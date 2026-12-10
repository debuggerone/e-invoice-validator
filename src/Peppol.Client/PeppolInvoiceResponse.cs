// Defines the Peppol invoice response data model.

using System.Xml;
using System.Xml.Linq;

namespace Peppol.Client;

/// <summary>Extracted T111 invoice response fields; this is not a full BIS conformance result.</summary>
public sealed record PeppolInvoiceResponse(string ResponseId, DateOnly IssueDate, string InvoiceId,
    string StatusCode, IReadOnlyList<string> Clarifications)
{
    public string? IssueTime
    {
        get; init;
    }
    public string? Note
    {
        get; init;
    }
    public InvoiceResponseParty? Sender
    {
        get; init;
    }
    public InvoiceResponseParty? Receiver
    {
        get; init;
    }
    public DateOnly? EffectiveDate
    {
        get; init;
    }
    public DateOnly? InvoiceIssueDate
    {
        get; init;
    }
    public string? DocumentTypeCode
    {
        get; init;
    }
    public IReadOnlyList<InvoiceResponseClarification> StatusDetails { get; init; } = Array.Empty<InvoiceResponseClarification>();
    public InvoiceReferencedParty? IssuerParty
    {
        get; init;
    }
    public InvoiceReferencedParty? RecipientParty
    {
        get; init;
    }
    public string ProfileId { get; init; } = Profile;
    private static readonly XNamespace Ubl = "urn:oasis:names:specification:ubl:schema:xsd:ApplicationResponse-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly HashSet<string> StatusCodes = new(StringComparer.Ordinal) { "AB", "AP", "RE", "IP", "UQ", "CA", "PD" };
    private const string Customization = "urn:fdc:peppol.eu:poacc:trns:invoice_response:3";
    private const string Profile = "urn:fdc:peppol.eu:poacc:bis:invoice_response:3";

    public static PeppolInvoiceResponse Parse(ReadOnlyMemory<byte> xml, int maxBytes = 4 * 1024 * 1024)
    {
        if (maxBytes <= 0 || xml.IsEmpty || xml.Length > maxBytes)
            throw new InvalidDataException("Invalid invoice response size.");
        using var stream = new MemoryStream(xml.ToArray(), writable: false);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = maxBytes
        });
        var root = XDocument.Load(reader).Root;
        if (root?.Name != Ubl + "ApplicationResponse")
            throw new InvalidDataException("Expected UBL ApplicationResponse.");
        if (!Required(root, Cbc + "CustomizationID").StartsWith(Customization, StringComparison.Ordinal) ||
            Required(root, Cbc + "ProfileID") is not (Profile or "urn:peppol:bis:billing_with_response"))
            throw new InvalidDataException("Not a supported Peppol invoice response profile.");
        var responseId = Required(root, Cbc + "ID");
        var dateText = Required(root, Cbc + "IssueDate");
        if (!DateOnly.TryParseExact(dateText, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var date))
            throw new InvalidDataException("Invalid invoice response issue date.");
        var docResponse = Single(root.Elements(Cac + "DocumentResponse"));
        var response = Single(docResponse.Elements(Cac + "Response"));
        var code = Required(response, Cbc + "ResponseCode");
        if (!StatusCodes.Contains(code))
            throw new InvalidDataException("Unsupported invoice status code.");
        var invoiceId = Required(Single(docResponse.Elements(Cac + "DocumentReference")), Cbc + "ID");
        var clarifications = new List<string>();
        var details = new List<InvoiceResponseClarification>();
        foreach (var status in response.Elements(Cac + "Status"))
        {
            var reasonCodes = status.Elements(Cbc + "StatusReasonCode").ToArray();
            var reasons = status.Elements(Cbc + "StatusReason").ToArray();
            if (reasonCodes.Length > 1 || reasons.Length > 1)
                throw new InvalidDataException("Ambiguous status clarification.");
            if (reasonCodes.Length == 1 && string.IsNullOrWhiteSpace((string?)reasonCodes[0].Attribute("listID")))
                throw new InvalidDataException("Clarification code list is missing.");
            if (reasonCodes.Length == 1 && !PeppolInvoiceResponseCodes.IsValid((string?)reasonCodes[0].Attribute("listID"), reasonCodes[0].Value))
                throw new InvalidDataException("Clarification code is not in the pinned OpenPeppol list.");
            if (reasonCodes.Length == 1 && !string.IsNullOrWhiteSpace(reasonCodes[0].Value))
                clarifications.Add(reasonCodes[0].Value);
            if (reasons.Length == 1 && !string.IsNullOrWhiteSpace(reasons[0].Value))
                clarifications.Add(reasons[0].Value);
            var conditions = status.Elements(Cac + "Condition").Select(x => new InvoiceResponseCondition(Required(x, Cbc + "AttributeID"), Optional(x, Cbc + "Description"))).ToArray();
            details.Add(new InvoiceResponseClarification(reasonCodes.SingleOrDefault()?.Value,
                (string?)reasonCodes.SingleOrDefault()?.Attribute("listID"), reasons.SingleOrDefault()?.Value, conditions));
        }
        if (code is "UQ" or "RE" or "CA" && !details.Any(x => !string.IsNullOrWhiteSpace(x.Code)))
            throw new InvalidDataException("Invoice status requires a clarification code (PEPPOL-T111-R001).");
        if (details.Any(x => x.Code == "PPD" && (code != "PD" || string.IsNullOrWhiteSpace(x.Description))))
            throw new InvalidDataException("Partial payment requires status PD and a clarification reason.");
        InvoiceResponseParty Party(string name)
        {
            var party = Single(root.Elements(Cac + name));
            var endpoint = Single(party.Elements(Cbc + "EndpointID"));
            var legal = Single(party.Elements(Cac + "PartyLegalEntity"));
            var identification = ZeroOrOne(party.Elements(Cac + "PartyIdentification"));
            var id = identification is null ? null : Single(identification.Elements(Cbc + "ID"));
            var contact = ZeroOrOne(party.Elements(Cac + "Contact"));
            return new InvoiceResponseParty((string?)endpoint.Attribute("schemeID") ?? "", endpoint.Value, Required(legal, Cbc + "RegistrationName"))
            {
                Identifier = id?.Value,
                IdentifierScheme = (string?)id?.Attribute("schemeID"),
                ContactName = contact is null ? null : Optional(contact, Cbc + "Name"),
                ContactTelephone = contact is null ? null : Optional(contact, Cbc + "Telephone"),
                ContactEmail = contact is null ? null : Optional(contact, Cbc + "ElectronicMail")
            };
        }
        InvoiceReferencedParty? Related(string name)
        {
            var party = ZeroOrOne(docResponse.Elements(Cac + name));
            if (party is null)
                return null;
            var identification = ZeroOrOne(party.Elements(Cac + "PartyIdentification"));
            var id = identification is null ? null : Single(identification.Elements(Cbc + "ID"));
            var nameElement = ZeroOrOne(party.Elements(Cac + "PartyName"));
            return new InvoiceReferencedParty(id?.Value, (string?)id?.Attribute("schemeID"), nameElement is null ? null : Optional(nameElement, Cbc + "Name"));
        }
        var reference = Single(docResponse.Elements(Cac + "DocumentReference"));
        return new PeppolInvoiceResponse(responseId, date, invoiceId, code, clarifications.AsReadOnly())
        {
            IssueTime = Optional(root, Cbc + "IssueTime"),
            Note = Optional(root, Cbc + "Note"),
            Sender = Party("SenderParty"),
            Receiver = Party("ReceiverParty"),
            EffectiveDate = OptionalDate(response, Cbc + "EffectiveDate"),
            InvoiceIssueDate = OptionalDate(reference, Cbc + "IssueDate"),
            DocumentTypeCode = Required(reference, Cbc + "DocumentTypeCode"),
            StatusDetails = details.AsReadOnly(),
            IssuerParty = Related("IssuerParty"),
            RecipientParty = Related("RecipientParty"),
            ProfileId = Required(root, Cbc + "ProfileID")
        };
    }

    private static string Required(XElement parent, XName name)
    {
        var value = Single(parent.Elements(name)).Value;
        return string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl)
            ? throw new InvalidDataException("Missing or invalid invoice response field.") : value;
    }
    private static XElement Single(IEnumerable<XElement> nodes)
    {
        var values = nodes.Take(2).ToArray();
        return values.Length == 1 ? values[0] : throw new InvalidDataException("Missing or ambiguous invoice response element.");
    }
    private static XElement? ZeroOrOne(IEnumerable<XElement> nodes)
    {
        var values = nodes.Take(2).ToArray();
        return values.Length switch
        {
            0 => null,
            1 => values[0],
            _ => throw new InvalidDataException("Ambiguous invoice response element.")
        };
    }
    private static string? Optional(XElement parent, XName name) => ZeroOrOne(parent.Elements(name))?.Value;
    private static DateOnly? OptionalDate(XElement parent, XName name)
    {
        var text = Optional(parent, name);
        if (text is null)
            return null;
        return DateOnly.TryParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var date) ? date : throw new InvalidDataException("Invalid invoice response date.");
    }
}
