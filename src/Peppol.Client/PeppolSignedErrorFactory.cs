// Creates signed AS4 error signals for Peppol messages.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace Peppol.Client;

/// <summary>Creates correlated and signed ebMS error signals for authenticated messages.</summary>
public sealed class PeppolSignedErrorFactory
{
    private const string Soap = "http://www.w3.org/2003/05/soap-envelope";
    private const string Eb = "http://docs.oasis-open.org/ebxml-msg/ebms/v3.0/ns/core/200704/";
    private const string Wsu = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";
    private const string Wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
    private readonly X509Certificate2? _certificate;
    private readonly RotatingCertificateProvider? _keys;
    private readonly PeppolInboundKeys? _addressedKeys;
    public PeppolSignedErrorFactory(PeppolInboundKeys keys) => _addressedKeys = keys ?? throw new ArgumentNullException(nameof(keys));
    public PeppolSignedErrorFactory(RotatingCertificateProvider keys) => _keys = keys ?? throw new ArgumentNullException(nameof(keys));
    public PeppolSignedErrorFactory(X509Certificate2 certificate) => _certificate = certificate ?? throw new ArgumentNullException(nameof(certificate));

    public byte[] CreateNotServiced(string authenticatedMessageId, DateTimeOffset timestamp) =>
        CreateFailure(authenticatedMessageId, timestamp, "EBMS:0004", "PEPPOL:NOT_SERVICED");

    internal byte[] CreateForPackage(ReadOnlyMemory<byte> package, string contentType, string messageId, string code, string? detail = null)
    {
        if (_addressedKeys is null)
            return CreateFailure(messageId, DateTimeOffset.UtcNow, code, detail);
        using var key = _addressedKeys.AcquireSigner(package, contentType);
        return new PeppolSignedErrorFactory(key.Certificate).CreateFailure(messageId, DateTimeOffset.UtcNow, code, detail);
    }

    internal byte[] CreateFailure(string authenticatedMessageId, DateTimeOffset timestamp, string code, string? detail = null)
    {
        if (string.IsNullOrWhiteSpace(authenticatedMessageId) || authenticatedMessageId.Length > 1024 || authenticatedMessageId.Any(char.IsControl) || timestamp == default)
            throw new ArgumentException("Invalid authenticated message identifier or timestamp.");
        using var lease = _keys?.Acquire();
        var certificate = lease?.Certificate ?? _certificate ?? throw new InvalidOperationException("The addressed message is required to select the signing key.");
        using var key = certificate.GetRSAPrivateKey() ?? throw new CryptographicException("RSA signing key required.");
        var doc = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        var envelope = doc.CreateElement("s", "Envelope", Soap);
        doc.AppendChild(envelope);
        var header = doc.CreateElement("s", "Header", Soap);
        envelope.AppendChild(header);
        var messaging = doc.CreateElement("eb", "Messaging", Eb);
        As4XmlAttribute.Set(messaging, "wsu", "Id", Wsu, "error-messaging");
        As4XmlAttribute.Set(messaging, "s", "mustUnderstand", Soap, "true");
        header.AppendChild(messaging);
        var signal = doc.CreateElement("eb", "SignalMessage", Eb);
        messaging.AppendChild(signal);
        var info = doc.CreateElement("eb", "MessageInfo", Eb);
        signal.AppendChild(info);
        AddText(doc, info, "Timestamp", timestamp.ToUniversalTime().ToString("O"));
        AddText(doc, info, "MessageId", Guid.NewGuid().ToString("N") + "@peppol.local");
        AddText(doc, info, "RefToMessageId", authenticatedMessageId);
        var error = doc.CreateElement("eb", "Error", Eb);
        error.SetAttribute("errorCode", code);
        error.SetAttribute("severity", "failure");
        if (detail is not null)
            error.SetAttribute("errorDetail", detail);
        error.SetAttribute("refToMessageInError", authenticatedMessageId);
        signal.AppendChild(error);
        var security = doc.CreateElement("wsse", "Security", Wsse);
        As4XmlAttribute.Set(security, "s", "mustUnderstand", Soap, "true");
        header.AppendChild(security);
        security.AppendChild(PeppolBinarySecurityToken.Create(doc, certificate, "error-signing-token"));
        var body = doc.CreateElement("s", "Body", Soap);
        As4XmlAttribute.Set(body, "wsu", "Id", Wsu, "error-body");
        envelope.AppendChild(body);
        var signed = new ErrorSignedXml(doc, messaging, body) { SigningKey = key };
        var infoToSign = signed.SignedInfo ?? throw new CryptographicException("SignedInfo unavailable.");
        infoToSign.CanonicalizationMethod = SignedXml.XmlDsigExcC14NTransformUrl;
        infoToSign.SignatureMethod = SignedXml.XmlDsigRSASHA256Url;
        foreach (var id in new[] { "error-messaging", "error-body" })
        {
            var reference = new Reference("#" + id) { DigestMethod = SignedXml.XmlDsigSHA256Url };
            reference.AddTransform(new XmlDsigExcC14NTransform());
            signed.AddReference(reference);
        }
        var keyInfo = new KeyInfo();
        keyInfo.AddClause(PeppolBinarySecurityToken.CreateKeyInfoReference(doc, "error-signing-token"));
        signed.KeyInfo = keyInfo;
        signed.ComputeSignature();
        security.AppendChild(doc.ImportNode(signed.GetXml(), true));
        using var output = new MemoryStream();
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings
        {
            Encoding = new System.Text.UTF8Encoding(false),
            OmitXmlDeclaration = false,
            CloseOutput = false
        }))
            doc.Save(writer);
        return output.ToArray();
    }

    private static void AddText(XmlDocument document, XmlElement parent, string name, string text)
    {
        var child = document.CreateElement("eb", name, Eb);
        child.InnerText = text;
        parent.AppendChild(child);
    }
    private sealed class ErrorSignedXml(XmlDocument document, XmlElement messaging, XmlElement body) : SignedXml(document)
    {
        public override XmlElement? GetIdElement(XmlDocument? doc, string idValue) => idValue switch
        {
            "error-messaging" => messaging,
            "error-body" => body,
            _ => null
        };
    }
}
