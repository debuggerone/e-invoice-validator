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
            var complete = true;
            var creationValid = false;
            var creation = default(DateTime);
            try
            {
                var creationText = Text(Child(Child(Child(root, "ReportDocument"), "IssueDateTime"), "DateTimeString"));
                creationValid = DateTime.TryParseExact(creationText, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out creation);
                if (!creationValid)
                    issues.Add(new Issue("france-reporting-1.5", "error", "The reporting creation timestamp has an invalid format or calendar value.", "FR-PPF-G7-53"));
            }
            catch (InvalidDataException) { complete = false; }
            if (!creationValid) complete = false;
            var ends = new List<DateOnly>();
            var hasPeriod = false;
            foreach (var groupName in new[] { "TransactionsReport", "PaymentsReport" })
            {
                XElement? group;
                XElement? period;
                try
                {
                    group = Child(root, groupName);
                    if (group is null) continue;
                    hasPeriod = true;
                    period = Child(group, "ReportPeriod");
                }
                catch (InvalidDataException) { complete = false; continue; }
                DateOnly? ReadDate(string name)
                {
                    try
                    {
                        var text = Text(Child(period, name));
                        if (DateOnly.TryParseExact(text, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) return parsed;
                        issues.Add(new Issue("france-reporting-1.5", "error", "A reporting period date is missing or invalid.", "FR-PPF-G1-09"));
                    }
                    catch (InvalidDataException) { }
                    complete = false;
                    return null;
                }
                var start = ReadDate("StartDate");
                var end = ReadDate("EndDate");
                if ((start is DateOnly s && s.Year is < 2000 or > 2099) || (end is DateOnly e && e.Year is < 2000 or > 2099))
                    issues.Add(new Issue("france-reporting-1.5", "error", "Reporting period years must be between 2000 and 2099.", "FR-PPF-G1-36"));
                if (start is DateOnly startDate && startDate > controlDate)
                    issues.Add(new Issue("france-reporting-1.5", "error", "The reporting period starts after the control date.", "FR-PPF-G6-24"));
                if (start is DateOnly periodStart && end is DateOnly periodEnd && periodEnd <= periodStart)
                    issues.Add(new Issue("france-reporting-1.5", "error", "The reporting period end must be after its start.", "FR-PPF-G6-25"));
                if (end is DateOnly endDate) ends.Add(endDate);
            }
            if (!hasPeriod) complete = false;
            if (ends.Any(end => end >= controlDate) || (creationValid &&
                (DateOnly.FromDateTime(creation) >= controlDate || ends.Any(end => end >= DateOnly.FromDateTime(creation)))))
                issues.Add(new Issue("france-reporting-1.5", "error", "Reporting creation and period-end dates do not precede the required dates.", "FR-PPF-G7-43"));
            if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Some reporting timing checks could not be completed."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            issues.Add(new Issue("france-reporting-1.5", "information", "Reporting dates could not be read unambiguously."));
            return new(false, issues.AsReadOnly());
        }
    }

    /// <summary>Extracts the named fields from a DGFiP flow 10 XML report and applies the focused checks.</summary>
    /// <remarks>This does not validate the report schema or the remaining e-reporting rules.</remarks>
    public static FrenchReporting15Result CheckXml(byte[] xml) => CheckXml(xml, null);

    /// <summary>Checks transmission fields with an independently authenticated exchange context.</summary>
    public static FrenchReporting15Result CheckXml(byte[] xml, FrenchReportingPublicPlatformEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            if (evidence is not null && !string.Equals(evidence.InputSha256, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException("Expected a DGFiP reporting document.");
            var document = Child(root, "ReportDocument");
            var sender = Child(document, "Sender");
            var senderId = Child(sender, "Id");
            var references = Child(document, "References");
            var reference = Child(references, "ReportId");
            if (references is not null && (reference is null || reference.Attribute("schemeId") is null))
                throw new InvalidDataException("The reporting reference is incomplete.");
            var result = Check(new(Text(Child(document, "Id")), Text(Child(document, "TypeCode")),
                (string?)reference?.Attribute("schemeId"), (string?)senderId?.Attribute("schemeId"), Text(senderId), Text(Child(sender, "RoleCode"))), evidence?.SentToPublicPlatform);
            if (!(evidence?.SentToPublicPlatform ?? (Text(Child(document, "Id"))?.StartsWith("PAPPF_", StringComparison.Ordinal) == true))) return result;
            var issuerRole = Text(Child(Child(document, "Issuer"), "RoleCode"));
            if (issuerRole is "BY" or "SE") return result;
            return new(result.Complete, result.Issues.Concat([new Issue("france-reporting-1.5", "error", "The public-platform declarant role must be BY or SE.", "FR-PPF-G7-52")]).ToArray());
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
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException("Expected a reporting document.");
            var document = Child(root, "ReportDocument") ?? throw new InvalidDataException("Missing reporting document.");
            void CheckIdentifier(Func<XElement?> find, bool required)
            {
                try
                {
                    var value = find();
                    if (value is null) { if (required) complete = false; return; }
                    var id = Text(value)!;
                    if (id.Length == 0 || id[0] == ' ' || id[^1] == ' ' || id.Contains("  ", StringComparison.Ordinal) ||
                        id.Any(c => !(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or ' ' or '-' or '+' or '_' or '/')))
                        issues.Add(new Issue("france-reporting-1.5", "error", "The transmission identifier contains invalid characters or spacing.", "FR-PPF-G1-104"));
                }
                catch (InvalidDataException) { complete = false; }
            }
            CheckIdentifier(() => Child(document, "Id"), true);
            CheckIdentifier(() => Child(Child(document, "References"), "ReportId"), false);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Transmission identifiers could not be checked unambiguously."));
        return new(complete, issues.AsReadOnly());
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

    public static FrenchReporting15Result Check(FrenchReporting15Fields fields) => Check(fields, null);

    private static FrenchReporting15Result Check(FrenchReporting15Fields fields, bool? publicPlatformContext)
    {
        ArgumentNullException.ThrowIfNull(fields);
        if (string.IsNullOrWhiteSpace(fields.TransmissionId))
            return new(false, [new Issue("france-reporting-1.5", "error", "Transmission identifier is required to establish the reporting context.", "BR-FR-EREP-00")]);
        var publicPlatform = publicPlatformContext ?? fields.TransmissionId.StartsWith("PAPPF_", StringComparison.Ordinal);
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
