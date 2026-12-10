// Writes Peppol invoice response documents.

using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Peppol.Client;

public sealed record InvoiceResponseParty(string EndpointScheme, string EndpointId, string Name)
{
    public string? Identifier
    {
        get; init;
    }
    public string? IdentifierScheme
    {
        get; init;
    }
    public string? ContactName
    {
        get; init;
    }
    public string? ContactTelephone
    {
        get; init;
    }
    public string? ContactEmail
    {
        get; init;
    }
}
public sealed record InvoiceResponseCondition(string AttributeId, string? Description = null);
public sealed record InvoiceResponseClarification(string? Code, string? ListId, string? Description,
    IReadOnlyList<InvoiceResponseCondition> Conditions);
public sealed record InvoiceReferencedParty(string? Identifier, string? IdentifierScheme, string? Name);
public sealed record InvoiceResponseDraft(string ResponseId, DateOnly IssueDate, InvoiceResponseParty Sender,
    InvoiceResponseParty Receiver, string InvoiceId, string StatusCode, string? Clarification = null)
{
    public string? IssueTime
    {
        get; init;
    }
    public string? Note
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
    public IReadOnlyList<InvoiceResponseClarification> Clarifications { get; init; } = Array.Empty<InvoiceResponseClarification>();
    public InvoiceReferencedParty? IssuerParty
    {
        get; init;
    }
    public InvoiceReferencedParty? RecipientParty
    {
        get; init;
    }
    public string ProfileId { get; init; } = "urn:fdc:peppol.eu:poacc:bis:invoice_response:3";
}

/// <summary>
/// Writes a minimal UBL T111 invoice response. It checks core mandatory fields,
/// status and clarification, but does not replace official XSD/Schematron or
/// code-list validation before transmission.
/// </summary>
public static class PeppolInvoiceResponseWriter
{
    private static readonly XNamespace Ubl = "urn:oasis:names:specification:ubl:schema:xsd:ApplicationResponse-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly HashSet<string> Codes = new(StringComparer.Ordinal) { "AB", "AP", "RE", "IP", "UQ", "CA", "PD" };

