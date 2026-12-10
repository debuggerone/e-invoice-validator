// Verifies signed AS4 receipt and error signals.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace Peppol.Client;

/// <summary>
/// Verifies an RSA-SHA256 WS-Security receipt whose signature references exactly
/// the SOAP body and ebMS Messaging header. Caller supplies certificate trust
/// and expected message-part evidence; this is a restricted profile subset.
/// </summary>
public sealed class As4SignedReceiptVerifier : IAs4ReceiptVerifier, IAs4ErrorVerifier
{
    private const string Soap = "http://www.w3.org/2003/05/soap-envelope";
    private const string Eb = "http://docs.oasis-open.org/ebxml-msg/ebms/v3.0/ns/core/200704/";
    private const string Wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
    private const string Wsu = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";
    private readonly X509Certificate2 _certificate;
    private readonly Action<X509Certificate2> _validateCertificate;
    private readonly IAs4ReceiptEvidenceValidator _evidence;

    public As4SignedReceiptVerifier(X509Certificate2 certificate, Action<X509Certificate2> validateCertificate,
        IAs4ReceiptEvidenceValidator evidence)
    {
        _certificate = certificate ?? throw new ArgumentNullException(nameof(certificate));
        _validateCertificate = validateCertificate ?? throw new ArgumentNullException(nameof(validateCertificate));
        _evidence = evidence ?? throw new ArgumentNullException(nameof(evidence));
    }

    public Task<As4ReceiptResult> VerifyAsync(ReadOnlyMemory<byte> receipt, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (document, messaging, ns) = VerifySignature(receipt);
        var id = Single(messaging, "eb:SignalMessage/eb:MessageInfo/eb:RefToMessageId", ns).InnerText;
        _ = Single(messaging, "eb:SignalMessage/eb:Receipt", ns);
        if (string.IsNullOrWhiteSpace(id) || id.Any(char.IsControl) || document.GetElementsByTagName("Error", Eb).Count != 0)
            throw new CryptographicException("Invalid AS4 receipt correlation or error signal.");
        _evidence.Validate(document);
        return Task.FromResult(new As4ReceiptResult(id, true, null, "Signed receipt and message-part digests verified"));
    }

    public Task<As4RemoteError> VerifyErrorAsync(ReadOnlyMemory<byte> signal, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (document, messaging, ns) = VerifySignature(signal);
        var id = Single(messaging, "eb:SignalMessage/eb:MessageInfo/eb:RefToMessageId", ns).InnerText;
        var errors = messaging.SelectNodes("eb:SignalMessage/eb:Error", ns)!.OfType<XmlElement>().ToArray();
        if (string.IsNullOrWhiteSpace(id) || id.Any(char.IsControl) || errors.Length is 0 or > 64 ||
            document.GetElementsByTagName("Error", Eb).Count != errors.Length || document.GetElementsByTagName("Receipt", Eb).Count != 0 ||
            errors.Any(e => string.IsNullOrWhiteSpace(e.GetAttribute("errorCode")) ||
                e.GetAttribute("severity") is not ("failure" or "warning") ||
                e.HasAttribute("refToMessageInError") && e.GetAttribute("refToMessageInError") != id))
            throw new CryptographicException("Invalid AS4 signed error signal.");
        var failure = errors.FirstOrDefault(e => e.GetAttribute("severity") == "failure")
            ?? throw new InvalidDataException("A warning signal does not attest delivery or terminal failure.");
        return Task.FromResult(new As4RemoteError(id, failure.GetAttribute("errorCode"), failure.GetAttribute("errorDetail"))
        {
            Diagnostics = errors.Select(e => new As4ErrorDiagnostic(e.GetAttribute("errorCode"), e.GetAttribute("severity"),
                e.GetAttribute("errorDetail"))).ToArray()
        });
    }

