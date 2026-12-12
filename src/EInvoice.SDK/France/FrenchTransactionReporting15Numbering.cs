// Checks invoice numbering facts for seller reporting.
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Authenticated mandate status, agent-specific numbering root, and legal numbering compliance.</summary>
public sealed record FrenchReportingNumberingContext(bool? IsMandated, string? AgentRoot, bool? StatutoryNumberingCompliant);
/// <summary>Numbering facts indexed by invoice/transaction group order and bound to the exact report.</summary>
public sealed record FrenchReportingNumberingEvidence(string InputSha256, IReadOnlyDictionary<int, FrenchReportingNumberingContext> ByGroup);

public static partial class FrenchTransactionReporting15Validator
{
    /// <summary>Checks G1.42 mandate-root and statutory numbering conditions from authenticated business evidence.</summary>
    /// <remarks>The caller authenticates the mandate, agent-specific root and legal compliance; the SDK cannot independently establish statutory numbering compliance from a single report.</remarks>
    public static FrenchReporting15Result CheckNumbering(byte[] xml, FrenchReportingNumberingEvidence? evidence)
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
            for (var i = 0; i < groups.Length; i++)
            {
                if (groups[i].Name != XName.Get("Invoice")) continue;
                FrenchReportingNumberingContext? context = null;
                evidence?.ByGroup.TryGetValue(i, out context);
                if (context?.StatutoryNumberingCompliant is null) complete = false;
                else if (context.StatutoryNumberingCompliant == false)
                    issues.Add(new Issue("france-reporting-1.5", "error", "Invoice numbering does not satisfy the statutory numbering conditions according to the supplied evidence.", "FR-PPF-G1-42"));
                if (context?.IsMandated is null) { complete = false; continue; }
                if (context.IsMandated == true)
                {
                    var ids = groups[i].Elements("ID").Take(2).ToArray();
                    if (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value) || string.IsNullOrWhiteSpace(context.AgentRoot)) { complete = false; continue; }
                    if (!ids[0].Value.StartsWith(context.AgentRoot, StringComparison.Ordinal))
                        issues.Add(new Issue("france-reporting-1.5", "error", "A mandated invoice number must start with the agent-specific numbering root.", "FR-PPF-G1-42"));
                }
                if (issues.Count >= 998) { complete = false; break; }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Invoice numbering evidence is missing, ambiguous or does not match the report."));
        return new(complete, issues.AsReadOnly());
    }
}
