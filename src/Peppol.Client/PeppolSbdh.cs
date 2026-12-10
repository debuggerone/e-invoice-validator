// Handles Peppol Standard Business Document Headers.

using System.Text;
using System.Xml;
using System.Xml.Linq;
using Peppol.Core;

namespace Peppol.Client;

/// <summary>Creates an integrated Peppol SBDH around a bounded XML business document.</summary>
public static class PeppolSbdh
{
    private static readonly XNamespace Ns = "http://www.unece.org/cefact/namespaces/StandardBusinessDocumentHeader";

    public static byte[] Wrap(Message message, DateTimeOffset createdAt, string? senderCountry = null)
    {
        ArgumentNullException.ThrowIfNull(message);
        _ = PeppolIdentifiers.ParticipantId(message.Sender);
        _ = PeppolIdentifiers.ParticipantId(message.Receiver);
        _ = PeppolIdentifiers.DocumentTypeId(message.Capability);
        _ = PeppolIdentifiers.ProcessId(message.Capability);
        if (string.IsNullOrWhiteSpace(message.Id) || message.Id.Length > 1024 || message.Id.Any(char.IsControl) || createdAt == default)
            throw new ArgumentException("Invalid SBDH message identifier or timestamp.", nameof(message));
        if (message.Payload is null || message.Payload.Length is 0 or > 20_000_000)
            throw new ArgumentException("Invalid SBDH business document size.", nameof(message));
        senderCountry ??= message.SenderCountry;
        if (!PeppolReportingCountries.EndUser(senderCountry))
            throw new ArgumentException("The SBDH requires a recognized country code for the original sender.", nameof(senderCountry));
        using var input = new MemoryStream(message.Payload, writable: false);
        using var reader = XmlReader.Create(input, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 20_000_000
        });
        var payload = XElement.Load(reader, LoadOptions.PreserveWhitespace);
        while (reader.Read())
        {
        }
        var documentId = message.Capability.DocumentType;
        var firstSeparator = documentId.IndexOf("::", StringComparison.Ordinal);
        var lastSeparator = documentId.LastIndexOf("::", StringComparison.Ordinal);
        var profileSeparator = documentId.IndexOf("##", StringComparison.Ordinal);
        if (firstSeparator <= 0 || profileSeparator <= firstSeparator + 2 || lastSeparator <= profileSeparator + 2 ||
            !string.Equals(documentId[..firstSeparator], payload.Name.NamespaceName, StringComparison.Ordinal) ||
            !string.Equals(documentId[(firstSeparator + 2)..profileSeparator], payload.Name.LocalName, StringComparison.Ordinal))
            throw new InvalidDataException("Business document root does not match the document identifier.");
        var version = documentId[(lastSeparator + 2)..];
        if (string.IsNullOrWhiteSpace(version))
            throw new InvalidDataException("Document type version is missing.");
        XElement Scope(string type, string value, string? scheme = null) => new(Ns + "Scope", new XElement(Ns + "Type", type),
            new XElement(Ns + "InstanceIdentifier", value), scheme is null ? null : new XElement(Ns + "Identifier", scheme));
        var scopes = new XElement(Ns + "BusinessScope",
            Scope("DOCUMENTID", documentId, message.Capability.DocumentTypeScheme),
            Scope("PROCESSID", message.Capability.Process, message.Capability.ProcessScheme));
        scopes.Add(Scope("COUNTRY_C1", senderCountry!));
        var header = new XElement(Ns + "StandardBusinessDocumentHeader", new XElement(Ns + "HeaderVersion", "1.0"),
            new XElement(Ns + "Sender", new XElement(Ns + "Identifier", new XAttribute("Authority", message.Sender.Scheme), message.Sender.Value)),
            new XElement(Ns + "Receiver", new XElement(Ns + "Identifier", new XAttribute("Authority", message.Receiver.Scheme), message.Receiver.Value)),
            new XElement(Ns + "DocumentIdentification", new XElement(Ns + "Standard", payload.Name.NamespaceName),
                new XElement(Ns + "TypeVersion", version), new XElement(Ns + "InstanceIdentifier", message.Id),
                new XElement(Ns + "Type", payload.Name.LocalName), new XElement(Ns + "CreationDateAndTime", createdAt.ToUniversalTime().ToString("O"))), scopes);
        var result = new XDocument(new XElement(Ns + "StandardBusinessDocument", header, payload));
        return Encoding.UTF8.GetBytes(result.ToString(SaveOptions.DisableFormatting));
    }
}
