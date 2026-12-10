// Handles certificate security tokens in Peppol SOAP messages.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace Peppol.Client;

/// <summary>Creates and resolves a WS-Security X.509 v3 binary security token reference.</summary>
public static class PeppolBinarySecurityToken
{
    private const string Wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
    private const string Wsu = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";
    public const string X509v3 = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-x509-token-profile-1.0#X509v3";
    public const string Base64Binary = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-soap-message-security-1.0#Base64Binary";

    public static XmlElement Create(XmlDocument document, X509Certificate2 certificate, string tokenId)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(certificate);
        ValidateId(tokenId);
        var token = document.CreateElement("wsse", "BinarySecurityToken", Wsse);
        As4XmlAttribute.Set(token, "wsu", "Id", Wsu, tokenId);
        token.SetAttribute("ValueType", X509v3);
        token.SetAttribute("EncodingType", Base64Binary);
        token.InnerText = Convert.ToBase64String(certificate.RawData);
        return token;
    }

    public static KeyInfoNode CreateKeyInfoReference(XmlDocument document, string tokenId)
    {
        ArgumentNullException.ThrowIfNull(document);
        ValidateId(tokenId);
        var securityReference = document.CreateElement("wsse", "SecurityTokenReference", Wsse);
        var reference = document.CreateElement("wsse", "Reference", Wsse);
        reference.SetAttribute("URI", "#" + tokenId);
        reference.SetAttribute("ValueType", X509v3);
        securityReference.AppendChild(reference);
        return new KeyInfoNode(securityReference);
    }

    /// <summary>Parses one uniquely referenced token; trust and identity must be validated separately.</summary>
    public static X509Certificate2 Resolve(XmlDocument document, XmlElement signature)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(signature);
        var ns = new XmlNamespaceManager(document.NameTable);
        ns.AddNamespace("ds", SignedXml.XmlDsigNamespaceUrl);
        ns.AddNamespace("wsse", Wsse);
        var refs = signature.SelectNodes("ds:KeyInfo/wsse:SecurityTokenReference/wsse:Reference", ns);
        if (refs?.Count != 1 || refs[0] is not XmlElement reference || reference.GetAttribute("ValueType") != X509v3)
            throw new CryptographicException("Exactly one X.509 token reference is required.");
        var uri = reference.GetAttribute("URI");
        if (!uri.StartsWith('#') || uri.Length < 2)
            throw new CryptographicException("Invalid token reference.");
        var id = uri[1..];
        ValidateId(id);
        XmlElement? token = null;
        var nodes = document.SelectNodes("//*[@*[local-name()='Id' or local-name()='id' or local-name()='ID']]");
        if (nodes is not null)
            foreach (XmlNode node in nodes)
                if (node is XmlElement element)
                    foreach (XmlAttribute attribute in element.Attributes)
                        if (attribute.LocalName is "Id" or "id" or "ID" && attribute.Value == id)
                        {
                            if (token is not null || element.LocalName != "BinarySecurityToken" || element.NamespaceURI != Wsse ||
                                attribute.LocalName != "Id" || attribute.NamespaceURI != Wsu)
                                throw new CryptographicException("Ambiguous security token ID.");
                            token = element;
                        }
        if (token is null || token.GetAttribute("ValueType") != X509v3 || token.GetAttribute("EncodingType") != Base64Binary ||
            !ReferenceEquals(token.ParentNode, signature.ParentNode))
            throw new CryptographicException("Invalid binary security token.");
        try
        {
            return X509CertificateLoader.LoadCertificate(Convert.FromBase64String(token.InnerText));
        }
        catch (FormatException ex) { throw new CryptographicException("Invalid security token certificate encoding.", ex); }
    }

    private static void ValidateId(string id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 128 || (!char.IsAsciiLetter(id[0]) && id[0] != '_') ||
            id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_' and not '.'))
            throw new ArgumentException("Invalid security token identifier.", nameof(id));
    }
}
