// Reads and decrypts encrypted AS4 MIME attachments.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml;

namespace Peppol.Client;

/// <summary>
/// Parses and decrypts one restricted XML Encryption attachment. The resulting
/// plaintext is unauthenticated as an AS4 message until the sender's complete
/// signature, participant identity and message references have been verified.
/// </summary>
public static class As4EncryptedAttachmentReader
{
    private const string Soap = "http://www.w3.org/2003/05/soap-envelope";
    private const string Wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
    private const string Wsu = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";
    private const string Ds = "http://www.w3.org/2000/09/xmldsig#";
    private const string Enc = "http://www.w3.org/2001/04/xmlenc#";
    private const string Enc11 = "http://www.w3.org/2009/xmlenc11#";
    private const string Swa = "http://docs.oasis-open.org/wss/oasis-wss-SwAProfile-1.1#";

    public static byte[] Decrypt(As4MimeParts parts, X509Certificate2 recipient)
    {
        ArgumentNullException.ThrowIfNull(recipient);
        var (tokenBytes, encrypted) = Read(parts);
        if (!CryptographicOperations.FixedTimeEquals(tokenBytes, recipient.RawData))
            throw new CryptographicException("Encrypted attachment is not addressed to this certificate.");
        return As4AttachmentEncryption.Decrypt(encrypted, recipient);
    }

    internal static (byte[] RecipientDer, As4EncryptedAttachment Attachment) Read(As4MimeParts parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var document = As4SoapResponseParser.Parse(parts.Soap);
        var ns = new XmlNamespaceManager(document.NameTable);
        ns.AddNamespace("s", Soap);
        ns.AddNamespace("wsse", Wsse);
        ns.AddNamespace("wsu", Wsu);
        ns.AddNamespace("ds", Ds);
        ns.AddNamespace("x", Enc);
        ns.AddNamespace("x11", Enc11);
        var security = Single(document, "/s:Envelope/s:Header/wsse:Security", ns);
        if (document.GetElementsByTagName("Security", Wsse).Count != 1 ||
            document.GetElementsByTagName("EncryptedKey", Enc).Count != 1 ||
            document.GetElementsByTagName("EncryptedData", Enc).Count != 1)
            throw new CryptographicException("Duplicate AS4 encryption metadata.");
        var key = Single(security, "x:EncryptedKey", ns);
        var data = Single(security, "x:EncryptedData", ns);
        var keyId = key.GetAttribute("Id");
        var dataId = data.GetAttribute("Id");
        if (string.IsNullOrWhiteSpace(keyId) || string.IsNullOrWhiteSpace(dataId) || keyId == dataId)
            throw new CryptographicException("Invalid AS4 encryption IDs.");
        CheckUniqueId(document, keyId, key, "Id", "");
        CheckUniqueId(document, dataId, data, "Id", "");
        if (Single(key, "x:EncryptionMethod", ns).GetAttribute("Algorithm") != Enc11 + "rsa-oaep" ||
            Single(key, "x:EncryptionMethod/ds:DigestMethod", ns).GetAttribute("Algorithm") != Enc + "sha256" ||
            Single(key, "x:EncryptionMethod/x11:MGF", ns).GetAttribute("Algorithm") != Enc11 + "mgf1sha256" ||
            Single(data, "x:EncryptionMethod", ns).GetAttribute("Algorithm") != Enc11 + "aes128-gcm" ||
            data.GetAttribute("Type") != Swa + "Attachment-Content-Only" || data.GetAttribute("MimeType") != "application/gzip")
            throw new CryptographicException("Unsupported AS4 encryption algorithms.");
        if (Single(key, "x:ReferenceList/x:DataReference", ns).GetAttribute("URI") != "#" + dataId ||
            Single(data, "ds:KeyInfo/wsse:SecurityTokenReference/wsse:Reference", ns).GetAttribute("URI") != "#" + keyId ||
            !As4ContentId.MatchesWireReference(Single(data, "x:CipherData/x:CipherReference", ns).GetAttribute("URI"), parts.AttachmentContentId) ||
            Single(data, "x:CipherData/x:CipherReference/x:Transforms/ds:Transform", ns).GetAttribute("Algorithm") != Swa + "Attachment-Ciphertext-Transform")
            throw new CryptographicException("AS4 encrypted-part references do not match.");
        var recipientLink = Single(key, "ds:KeyInfo/wsse:SecurityTokenReference/wsse:Reference", ns);
        var tokenUri = recipientLink.GetAttribute("URI");
        if (!tokenUri.StartsWith('#') || tokenUri.Length < 2 || recipientLink.GetAttribute("ValueType") != PeppolBinarySecurityToken.X509v3)
            throw new CryptographicException("Invalid recipient token reference.");
        var tokenId = tokenUri[1..];
        XmlElement? token = null;
        foreach (XmlNode node in security.GetElementsByTagName("BinarySecurityToken", Wsse))
            if (node is XmlElement element && element.GetAttribute("Id", Wsu) == tokenId)
            {
                if (token is not null)
                    throw new CryptographicException("Ambiguous recipient token.");
                token = element;
            }
        if (token is null || token.GetAttribute("ValueType") != PeppolBinarySecurityToken.X509v3 ||
            token.GetAttribute("EncodingType") != PeppolBinarySecurityToken.Base64Binary)
            throw new CryptographicException("Invalid recipient security token.");
        CheckUniqueId(document, tokenId, token, "Id", Wsu);
        byte[] tokenBytes, wrapped;
        try
        {
            tokenBytes = Convert.FromBase64String(token.InnerText);
            wrapped = Convert.FromBase64String(Single(key, "x:CipherData/x:CipherValue", ns).InnerText);
        }
        catch (FormatException ex) { throw new CryptographicException("Invalid AS4 encryption data encoding.", ex); }
        return (tokenBytes, new As4EncryptedAttachment(parts.Attachment, wrapped));
    }

    private static XmlElement Single(XmlNode parent, string path, XmlNamespaceManager ns)
    {
        var nodes = parent.SelectNodes(path, ns);
        if (nodes?.Count != 1 || nodes[0] is not XmlElement result)
            throw new CryptographicException("Missing or ambiguous AS4 encryption element.");
        return result;
    }

    private static void CheckUniqueId(XmlDocument document, string id, XmlElement expected, string localName, string namespaceUri)
    {
        var matches = 0;
        var nodes = document.SelectNodes("//*[@*[local-name()='Id' or local-name()='id' or local-name()='ID']]");
        if (nodes is not null)
            foreach (XmlNode node in nodes)
                if (node is XmlElement element)
                    foreach (XmlAttribute attribute in element.Attributes)
                        if (attribute.LocalName is "Id" or "id" or "ID" && attribute.Value == id)
                        {
                            if (!ReferenceEquals(element, expected) || attribute.LocalName != localName || attribute.NamespaceURI != namespaceUri)
                                throw new CryptographicException("Ambiguous AS4 encryption ID.");
                            matches++;
                        }
        if (matches != 1)
            throw new CryptographicException("Invalid AS4 encryption ID.");
    }
}
