// Checks the 1.5 e-reporting transmission fields after the caller extracts them.

using EInvoice.Validation;
using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace EInvoice.SDK.France;

/// <summary>Selected e-reporting transmission fields, identified by their French semantic IDs.</summary>
public sealed record FrenchReporting15Fields(string? TransmissionId, string? TransmissionType, string? OperationType,
    string? SenderScheme, string? SenderId, string? SenderRole);

/// <summary>Outcome of the named field checks only, not complete e-reporting validation.</summary>
public sealed record FrenchReporting15Result(bool Complete, IReadOnlyList<Issue> Issues);

/// <summary>Checks EREP-01 through EREP-04 using the transmission identifier context of EREP-00.</summary>
public static class FrenchReporting15Supplement
{
    private static readonly HashSet<string> GeneralTransmissionTypes = new(StringComparer.Ordinal) { "IN", "RE", "CO", "MO" };
    private static readonly HashSet<string> GeneralOperationTypes = new(StringComparer.Ordinal) { "IN", "CO", "MO" };
    private static readonly HashSet<string> PublicTransmissionTypes = new(StringComparer.Ordinal) { "IN", "RE" };
    private static readonly HashSet<string> Roles = new(StringComparer.Ordinal) { "BY", "DL", "SE", "AB", "SR", "WK", "PE", "PR", "II", "IV" };

    /// <summary>Checks G7.43 using the caller's independently established control date in Paris.</summary>
    public static FrenchReporting15Result CheckXmlTiming(byte[] xml, DateOnly controlDate)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException("Expected a reporting document.");
            var creationText = Text(Child(Child(Child(root, "ReportDocument"), "IssueDateTime"), "DateTimeString"));
            if (!DateTime.TryParseExact(creationText, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var creation))
                throw new InvalidDataException("Missing or invalid reporting creation timestamp.");
            var ends = new List<DateOnly>();
            foreach (var groupName in new[] { "TransactionsReport", "PaymentsReport" })
            {
                var group = Child(root, groupName);
                if (group is null) continue;
                var period = Child(group, "ReportPeriod");
                var startText = Text(Child(period, "StartDate"));
                var endText = Text(Child(period, "EndDate"));
                if (!DateOnly.TryParseExact(startText, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ||
                    !DateOnly.TryParseExact(endText, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end))
                    throw new InvalidDataException("Missing or invalid reporting period dates.");
                if (start.Year is < 2000 or > 2099 || end.Year is < 2000 or > 2099)
                    issues.Add(new Issue("france-reporting-1.5", "error", "Reporting period years must be between 2000 and 2099.", "FR-PPF-G1-36"));
                if (start > controlDate)
                    issues.Add(new Issue("france-reporting-1.5", "error", "The reporting period starts after the control date.", "FR-PPF-G6-24"));
                // G6.25 applies to both transaction and payment reporting periods.
                if (end <= start)
                    issues.Add(new Issue("france-reporting-1.5", "error", "The reporting period end must be after its start.", "FR-PPF-G6-25"));
                ends.Add(end);
            }
            if (ends.Count == 0) throw new InvalidDataException("No reporting period was supplied.");
            var created = DateOnly.FromDateTime(creation);
            if (created >= controlDate || ends.Any(end => end >= controlDate || end >= created))
                issues.Add(new Issue("france-reporting-1.5", "error", "Reporting creation and period-end dates do not precede the required dates.", "FR-PPF-G7-43"));
            return new(true, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            issues.Add(new Issue("france-reporting-1.5", "information", "Reporting dates could not be read unambiguously."));
            return new(false, issues.AsReadOnly());
        }
    }

