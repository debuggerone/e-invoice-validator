// Builds Peppol-specific AS4 message envelopes.

using System.Xml.Linq;
using Peppol.Core;

namespace Peppol.Client;

/// <summary>
/// Constructs the unsigned Peppol-specific ebMS UserMessage header. AP party
/// identifiers are certificate identities, distinct from business participants.
/// Security, SBDH, compression and MIME packaging must be applied separately.
/// </summary>
public static class PeppolAs4Envelope
{
    public const string Agreement = "urn:fdc:peppol.eu:2017:agreements:tia:ap_provider";
    public const string AccessPointScheme = "urn:fdc:peppol.eu:2017:identifiers:ap";
    private static readonly XNamespace Soap = "http://www.w3.org/2003/05/soap-envelope";
    private static readonly XNamespace Eb = "http://docs.oasis-open.org/ebxml-msg/ebms/v3.0/ns/core/200704/";

    public static XDocument Create(Message message, string senderAccessPointId, string receiverAccessPointId,
        string conversationId, string payloadContentId, DateTimeOffset timestamp)
    {
        ArgumentNullException.ThrowIfNull(message);
        Required(message.Id, nameof(message.Id));
        Required(senderAccessPointId, nameof(senderAccessPointId));
        Required(receiverAccessPointId, nameof(receiverAccessPointId));
        Required(conversationId, nameof(conversationId));
        if (timestamp == default)
            throw new ArgumentOutOfRangeException(nameof(timestamp));
        var payloadId = As4ContentId.Normalize(payloadContentId);
        _ = PeppolIdentifiers.ParticipantId(message.Sender);
        _ = PeppolIdentifiers.ParticipantId(message.Receiver);
        var documentType = PeppolIdentifiers.DocumentTypeId(message.Capability);
        _ = PeppolIdentifiers.ProcessId(message.Capability);
        XElement Party(string name, string id, string role) => new(Eb + name,
            new XElement(Eb + "PartyId", new XAttribute("type", AccessPointScheme), id),
            new XElement(Eb + "Role", Eb.NamespaceName + role));
        XElement Property(string name, string value) => new(Eb + "Property", new XAttribute("name", name), value);
        return new XDocument(new XElement(Soap + "Envelope",
            new XAttribute(XNamespace.Xmlns + "s", Soap), new XAttribute(XNamespace.Xmlns + "eb", Eb),
            new XElement(Soap + "Header", new XElement(Eb + "Messaging", new XAttribute(Soap + "mustUnderstand", "true"),
                new XElement(Eb + "UserMessage",
                    new XElement(Eb + "MessageInfo", new XElement(Eb + "Timestamp", timestamp.ToUniversalTime().ToString("O")),
                        new XElement(Eb + "MessageId", message.Id)),
                    new XElement(Eb + "PartyInfo", Party("From", senderAccessPointId, "initiator"),
                        Party("To", receiverAccessPointId, "responder")),
                    new XElement(Eb + "CollaborationInfo", new XElement(Eb + "AgreementRef", Agreement),
                        new XElement(Eb + "Service", new XAttribute("type", message.Capability.ProcessScheme), message.Capability.Process),
                        new XElement(Eb + "Action", documentType), new XElement(Eb + "ConversationId", conversationId)),
                    new XElement(Eb + "MessageProperties",
                        new XElement(Eb + "Property", new XAttribute("name", "originalSender"), new XAttribute("type", message.Sender.Scheme), message.Sender.Value),
                        new XElement(Eb + "Property", new XAttribute("name", "finalRecipient"), new XAttribute("type", message.Receiver.Scheme), message.Receiver.Value)),
                    new XElement(Eb + "PayloadInfo", new XElement(Eb + "PartInfo", new XAttribute("href", "cid:" + payloadId),
                        new XElement(Eb + "PartProperties", Property("MimeType", "application/xml"), Property("CompressionType", "application/gzip"))))))),
            new XElement(Soap + "Body")));
    }

    private static void Required(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 1024 || value.Any(char.IsControl))
            throw new ArgumentException("Invalid AS4 header value.", name);
    }
}
