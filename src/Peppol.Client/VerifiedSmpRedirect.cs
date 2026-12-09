using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml;
using Peppol.Core;
using Peppol.Discovery;

namespace Peppol.Client;

/// <summary>
/// Verifies one signed SMP redirect and binds the destination signer to the
/// signed certificate UID using an explicit deployment-specific UID extractor.
/// Both SMP signers and the AP endpoint certificate require configured trust.
/// </summary>
public sealed class VerifiedSmpRedirect : ISignedSmpRedirectVerifier
{
    private const string Smp = "http://busdox.org/serviceMetadata/publishing/1.0/";
    private readonly Action<X509Certificate2> _validateSmpSigner;
    private readonly Action<X509Certificate2> _validateEndpoint;
    private readonly Func<X509Certificate2, string> _certificateUid;

    public VerifiedSmpRedirect(Action<X509Certificate2> validateSmpSigner, Action<X509Certificate2> validateEndpoint,
        Func<X509Certificate2, string> certificateUid)
    {
        _validateSmpSigner = validateSmpSigner ?? throw new ArgumentNullException(nameof(validateSmpSigner));
        _validateEndpoint = validateEndpoint ?? throw new ArgumentNullException(nameof(validateEndpoint));
        _certificateUid = certificateUid ?? throw new ArgumentNullException(nameof(certificateUid));
    }

    public SignedSmpRedirect? Inspect(ReadOnlyMemory<byte> signedMetadata)
    {
        var document = SmpXmlSignature.Verify(signedMetadata, _validateSmpSigner);
        var ns = new XmlNamespaceManager(document.NameTable); ns.AddNamespace("s", Smp);
        var metadata = Single(document, "/s:SignedServiceMetadata/s:ServiceMetadata", ns);
        var redirects = metadata.SelectNodes("s:Redirect", ns);
        var information = metadata.SelectNodes("s:ServiceInformation", ns);
        if (redirects?.Count == 0 && information?.Count == 1) return null;
        if (redirects?.Count != 1 || information?.Count != 0 || redirects[0] is not XmlElement redirect)
            throw new CryptographicException("Invalid or ambiguous signed SMP redirect.");
        var uid = Single(redirect, "s:CertificateUID", ns).InnerText;
        if (string.IsNullOrWhiteSpace(uid) || uid.Length > 1024 || uid.Any(char.IsControl) ||
            !Uri.TryCreate(redirect.GetAttribute("href"), UriKind.Absolute, out var address) ||
            address.Scheme != Uri.UriSchemeHttps || address.Port != 443 || string.IsNullOrWhiteSpace(address.Host) ||
            !string.IsNullOrEmpty(address.UserInfo) || !string.IsNullOrEmpty(address.Query) || !string.IsNullOrEmpty(address.Fragment))
            throw new CryptographicException("Invalid signed SMP redirect target.");
        return new SignedSmpRedirect(address, uid);
    }

    public Endpoint VerifyDestination(ReadOnlyMemory<byte> signedMetadata, string certificateUid,
        Participant participant, Capability capability, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(certificateUid)) throw new ArgumentException("Certificate UID required.", nameof(certificateUid));
        void ValidateBoundSigner(X509Certificate2 certificate)
        {
            _validateSmpSigner(certificate);
            var actual = _certificateUid(certificate);
            if (string.IsNullOrWhiteSpace(actual) || !string.Equals(actual, certificateUid, StringComparison.Ordinal))
                throw new CryptographicException("SMP redirect certificate UID mismatch.");
        }
        // This rejects a second redirect because VerifiedSmpMetadata requires
        // exactly one ServiceInformation element and checks requested identifiers.
        return new VerifiedSmpMetadata(ValidateBoundSigner, _validateEndpoint).VerifyAndSelect(signedMetadata, participant, capability, now);
    }

    private static XmlElement Single(XmlNode parent, string path, XmlNamespaceManager ns)
    {
        var nodes = parent.SelectNodes(path, ns);
        return nodes?.Count == 1 && nodes[0] is XmlElement element ? element : throw new CryptographicException("Missing or ambiguous SMP element.");
    }
}
