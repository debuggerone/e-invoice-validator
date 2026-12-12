// Verifies inbound Peppol messages and exposes diagnostics.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Peppol.Core;

namespace Peppol.Client;

/// <summary>
/// Restricted single-attachment AS4 receive path: parse MIME, decrypt, verify
/// the sender's signature and signed AP identities, then decompress and bind
/// SBDH routing identifiers to the signed ebMS header. Replay protection,
/// recipient servicing, certificate policy and independent interoperability
/// remain responsibilities of the deployment.
/// </summary>
public sealed class PeppolInboundMessageVerifier : IInboundMessageVerifierWithDiagnostics
{
    private static readonly XNamespace Sbdh = "http://www.unece.org/cefact/namespaces/StandardBusinessDocumentHeader";
    private const string Eb = "http://docs.oasis-open.org/ebxml-msg/ebms/v3.0/ns/core/200704/";
    private readonly X509Certificate2 _recipient;
    private readonly As4SignedMessageVerifier _signature;
    private readonly int _maxDecompressedBytes;
    private readonly PeppolParticipantRegistry _participants;
    private readonly PeppolCapabilityRegistry? _capabilities;
    private readonly PeppolBillingValidation? _billing;
    private readonly PeppolSelfBillingValidation? _selfBilling;
    private readonly PeppolXRechnungValidation? _xrechnung;
    private readonly OpenPeppolCodeLists? _codeLists;
    private readonly PeppolResponseRules? _responses;
    private readonly PeppolReportingRules? _reporting;
    private readonly Participant? _reportingAuthority;

    public PeppolInboundMessageVerifier(X509Certificate2 recipient, As4SignedMessageVerifier signature,
        PeppolParticipantRegistry participants, int maxDecompressedBytes = 20_000_000,
        PeppolCapabilityRegistry? capabilities = null, PeppolBillingValidation? billing = null,
        string? codeListDirectory = null, PeppolResponseRules? responses = null,
        PeppolReportingRules? reporting = null, Participant? reportingAuthority = null)
        : this(recipient, signature, participants, maxDecompressedBytes, capabilities, billing, codeListDirectory, responses, reporting, reportingAuthority, null) { }

    public PeppolInboundMessageVerifier(X509Certificate2 recipient, As4SignedMessageVerifier signature,
        PeppolParticipantRegistry participants, int maxDecompressedBytes, PeppolCapabilityRegistry? capabilities,
        PeppolBillingValidation? billing, string? codeListDirectory, PeppolResponseRules? responses,
        PeppolReportingRules? reporting, Participant? reportingAuthority, PeppolSelfBillingValidation? selfBilling)
        : this(recipient, signature, participants, maxDecompressedBytes, capabilities, billing, codeListDirectory,
            responses, reporting, reportingAuthority, selfBilling, null) { }

