// Uses inbound keys for message verification and receipt creation.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Peppol.Core;

namespace Peppol.Client;

/// <summary>Retains selected AP keys through the announced overlap and signs receipts with the addressed key.</summary>
public sealed class PeppolInboundKeys : IInboundMessageVerifierWithDiagnostics, IAs4ReceiptFactory, IDisposable
{
    private sealed record Key(RotatingCertificateProvider Provider, DateTimeOffset Until);
    private readonly object _gate = new();
    private readonly Dictionary<string, Key> _keys = new(StringComparer.OrdinalIgnoreCase);
    private readonly PeppolG3Trust _trust;
    private readonly string _ap;
    private readonly Func<X509Certificate2, PeppolInboundMessageVerifier> _verifier;
    private readonly As4SignedMessageVerifier _signature;
    private bool _disposed;

    public PeppolInboundKeys(PeppolG3Trust trust, As4SignedMessageVerifier signature,
        Func<X509Certificate2, PeppolInboundMessageVerifier> verifierFactory)
    {
        _trust = trust ?? throw new ArgumentNullException(nameof(trust));
        _signature = signature ?? throw new ArgumentNullException(nameof(signature));
        _ap = signature.ReceiverAccessPointId;
        _verifier = verifierFactory ?? throw new ArgumentNullException(nameof(verifierFactory));
    }

    /// <summary>Transfers ownership on success. During rollover keep both published keys until their respective deadlines.</summary>
    public void Retain(X509Certificate2 certificate, DateTimeOffset until)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        if (until <= DateTimeOffset.UtcNow || until > certificate.NotAfter.ToUniversalTime())
            throw new ArgumentOutOfRangeException(nameof(until));
        if (PeppolCertificateIdentity.AccessPointSubjectCommonName(certificate) != _ap)
            throw new CryptographicException("AP key belongs to a different service provider.");
        _trust.ValidateApSigner(certificate);
        var id = certificate.GetCertHashString(HashAlgorithmName.SHA256);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_keys.Count >= 16 || _keys.ContainsKey(id))
                throw new InvalidOperationException("Duplicate key or AP retention limit reached.");
            var provider = new RotatingCertificateProvider(certificate, _trust.ValidateApEncryption);
            _keys.Add(id, new Key(provider, until));
        }
    }

    public void Withdraw(string certificateSha256)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_keys.Remove(certificateSha256, out var removed))
                removed.Provider.Dispose();
        }
    }

    private RotatingCertificateProvider.Lease Select(ReadOnlyMemory<byte> package, string contentType)
    {
        var parts = As4MimeReader.ParseUserMessage(package, contentType, 32 * 1024 * 1024, peppol: true);
        var id = Convert.ToHexString(SHA256.HashData(As4EncryptedAttachmentReader.Read(parts).RecipientDer));
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_keys.TryGetValue(id, out var entry) || entry.Until <= DateTimeOffset.UtcNow)
                throw new CryptographicException("AP decryption key is unavailable or withdrawn.");
            return entry.Provider.Acquire();
        }
    }

    internal RotatingCertificateProvider.Lease AcquireSigner(ReadOnlyMemory<byte> package, string contentType)
    {
        var key = Select(package, contentType);
        try
        {
            _trust.ValidateApSigner(key.Certificate);
            return key;
        }
        catch { key.Dispose(); throw; }
    }

    public async Task<VerifiedInboundMessage> VerifyWithDiagnosticsAsync(ReadOnlyMemory<byte> package, string contentType, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var key = Select(package, contentType);
        _trust.ValidateApEncryption(key.Certificate);
        return await _verifier(key.Certificate).VerifyWithDiagnosticsAsync(package, contentType, ct).ConfigureAwait(false);
    }

    public async Task<Message> VerifyAsync(ReadOnlyMemory<byte> package, string contentType, CancellationToken ct) =>
        (await VerifyWithDiagnosticsAsync(package, contentType, ct).ConfigureAwait(false)).Message;

    public async Task<byte[]> CreateAsync(ReadOnlyMemory<byte> package, string contentType, Message message, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var key = AcquireSigner(package, contentType);
        return await new PeppolReceiptFactory(key.Certificate, key.Certificate, _signature)
            .CreateAsync(package, contentType, message, ct).ConfigureAwait(false);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            foreach (var key in _keys.Values)
                key.Provider.Dispose();
            _keys.Clear();
        }
    }
}
