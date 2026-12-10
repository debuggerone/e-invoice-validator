// Applies Peppol AS4 signing and encryption to outgoing messages.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;
using System.Xml.Linq;

namespace Peppol.Client;

/// <summary>
/// Constructs a signed and encrypted single-attachment AS4 MIME package using
/// RSA-SHA256, SwA attachment-content signature, AES-128-GCM and RSA-OAEP-SHA256.
/// Deployment must validate certificate identities and trust before invoking it.
/// Independent Peppol interoperability and complete profile verification remain
/// necessary before using this implementation as an access point.
/// </summary>
public sealed class PeppolAs4WireProtector : IPeppolAs4WireProtector
{
    private const string Soap = "http://www.w3.org/2003/05/soap-envelope";
    private const string Eb = "http://docs.oasis-open.org/ebxml-msg/ebms/v3.0/ns/core/200704/";
    private const string Wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
    private const string Wsu = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";
    private readonly X509Certificate2? _signingCertificate;
    private readonly RotatingCertificateProvider? _certificates;
    private readonly As4ReceiptEvidenceStore _receiptEvidence;

    public PeppolAs4WireProtector(X509Certificate2 signingCertificate, As4ReceiptEvidenceStore receiptEvidence)
    {
        _signingCertificate = signingCertificate ?? throw new ArgumentNullException(nameof(signingCertificate));
        _receiptEvidence = receiptEvidence ?? throw new ArgumentNullException(nameof(receiptEvidence));
        if (!signingCertificate.HasPrivateKey)
            throw new ArgumentException("Signing certificate needs a private key.", nameof(signingCertificate));
    }

    public PeppolAs4WireProtector(RotatingCertificateProvider certificates, As4ReceiptEvidenceStore receiptEvidence)
    {
        _certificates = certificates ?? throw new ArgumentNullException(nameof(certificates));
        _receiptEvidence = receiptEvidence ?? throw new ArgumentNullException(nameof(receiptEvidence));
    }

    /// <summary>Reads durable expected digests for a message-specific receipt verifier.</summary>
    public IReadOnlyDictionary<string, byte[]> ReadReceiptEvidence(string messageId) => _receiptEvidence.Read(messageId);

