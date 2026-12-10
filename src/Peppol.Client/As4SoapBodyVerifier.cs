// Verifies signatures over AS4 SOAP message content.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace Peppol.Client;

/// <summary>
/// Verifies the SOAP Body signature and rejects signature wrapping.
/// A separate AS4 profile validator must also verify signed ebMS headers,
/// MIME attachments, algorithms, trust and the complete signature coverage.
/// </summary>
public static class As4SoapBodyVerifier
{
    private const string Soap = "http://www.w3.org/2003/05/soap-envelope";
    private const string Wsu = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";
    private const string Wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";

    public static void Verify(XmlDocument document, X509Certificate2 signer,
        As4CertificateTrust trust)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(signer);
        ArgumentNullException.ThrowIfNull(trust);
        var ns = new XmlNamespaceManager(document.NameTable);
        ns.AddNamespace("s", Soap);
        ns.AddNamespace("w", Wsse);
        var bodies = document.SelectNodes("/s:Envelope/s:Body", ns);
        if (bodies?.Count != 1 || bodies[0] is not XmlElement body)
            throw new CryptographicException("Exactly one SOAP Body required");
        if (document.GetElementsByTagName("Body", Soap).Count != 1)
            throw new CryptographicException("Nested or duplicate SOAP Body rejected");
        var headers = document.SelectNodes("/s:Envelope/s:Header", ns);
        if (headers?.Count != 1 || document.GetElementsByTagName("Header", Soap).Count != 1)
            throw new CryptographicException("Exactly one SOAP Header required");
        var signatures = document.SelectNodes("/s:Envelope/s:Header/w:Security/*[local-name()='Signature' and namespace-uri()='http://www.w3.org/2000/09/xmldsig#']", ns);
        if (signatures?.Count != 1 || signatures[0] is not XmlElement signature ||
            document.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl).Count != 1)
            throw new CryptographicException("Exactly one WS-Security signature required");
        if (document.DocumentElement?.NamespaceURI != Soap || document.DocumentElement.LocalName != "Envelope")
            throw new CryptographicException("Invalid SOAP envelope");
        var securityHeaders = document.SelectNodes("/s:Envelope/s:Header/w:Security", ns);
        if (securityHeaders?.Count != 1 || document.GetElementsByTagName("Security", Wsse).Count != 1)
            throw new CryptographicException("Exactly one WS-Security header required");
        var bodyId = body.GetAttribute("Id", Wsu);
        if (string.IsNullOrWhiteSpace(bodyId))
            throw new CryptographicException("Unsigned SOAP Body");
        foreach (XmlAttribute attribute in body.Attributes)
            if ((attribute.LocalName == "Id" || attribute.LocalName == "id") &&
                (attribute.LocalName != "Id" || attribute.NamespaceURI != Wsu))
                throw new CryptographicException("Ambiguous SOAP Body ID attributes");
        var ids = document.SelectNodes("//*[@*[local-name()='Id' or local-name()='id']]");
        if (ids is not null)
        {
            foreach (XmlNode node in ids)
            {
                if (node is XmlElement element && !ReferenceEquals(element, body))
                {
                    foreach (XmlAttribute attr in element.Attributes)
                        if ((attr.LocalName == "Id" || attr.LocalName == "id") && attr.Value == bodyId)
                            throw new CryptographicException("Duplicate signed reference ID");
                }
            }
        }
        var signed = new BodySignedXml(document, body);
        signed.LoadXml(signature);
        if (signed.SignedInfo?.References.Count != 1 ||
            signed.SignedInfo.SignatureMethod != SignedXml.XmlDsigRSASHA256Url)
            throw new CryptographicException("Unexpected signature method or reference count");
        var reference = (Reference)signed.SignedInfo.References[0]!;
        if (reference.Uri != "#" + bodyId || reference.DigestMethod != SignedXml.XmlDsigSHA256Url)
            throw new CryptographicException("SOAP Body signature reference mismatch");
        if (signed.SignedInfo.CanonicalizationMethod != SignedXml.XmlDsigExcC14NTransformUrl)
            throw new CryptographicException("Unsupported canonicalization method");
        if (reference.TransformChain.Count != 1 ||
            reference.TransformChain[0].Algorithm != SignedXml.XmlDsigExcC14NTransformUrl)
            throw new CryptographicException("Unsupported reference transforms");
        trust.Validate(signer);
        if (!signed.CheckSignature(signer, verifySignatureOnly: true))
            throw new CryptographicException("SOAP Body signature invalid");
    }

    private sealed class BodySignedXml(XmlDocument document, XmlElement body) : SignedXml(document)
    {
        public override XmlElement? GetIdElement(XmlDocument? doc, string id) =>
            body.GetAttribute("Id", Wsu) == id ? body : null;
    }
}
