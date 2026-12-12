// Checks selected legally required B2B international reporting fields.
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Authenticated international B2B status and legal obligations for selected header fields.</summary>
public sealed record FrenchReportingLegalFieldsContext(bool? IsInternationalB2B, IReadOnlyDictionary<string, bool>? RequiredFields)
{
    /// <summary>Whether the listed 2026 occurrence obligations are exhaustive.</summary>
    public bool? Occurrences2026Complete { get; init; }
    /// <summary>Whether the listed 2027 occurrence obligations are exhaustive.</summary>
    public bool? Occurrences2027Complete { get; init; }
    /// <summary>Individually required occurrences. Indexes are zero-based within their parent.</summary>
    public IReadOnlyList<FrenchReportingLegalOccurrence>? RequiredOccurrences { get; init; }
}
/// <summary>One legally required field or group and its optional zero-based parent indexes.</summary>
public sealed record FrenchReportingLegalOccurrence(string Field, int? Index = null, int? SubIndex = null);
/// <summary>Facts indexed by invoice/transaction group order and bound to the exact report.</summary>
public sealed record FrenchReportingLegalFieldsEvidence(string InputSha256, IReadOnlyDictionary<int, FrenchReportingLegalFieldsContext> ByGroup);

public static partial class FrenchTransactionReporting15Validator
{
    private static readonly IReadOnlyDictionary<string, string[]> LegalHeaderPaths = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["TT-201"] = ["DueDate"], ["TT-33"] = ["Seller", "CompanyId"], ["TT-34"] = ["Seller", "TaxRegistrationId"],
        ["TT-36"] = ["Buyer", "CompanyId"], ["TT-38"] = ["Buyer", "TaxRegistrationId"],
        ["TT-41"] = ["Delivery", "Date"], ["TT-42"] = ["InvoicePeriod", "StartDate"], ["TT-43"] = ["InvoicePeriod", "EndDate"]
    };

    /// <summary>Checks selected G6.14 single-valued header fields against independently authenticated legal obligations.</summary>
    /// <remarks>Only the eight named fields are covered; notes, references, groups, exemptions and G6.15 require separate occurrence-specific evidence.</remarks>
    public static FrenchReporting15Result CheckLegalHeaderFields(byte[] xml, DateOnly controlDate, FrenchReportingLegalFieldsEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException();
            var snapshot = (byte[])xml.Clone();
            if (evidence is not null && (evidence.ByGroup is null || evidence.ByGroup.Count > 10000 ||
                !string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(snapshot)), StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException();
            var root = FrenchBoundedXml.Load(snapshot);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length != 1) throw new InvalidDataException();
            var groups = reports[0].Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
            if (groups.Length is 0 or > 10000) throw new InvalidDataException();
            if (evidence?.ByGroup.Keys.Any(i => i < 0 || i >= groups.Length || groups[i].Name != XName.Get("Invoice")) == true) complete = false;
            if (controlDate < new DateOnly(2026, 9, 1)) return new(true, []);
            for (var i = 0; i < groups.Length; i++)
            {
                if (groups[i].Name != XName.Get("Invoice")) continue;
                FrenchReportingLegalFieldsContext? context = null;
                evidence?.ByGroup.TryGetValue(i, out context);
                if (context?.RequiredFields is { } supplied && (supplied.Count > LegalHeaderPaths.Count || supplied.Keys.Any(k => !LegalHeaderPaths.ContainsKey(k)))) { complete = false; continue; }
                if (context?.IsInternationalB2B == false) continue;
                if (context?.IsInternationalB2B is null) { complete = false; continue; }
                foreach (var (field, path) in LegalHeaderPaths)
                {
                    if (context.RequiredFields is null || !context.RequiredFields.TryGetValue(field, out var required)) { complete = false; continue; }
                    if (!required) continue;
                    XElement? owner = groups[i];
                    for (var step = 0; step < path.Length; step++)
                    {
                        var values = owner?.Elements(path[step]).Take(2).ToArray() ?? [];
                        if (values.Length > 1 || (step == path.Length - 1 && values.Any(v => v.HasElements))) { complete = false; owner = null; break; }
                        if (values.Length == 0)
                        {
                            issues.Add(new Issue("france-reporting-1.5", "error", $"The legally required reporting field {field} is missing.", "FR-PPF-G6-14"));
                            owner = null;
                            break;
                        }
                        owner = values[0];
                    }
                    if (owner is not null && string.IsNullOrWhiteSpace(owner.Value))
                        issues.Add(new Issue("france-reporting-1.5", "error", $"The legally required reporting field {field} is empty.", "FR-PPF-G6-14"));
                    if (issues.Count >= 998) { complete = false; break; }
                }
                if (issues.Count >= 998) break;
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Legal field obligations are missing, ambiguous or do not match the report."));
        return new(complete, issues.AsReadOnly());
    }
}