    public PeppolInboundMessageVerifier(X509Certificate2 recipient, As4SignedMessageVerifier signature,
        PeppolParticipantRegistry participants, int maxDecompressedBytes, PeppolCapabilityRegistry? capabilities,
        PeppolBillingValidation? billing, string? codeListDirectory, PeppolResponseRules? responses,
        PeppolReportingRules? reporting, Participant? reportingAuthority, PeppolSelfBillingValidation? selfBilling,
        PeppolXRechnungValidation? xrechnung)
    {
        _recipient = recipient ?? throw new ArgumentNullException(nameof(recipient));
        _signature = signature ?? throw new ArgumentNullException(nameof(signature));
        if (!string.Equals(PeppolCertificateIdentity.AccessPointSubjectCommonName(recipient), signature.ReceiverAccessPointId, StringComparison.Ordinal))
            throw new ArgumentException("Recipient certificate does not match the configured access point identity.", nameof(recipient));
        _participants = participants ?? throw new ArgumentNullException(nameof(participants));
        _capabilities = capabilities;
        _billing = billing;
        _selfBilling = selfBilling;
        _xrechnung = xrechnung;
        _codeLists = codeListDirectory is null ? null : OpenPeppolCodeLists.Load(codeListDirectory);
        _responses = responses;
        _reporting = reporting;
        _reportingAuthority = reportingAuthority;
        if (maxDecompressedBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxDecompressedBytes));
        _maxDecompressedBytes = maxDecompressedBytes;
    }

    public async Task<Message> VerifyAsync(ReadOnlyMemory<byte> package, string contentType, CancellationToken cancellationToken)
        => (await VerifyWithDiagnosticsAsync(package, contentType, cancellationToken).ConfigureAwait(false)).Message;

    /// <summary>Verifies the message and returns Billing diagnostics, including warnings.</summary>
    public async Task<VerifiedInboundMessage> VerifyWithDiagnosticsAsync(ReadOnlyMemory<byte> package, string contentType, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var parts = As4MimeReader.ParseUserMessage(package, contentType, 32 * 1024 * 1024, peppol: true);
        var compressed = As4EncryptedAttachmentReader.Decrypt(parts, _recipient);
        string? authenticatedId = null;
        try
        {
            var signed = _signature.Verify(parts, compressed);
            var references = As4SignedPartReferences.Extract(signed)
                .Select(reference => new { Uri = reference.GetAttribute("URI"), Digest = Convert.ToHexString(Convert.FromBase64String(reference.GetElementsByTagName("DigestValue", "http://www.w3.org/2000/09/xmldsig#")[0]?.InnerText ?? "")) })
                .OrderBy(reference => reference.Uri, StringComparer.Ordinal).ToArray();
            var binding = SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(references));
            var signedNs = new XmlNamespaceManager(signed.NameTable);
            signedNs.AddNamespace("s", "http://www.w3.org/2003/05/soap-envelope");
            signedNs.AddNamespace("eb", Eb);
            var peer = Single(signed, "/s:Envelope/s:Header/eb:Messaging/eb:UserMessage/eb:PartyInfo/eb:From/eb:PartyId", signedNs).InnerText;
            var id = Single(signed, "/s:Envelope/s:Header/eb:Messaging/eb:UserMessage/eb:MessageInfo/eb:MessageId", signedNs).InnerText;
            if (string.IsNullOrWhiteSpace(id) || id.Length > 1024 || id.Any(char.IsControl))
                throw new CryptographicException("Invalid signed AS4 message ID.");
            authenticatedId = id;
            byte[] plaintext;
            try
            {
                plaintext = await As4PayloadCompression.DecompressAsync(compressed, _maxDecompressedBytes, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException)
            {
                throw new AuthenticatedAs4Failure(id, "EBMS:0303", ex);
            }
            var message = ParseAndBind(signed, plaintext);
            _participants.Validate(message.Sender);
            _participants.Validate(message.Receiver);
            _capabilities?.Validate(message.Capability);
            EInvoice.Validation.Result? result = null;
            if (PeppolBillingParticipantRules.Applies(message.Capability))
            {
                if (_codeLists is null || _billing is null)
                    throw new InvalidOperationException("Pinned code lists and Billing rule configuration are required for Billing reception.");
                _codeLists.Participants.Validate(message.Sender);
                _codeLists.Participants.Validate(message.Receiver);
                _codeLists.Capabilities.Validate(message.Capability);
                result = _billing.Validate(message);
                if (!result.IsValid)
                    throw new InvalidDataException("Billing document failed the configured validation rules.");
            }
            if (PeppolSelfBillingProfile.Applies(message.Capability))
            {
                if (_codeLists is null || _selfBilling is null)
                    throw new InvalidOperationException("Pinned code lists and Self-Billing rules are required for reception.");
                _codeLists.Participants.Validate(message.Sender);
                _codeLists.Participants.Validate(message.Receiver);
                _codeLists.Capabilities.Validate(message.Capability);
                result = _selfBilling.Validate(message);
                if (!result.IsValid)
                    throw new InvalidDataException("Self-billing document failed the configured rules.");
            }
            if (PeppolXRechnungValidation.Applies(message.Capability))
            {
                if (_codeLists is null || _xrechnung is null)
                    throw new InvalidOperationException("Pinned code lists and XRechnung rules are required for reception.");
                _codeLists.Participants.Validate(message.Sender);
                _codeLists.Participants.Validate(message.Receiver);
                _codeLists.Capabilities.Validate(message.Capability);
                result = _xrechnung.Validate(message);
                if (!result.IsValid) throw new InvalidDataException("XRechnung document failed the configured rules.");
            }
            EInvoice.Validation.Result? responseResult = null;
            var responseKind = PeppolResponseRulesProfile.Kind(message.Capability);
            if (responseKind != 0)
            {
                PeppolResponseRulesProfile.ValidateRouting(message);
                if (_codeLists is null || _responses is null)
                    throw new InvalidOperationException("Pinned code lists and response rules are required for response reception.");
                _codeLists.Participants.Validate(message.Sender);
                _codeLists.Participants.Validate(message.Receiver);
                _codeLists.Capabilities.Validate(message.Capability);
                responseResult = responseKind == 111 ? _responses.ValidateInvoiceResponse(message.Payload) : _responses.ValidateMessageResponse(message.Payload);
                if (!responseResult.IsValid)
                    throw new InvalidDataException("Response failed the configured profile validation rules.");
            }
            EInvoice.Validation.Result? reportingResult = null;
            if (PeppolReportingDocument.IsStatistics(message))
            {
                if (_codeLists is null || _reporting is null)
                    throw new InvalidOperationException("Pinned code lists and reporting rules are required for report reception.");
                _codeLists.Participants.Validate(message.Sender);
                _codeLists.Participants.Validate(message.Receiver);
                _codeLists.Capabilities.Validate(message.Capability);
                var transaction = PeppolReportingProfile.ValidateRouting(message, _reportingAuthority, peer);
                reportingResult = transaction ? _reporting.ValidateTransaction(message.Payload) : _reporting.ValidateEndUser(message.Payload);
                if (!reportingResult.IsValid)
                    throw new InvalidDataException("Report failed the configured reporting profile rules.");
            }
            return new VerifiedInboundMessage(message, result) { ResponseValidation = responseResult, ReportingValidation = reportingResult, PeerAccessPointId = peer, ReceiptBinding = binding };
        }
        catch (Exception ex) when (authenticatedId is not null &&
            ex is (XmlException or CryptographicException or InvalidDataException or ArgumentException or FormatException))
        {
            throw new AuthenticatedAs4Failure(authenticatedId, "EBMS:0003", ex);
        }
        finally { CryptographicOperations.ZeroMemory(compressed); }
    }

    private static Message ParseAndBind(XmlDocument signed, byte[] payload)
    {
        var ns = new XmlNamespaceManager(signed.NameTable);
        ns.AddNamespace("eb", Eb);
        ns.AddNamespace("s", "http://www.w3.org/2003/05/soap-envelope");
        var user = Single(signed, "/s:Envelope/s:Header/eb:Messaging/eb:UserMessage", ns);
        var messageId = Single(user, "eb:MessageInfo/eb:MessageId", ns).InnerText;
        if (string.IsNullOrWhiteSpace(messageId) || messageId.Length > 1024 || messageId.Any(char.IsControl))
            throw new CryptographicException("Invalid signed AS4 message ID.");
        var agreement = Single(user, "eb:CollaborationInfo/eb:AgreementRef", ns);
        if (user.HasAttribute("mpc") && user.GetAttribute("mpc") != "http://docs.oasis-open.org/ebxml-msg/ebms/v3.0/ns/core/200704/defaultMPC" ||
            user.SelectNodes("eb:MessageInfo/eb:RefToMessageId", ns)?.Count != 0 ||
            Single(user, "eb:PartyInfo/eb:From/eb:Role", ns).InnerText != "http://docs.oasis-open.org/ebxml-msg/ebms/v3.0/ns/core/200704/initiator" ||
            Single(user, "eb:PartyInfo/eb:To/eb:Role", ns).InnerText != "http://docs.oasis-open.org/ebxml-msg/ebms/v3.0/ns/core/200704/responder" ||
            agreement.HasAttribute("type") || agreement.InnerText != PeppolAs4Envelope.Agreement)
            throw new CryptographicException("Unsupported AS4 agreement.");
        var service = Single(user, "eb:CollaborationInfo/eb:Service", ns);
        var action = Single(user, "eb:CollaborationInfo/eb:Action", ns).InnerText;
        var conversation = Single(user, "eb:CollaborationInfo/eb:ConversationId", ns).InnerText;
        if (string.IsNullOrWhiteSpace(conversation) || conversation.Length > 1024 || conversation.Any(char.IsControl))
            throw new CryptographicException("Invalid AS4 conversation identifier.");
        var properties = Single(user, "eb:MessageProperties", ns);
        var originalSender = PropertyElement(properties, ns, "originalSender");
        var finalRecipient = PropertyElement(properties, ns, "finalRecipient");
        var part = Single(user, "eb:PayloadInfo/eb:PartInfo", ns);
        var partProperties = Single(part, "eb:PartProperties", ns);
        if (Property(partProperties, ns, "MimeType") != "application/xml" || Property(partProperties, ns, "CompressionType") != "application/gzip")
            throw new CryptographicException("Unsupported AS4 attachment properties.");
        using var source = new MemoryStream(payload, writable: false);
        using var reader = XmlReader.Create(source, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 20_000_000
        });
        var doc = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        var root = doc.Root;
        if (root?.Name != Sbdh + "StandardBusinessDocument")
            throw new CryptographicException("Invalid SBDH root.");
        var header = One(root.Elements(Sbdh + "StandardBusinessDocumentHeader"));
        if (root.Elements().First() != header || One(header.Elements(Sbdh + "HeaderVersion")).Value != "1.0")
            throw new CryptographicException("Invalid SBDH version or header position.");
        var senderId = One(One(header.Elements(Sbdh + "Sender")).Elements(Sbdh + "Identifier"));
        var receiverId = One(One(header.Elements(Sbdh + "Receiver")).Elements(Sbdh + "Identifier"));
        var sender = new Participant((string?)senderId.Attribute("Authority") ?? "", senderId.Value);
        var receiver = new Participant((string?)receiverId.Attribute("Authority") ?? "", receiverId.Value);
        var scope = One(header.Elements(Sbdh + "BusinessScope"));
        var country = One(Scope(scope, "COUNTRY_C1").Elements(Sbdh + "InstanceIdentifier")).Value;
        if (!PeppolReportingCountries.EndUser(country))
            throw new CryptographicException("Invalid SBDH sender country.");
        var scopeKeys = scope.Elements(Sbdh + "Scope").Select(s => One(s.Elements(Sbdh + "Type")).Value).ToArray();
        if (scopeKeys.Distinct(StringComparer.Ordinal).Count() != scopeKeys.Length)
            throw new CryptographicException("Duplicate SBDH scope type.");
        var docScope = Scope(scope, "DOCUMENTID");
        var processScope = Scope(scope, "PROCESSID");
        var capability = new Capability(One(docScope.Elements(Sbdh + "InstanceIdentifier")).Value,
            One(processScope.Elements(Sbdh + "InstanceIdentifier")).Value)
        {
            DocumentTypeScheme = OptionalScheme(docScope, "busdox-docid-qns"),
            ProcessScheme = OptionalScheme(processScope, "cenbii-procid-ubl")
        };
        _ = PeppolIdentifiers.ParticipantId(sender);
        _ = PeppolIdentifiers.ParticipantId(receiver);
        if (!string.Equals(sender.Scheme, originalSender.GetAttribute("type"), StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(sender.Value, originalSender.InnerText, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(receiver.Scheme, finalRecipient.GetAttribute("type"), StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(receiver.Value, finalRecipient.InnerText, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(PeppolIdentifiers.DocumentTypeId(capability), action, StringComparison.Ordinal) ||
            !string.Equals(capability.Process, service.InnerText, StringComparison.Ordinal) ||
            !string.Equals(capability.ProcessScheme, service.GetAttribute("type"), StringComparison.Ordinal))
            throw new CryptographicException("SBDH and signed AS4 routing data do not match.");
        var documents = root.Elements().Where(x => x.Name != Sbdh + "StandardBusinessDocumentHeader").ToArray();
        if (documents.Length != 1)
            throw new CryptographicException("Expected exactly one business document.");
        var business = documents[0];
        var docId = capability.DocumentType;
        var prefix = business.Name.NamespaceName + "::" + business.Name.LocalName + "##";
        if (!docId.StartsWith(prefix, StringComparison.Ordinal))
            throw new CryptographicException("Business document type does not match SBDH.");
        var identification = One(header.Elements(Sbdh + "DocumentIdentification"));
        var versionSeparator = docId.LastIndexOf("::", StringComparison.Ordinal);
        if (versionSeparator < prefix.Length || One(identification.Elements(Sbdh + "Standard")).Value != business.Name.NamespaceName ||
            One(identification.Elements(Sbdh + "Type")).Value != business.Name.LocalName ||
            One(identification.Elements(Sbdh + "TypeVersion")).Value != docId[(versionSeparator + 2)..] ||
            string.IsNullOrWhiteSpace(One(identification.Elements(Sbdh + "InstanceIdentifier")).Value))
            throw new CryptographicException("SBDH document identification differs from the signed document type.");
        _ = XmlConvert.ToDateTimeOffset(One(identification.Elements(Sbdh + "CreationDateAndTime")).Value);
        return new Message(messageId, sender, receiver, capability, Encoding.UTF8.GetBytes(business.ToString(SaveOptions.DisableFormatting)))
        {
            SenderCountry = country
        };
    }

    private static string Property(XmlElement parent, XmlNamespaceManager ns, string name)
    {
        return PropertyElement(parent, ns, name).InnerText;
    }
    private static XmlElement PropertyElement(XmlElement parent, XmlNamespaceManager ns, string name)
    {
        var nodes = parent.SelectNodes("eb:Property[@name='" + name + "']", ns);
        if (nodes?.Count != 1 || nodes[0] is not XmlElement property || string.IsNullOrWhiteSpace(property.InnerText))
            throw new CryptographicException("Missing or ambiguous AS4 property.");
        return property;
    }
    private static string OptionalScheme(XElement scope, string defaultScheme) =>
        scope.Elements(Sbdh + "Identifier").Any() ? One(scope.Elements(Sbdh + "Identifier")).Value : defaultScheme;

    private static XElement Scope(XElement parent, string type) => One(parent.Elements(Sbdh + "Scope").Where(x =>
        x.Elements(Sbdh + "Type").Count() == 1 && x.Element(Sbdh + "Type")!.Value == type));
    private static XElement One(IEnumerable<XElement> nodes)
    {
        var array = nodes.Take(2).ToArray();
        return array.Length == 1 ? array[0] : throw new CryptographicException("Missing or ambiguous SBDH element.");
    }
    private static XmlElement Single(XmlNode parent, string path, XmlNamespaceManager ns)
    {
        var nodes = parent.SelectNodes(path, ns);
        return nodes?.Count == 1 && nodes[0] is XmlElement element ? element : throw new CryptographicException("Missing or ambiguous AS4 element.");
    }
}
