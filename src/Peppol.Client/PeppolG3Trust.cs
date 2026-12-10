// Configures Peppol G3 certificate trust by environment.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Peppol.Discovery;

namespace Peppol.Client;

public enum PeppolPkiEnvironment
{
    Test, Production
}

/// <summary>OpenPeppol G3 two-tier hierarchy with pinned environment and issuer role.</summary>
public sealed class PeppolG3Trust : IDisposable
{
    private readonly X509Certificate2 _root;
    private readonly X509Certificate2 _smp;
    private readonly X509Certificate2 _ap;

    public PeppolG3Trust(PeppolPkiEnvironment environment, string caDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(caDirectory);
        var suffix = environment switch
        {
            PeppolPkiEnvironment.Test => "_TEST_CA-G3.pem",
            PeppolPkiEnvironment.Production => "_CA-G3.pem",
            _ => throw new ArgumentOutOfRangeException(nameof(environment))
        };
        using var resource = typeof(PeppolG3Trust).Assembly.GetManifestResourceStream("Peppol.G3Authorities")
            ?? throw new InvalidOperationException("G3 authority pins are missing.");
        using var pins = JsonDocument.Parse(resource);
        X509Certificate2 Load(string name)
        {
            var certificate = X509Certificate2.CreateFromPem(File.ReadAllText(Path.Combine(caDirectory, name)));
            var expected = pins.RootElement.GetProperty("authorities").GetProperty(name).GetString();
            if (string.Equals(certificate.GetCertHashString(HashAlgorithmName.SHA256), expected, StringComparison.OrdinalIgnoreCase))
                return certificate;
            certificate.Dispose();
            throw new CryptographicException("Unexpected OpenPeppol authority fingerprint: " + name);
        }
        _root = Load("PEPPOL_Root" + suffix);
        try
        {
            _smp = Load("PEPPOL_SERVICE_METADATA_PUBLISHER" + suffix);
            try
            {
                _ap = Load("PEPPOL_ACCESS_POINT" + suffix);
            }
            catch { _smp.Dispose(); throw; }
        }
        catch { _root.Dispose(); throw; }
    }

    public void ValidateMetadataSigner(X509Certificate2 certificate) =>
        Validate(certificate, _smp, X509KeyUsageFlags.DigitalSignature);

    public void ValidateApSigner(X509Certificate2 certificate) =>
        Validate(certificate, _ap, X509KeyUsageFlags.DigitalSignature);

    public void ValidateApEncryption(X509Certificate2 certificate) =>
        Validate(certificate, _ap, X509KeyUsageFlags.KeyEncipherment);

    private void Validate(X509Certificate2 certificate, X509Certificate2 issuer, X509KeyUsageFlags usage)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        var flags = certificate.Extensions.OfType<X509KeyUsageExtension>().SingleOrDefault();
        var constraints = certificate.Extensions.OfType<X509BasicConstraintsExtension>().SingleOrDefault();
        using var rsa = certificate.GetRSAPublicKey();
        if (rsa is null || rsa.KeySize < 2048 || constraints?.CertificateAuthority == true ||
            flags is null || !flags.KeyUsages.HasFlag(usage))
            throw new CryptographicException("Invalid Peppol leaf certificate or key usage.");
        _ = PeppolCertificateIdentity.AccessPointSubjectCommonName(certificate);
        using var chain = new X509Chain();
        var policy = chain.ChainPolicy;
        policy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        policy.CustomTrustStore.Add(_root);
        policy.ExtraStore.Add(issuer);
        policy.DisableCertificateDownloads = true;
        policy.RevocationMode = X509RevocationMode.Online;
        policy.RevocationFlag = X509RevocationFlag.ExcludeRoot;
        policy.VerificationFlags = X509VerificationFlags.NoFlag;
        policy.UrlRetrievalTimeout = TimeSpan.FromSeconds(10);
        if (!chain.Build(certificate) || chain.ChainElements.Count != 3 ||
            !chain.ChainElements[1].Certificate.RawDataMemory.Span.SequenceEqual(issuer.RawDataMemory.Span) ||
            !chain.ChainElements[2].Certificate.RawDataMemory.Span.SequenceEqual(_root.RawDataMemory.Span))
            throw new CryptographicException("OpenPeppol issuer role, chain or revocation check failed.");
    }

    public SmpDiscovery CreateDiscovery(ISmlResolver resolver, string smlDomain, TimeSpan timeout) =>
        new(resolver, new VerifiedSmpMetadata(ValidateMetadataSigner, ValidateApEncryption), smlDomain, timeout,
            redirects: new VerifiedSmpRedirect(ValidateMetadataSigner, ValidateApEncryption));

    public void Dispose()
    {
        _ap.Dispose();
        _smp.Dispose();
        _root.Dispose();
    }
}
