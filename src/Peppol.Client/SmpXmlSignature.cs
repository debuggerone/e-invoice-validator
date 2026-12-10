// Signs and verifies SMP XML metadata.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace Peppol.Client;

/// <summary>
/// Verifies an enveloped SignedServiceMetadata XML signature using the algorithm
/// constraints of Peppol SMP 1.4.0 section 5.5.1. The caller must validate the
/// signing certificate's Peppol chain, identity, revocation and trust policy.
/// This verifies a signature only; it does not select or trust an endpoint.
/// </summary>
public static class SmpXmlSignature
{
    private const string Smp = "http://busdox.org/serviceMetadata/publishing/1.0/";
    private const string Dsig = SignedXml.XmlDsigNamespaceUrl;

    public static XmlDocument Verify(ReadOnlyMemory<byte> xml, Action<X509Certificate2> validateSigner,
        int maxBytes = 1024 * 1024)
    {
        ArgumentNullException.ThrowIfNull(validateSigner);
        if (maxBytes <= 0 || xml.Length == 0 || xml.Length > maxBytes)
            throw new ArgumentException("Invalid signed SMP metadata size.", nameof(xml));
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = maxBytes
        };
        var document = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        using (var stream = new MemoryStream(xml.ToArray(), writable: false))
        using (var reader = XmlReader.Create(stream, settings))
            document.Load(reader);
        if (document.DocumentElement is not XmlElement root || root.LocalName != "SignedServiceMetadata" || root.NamespaceURI != Smp)
            throw new CryptographicException("Unexpected SMP metadata document root.");
        var ns = new XmlNamespaceManager(document.NameTable);
        ns.AddNamespace("smp", Smp);
        ns.AddNamespace("ds", Dsig);
        var signatures = document.SelectNodes("/smp:SignedServiceMetadata/ds:Signature", ns);
        if (signatures?.Count != 1 || signatures[0] is not XmlElement signature ||
            document.GetElementsByTagName("Signature", Dsig).Count != 1 ||
            document.SelectNodes("/smp:SignedServiceMetadata/smp:ServiceMetadata", ns)?.Count != 1)
            throw new CryptographicException("Missing or ambiguous SMP signature or metadata.");
        var certificates = signature.SelectNodes("ds:KeyInfo/ds:X509Data/ds:X509Certificate", ns);
        if (certificates?.Count != 1 || certificates[0] is not XmlElement certificateElement)
            throw new CryptographicException("Exactly one SMP signer certificate is required.");
        byte[] certificateDer;
        try
        {
            certificateDer = Convert.FromBase64String(certificateElement.InnerText);
        }
        catch (FormatException ex) { throw new CryptographicException("Invalid SMP signer certificate encoding.", ex); }
        using var certificate = X509CertificateLoader.LoadCertificate(certificateDer);
        var signed = new SignedXml(document);
        signed.LoadXml(signature);
        if (signed.SignedInfo is null || signed.SignedInfo.References.Count != 1 ||
            signed.SignedInfo.SignatureMethod != SignedXml.XmlDsigRSASHA256Url ||
            signed.SignedInfo.CanonicalizationMethod != SignedXml.XmlDsigC14NTransformUrl)
            throw new CryptographicException("Unsupported SMP signature algorithm or reference count.");
        if (signed.SignedInfo.References[0] is not Reference reference || reference.Uri != string.Empty ||
            reference.DigestMethod != SignedXml.XmlDsigSHA256Url || reference.TransformChain.Count != 1 ||
            reference.TransformChain[0].Algorithm != SignedXml.XmlDsigEnvelopedSignatureTransformUrl)
            throw new CryptographicException("Unsupported SMP signature reference or transform.");
        validateSigner(certificate);
        if (!signed.CheckSignature(certificate, verifySignatureOnly: true))
            throw new CryptographicException("SMP XML signature verification failed.");
        return document;
    }
}
