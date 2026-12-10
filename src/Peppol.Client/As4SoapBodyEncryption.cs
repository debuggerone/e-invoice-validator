// Encrypts the AS4 SOAP body for a recipient certificate.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace Peppol.Client;

/// <summary>
/// Encrypts a SOAP Body using XML Encryption AES-256-GCM and RSA-OAEP-SHA256.
/// This is an experimental XML Encryption packaging building block, not an interoperable AS4 encryption implementation. Peppol AS4 policy compliance also requires
/// signed ebMS metadata, attachment protection and interoperable profiles.
/// </summary>
public static class As4SoapBodyEncryption
{
    private const string Soap = "http://www.w3.org/2003/05/soap-envelope";
    private const string XmlEnc11 = "http://www.w3.org/2009/xmlenc11#";
    private const string Aes256Gcm = XmlEnc11 + "aes256-gcm";
    private const string RsaOaep = "http://www.w3.org/2009/xmlenc11#rsa-oaep";

    public static XmlDocument Encrypt(XmlDocument envelope, X509Certificate2 recipient)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(recipient);
        var document = (XmlDocument)envelope.CloneNode(true);
        document.PreserveWhitespace = true;
        var ns = new XmlNamespaceManager(document.NameTable);
        ns.AddNamespace("s", Soap);
        var body = document.SelectSingleNode("/s:Envelope/s:Body", ns) as XmlElement
            ?? throw new CryptographicException("SOAP Body required");
        if (document.SelectNodes("/s:Envelope/s:Body", ns)?.Count != 1)
            throw new CryptographicException("Ambiguous SOAP Body");
        if (body.ChildNodes.Count == 0)
            throw new CryptographicException("Cannot encrypt an empty SOAP Body");
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            using var rsa = recipient.GetRSAPublicKey()
                ?? throw new CryptographicException("RSA recipient key required");
            var wrapped = rsa.Encrypt(key, RSAEncryptionPadding.OaepSHA256);
            var plaintext = System.Text.Encoding.UTF8.GetBytes(body.InnerXml);
            var encrypted = As4AesGcm.Encrypt(plaintext, key, Array.Empty<byte>());
            CryptographicOperations.ZeroMemory(plaintext);
            var ed = document.CreateElement("xenc", "EncryptedData", EncryptedXml.XmlEncNamespaceUrl);
            ed.SetAttribute("Type", EncryptedXml.XmlEncElementContentUrl);
            var method = document.CreateElement("xenc", "EncryptionMethod", EncryptedXml.XmlEncNamespaceUrl);
            method.SetAttribute("Algorithm", Aes256Gcm);
            ed.AppendChild(method);
            var keyInfo = document.CreateElement("ds", "KeyInfo", SignedXml.XmlDsigNamespaceUrl);
            var encryptedKey = document.CreateElement("xenc", "EncryptedKey", EncryptedXml.XmlEncNamespaceUrl);
            var keyMethod = document.CreateElement("xenc", "EncryptionMethod", EncryptedXml.XmlEncNamespaceUrl);
            keyMethod.SetAttribute("Algorithm", RsaOaep);
            encryptedKey.AppendChild(keyMethod);
            var keyCipherData = document.CreateElement("xenc", "CipherData", EncryptedXml.XmlEncNamespaceUrl);
            var keyCipherValue = document.CreateElement("xenc", "CipherValue", EncryptedXml.XmlEncNamespaceUrl);
            keyCipherValue.InnerText = Convert.ToBase64String(wrapped);
            keyCipherData.AppendChild(keyCipherValue);
            encryptedKey.AppendChild(keyCipherData);
            keyInfo.AppendChild(encryptedKey);
            ed.AppendChild(keyInfo);
            var cipherData = document.CreateElement("xenc", "CipherData", EncryptedXml.XmlEncNamespaceUrl);
            var cipherValue = document.CreateElement("xenc", "CipherValue", EncryptedXml.XmlEncNamespaceUrl);
            cipherValue.InnerText = Convert.ToBase64String(encrypted);
            cipherData.AppendChild(cipherValue);
            ed.AppendChild(cipherData);
            while (body.HasChildNodes)
                body.RemoveChild(body.FirstChild!);
            body.AppendChild(ed);
            return document;
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }
}
