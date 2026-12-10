// Signs AS4 SOAP message content.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace Peppol.Client;

/// <summary>
/// Signs the SOAP Body with XMLDSIG using an explicitly supplied X.509 key.
/// This is a WS-Security building block, not a complete Peppol AS4 profile.
/// </summary>
public static class As4SoapBodySigner
{
    private const string SoapNs = "http://www.w3.org/2003/05/soap-envelope";
    private const string WsuNs = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";
    private const string WsseNs = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";

    public static XmlDocument Sign(XmlDocument envelope, X509Certificate2 signingCertificate)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(signingCertificate);
        if (!signingCertificate.HasPrivateKey)
            throw new CryptographicException("Signing certificate requires a private key");
        var result = (XmlDocument)envelope.CloneNode(true);
        result.PreserveWhitespace = true;
        if (result.DocumentElement?.NamespaceURI != SoapNs || result.DocumentElement.LocalName != "Envelope")
            throw new CryptographicException("Invalid SOAP envelope");
        var ns = new XmlNamespaceManager(result.NameTable);
        ns.AddNamespace("soap", SoapNs);
        var body = result.SelectSingleNode("/soap:Envelope/soap:Body", ns) as XmlElement
            ?? throw new CryptographicException("SOAP Body is missing");
        if (result.SelectNodes("/soap:Envelope/soap:Body", ns)?.Count != 1 ||
            result.GetElementsByTagName("Body", SoapNs).Count != 1)
            throw new CryptographicException("Ambiguous SOAP Body");
        var header = result.SelectSingleNode("/soap:Envelope/soap:Header", ns) as XmlElement
            ?? throw new CryptographicException("SOAP Header is missing");
        if (result.SelectNodes("/soap:Envelope/soap:Header", ns)?.Count != 1 ||
            result.GetElementsByTagName("Header", SoapNs).Count != 1)
            throw new CryptographicException("Ambiguous SOAP Header");
        if (result.GetElementsByTagName("Security", WsseNs).Count != 0)
            throw new CryptographicException("Envelope already contains WS-Security");
        if (result.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl).Count != 0)
            throw new CryptographicException("Envelope already contains an XML signature");
        // Prevent caller-controlled ID attributes from being mistaken for the signed body.
        foreach (XmlAttribute attribute in body.Attributes)
            if (attribute.LocalName == "Id" || attribute.LocalName == "id")
                throw new CryptographicException("SOAP Body already contains an ID attribute");
        const string bodyId = "as4-body";
        if (result.SelectNodes("//*[@Id='as4-body' or @id='as4-body']")?.Count > 0)
            throw new CryptographicException("Duplicate signature reference ID");
        if (body.HasAttribute("Id", WsuNs))
            throw new CryptographicException("SOAP Body already has a security ID");
        if (result.SelectNodes("//*[@*[local-name()='Id' or local-name()='id']]") is XmlNodeList nodes)
        {
            foreach (XmlNode node in nodes)
            {
                if (node is not XmlElement element)
                    continue;
                foreach (XmlAttribute attribute in element.Attributes)
                    if ((attribute.LocalName == "Id" || attribute.LocalName == "id") && attribute.Value == bodyId)
                        throw new CryptographicException("Duplicate signature reference ID");
            }
        }
        As4XmlAttribute.Set(body, "wsu", "Id", WsuNs, bodyId);
        using var key = signingCertificate.GetRSAPrivateKey()
            ?? throw new CryptographicException("RSA signing key required");
        var signed = new SoapSignedXml(result) { SigningKey = key };
        var signedInfo = signed.SignedInfo ?? throw new CryptographicException("SignedInfo unavailable");
        signedInfo.CanonicalizationMethod = SignedXml.XmlDsigExcC14NTransformUrl;
        signedInfo.SignatureMethod = SignedXml.XmlDsigRSASHA256Url;
        var reference = new Reference("#" + bodyId) { DigestMethod = SignedXml.XmlDsigSHA256Url };
        reference.AddTransform(new XmlDsigExcC14NTransform());
        signed.AddReference(reference);
        var keyInfo = new KeyInfo();
        keyInfo.AddClause(new KeyInfoX509Data(signingCertificate));
        signed.KeyInfo = keyInfo;
        signed.ComputeSignature();
        var security = result.CreateElement("wsse", "Security", WsseNs);
        As4XmlAttribute.Set(security, "s", "mustUnderstand", SoapNs, "true");
        security.AppendChild(result.ImportNode(signed.GetXml(), true));
        header.AppendChild(security);
        return result;
    }

    private sealed class SoapSignedXml(XmlDocument document) : SignedXml(document)
    {
        public override XmlElement? GetIdElement(XmlDocument? document, string idValue)
        {
            if (document is null || idValue != "as4-body")
                return null;
            var ns = new XmlNamespaceManager(document.NameTable);
            ns.AddNamespace("soap", SoapNs);
            var body = document.SelectSingleNode("/soap:Envelope/soap:Body", ns) as XmlElement;
            return body?.GetAttribute("Id", WsuNs) == idValue ? body : null;
        }
    }
}
