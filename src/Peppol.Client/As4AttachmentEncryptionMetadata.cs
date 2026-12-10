// Reads and writes encryption metadata for AS4 attachments.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace Peppol.Client;

/// <summary>Builds XML Encryption references for one AES-128-GCM MIME attachment.</summary>
public static class As4AttachmentEncryptionMetadata
{
    private const string Enc = "http://www.w3.org/2001/04/xmlenc#";
    private const string Enc11 = "http://www.w3.org/2009/xmlenc11#";
    private const string Ds = SignedXml.XmlDsigNamespaceUrl;
    private const string Wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
    private const string Wsse11 = "http://docs.oasis-open.org/wss/oasis-wss-wssecurity-secext-1.1.xsd";
    private const string Swa = "http://docs.oasis-open.org/wss/oasis-wss-SwAProfile-1.1#";

    /// <summary>
    /// Adds the recipient BST, EncryptedKey and EncryptedData nodes to an existing
    /// WS-Security header. Caller must sign the unencrypted content first and
    /// transmit ciphertext as the referenced MIME part. Certificate trust,
    /// complete WS-Security construction and interoperability are separate.
    /// </summary>
    public static void Append(XmlElement security, string contentId, X509Certificate2 recipient, As4EncryptedAttachment encrypted)
    {
        ArgumentNullException.ThrowIfNull(security);
        ArgumentNullException.ThrowIfNull(recipient);
        ArgumentNullException.ThrowIfNull(encrypted);
        if (security.LocalName != "Security" || security.NamespaceURI != Wsse || encrypted.WrappedKey is null || encrypted.WrappedKey.Length == 0)
            throw new CryptographicException("Invalid AS4 security header or encrypted key.");
        var document = security.OwnerDocument ?? throw new CryptographicException("Security element requires an owner document.");
        var cid = As4ContentId.Normalize(contentId);
        var suffix = Guid.NewGuid().ToString("N");
        var tokenId = "recipient-" + suffix;
        var keyId = "key-" + suffix;
        var dataId = "data-" + suffix;
        security.AppendChild(PeppolBinarySecurityToken.Create(document, recipient, tokenId));
        var encryptedKey = document.CreateElement("xenc", "EncryptedKey", Enc);
        encryptedKey.SetAttribute("Id", keyId);
        var method = document.CreateElement("xenc", "EncryptionMethod", Enc);
        method.SetAttribute("Algorithm", Enc11 + "rsa-oaep");
        var digest = document.CreateElement("ds", "DigestMethod", Ds);
        digest.SetAttribute("Algorithm", SignedXml.XmlDsigSHA256Url);
        method.AppendChild(digest);
        var mgf = document.CreateElement("xenc11", "MGF", Enc11);
        mgf.SetAttribute("Algorithm", Enc11 + "mgf1sha256");
        method.AppendChild(mgf);
        encryptedKey.AppendChild(method);
        var keyInfo = document.CreateElement("ds", "KeyInfo", Ds);
        var tokenReference = document.CreateElement("wsse", "SecurityTokenReference", Wsse);
        var tokenLink = document.CreateElement("wsse", "Reference", Wsse);
        tokenLink.SetAttribute("URI", "#" + tokenId);
        tokenLink.SetAttribute("ValueType", PeppolBinarySecurityToken.X509v3);
        tokenReference.AppendChild(tokenLink);
        keyInfo.AppendChild(tokenReference);
        encryptedKey.AppendChild(keyInfo);
        var keyCipher = document.CreateElement("xenc", "CipherData", Enc);
        var keyValue = document.CreateElement("xenc", "CipherValue", Enc);
        keyValue.InnerText = Convert.ToBase64String(encrypted.WrappedKey);
        keyCipher.AppendChild(keyValue);
        encryptedKey.AppendChild(keyCipher);
        var referenceList = document.CreateElement("xenc", "ReferenceList", Enc);
        var dataReference = document.CreateElement("xenc", "DataReference", Enc);
        dataReference.SetAttribute("URI", "#" + dataId);
        referenceList.AppendChild(dataReference);
        encryptedKey.AppendChild(referenceList);
        security.AppendChild(encryptedKey);
        var encryptedData = document.CreateElement("xenc", "EncryptedData", Enc);
        encryptedData.SetAttribute("Id", dataId);
        encryptedData.SetAttribute("MimeType", "application/gzip");
        encryptedData.SetAttribute("Type", Swa + "Attachment-Content-Only");
        var dataMethod = document.CreateElement("xenc", "EncryptionMethod", Enc);
        dataMethod.SetAttribute("Algorithm", Enc11 + "aes128-gcm");
        encryptedData.AppendChild(dataMethod);
        var dataKeyInfo = document.CreateElement("ds", "KeyInfo", Ds);
        var keyReference = document.CreateElement("wsse", "SecurityTokenReference", Wsse);
        keyReference.SetAttribute("TokenType", Wsse11, "http://docs.oasis-open.org/wss/oasis-wss-soap-message-security-1.1#EncryptedKey");
        var keyLink = document.CreateElement("wsse", "Reference", Wsse);
        keyLink.SetAttribute("URI", "#" + keyId);
        keyReference.AppendChild(keyLink);
        dataKeyInfo.AppendChild(keyReference);
        encryptedData.AppendChild(dataKeyInfo);
        var dataCipher = document.CreateElement("xenc", "CipherData", Enc);
        var cipherReference = document.CreateElement("xenc", "CipherReference", Enc);
        cipherReference.SetAttribute("URI", "cid:" + cid);
        var transforms = document.CreateElement("xenc", "Transforms", Enc);
        var transform = document.CreateElement("ds", "Transform", Ds);
        transform.SetAttribute("Algorithm", Swa + "Attachment-Ciphertext-Transform");
        transforms.AppendChild(transform);
        cipherReference.AppendChild(transforms);
        dataCipher.AppendChild(cipherReference);
        encryptedData.AppendChild(dataCipher);
        security.AppendChild(encryptedData);
    }
}