    public static byte[] Write(InvoiceResponseDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        Required(draft.ResponseId, nameof(draft.ResponseId));
        Required(draft.InvoiceId, nameof(draft.InvoiceId));
        Required(draft.DocumentTypeCode, nameof(draft.DocumentTypeCode));
        ArgumentNullException.ThrowIfNull(draft.Sender);
        ArgumentNullException.ThrowIfNull(draft.Receiver);
        Required(draft.Sender.EndpointScheme, "Sender.EndpointScheme");
        Required(draft.Sender.EndpointId, "Sender.EndpointId");
        Required(draft.Sender.Name, "Sender.Name");
        Required(draft.Receiver.EndpointScheme, "Receiver.EndpointScheme");
        Required(draft.Receiver.EndpointId, "Receiver.EndpointId");
        Required(draft.Receiver.Name, "Receiver.Name");
        if (draft.IssueDate == default || !Codes.Contains(draft.StatusCode))
            throw new ArgumentException("Invalid response date or status.", nameof(draft));
        if (draft.ProfileId is not ("urn:fdc:peppol.eu:poacc:bis:invoice_response:3" or "urn:peppol:bis:billing_with_response"))
            throw new ArgumentException("Unsupported invoice response process.", nameof(draft));
        ArgumentNullException.ThrowIfNull(draft.Clarifications);
        if (draft.StatusCode is "UQ" or "RE" or "CA" && !draft.Clarifications.Any(x => !string.IsNullOrWhiteSpace(x?.Code)))
            throw new ArgumentException("This invoice status requires a clarification code (PEPPOL-T111-R001).", nameof(draft));
        if (draft.Clarification is not null)
            Required(draft.Clarification, nameof(draft.Clarification));
        XElement Party(string name, InvoiceResponseParty party) => new(Cac + name,
            new XElement(Cbc + "EndpointID", new XAttribute("schemeID", party.EndpointScheme), party.EndpointId),
            party.Identifier is null ? null : new XElement(Cac + "PartyIdentification", new XElement(Cbc + "ID",
                party.IdentifierScheme is null ? null : new XAttribute("schemeID", party.IdentifierScheme), party.Identifier)),
            new XElement(Cac + "PartyLegalEntity", new XElement(Cbc + "RegistrationName", party.Name)),
            party.ContactName is null && party.ContactTelephone is null && party.ContactEmail is null ? null :
                new XElement(Cac + "Contact", OptionalElement("Name", party.ContactName), OptionalElement("Telephone", party.ContactTelephone), OptionalElement("ElectronicMail", party.ContactEmail)));
        var response = new XElement(Cac + "Response", new XElement(Cbc + "ResponseCode", draft.StatusCode));
        if (draft.EffectiveDate is not null)
            response.Add(new XElement(Cbc + "EffectiveDate", draft.EffectiveDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        if (draft.Clarification is not null)
            response.Add(new XElement(Cac + "Status", new XElement(Cbc + "StatusReason", draft.Clarification)));
        foreach (var clarification in draft.Clarifications)
        {
            ArgumentNullException.ThrowIfNull(clarification);
            if (clarification.Code is not null && string.IsNullOrWhiteSpace(clarification.ListId))
                throw new ArgumentException("Clarification code requires a list identifier.");
            if (clarification.Code is not null && !PeppolInvoiceResponseCodes.IsValid(clarification.ListId, clarification.Code))
                throw new ArgumentException("Clarification code is not in the pinned OpenPeppol list.");
            if (clarification.Code == "PPD" && (string.IsNullOrWhiteSpace(clarification.Description) || draft.StatusCode != "PD"))
                throw new ArgumentException("Partial payment requires status PD and a clarification reason.");
            if (string.IsNullOrWhiteSpace(clarification.Code) && string.IsNullOrWhiteSpace(clarification.Description))
                throw new ArgumentException("Clarification requires a code or description.");
            ArgumentNullException.ThrowIfNull(clarification.Conditions);
            var status = new XElement(Cac + "Status", clarification.Code is null ? null : new XElement(Cbc + "StatusReasonCode", new XAttribute("listID", clarification.ListId!), clarification.Code),
                OptionalElement("StatusReason", clarification.Description));
            foreach (var condition in clarification.Conditions)
            {
                ArgumentNullException.ThrowIfNull(condition);
                Required(condition.AttributeId, "Condition.AttributeId");
                status.Add(new XElement(Cac + "Condition", new XElement(Cbc + "AttributeID", condition.AttributeId), OptionalElement("Description", condition.Description)));
            }
            response.Add(status);
        }
        XElement? ReferencedParty(string name, InvoiceReferencedParty? party) => party is null ? null : new XElement(Cac + name,
            party.Identifier is null ? null : new XElement(Cac + "PartyIdentification", new XElement(Cbc + "ID", party.IdentifierScheme is null ? null : new XAttribute("schemeID", party.IdentifierScheme), party.Identifier)),
            party.Name is null ? null : new XElement(Cac + "PartyName", new XElement(Cbc + "Name", party.Name)));
        var root = new XElement(Ubl + "ApplicationResponse", new XAttribute(XNamespace.Xmlns + "cbc", Cbc), new XAttribute(XNamespace.Xmlns + "cac", Cac),
            new XElement(Cbc + "CustomizationID", "urn:fdc:peppol.eu:poacc:trns:invoice_response:3"),
            new XElement(Cbc + "ProfileID", draft.ProfileId),
            new XElement(Cbc + "ID", draft.ResponseId), new XElement(Cbc + "IssueDate", draft.IssueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            OptionalElement("IssueTime", draft.IssueTime), OptionalElement("Note", draft.Note),
            Party("SenderParty", draft.Sender), Party("ReceiverParty", draft.Receiver),
            new XElement(Cac + "DocumentResponse", response, new XElement(Cac + "DocumentReference", new XElement(Cbc + "ID", draft.InvoiceId),
                draft.InvoiceIssueDate is null ? null : new XElement(Cbc + "IssueDate", draft.InvoiceIssueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                OptionalElement("DocumentTypeCode", draft.DocumentTypeCode)), ReferencedParty("IssuerParty", draft.IssuerParty), ReferencedParty("RecipientParty", draft.RecipientParty)));
        return Encoding.UTF8.GetBytes(new XDocument(root).ToString(SaveOptions.DisableFormatting));
    }

    private static XElement? OptionalElement(string name, string? value)
    {
        if (value is null)
            return null;
        Required(value, name);
        return new XElement(Cbc + name, value);
    }

    private static void Required(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 4096 || value.Any(c => char.IsControl(c) && c is not '\n' and not '\r' and not '\t'))
            throw new ArgumentException("Invalid invoice response field.", name);
    }
}
