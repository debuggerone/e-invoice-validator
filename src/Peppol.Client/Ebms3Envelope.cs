// Builds ebMS 3 SOAP envelopes for Peppol messages.

using System.Xml.Linq;
using Peppol.Core;

namespace Peppol.Client;

/// <summary>Constructs a SOAP 1.2 ebMS3 UserMessage envelope.
/// This is a message-building primitive, not an AS4 sender or security implementation.</summary>
public static class Ebms3Envelope
{
    private static readonly XNamespace Soap = "http://www.w3.org/2003/05/soap-envelope";
    private static readonly XNamespace Eb = "http://docs.oasis-open.org/ebxml-msg/ebms/v3.0/ns/core/200704/";
    public static XDocument Create(Message message, string conversationId, string agreementRef,
        DateTimeOffset timestamp)
    {
        ArgumentNullException.ThrowIfNull(message);
        static string Required(string? value, string name) =>
            !string.IsNullOrWhiteSpace(value) ? value : throw new ArgumentException("Missing " + name, name);
        Required(message.Id, nameof(message.Id));
        Required(conversationId, nameof(conversationId));
        Required(agreementRef, nameof(agreementRef));
        if (message.Sender is null || message.Receiver is null || message.Capability is null)
            throw new ArgumentException("Missing message parties or capability", nameof(message));
        var senderScheme = Required(message.Sender.Scheme, "Sender.Scheme");
        var sender = Required(message.Sender.Value, "Sender.Value");
        var receiverScheme = Required(message.Receiver.Scheme, "Receiver.Scheme");
        var receiver = Required(message.Receiver.Value, "Receiver.Value");
        var documentType = Required(message.Capability.DocumentType, "DocumentType");
        var process = Required(message.Capability.Process, "Process");
        return new XDocument(
            new XElement(Soap + "Envelope",
                new XAttribute(XNamespace.Xmlns + "soap", Soap),
                new XAttribute(XNamespace.Xmlns + "eb", Eb),
                new XElement(Soap + "Header",
                    new XElement(Eb + "Messaging",
                        new XAttribute(Soap + "mustUnderstand", "true"),
                        new XElement(Eb + "UserMessage",
                            new XElement(Eb + "MessageInfo",
                                new XElement(Eb + "Timestamp", timestamp.ToUniversalTime().ToString("O")),
                                new XElement(Eb + "MessageId", message.Id)),
                            new XElement(Eb + "PartyInfo",
                                new XElement(Eb + "From",
                                    new XElement(Eb + "PartyId", new XAttribute("type", senderScheme), sender),
                                    new XElement(Eb + "Role", "http://docs.oasis-open.org/ebxml-msg/ebms/v3.0/ns/core/200704/initiator")),
                                new XElement(Eb + "To",
                                    new XElement(Eb + "PartyId", new XAttribute("type", receiverScheme), receiver),
                                    new XElement(Eb + "Role", "http://docs.oasis-open.org/ebxml-msg/ebms/v3.0/ns/core/200704/responder"))),
                            new XElement(Eb + "CollaborationInfo",
                                new XElement(Eb + "AgreementRef", agreementRef),
                                new XElement(Eb + "Service", documentType),
                                new XElement(Eb + "Action", process),
                                new XElement(Eb + "ConversationId", conversationId)),
                            new XElement(Eb + "PayloadInfo",
                                new XElement(Eb + "PartInfo",
                                    new XAttribute("href", "cid:payload@peppol")))))),
                new XElement(Soap + "Body")));
    }
}
