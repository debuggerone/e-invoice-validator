// Creates protected outbound Peppol AS4 packages.

using System.IO.Compression;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using Peppol.Core;

namespace Peppol.Client;

/// <summary>
/// Implements the Peppol AS4 wire-level signing, attachment protection and
/// encryption, and returns a multipart/related package. A complete provider
/// must bind the header, SOAP body, MIME attachment and recipient certificate.
/// </summary>
public interface IPeppolAs4WireProtector
{
    Task<HttpContent> ProtectAsync(XDocument envelope, ReadOnlyMemory<byte> compressedSbdh,
        string payloadContentId, X509Certificate2 recipientCertificate, CancellationToken cancellationToken);
}

/// <summary>
/// Builds the Peppol header and compressed integrated SBDH, then delegates the
/// required security and MIME packaging to an explicitly configured provider.
/// It is not a complete AS4 wire-security implementation by itself.
/// </summary>
public sealed class PeppolProtectedPackageFactory : IAs4ProtectedPackageFactory
{
    private readonly string _senderAp;
    private readonly Func<X509Certificate2, string> _validateAndIdentifyReceiver;
    private readonly IPeppolAs4WireProtector _protector;
    private readonly Func<DateTimeOffset> _clock;
    private readonly PeppolParticipantRegistry _participants;
    private readonly PeppolCapabilityRegistry? _capabilities;
    /// <summary>Directory lookup for messages whose originating application supplied no C1 country.</summary>
    public Func<Participant, string>? ResolveSenderCountry
    {
        get; init;
    }
    public string SenderAccessPointId => _senderAp;

    public PeppolProtectedPackageFactory(string senderAccessPointId, Func<X509Certificate2, string> validateAndIdentifyReceiver,
        IPeppolAs4WireProtector protector, PeppolParticipantRegistry participants, Func<DateTimeOffset>? clock = null,
        PeppolCapabilityRegistry? capabilities = null)
    {
        if (string.IsNullOrWhiteSpace(senderAccessPointId) || senderAccessPointId.Any(char.IsControl))
            throw new ArgumentException("Invalid sender access point identifier.", nameof(senderAccessPointId));
        _senderAp = senderAccessPointId;
        _validateAndIdentifyReceiver = validateAndIdentifyReceiver ?? throw new ArgumentNullException(nameof(validateAndIdentifyReceiver));
        _protector = protector ?? throw new ArgumentNullException(nameof(protector));
        _participants = participants ?? throw new ArgumentNullException(nameof(participants));
        _capabilities = capabilities;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public async Task<HttpContent> CreateAsync(Message message, Endpoint endpoint, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(endpoint);
        _participants.Validate(message.Sender);
        _participants.Validate(message.Receiver);
        _capabilities?.Validate(message.Capability);
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.Equals(endpoint.TransportProfile, VerifiedSmpMetadata.As4Profile, StringComparison.Ordinal) ||
            endpoint.Certificate is null || endpoint.Certificate.Length == 0)
            throw new InvalidDataException("Invalid Peppol AS4 endpoint metadata.");
        using var recipient = X509CertificateLoader.LoadCertificate(endpoint.Certificate);
        var recipientAp = _validateAndIdentifyReceiver(recipient);
        if (string.IsNullOrWhiteSpace(recipientAp) || recipientAp.Any(char.IsControl))
            throw new InvalidDataException("Recipient certificate has no valid access point identity.");
        var now = _clock();
        if (now == default)
            throw new InvalidOperationException("Invalid message creation time.");
        var sbdh = PeppolSbdh.Wrap(message, now, message.SenderCountry ?? ResolveSenderCountry?.Invoke(message.Sender));
        byte[] compressed;
        using (var buffer = new MemoryStream())
        {
            using (var gzip = new GZipStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
                await gzip.WriteAsync(sbdh, cancellationToken).ConfigureAwait(false);
            compressed = buffer.ToArray();
        }
        var payloadId = "payload@peppol";
        var envelope = PeppolAs4Envelope.Create(message, _senderAp, recipientAp, message.Id, payloadId, now);
        var result = await _protector.ProtectAsync(envelope, compressed, payloadId, recipient, cancellationToken).ConfigureAwait(false);
        if (result is null || !string.Equals(result.Headers.ContentType?.MediaType, "multipart/related", StringComparison.OrdinalIgnoreCase))
        {
            result?.Dispose();
            throw new InvalidDataException("AS4 security provider did not return multipart/related content.");
        }
        return result;
    }
}
