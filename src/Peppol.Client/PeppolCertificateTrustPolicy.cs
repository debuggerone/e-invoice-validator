// Applies certificate trust and purpose requirements for Peppol.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Peppol.Client;

public enum PeppolCertificatePurpose
{
    MetadataSigning, EndpointEncryption
}

/// <summary>
/// Strict configurable certificate trust boundary for SMP metadata signing or
/// endpoint encryption. Trust roots, allowed public-key hashes and an identity
/// predicate are supplied by the deployment for each distinct certificate role.
/// Online revocation failures fail validation. This is not a substitute for
/// auditing the full certificate profile and trust anchors for the Peppol network.
/// </summary>
public sealed class PeppolCertificateTrustPolicy
{
    private readonly X509Certificate2Collection _roots = new();
    private readonly byte[][] _pins;
    private readonly Func<X509Certificate2, bool> _identity;
    private readonly PeppolCertificatePurpose _purpose;

    public PeppolCertificateTrustPolicy(X509Certificate2Collection trustedRoots, IEnumerable<byte[]> allowedSpkiSha256,
        PeppolCertificatePurpose purpose, Func<X509Certificate2, bool> identity)
    {
        ArgumentNullException.ThrowIfNull(trustedRoots);
        ArgumentNullException.ThrowIfNull(allowedSpkiSha256);
        _identity = identity ?? throw new ArgumentNullException(nameof(identity));
        if (!Enum.IsDefined(purpose))
            throw new ArgumentOutOfRangeException(nameof(purpose));
        if (trustedRoots.Count == 0)
            throw new ArgumentException("At least one explicit trust root is required.", nameof(trustedRoots));
        _roots.AddRange(trustedRoots);
        _pins = allowedSpkiSha256.Select(pin => pin is { Length: 32 } ? (byte[])pin.Clone() :
            throw new ArgumentException("Each public-key pin must be a SHA-256 digest.", nameof(allowedSpkiSha256))).ToArray();
        if (_pins.Length == 0)
            throw new ArgumentException("At least one public-key pin is required.", nameof(allowedSpkiSha256));
        _purpose = purpose;
    }

    public void Validate(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        var constraints = certificate.Extensions.OfType<X509BasicConstraintsExtension>().ToArray();
        if (constraints.Length > 1 || constraints.Any(x => x.CertificateAuthority))
            throw new CryptographicException("A CA certificate cannot be used as a Peppol endpoint certificate.");
        var usages = certificate.Extensions.OfType<X509KeyUsageExtension>().ToArray();
        if (usages.Length != 1)
            throw new CryptographicException("A single key usage extension is required.");
        var required = _purpose == PeppolCertificatePurpose.MetadataSigning
            ? X509KeyUsageFlags.DigitalSignature
            : X509KeyUsageFlags.KeyEncipherment;
        if ((usages[0].KeyUsages & required) != required)
            throw new CryptographicException("Certificate key usage does not permit the selected role.");
        var hash = SHA256.HashData(certificate.PublicKey.ExportSubjectPublicKeyInfo());
        var pinned = false;
        foreach (var pin in _pins)
            pinned |= CryptographicOperations.FixedTimeEquals(hash, pin);
        if (!pinned || !_identity(certificate))
            throw new CryptographicException("Certificate pin or identity mismatch.");
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.AddRange(_roots);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.Online;
        chain.ChainPolicy.RevocationFlag = X509RevocationFlag.ExcludeRoot;
        chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag;
        chain.ChainPolicy.UrlRetrievalTimeout = TimeSpan.FromSeconds(10);
        if (!chain.Build(certificate))
            throw new CryptographicException("Certificate chain or revocation validation failed.");
    }
}