    /// <summary>Extracts the named fields from a DGFiP flow 10 XML report and applies the focused checks.</summary>
    /// <remarks>This does not validate the report schema or the remaining e-reporting rules.</remarks>
    public static FrenchReporting15Result CheckXml(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException("Expected a DGFiP reporting document.");
            var document = Child(root, "ReportDocument");
            var sender = Child(document, "Sender");
            var senderId = Child(sender, "Id");
            var references = Child(document, "References");
            var reference = Child(references, "ReportId");
            if (references is not null && (reference is null || reference.Attribute("schemeId") is null))
                throw new InvalidDataException("The reporting reference is incomplete.");
            return Check(new(Text(Child(document, "Id")), Text(Child(document, "TypeCode")),
                (string?)reference?.Attribute("schemeId"), (string?)senderId?.Attribute("schemeId"), Text(senderId), Text(Child(sender, "RoleCode"))));
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-reporting-1.5", "error", "The reporting document could not be read unambiguously.")]);
        }
    }

    /// <summary>Checks allowed characters and spacing in current and previous transmission identifiers (G1.104).</summary>
    public static FrenchReporting15Result CheckTransmissionIdentifiers(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException("Expected a reporting document.");
            var document = Child(root, "ReportDocument") ?? throw new InvalidDataException("Missing reporting document.");
            var current = Child(document, "Id");
            var reference = Child(Child(document, "References"), "ReportId");
            var issues = new List<Issue>();
            foreach (var value in new[] { current, reference })
            {
                if (value is null) continue;
                var id = Text(value)!;
                if (id.Length == 0 || id[0] == ' ' || id[^1] == ' ' || id.Contains("  ", StringComparison.Ordinal) ||
                    id.Any(c => !(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or ' ' or '-' or '+' or '_' or '/')))
                    issues.Add(new Issue("france-reporting-1.5", "error", "The transmission identifier contains invalid characters or spacing.", "FR-PPF-G1-104"));
            }
            if (current is null) return new(false, [.. issues, new Issue("france-reporting-1.5", "information", "The transmission identifier is unavailable.")]);
            return new(true, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-reporting-1.5", "information", "Transmission identifiers could not be checked unambiguously.")]);
        }
    }

    private static XElement? Child(XElement? parent, XName name)
    {
        var matches = parent?.Elements(name).Take(2).ToArray() ?? [];
        if (matches.Length > 1) throw new InvalidDataException("Ambiguous reporting field.");
        return matches.SingleOrDefault();
    }

    private static string? Text(XElement? element)
    {
        if (element?.HasElements == true) throw new InvalidDataException("Mixed content in reporting field.");
        return (string?)element;
    }

    public static FrenchReporting15Result Check(FrenchReporting15Fields fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        if (string.IsNullOrWhiteSpace(fields.TransmissionId))
            return new(false, [new Issue("france-reporting-1.5", "error", "Transmission identifier is required to establish the reporting context.", "BR-FR-EREP-00")]);
        var publicPlatform = fields.TransmissionId.StartsWith("PAPPF_", StringComparison.Ordinal);
        var issues = new List<Issue>();
        void Add(string rule, string message) => issues.Add(new Issue("france-reporting-1.5", "error", message, rule));
        var idLength = 0;
        foreach (var _ in fields.TransmissionId.EnumerateRunes()) idLength++;
        if (publicPlatform && idLength > 50)
            Add("FR-PPF-G7-34", "A public-platform transmission identifier cannot exceed 50 characters.");
        if (!(publicPlatform ? PublicTransmissionTypes : GeneralTransmissionTypes).Contains(fields.TransmissionType ?? ""))
            Add("BR-FR-EREP-01", "Transmission type is not allowed in this reporting context.");
        // TG-2 is optional. When it exists, TT-6 is constrained by EREP-02.
        if (fields.OperationType is not null && (publicPlatform ? fields.OperationType != "IN" : !GeneralOperationTypes.Contains(fields.OperationType)))
            Add("BR-FR-EREP-02", "Operation type is not allowed in this reporting context.");
        var length = publicPlatform ? 4 : 9;
        if (fields.SenderScheme != (publicPlatform ? "0238" : "0002") || fields.SenderId is null ||
            fields.SenderId.Length != length || fields.SenderId.Any(c => c is < '0' or > '9'))
            Add("BR-FR-EREP-03", "Sender scheme or identifier is not valid for this reporting context.");
        if (fields.SenderScheme == "0238" ? fields.SenderRole != "WK" : !Roles.Contains(fields.SenderRole ?? ""))
            Add("BR-FR-EREP-04", "Sender role is not allowed for the selected scheme.");
        return new(true, issues.AsReadOnly());
    }
}
