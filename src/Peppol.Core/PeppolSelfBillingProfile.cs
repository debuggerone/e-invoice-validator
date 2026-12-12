// Exact identifiers and routing for the Peppol BIS Self-Billing process.
using System.Xml;
using System.Xml.Linq;

namespace Peppol.Core;

public static class PeppolSelfBillingProfile
{
    public const string SpecificationId = "urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:selfbilling:3.0";
    public const string ProcessId = "urn:fdc:peppol.eu:2017:poacc:selfbilling:01:1.0";
    public const string InvoiceDocumentType = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2::Invoice##" + SpecificationId + "::2.1";
    public const string CreditNoteDocumentType = "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2::CreditNote##" + SpecificationId + "::2.1";

    /// <summary>The exact SMP capability for receiving a self-billed invoice.</summary>
    public static Capability InvoiceCapability => new(InvoiceDocumentType, ProcessId);
    /// <summary>The exact SMP capability for receiving a self-billed credit note.</summary>
    public static Capability CreditNoteCapability => new(CreditNoteDocumentType, ProcessId);

    public static bool Applies(Capability capability) => capability.DocumentType is InvoiceDocumentType or CreditNoteDocumentType;

    /// <summary>Checks BR-SBDH-3/4: the buyer sends and the seller receives.</summary>
    public static void ValidateRouting(Message message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!Applies(message.Capability) || message.Capability.Process != ProcessId)
            throw new ArgumentException("Unsupported self-billing capability.", nameof(message));
        if (message.Payload.Length is 0 or > 20_000_000)
            throw new InvalidDataException("Invalid self-billing document size.");
        using var stream = new MemoryStream(message.Payload, false);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 20_000_000 });
        var root = XDocument.Load(reader).Root ?? throw new InvalidDataException("Missing self-billing document root.");
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var expectedRoot = message.Capability.DocumentType == InvoiceDocumentType ? XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") : XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
        if (root.Name != expectedRoot)
            throw new InvalidDataException("Self-billing document root does not match the capability.");
        static XElement One(IEnumerable<XElement> values) => values.Take(2).ToArray() is [var item] ? item : throw new InvalidDataException("Missing or ambiguous self-billing party endpoint.");
        string Endpoint(string partyName)
        {
            var party = One(One(root.Elements(cac + partyName)).Elements(cac + "Party"));
            var endpoint = One(party.Elements(cbc + "EndpointID"));
            var scheme = (string?)endpoint.Attribute("schemeID");
            if (string.IsNullOrWhiteSpace(scheme) || string.IsNullOrWhiteSpace(endpoint.Value))
                throw new InvalidDataException("Missing self-billing party endpoint identifier.");
            return scheme + ":" + string.Join(" ", endpoint.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        }
        if (message.Sender.Value != Endpoint("AccountingCustomerParty") || message.Receiver.Value != Endpoint("AccountingSupplierParty"))
            throw new InvalidDataException("Self-billing sender or receiver does not match the buyer or seller endpoint (BR-SBDH-3/4).");
    }
}
