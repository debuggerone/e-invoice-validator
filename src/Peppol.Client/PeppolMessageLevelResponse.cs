// Defines and handles Peppol message-level responses.

using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Peppol.Client;

public sealed record MessageLevelParty(string Scheme, string EndpointId);
public sealed record MessageLevelIssue(string Location, string Description, string ReasonCode)
{
    public string? ResponseCode
    {
        get; init;
    }
}
public sealed record PeppolMessageLevelResponse(string ResponseId, DateOnly IssueDate, MessageLevelParty Sender,
    MessageLevelParty Receiver, string OriginalEnvelopeId, string StatusCode, string? Description = null)
{
    public IReadOnlyList<MessageLevelIssue> Issues { get; init; } = Array.Empty<MessageLevelIssue>();
    public string? IssueTime
    {
        get; init;
    }
    public string? OriginalDocumentTypeCode
    {
        get; init;
    }
    public string? OriginalDocumentVersion
    {
        get; init;
    }
    private static readonly XNamespace Ubl = "urn:oasis:names:specification:ubl:schema:xsd:ApplicationResponse-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private const string Customization = "urn:fdc:peppol.eu:poacc:trns:mlr:3";
    private const string Profile = "urn:fdc:peppol.eu:poacc:bis:mlr:3";

    /// <summary>Writes a minimal T71 document. XSD, code-list and business-rule validation remain required.</summary>
    public byte[] Write()
    {
        Validate(this);
        XElement Party(string name, MessageLevelParty party) => new(Cac + name,
            new XElement(Cbc + "EndpointID", new XAttribute("schemeID", party.Scheme), party.EndpointId));
        var response = new XElement(Cac + "Response", new XElement(Cbc + "ResponseCode", StatusCode));
        if (Description is not null)
            response.Add(new XElement(Cbc + "Description", Description));
        var documentResponse = new XElement(Cac + "DocumentResponse", response,
            new XElement(Cac + "DocumentReference", new XElement(Cbc + "ID", OriginalEnvelopeId),
                OriginalDocumentTypeCode is null ? null : new XElement(Cbc + "DocumentTypeCode", OriginalDocumentTypeCode),
                OriginalDocumentVersion is null ? null : new XElement(Cbc + "VersionID", OriginalDocumentVersion)));
        foreach (var issue in Issues)
            documentResponse.Add(new XElement(Cac + "LineResponse",
                new XElement(Cac + "LineReference", new XElement(Cbc + "LineID", issue.Location)),
                new XElement(Cac + "Response", issue.ResponseCode is null ? null : new XElement(Cbc + "ResponseCode", issue.ResponseCode), new XElement(Cbc + "Description", issue.Description),
                    new XElement(Cac + "Status", new XElement(Cbc + "StatusReasonCode", issue.ReasonCode)))));
        var root = new XElement(Ubl + "ApplicationResponse", new XAttribute(XNamespace.Xmlns + "cbc", Cbc), new XAttribute(XNamespace.Xmlns + "cac", Cac),
            new XElement(Cbc + "CustomizationID", Customization), new XElement(Cbc + "ProfileID", Profile),
            new XElement(Cbc + "ID", ResponseId), new XElement(Cbc + "IssueDate", IssueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            IssueTime is null ? null : new XElement(Cbc + "IssueTime", IssueTime),
            Party("SenderParty", Sender), Party("ReceiverParty", Receiver), documentResponse);
        return Encoding.UTF8.GetBytes(new XDocument(root).ToString(SaveOptions.DisableFormatting));
    }

    /// <summary>Reads core fields of a T71 document, without claiming full BIS conformance.</summary>
    public static PeppolMessageLevelResponse Parse(ReadOnlyMemory<byte> xml, int maxBytes = 4 * 1024 * 1024)
    {
        if (maxBytes <= 0 || xml.IsEmpty || xml.Length > maxBytes)
            throw new InvalidDataException("Invalid message response size.");
        using var source = new MemoryStream(xml.ToArray(), writable: false);
        using var reader = XmlReader.Create(source, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = maxBytes
        });
        var root = XDocument.Load(reader).Root;
        if (root?.Name != Ubl + "ApplicationResponse" || Required(root, Cbc + "CustomizationID") != Customization || Required(root, Cbc + "ProfileID") != Profile)
            throw new InvalidDataException("Not a supported Peppol message response.");
        var id = Required(root, Cbc + "ID");
        if (!DateOnly.TryParseExact(Required(root, Cbc + "IssueDate"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            throw new InvalidDataException("Invalid message response date.");
        MessageLevelParty Party(string name)
        {
            var endpoint = Single(Single(root.Elements(Cac + name)).Elements(Cbc + "EndpointID"));
            return new MessageLevelParty((string?)endpoint.Attribute("schemeID") ?? "", endpoint.Value);
        }
        var documentResponse = Single(root.Elements(Cac + "DocumentResponse"));
        var response = Single(documentResponse.Elements(Cac + "Response"));
        var code = Required(response, Cbc + "ResponseCode");
        var descriptions = response.Elements(Cbc + "Description").ToArray();
        if (descriptions.Length > 1)
            throw new InvalidDataException("Ambiguous message response description.");
        var issues = new List<MessageLevelIssue>();
        foreach (var line in documentResponse.Elements(Cac + "LineResponse"))
        {
            var lineReference = Single(line.Elements(Cac + "LineReference"));
            var lineResponse = Single(line.Elements(Cac + "Response"));
            var status = Single(lineResponse.Elements(Cac + "Status"));
            issues.Add(new MessageLevelIssue(Required(lineReference, Cbc + "LineID"), Required(lineResponse, Cbc + "Description"),
                Required(status, Cbc + "StatusReasonCode"))
            {
                ResponseCode = Optional(lineResponse, Cbc + "ResponseCode")
            });
        }
        var reference = Single(documentResponse.Elements(Cac + "DocumentReference"));
        var result = new PeppolMessageLevelResponse(id, date, Party("SenderParty"), Party("ReceiverParty"),
            Required(reference, Cbc + "ID"), code,
            descriptions.Length == 0 ? null : descriptions[0].Value)
        {
            Issues = issues.AsReadOnly(),
            IssueTime = Optional(root, Cbc + "IssueTime"),
            OriginalDocumentTypeCode = Optional(reference, Cbc + "DocumentTypeCode"),
            OriginalDocumentVersion = Optional(reference, Cbc + "VersionID")
        };
        try
        {
            Validate(result);
        }
        catch (ArgumentException ex) { throw new InvalidDataException("Invalid message response fields.", ex); }
        return result;
    }

    private static void Validate(PeppolMessageLevelResponse value)
    {
        RequiredValue(value.ResponseId);
        RequiredValue(value.OriginalEnvelopeId);
        ArgumentNullException.ThrowIfNull(value.Sender);
        ArgumentNullException.ThrowIfNull(value.Receiver);
        RequiredValue(value.Sender.Scheme);
        RequiredValue(value.Sender.EndpointId);
        RequiredValue(value.Receiver.Scheme);
        RequiredValue(value.Receiver.EndpointId);
        if (value.IssueDate == default || value.StatusCode is not ("AB" or "AP" or "RE"))
            throw new ArgumentException("Invalid message response status, date or description.");
        if (value.Description is not null)
            RequiredValue(value.Description);
        if (value.IssueTime is not null)
        {
            RequiredValue(value.IssueTime);
            try
            {
                _ = XmlConvert.ToDateTime(value.IssueTime, XmlDateTimeSerializationMode.RoundtripKind);
            }
            catch (FormatException) { throw new ArgumentException("Invalid response time."); }
        }
        if (value.OriginalDocumentTypeCode is not null)
            RequiredValue(value.OriginalDocumentTypeCode);
        if (value.OriginalDocumentVersion is not null)
            RequiredValue(value.OriginalDocumentVersion);
        ArgumentNullException.ThrowIfNull(value.Issues);
        if (value.Issues.Count > 10000)
            throw new ArgumentException("Too many message response issues.");
        foreach (var issue in value.Issues)
        {
            if (issue is null)
                throw new ArgumentException("Invalid message response issue.");
            RequiredValue(issue.Location);
            RequiredValue(issue.Description);
            if (issue.ResponseCode is not null)
                RequiredValue(issue.ResponseCode);
            if (issue.ReasonCode is not ("BV" or "BW" or "SV"))
                throw new ArgumentException("Unsupported message response reason code.");
        }
    }
    private static void RequiredValue(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 4096 || value.Any(c => char.IsControl(c) && c is not '\n' and not '\r' and not '\t'))
            throw new ArgumentException("Invalid message response field.");
    }
    private static string Required(XElement parent, XName name) => Single(parent.Elements(name)).Value;
    private static string? Optional(XElement parent, XName name)
    {
        var nodes = parent.Elements(name).Take(2).ToArray();
        return nodes.Length switch
        {
            0 => null,
            1 => nodes[0].Value,
            _ => throw new InvalidDataException("Ambiguous message response field.")
        };
    }
    private static XElement Single(IEnumerable<XElement> nodes)
    {
        var values = nodes.Take(2).ToArray();
        return values.Length == 1 ? values[0] : throw new InvalidDataException("Missing or ambiguous message response element.");
    }
}