    public Task<HttpContent> ProtectAsync(XDocument envelope, ReadOnlyMemory<byte> compressedSbdh,
        string payloadContentId, X509Certificate2 recipientCertificate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(recipientCertificate);
        cancellationToken.ThrowIfCancellationRequested();
        using var lease = _certificates?.Acquire();
        var signingCertificate = lease?.Certificate ?? _signingCertificate ?? throw new CryptographicException("Signing certificate unavailable.");
        if (envelope.DocumentType is not null || compressedSbdh.IsEmpty || compressedSbdh.Length > 32 * 1024 * 1024)
            throw new ArgumentException("Invalid AS4 envelope or attachment.");
        var payloadId = As4ContentId.Normalize(payloadContentId);
        var doc = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        using (var reader = envelope.CreateReader())
            doc.Load(reader);
        var ns = new XmlNamespaceManager(doc.NameTable);
        ns.AddNamespace("s", Soap);
        ns.AddNamespace("eb", Eb);
        ns.AddNamespace("wsse", Wsse);
        var header = Single(doc, "/s:Envelope/s:Header", ns);
        var body = Single(doc, "/s:Envelope/s:Body", ns);
        var messaging = Single(doc, "/s:Envelope/s:Header/eb:Messaging", ns);
        var senderAp = Single(messaging, "eb:UserMessage/eb:PartyInfo/eb:From/eb:PartyId", ns);
        var receiverAp = Single(messaging, "eb:UserMessage/eb:PartyInfo/eb:To/eb:PartyId", ns);
        if (senderAp.GetAttribute("type") != PeppolAs4Envelope.AccessPointScheme ||
            receiverAp.GetAttribute("type") != PeppolAs4Envelope.AccessPointScheme ||
            !string.Equals(senderAp.InnerText, PeppolCertificateIdentity.AccessPointSubjectCommonName(signingCertificate), StringComparison.Ordinal) ||
            !string.Equals(receiverAp.InnerText, PeppolCertificateIdentity.AccessPointSubjectCommonName(recipientCertificate), StringComparison.Ordinal))
            throw new CryptographicException("AS4 access point identities must match the signing and encryption certificate subjects.");
        var messageId = Single(messaging, "eb:UserMessage/eb:MessageInfo/eb:MessageId", ns).InnerText;
        var part = Single(messaging, "eb:UserMessage/eb:PayloadInfo/eb:PartInfo", ns);
        if (string.IsNullOrWhiteSpace(messageId) || messageId.Length > 1024 || messageId.Any(char.IsControl) ||
            part.GetAttribute("href") != "cid:" + payloadId || doc.GetElementsByTagName("Security", Wsse).Count != 0 ||
            doc.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl).Count != 0)
            throw new CryptographicException("Invalid or already protected AS4 envelope.");
        if (doc.SelectNodes("//*[@*[local-name()='Id' or local-name()='id' or local-name()='ID']]")?.Count > 0)
            throw new CryptographicException("Pre-existing IDs are not accepted in AS4 envelopes.");
        var suffix = Guid.NewGuid().ToString("N");
        var bodyId = "body-" + suffix;
        var messagingId = "messaging-" + suffix;
        var signingTokenId = "signer-" + suffix;
        As4XmlAttribute.Set(body, "wsu", "Id", Wsu, bodyId);
        As4XmlAttribute.Set(messaging, "wsu", "Id", Wsu, messagingId);
        var security = doc.CreateElement("wsse", "Security", Wsse);
        As4XmlAttribute.Set(security, "s", "mustUnderstand", Soap, "true");
        header.AppendChild(security);
        var signingToken = PeppolBinarySecurityToken.Create(doc, signingCertificate, signingTokenId);
        security.AppendChild(signingToken);
        using var key = signingCertificate.GetRSAPrivateKey() ?? throw new CryptographicException("RSA signing key required.");
        var signed = new BodyAndMessagingSignedXml(doc, body, messaging, bodyId, messagingId) { SigningKey = key };
        var info = signed.SignedInfo ?? throw new CryptographicException("SignedInfo unavailable.");
        info.CanonicalizationMethod = SignedXml.XmlDsigExcC14NTransformUrl;
        info.SignatureMethod = SignedXml.XmlDsigRSASHA256Url;
        foreach (var id in new[] { bodyId, messagingId })
        {
            var reference = new Reference("#" + id) { DigestMethod = SignedXml.XmlDsigSHA256Url };
            reference.AddTransform(new XmlDsigExcC14NTransform());
            signed.AddReference(reference);
        }
        using var attachment = new MemoryStream(compressedSbdh.ToArray(), writable: false);
        var attachmentReference = new Reference(attachment) { Uri = "cid:" + payloadId, DigestMethod = SignedXml.XmlDsigSHA256Url };
        attachmentReference.AddTransform(new As4AttachmentContentSignatureTransform());
        signed.AddReference(attachmentReference);
        var keyInfo = new KeyInfo();
        keyInfo.AddClause(PeppolBinarySecurityToken.CreateKeyInfoReference(doc, signingTokenId));
        signed.KeyInfo = keyInfo;
        signed.ComputeSignature();
        var expected = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (Reference reference in info.References)
        {
            if (string.IsNullOrEmpty(reference.Uri) || reference.DigestValue is not { Length: 32 })
                throw new CryptographicException("Missing AS4 signature evidence.");
            expected.Add(reference.Uri, (byte[])reference.DigestValue.Clone());
        }
        var signature = doc.ImportNode(signed.GetXml(), true);
        security.AppendChild(signature);
        var encrypted = As4AttachmentEncryption.Encrypt(compressedSbdh.Span, recipientCertificate);
        As4AttachmentEncryptionMetadata.Append(security, payloadId, recipientCertificate, encrypted);
        // Receivers process WS-Security tokens in document order. Decrypt the
        // attachment before checking its signature over the plaintext bytes.
        security.AppendChild(signingToken);
        security.AppendChild(signature);
        cancellationToken.ThrowIfCancellationRequested();
        var soap = XDocument.Parse(doc.OuterXml, LoadOptions.PreserveWhitespace);
        var mime = As4MimePackage.Create(soap, encrypted.Ciphertext, "rootpart@peppol", payloadId);
        try
        {
            _receiptEvidence.Store(messageId, expected);
        }
        catch
        {
            mime.Dispose();
            throw;
        }
        return Task.FromResult<HttpContent>(mime);
    }

    private static XmlElement Single(XmlNode parent, string path, XmlNamespaceManager ns)
    {
        var nodes = parent.SelectNodes(path, ns);
        if (nodes?.Count != 1 || nodes[0] is not XmlElement result)
            throw new CryptographicException("Missing or ambiguous AS4 element.");
        return result;
    }
    private sealed class BodyAndMessagingSignedXml(XmlDocument document, XmlElement body, XmlElement messaging,
        string bodyId, string messagingId) : SignedXml(document)
    {
        public override XmlElement? GetIdElement(XmlDocument? doc, string idValue) =>
            idValue == bodyId ? body : idValue == messagingId ? messaging : null;
    }
}
