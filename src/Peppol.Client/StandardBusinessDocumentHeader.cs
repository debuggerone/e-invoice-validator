using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Peppol.Core;

namespace Peppol.Client;

/// <summary>
/// Creates a deterministic, XML-escaped SBDH envelope. This is only a packaging
/// component, not a signed or encrypted Peppol AS4 transmission.
/// </summary>
public static class StandardBusinessDocumentHeader
{
    private static readonly XNamespace Ns = "http://www.unece.org/cefact/namespaces/StandardBusinessDocumentHeader";
    public static byte[] Wrap(Message message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (string.IsNullOrWhiteSpace(message.Id)) throw new ArgumentException("Message ID required", nameof(message));
        if (message.Payload is null || message.Payload.Length == 0) throw new ArgumentException("Payload required", nameof(message));
        if (message.Sender is null || message.Receiver is null || message.Capability is null)
            throw new ArgumentException("Sender, receiver and capability required", nameof(message));
        if (string.IsNullOrWhiteSpace(message.Sender.Scheme) || string.IsNullOrWhiteSpace(message.Sender.Value) ||
            string.IsNullOrWhiteSpace(message.Receiver.Scheme) || string.IsNullOrWhiteSpace(message.Receiver.Value) ||
            string.IsNullOrWhiteSpace(message.Capability.DocumentType) || string.IsNullOrWhiteSpace(message.Capability.Process))
            throw new ArgumentException("Incomplete SBDH metadata", nameof(message));
        using var input = new MemoryStream(message.Payload, writable: false);
        using var reader = XmlReader.Create(input, new XmlReaderSettings {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 20_000_000
        });
        var payload = XElement.Load(reader);
        var header = new XElement(Ns + "StandardBusinessDocumentHeader",
            new XElement(Ns + "HeaderVersion", "1.0"),
            new XElement(Ns + "Sender", new XElement(Ns + "Identifier",
                new XAttribute("Authority", message.Sender.Scheme), message.Sender.Value)),
            new XElement(Ns + "Receiver", new XElement(Ns + "Identifier",
                new XAttribute("Authority", message.Receiver.Scheme), message.Receiver.Value)),
            new XElement(Ns + "DocumentIdentification",
                new XElement(Ns + "Standard", message.Capability.DocumentType),
                new XElement(Ns + "TypeVersion", "1.0"),
                new XElement(Ns + "InstanceIdentifier", message.Id),
                new XElement(Ns + "Type", "Invoice"),
                new XElement(Ns + "CreationDateAndTime", DateTimeOffset.UtcNow.ToString("O"))),
            new XElement(Ns + "BusinessScope",
                new XElement(Ns + "Scope", new XElement(Ns + "Type", "PROCESSID"),
                    new XElement(Ns + "InstanceIdentifier", message.Capability.Process))));
        var document = new XDocument(new XElement(Ns + "StandardBusinessDocument", header, payload));
        return Encoding.UTF8.GetBytes(document.ToString(SaveOptions.DisableFormatting));
    }

    public static string Sha256Hex(ReadOnlySpan<byte> payload) =>
        Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
}
