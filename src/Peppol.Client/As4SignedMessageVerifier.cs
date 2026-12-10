// Verifies signatures and referenced parts of inbound AS4 messages.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace Peppol.Client;

/// <summary>
/// Verifies a restricted three-reference AS4 signature over SOAP Body, ebMS
/// Messaging and the decrypted (still compressed) binary attachment. Only the
/// exact algorithms and transforms emitted by PeppolAs4WireProtector are
/// supported. The supplied signer policy must validate chain and AP identity.
/// </summary>
public sealed class As4SignedMessageVerifier
{
    private const string Soap = "http://www.w3.org/2003/05/soap-envelope";
    private const string Eb = "http://docs.oasis-open.org/ebxml-msg/ebms/v3.0/ns/core/200704/";
    private const string Wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
    private const string Wsu = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";
    private const string Ds = SignedXml.XmlDsigNamespaceUrl;
    private readonly Func<X509Certificate2, string> _validateSigner;
    private readonly string _receiverAp;
    private readonly TimeSpan _maxAge;
    private readonly TimeSpan _maxFutureSkew;
    private readonly Func<DateTimeOffset> _clock;
    public string ReceiverAccessPointId => _receiverAp;

    public As4SignedMessageVerifier(Func<X509Certificate2, string> validateSignerAndGetAccessPointId, string receiverAccessPointId,
        TimeSpan? maxAge = null, TimeSpan? maxFutureSkew = null, Func<DateTimeOffset>? clock = null)
    {
        _validateSigner = validateSignerAndGetAccessPointId ?? throw new ArgumentNullException(nameof(validateSignerAndGetAccessPointId));
        if (string.IsNullOrWhiteSpace(receiverAccessPointId) || receiverAccessPointId.Any(char.IsControl))
            throw new ArgumentException("Invalid receiver access point identity.", nameof(receiverAccessPointId));
        _receiverAp = receiverAccessPointId;
        _maxAge = maxAge ?? TimeSpan.FromDays(7);
        _maxFutureSkew = maxFutureSkew ?? TimeSpan.FromMinutes(5);
        if (_maxAge <= TimeSpan.Zero || _maxAge > TimeSpan.FromDays(365) || _maxFutureSkew < TimeSpan.Zero || _maxFutureSkew > TimeSpan.FromDays(1))
            throw new ArgumentOutOfRangeException(nameof(maxAge));
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public XmlDocument Verify(As4MimeParts parts, ReadOnlySpan<byte> decryptedCompressedAttachment)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (decryptedCompressedAttachment.IsEmpty)
            throw new CryptographicException("Empty AS4 attachment.");
        var doc = As4SoapResponseParser.Parse(parts.Soap);
        var ns = new XmlNamespaceManager(doc.NameTable);
        ns.AddNamespace("s", Soap);
        ns.AddNamespace("eb", Eb);
        ns.AddNamespace("wsse", Wsse);
        ns.AddNamespace("ds", Ds);
        var body = Single(doc, "/s:Envelope/s:Body", ns);
        var messaging = Single(doc, "/s:Envelope/s:Header/eb:Messaging", ns);
        var signature = Single(doc, "/s:Envelope/s:Header/wsse:Security/ds:Signature", ns);
        if (doc.GetElementsByTagName("Security", Wsse).Count != 1 || doc.GetElementsByTagName("Signature", Ds).Count != 1 ||
            doc.GetElementsByTagName("Messaging", Eb).Count != 1)
            throw new CryptographicException("Ambiguous AS4 signature structure.");
        if (body.ChildNodes.OfType<XmlElement>().Any() || messaging.SelectNodes("eb:UserMessage", ns)?.Count != 1 ||
            messaging.SelectNodes("eb:SignalMessage", ns)?.Count != 0)
            throw new CryptographicException("Invalid One-Way/Push message envelope.");
        foreach (XmlElement header in messaging.ParentNode!.ChildNodes.OfType<XmlElement>())
            if (header != messaging && !(header.NamespaceURI == Wsse && header.LocalName == "Security") &&
                header.GetAttribute("mustUnderstand", Soap) is "1" or "true" &&
                header.GetAttribute("role", Soap) is "" or "http://www.w3.org/2003/05/soap-envelope/role/ultimateReceiver" or "http://www.w3.org/2003/05/soap-envelope/role/next")
                throw new CryptographicException("Unrecognized mandatory SOAP header.");
        var bodyId = body.GetAttribute("Id", Wsu);
        var messagingId = messaging.GetAttribute("Id", Wsu);
        if (string.IsNullOrWhiteSpace(bodyId) || string.IsNullOrWhiteSpace(messagingId) || bodyId == messagingId)
            throw new CryptographicException("Missing or duplicate AS4 signed IDs.");
        CheckUniqueId(doc, body, bodyId);
        CheckUniqueId(doc, messaging, messagingId);
        var part = Single(messaging, "eb:UserMessage/eb:PayloadInfo/eb:PartInfo", ns);
        if (!As4ContentId.MatchesWireReference(part.GetAttribute("href"), parts.AttachmentContentId))
            throw new CryptographicException("Signed payload reference does not match MIME attachment.");
        var signedInfo = Single(signature, "ds:SignedInfo", ns);
        var canonicalMethod = Single(signedInfo, "ds:CanonicalizationMethod", ns);
        if (canonicalMethod.GetAttribute("Algorithm") != SignedXml.XmlDsigExcC14NTransformUrl ||
            Single(signedInfo, "ds:SignatureMethod", ns).GetAttribute("Algorithm") != SignedXml.XmlDsigRSASHA256Url)
            throw new CryptographicException("Unsupported AS4 signature algorithm.");
        var references = signedInfo.SelectNodes("ds:Reference", ns);
        if (references?.Count != 3)
            throw new CryptographicException("Exactly three signed references required.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (XmlNode node in references)
        {
            if (node is not XmlElement reference)
                throw new CryptographicException("Invalid AS4 signature reference.");
            var uri = reference.GetAttribute("URI");
            var isAttachment = As4ContentId.MatchesWireReference(uri, parts.AttachmentContentId);
            if (!seen.Add(isAttachment ? "cid:" + parts.AttachmentContentId : uri))
                throw new CryptographicException("Duplicate AS4 signature reference.");
            var expectedTransform = isAttachment
                ? As4AttachmentContentSignatureTransform.AlgorithmUri : SignedXml.XmlDsigExcC14NTransformUrl;
            var transform = Single(reference, "ds:Transforms/ds:Transform", ns);
            if (Single(reference, "ds:DigestMethod", ns).GetAttribute("Algorithm") != SignedXml.XmlDsigSHA256Url ||
                transform.GetAttribute("Algorithm") != expectedTransform || isAttachment && transform.ChildNodes.OfType<XmlElement>().Any())
                throw new CryptographicException("Unsupported AS4 reference transform or digest.");
            byte[] expected;
            try
            {
                expected = Convert.FromBase64String(Single(reference, "ds:DigestValue", ns).InnerText);
            }
            catch (FormatException ex) { throw new CryptographicException("Invalid AS4 digest encoding.", ex); }
            byte[] actual;
            if (uri == "#" + bodyId)
                actual = CanonicalHash(body, transform);
            else if (uri == "#" + messagingId)
                actual = CanonicalHash(messaging, transform);
            else if (isAttachment)
                actual = SHA256.HashData(decryptedCompressedAttachment);
            else
                throw new CryptographicException("Unexpected AS4 signed reference.");
            if (expected.Length != 32 || !CryptographicOperations.FixedTimeEquals(expected, actual))
                throw new CryptographicException("AS4 signed-part digest mismatch (" +
                    (uri == "#" + bodyId ? "SOAP body" : uri == "#" + messagingId ? "messaging header" : "attachment") + ").");
        }
        if (seen.Count != 3 || !seen.Contains("#" + bodyId) || !seen.Contains("#" + messagingId) || !seen.Contains("cid:" + parts.AttachmentContentId))
            throw new CryptographicException("Required AS4 parts are not signed.");
        using var signer = PeppolBinarySecurityToken.Resolve(doc, signature);
        var senderAp = _validateSigner(signer);
        var from = Single(messaging, "eb:UserMessage/eb:PartyInfo/eb:From/eb:PartyId", ns);
        var to = Single(messaging, "eb:UserMessage/eb:PartyInfo/eb:To/eb:PartyId", ns);
        if (string.IsNullOrWhiteSpace(senderAp) || from.GetAttribute("type") != PeppolAs4Envelope.AccessPointScheme ||
            to.GetAttribute("type") != PeppolAs4Envelope.AccessPointScheme ||
            !string.Equals(from.InnerText, senderAp, StringComparison.Ordinal) || !string.Equals(to.InnerText, _receiverAp, StringComparison.Ordinal))
            throw new CryptographicException("AS4 access point identities do not match the certificates.");
        using var rsa = signer.GetRSAPublicKey() ?? throw new CryptographicException("RSA signer certificate required.");
        byte[] signatureValue;
        try
        {
            signatureValue = Convert.FromBase64String(Single(signature, "ds:SignatureValue", ns).InnerText);
        }
        catch (FormatException ex) { throw new CryptographicException("Invalid signature encoding.", ex); }
        using var canonicalInfo = Canonicalize(signedInfo, canonicalMethod);
        if (!rsa.VerifyData(canonicalInfo, signatureValue, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            throw new CryptographicException("AS4 signature verification failed.");
        var timestampText = Single(messaging, "eb:UserMessage/eb:MessageInfo/eb:Timestamp", ns).InnerText;
        if (!System.Text.RegularExpressions.Regex.IsMatch(timestampText, @"(?:Z|[+-]\d{2}:\d{2})$", System.Text.RegularExpressions.RegexOptions.CultureInvariant))
            throw new CryptographicException("AS4 message timestamp must contain a timezone.");
        DateTimeOffset timestamp;
        try
        {
            timestamp = XmlConvert.ToDateTimeOffset(timestampText);
        }
        catch (FormatException ex) { throw new CryptographicException("Invalid AS4 message timestamp.", ex); }
        var now = _clock();
        if (now == default || timestamp < now - _maxAge || timestamp > now + _maxFutureSkew)
            throw new CryptographicException("AS4 message timestamp outside the accepted window.");
        return doc;
    }

    private static byte[] CanonicalHash(XmlElement element, XmlElement method)
    {
        using var stream = Canonicalize(element, method);
        return SHA256.HashData(stream);
    }
    private static Stream Canonicalize(XmlElement element, XmlElement method)
    {
        // The signed subtree inherits namespace declarations from its ancestors.
        // Materialize the in-scope namespaces before canonicalization so an
        // InclusiveNamespaces prefix is preserved even if declared on Envelope.
        var navigator = element.CreateNavigator() ?? throw new CryptographicException("Cannot inspect signed namespaces.");
        var detached = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        var root = (XmlElement)detached.ImportNode(element, true);
        detached.AppendChild(root);
        foreach (var (prefix, namespaceUri) in navigator.GetNamespacesInScope(System.Xml.XmlNamespaceScope.All))
        {
            if (prefix == "xml" || prefix == "xmlns") continue;
            var localName = prefix.Length == 0 ? "xmlns" : prefix;
            if (root.GetAttributeNode(localName, "http://www.w3.org/2000/xmlns/") is not null) continue;
            var declaration = prefix.Length == 0
                ? detached.CreateAttribute("", "xmlns", "http://www.w3.org/2000/xmlns/")
                : detached.CreateAttribute("xmlns", prefix, "http://www.w3.org/2000/xmlns/");
            declaration.Value = namespaceUri;
            root.SetAttributeNode(declaration);
        }
        var parameters = method.ChildNodes.OfType<XmlElement>().ToArray();
        if (parameters.Length > 1 || parameters.Any(e => e.LocalName != "InclusiveNamespaces" ||
            e.NamespaceURI != SignedXml.XmlDsigExcC14NTransformUrl || !e.HasAttribute("PrefixList") || e.HasChildNodes))
            throw new CryptographicException("Invalid exclusive canonicalization parameters.");
        var prefixes = parameters.SingleOrDefault()?.GetAttribute("PrefixList");
        if (prefixes?.Length > 1024)
            throw new CryptographicException("Canonicalization prefix list exceeds limit.");
        var transform = new XmlDsigExcC14NTransform(false, prefixes);
        transform.LoadInput(detached);
        return (Stream)transform.GetOutput(typeof(Stream));
    }
    private static XmlElement Single(XmlNode parent, string path, XmlNamespaceManager ns)
    {
        var nodes = parent.SelectNodes(path, ns);
        if (nodes?.Count != 1 || nodes[0] is not XmlElement element)
            throw new CryptographicException("Missing or ambiguous AS4 signed element.");
        return element;
    }
    private static void CheckUniqueId(XmlDocument doc, XmlElement expected, string id)
    {
        var count = 0;
        var nodes = doc.SelectNodes("//*[@*[local-name()='Id' or local-name()='id' or local-name()='ID']]");
        if (nodes is not null)
            foreach (XmlNode node in nodes)
                if (node is XmlElement element)
                    foreach (XmlAttribute attribute in element.Attributes)
                        if (attribute.LocalName is "Id" or "id" or "ID" && attribute.Value == id)
                        {
                            if (!ReferenceEquals(element, expected) || attribute.LocalName != "Id" || attribute.NamespaceURI != Wsu)
                                throw new CryptographicException("Ambiguous signed AS4 ID.");
                            count++;
                        }
        if (count != 1)
            throw new CryptographicException("Invalid signed AS4 ID.");
    }
}
