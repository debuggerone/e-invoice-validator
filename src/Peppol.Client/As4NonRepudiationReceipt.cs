// Creates AS4 non-repudiation receipts.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace Peppol.Client;

/// <summary>
/// Constructs a signed ebMS signal containing non-repudiation reference data.
/// The caller must pass the exact verified ds:Reference elements from the
/// authenticated incoming message signature, including the body and every
/// attachment. This building block does not implement the complete Peppol AS4
/// WS-Security token/profile requirements and is not an IAs4ReceiptFactory.
/// </summary>
public static class As4NonRepudiationReceipt
{
    private const string Soap = "http://www.w3.org/2003/05/soap-envelope";
    private const string Eb = "http://docs.oasis-open.org/ebxml-msg/ebms/v3.0/ns/core/200704/";
    private const string Bp = "http://docs.oasis-open.org/ebxml-bp/ebbp-signals-2.0";
    private const string Wsu = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";
    private const string Wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";

    public static byte[] Create(string signalId, string referencedMessageId, DateTimeOffset timestamp,
        X509Certificate2 certificate, IReadOnlyList<XmlElement> verifiedReferences)
    {
        ValidateId(signalId, nameof(signalId));
        ValidateId(referencedMessageId, nameof(referencedMessageId));
        ArgumentNullException.ThrowIfNull(certificate);
        ArgumentNullException.ThrowIfNull(verifiedReferences);
        if (timestamp == default || verifiedReferences.Count is < 2 or > 1000)
            throw new ArgumentException("Valid timestamp and signed message-part references required.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var hasBody = false;
        var hasAttachment = false;
        foreach (var reference in verifiedReferences)
        {
            if (reference is null || reference.LocalName != "Reference" || reference.NamespaceURI != SignedXml.XmlDsigNamespaceUrl)
                throw new CryptographicException("Invalid signed message-part reference.");
            var uri = reference.GetAttribute("URI");
            if (string.IsNullOrEmpty(uri) || uri.Length > 1024 || uri.Any(char.IsControl) || !seen.Add(uri))
                throw new CryptographicException("Invalid or duplicated message-part reference URI.");
            hasBody |= uri.StartsWith('#');
            hasAttachment |= uri.StartsWith("cid:", StringComparison.Ordinal);
            if (!uri.StartsWith('#') && !uri.StartsWith("cid:", StringComparison.Ordinal))
                throw new CryptographicException("External message-part reference is forbidden.");
            var methods = reference.GetElementsByTagName("DigestMethod", SignedXml.XmlDsigNamespaceUrl);
            var digests = reference.GetElementsByTagName("DigestValue", SignedXml.XmlDsigNamespaceUrl);
            if (methods.Count != 1 || methods[0] is not XmlElement method || method.GetAttribute("Algorithm") != SignedXml.XmlDsigSHA256Url || digests.Count != 1)
                throw new CryptographicException("Invalid signed message-part digest.");
            try
            {
                if (Convert.FromBase64String(digests[0]!.InnerText).Length != 32)
                    throw new CryptographicException("Invalid SHA-256 digest size.");
            }
            catch (FormatException ex) { throw new CryptographicException("Invalid message-part digest encoding.", ex); }
        }
        if (!hasBody || !hasAttachment)
            throw new CryptographicException("Signed SOAP body and attachment references are required.");
        using var key = certificate.GetRSAPrivateKey() ?? throw new CryptographicException("RSA signing key required.");
        var document = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        var envelope = document.CreateElement("s", "Envelope", Soap);
        document.AppendChild(envelope);
        var header = document.CreateElement("s", "Header", Soap);
        envelope.AppendChild(header);
        var messaging = document.CreateElement("eb", "Messaging", Eb);
        header.AppendChild(messaging);
        As4XmlAttribute.Set(messaging, "wsu", "Id", Wsu, "receipt-messaging");
        As4XmlAttribute.Set(messaging, "s", "mustUnderstand", Soap, "true");
        var signal = document.CreateElement("eb", "SignalMessage", Eb);
        messaging.AppendChild(signal);
        var info = document.CreateElement("eb", "MessageInfo", Eb);
        signal.AppendChild(info);
        AddText(document, info, "Timestamp", timestamp.ToUniversalTime().ToString("O"));
        AddText(document, info, "MessageId", signalId);
        AddText(document, info, "RefToMessageId", referencedMessageId);
        var receipt = document.CreateElement("eb", "Receipt", Eb);
        signal.AppendChild(receipt);
        var nrr = document.CreateElement("bp", "NonRepudiationInformation", Bp);
        receipt.AppendChild(nrr);
        foreach (var reference in verifiedReferences)
        {
            var part = document.CreateElement("bp", "MessagePartNRInformation", Bp);
            part.AppendChild(document.ImportNode(reference, true));
            nrr.AppendChild(part);
        }
        var security = document.CreateElement("wsse", "Security", Wsse);
        header.AppendChild(security);
        As4XmlAttribute.Set(security, "s", "mustUnderstand", Soap, "true");
        security.AppendChild(PeppolBinarySecurityToken.Create(document, certificate, "receipt-signing-token"));
        var body = document.CreateElement("s", "Body", Soap);
        envelope.AppendChild(body);
        As4XmlAttribute.Set(body, "wsu", "Id", Wsu, "receipt-body");
        var signed = new ReceiptSignedXml(document, messaging, body) { SigningKey = key };
        var signedInfo = signed.SignedInfo ?? throw new CryptographicException("SignedInfo unavailable.");
        signedInfo.CanonicalizationMethod = SignedXml.XmlDsigExcC14NTransformUrl;
        signedInfo.SignatureMethod = SignedXml.XmlDsigRSASHA256Url;
        foreach (var id in new[] { "receipt-messaging", "receipt-body" })
        {
            var signedPart = new Reference("#" + id) { DigestMethod = SignedXml.XmlDsigSHA256Url };
            signedPart.AddTransform(new XmlDsigExcC14NTransform());
            signed.AddReference(signedPart);
        }
        var keyInfo = new KeyInfo();
        keyInfo.AddClause(PeppolBinarySecurityToken.CreateKeyInfoReference(document, "receipt-signing-token"));
        signed.KeyInfo = keyInfo;
        signed.ComputeSignature();
        security.AppendChild(document.ImportNode(signed.GetXml(), true));
        using var output = new MemoryStream();
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings
        {
            Encoding = new System.Text.UTF8Encoding(false),
            OmitXmlDeclaration = false,
            CloseOutput = false
        }))
            document.Save(writer);
        return output.ToArray();
    }

    private static void AddText(XmlDocument document, XmlElement parent, string name, string text)
    {
        var child = document.CreateElement("eb", name, Eb);
        child.InnerText = text;
        parent.AppendChild(child);
    }
    private static void ValidateId(string id, string name)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 1024 || id.Any(char.IsControl))
            throw new ArgumentException("Invalid ebMS message identifier.", name);
    }
    private sealed class ReceiptSignedXml(XmlDocument document, XmlElement messaging, XmlElement body) : SignedXml(document)
    {
        public override XmlElement? GetIdElement(XmlDocument? doc, string idValue) => idValue switch
        {
            "receipt-messaging" => messaging,
            "receipt-body" => body,
            _ => null
        };
    }
}