    private (XmlDocument Document, XmlElement Messaging, XmlNamespaceManager Namespaces) VerifySignature(ReadOnlyMemory<byte> receipt)
    {
        if (receipt.IsEmpty || receipt.Length > 16 * 1024 * 1024)
            throw new InvalidDataException("Invalid receipt size.");
        var document = As4SoapResponseParser.Parse(receipt.ToArray(), 16 * 1024 * 1024);
        var ns = new XmlNamespaceManager(document.NameTable);
        ns.AddNamespace("s", Soap);
        ns.AddNamespace("eb", Eb);
        ns.AddNamespace("wsse", Wsse);
        ns.AddNamespace("ds", SignedXml.XmlDsigNamespaceUrl);
        var body = Single(document, "/s:Envelope/s:Body", ns);
        var messaging = Single(document, "/s:Envelope/s:Header/eb:Messaging", ns);
        var signature = Single(document, "/s:Envelope/s:Header/wsse:Security/ds:Signature", ns);
        if (document.GetElementsByTagName("Messaging", Eb).Count != 1 ||
            document.GetElementsByTagName("Security", Wsse).Count != 1 ||
            document.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl).Count != 1)
            throw new CryptographicException("Duplicate AS4 receipt security elements.");
        using var tokenCertificate = PeppolBinarySecurityToken.Resolve(document, signature);
        if (!CryptographicOperations.FixedTimeEquals(tokenCertificate.RawData, _certificate.RawData))
            throw new CryptographicException("Receipt security token does not match the trusted signing certificate.");
        var bodyId = body.GetAttribute("Id", Wsu);
        var messagingId = messaging.GetAttribute("Id", Wsu);
        if (string.IsNullOrWhiteSpace(bodyId) || string.IsNullOrWhiteSpace(messagingId) || bodyId == messagingId)
            throw new CryptographicException("Missing or duplicate signed receipt IDs.");
        var all = document.SelectNodes("//*[@*[local-name()='Id' or local-name()='id' or local-name()='ID']]");
        if (all is not null)
        {
            foreach (XmlNode node in all)
                if (node is XmlElement element)
                    foreach (XmlAttribute attribute in element.Attributes)
                        if (attribute.LocalName is "Id" or "id" or "ID" &&
                            (attribute.Value == bodyId || attribute.Value == messagingId) &&
                            !((ReferenceEquals(element, body) && attribute.LocalName == "Id" && attribute.NamespaceURI == Wsu && attribute.Value == bodyId) ||
                              (ReferenceEquals(element, messaging) && attribute.LocalName == "Id" && attribute.NamespaceURI == Wsu && attribute.Value == messagingId)))
                            throw new CryptographicException("Duplicate or ambiguous signed receipt ID.");
        }
        var signed = new ReceiptSignedXml(document, body, messaging, bodyId, messagingId);
        signed.LoadXml(signature);
        if (signed.SignedInfo is null || signed.SignedInfo.References.Count != 2 ||
            signed.SignedInfo.SignatureMethod != SignedXml.XmlDsigRSASHA256Url ||
            signed.SignedInfo.CanonicalizationMethod != SignedXml.XmlDsigExcC14NTransformUrl)
            throw new CryptographicException("Unsupported AS4 receipt signature.");
        var expected = new HashSet<string>(StringComparer.Ordinal) { "#" + bodyId, "#" + messagingId };
        foreach (Reference reference in signed.SignedInfo.References)
        {
            if (reference.Uri is null || !expected.Remove(reference.Uri) || reference.DigestMethod != SignedXml.XmlDsigSHA256Url ||
                reference.TransformChain.Count != 1 || reference.TransformChain[0].Algorithm != SignedXml.XmlDsigExcC14NTransformUrl)
                throw new CryptographicException("Unsupported AS4 receipt signed reference.");
        }
        if (expected.Count != 0)
            throw new CryptographicException("Required receipt parts are unsigned.");
        _validateCertificate(_certificate);
        if (!signed.CheckSignature(_certificate, verifySignatureOnly: true))
            throw new CryptographicException("AS4 receipt signature verification failed.");
        return (document, messaging, ns);
    }

    private static XmlElement Single(XmlNode parent, string path, XmlNamespaceManager ns)
    {
        var nodes = parent.SelectNodes(path, ns);
        if (nodes?.Count != 1 || nodes[0] is not XmlElement result)
            throw new CryptographicException("Missing or ambiguous AS4 receipt element.");
        return result;
    }

    private sealed class ReceiptSignedXml(XmlDocument document, XmlElement body, XmlElement messaging,
        string bodyId, string messagingId) : SignedXml(document)
    {
        public override XmlElement? GetIdElement(XmlDocument? doc, string idValue) =>
            idValue == bodyId ? body : idValue == messagingId ? messaging : null;
    }
}
