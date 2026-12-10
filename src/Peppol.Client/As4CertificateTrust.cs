// Evaluates certificate trust for AS4 message security.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Peppol.Client;

/// <summary>
/// Explicit trust policy for AS4 signing certificates. A pinned public key is
/// checked alongside chain validity; callers provide the appropriate trust
/// anchors and revocation policy for their Peppol environment.
/// </summary>
public sealed class As4CertificateTrust
{
    private readonly byte[] _pinnedSpkiHash;
    private readonly X509Certificate2Collection _trustedRoots;
    private readonly X509RevocationMode _revocationMode;

    public As4CertificateTrust(byte[] pinnedSpkiSha256,
        X509Certificate2Collection trustedRoots,
        X509RevocationMode revocationMode = X509RevocationMode.Online)
    {
        ArgumentNullException.ThrowIfNull(pinnedSpkiSha256);
        ArgumentNullException.ThrowIfNull(trustedRoots);
        if (pinnedSpkiSha256.Length != 32)
            throw new ArgumentException("Expected SHA-256 digest", nameof(pinnedSpkiSha256));
        if (trustedRoots.Count == 0)
            throw new ArgumentException("At least one trusted root is required", nameof(trustedRoots));
        _pinnedSpkiHash = (byte[])pinnedSpkiSha256.Clone();
        _trustedRoots = new X509Certificate2Collection();
        _trustedRoots.AddRange(trustedRoots);
        _revocationMode = revocationMode;
    }

    public void Validate(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.AddRange(_trustedRoots);
        chain.ChainPolicy.RevocationMode = _revocationMode;
        chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag;
        if (!chain.Build(certificate))
            throw new CryptographicException("AS4 signing certificate chain validation failed");
        var publicKey = certificate.PublicKey.ExportSubjectPublicKeyInfo();
        var actual = SHA256.HashData(publicKey);
        if (!CryptographicOperations.FixedTimeEquals(actual, _pinnedSpkiHash))
            throw new CryptographicException("AS4 signing certificate public key mismatch");
    }
}
