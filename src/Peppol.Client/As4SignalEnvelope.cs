// Builds SOAP envelopes for AS4 receipt and error signals.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace Peppol.Client;

/// <summary>
/// Constructs a signed ebMS signal XML envelope for integration work. This
/// primitive does not calculate the received message-part digests required for
/// an AS4 non-repudiation receipt and is not an IAs4ReceiptFactory. It must not
/// be used as evidence of delivery or sent as a production Peppol receipt.
/// </summary>
public static class As4SignalEnvelope
{
    private const string Soap = "http://www.w3.org/2003/05/soap-envelope";
    private const string Ebms = "http://docs.oasis-open.org/ebxml-msg/ebms/v3.0/ns/core/200704/";
    private const string Wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";

    public static byte[] CreateSignedReceiptSkeleton(string signalId, string referencedMessageId,
        DateTimeOffset timestamp, X509Certificate2 signingCertificate)
    {
        ValidateId(signalId, nameof(signalId));
        ValidateId(referencedMessageId, nameof(referencedMessageId));
        if (timestamp == default)
            throw new ArgumentOutOfRangeException(nameof(timestamp));
        ArgumentNullException.ThrowIfNull(signingCertificate);
        using var key = signingCertificate.GetRSAPrivateKey() ??
            throw new CryptographicException("An RSA signing private key is required.");
        var document = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        var envelope = document.CreateElement("s", "Envelope", Soap);
        document.AppendChild(envelope);
        var header = document.CreateElement("s", "Header", Soap);
        envelope.AppendChild(header);
        var messaging = document.CreateElement("eb", "Messaging", Ebms);
        header.AppendChild(messaging);
        var signal = document.CreateElement("eb", "SignalMessage", Ebms);
        messaging.AppendChild(signal);
        var info = document.CreateElement("eb", "MessageInfo", Ebms);
        signal.AppendChild(info);
        AddText(document, info, "Timestamp", timestamp.ToUniversalTime().ToString("O"));
        AddText(document, info, "MessageId", signalId);
        AddText(document, info, "RefToMessageId", referencedMessageId);
        signal.AppendChild(document.CreateElement("eb", "Receipt", Ebms));
        var security = document.CreateElement("wsse", "Security", Wsse);
        header.AppendChild(security);
        envelope.AppendChild(document.CreateElement("s", "Body", Soap));
        var signed = new SignedXml(document) { SigningKey = key };
        var signedInfo = signed.SignedInfo ?? throw new CryptographicException("Could not construct signature.");
        signedInfo.CanonicalizationMethod = SignedXml.XmlDsigExcC14NTransformUrl;
        signedInfo.SignatureMethod = SignedXml.XmlDsigRSASHA256Url;
        var reference = new Reference("") { DigestMethod = SignedXml.XmlDsigSHA256Url };
        reference.AddTransform(new XmlDsigEnvelopedSignatureTransform());
        signed.AddReference(reference);
        var keyInfo = new KeyInfo();
        keyInfo.AddClause(new KeyInfoX509Data(signingCertificate));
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
        var child = document.CreateElement("eb", name, Ebms);
        child.InnerText = text;
        parent.AppendChild(child);
    }

    private static void ValidateId(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 1024 || value.Any(char.IsControl))
            throw new ArgumentException("Invalid ebMS message identifier.", name);
    }
}
