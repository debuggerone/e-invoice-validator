// Checks occurrence-specific legal obligations in international B2B reporting.
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

public static partial class FrenchTransactionReporting15Validator
{
    private static readonly HashSet<string> Legal2026Occurrences = ["TT-26", "TT-27", "TT-30", "TG-16", "TG-17", "TG-18", "TT-58", "TT-59"];
    private static readonly HashSet<string> Legal2027Occurrences = ["TT-31", "TG-20", "TG-21", "TG-24", "TT-61", "TT-61-0", "TT-61-1"];

    /// <summary>Checks individually identified G6.14/G6.15 field and group obligations.</summary>
    /// <remarks>The caller authenticates the obligations, identifies their parent occurrence and attests whether each applicable year's list is exhaustive.</remarks>
    public static FrenchReporting15Result CheckLegalOccurrences(byte[] xml, DateOnly controlDate, FrenchReportingLegalFieldsEvidence? evidence)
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
            if (groups.Length is 0 or > 10000 || evidence?.ByGroup.Keys.Any(i => i < 0 || i >= groups.Length || groups[i].Name != XName.Get("Invoice")) == true) throw new InvalidDataException();
            if (controlDate < new DateOnly(2026, 9, 1)) return new(true, []);
            var examined = 0;
            for (var i = 0; i < groups.Length; i++)
            {
                if (groups[i].Name != XName.Get("Invoice")) continue;
                FrenchReportingLegalFieldsContext? context = null;
                evidence?.ByGroup.TryGetValue(i, out context);
                if (context?.IsInternationalB2B == false) continue;
                if (context?.IsInternationalB2B is null) { complete = false; continue; }
                if (context.Occurrences2026Complete != true || (controlDate >= new DateOnly(2027, 9, 1) && context.Occurrences2027Complete != true)) complete = false;
                var occurrences = context.RequiredOccurrences;
                if (occurrences is null) { complete = false; continue; }
                if (occurrences.Count > 10000 || occurrences.Any(o => o is null) || occurrences.Distinct().Count() != occurrences.Count) { complete = false; continue; }
                foreach (var item in occurrences)
                {
                    if (issues.Count >= 998) throw new InvalidDataException();
                    if (item.Field is null || (!Legal2026Occurrences.Contains(item.Field) && !Legal2027Occurrences.Contains(item.Field))) { complete = false; continue; }
                    if (Legal2027Occurrences.Contains(item.Field) && controlDate < new DateOnly(2027, 9, 1)) continue;
                    var requiresIndex = item.Field is not ("TG-16" or "TG-17" or "TG-18");
                    var requiresSubIndex = item.Field is "TT-61" or "TT-61-0" or "TT-61-1";
                    if ((requiresIndex && (item.Index is null or < 0 or > 9999)) || (!requiresIndex && item.Index is not null) ||
                        (requiresSubIndex && (item.SubIndex is null or < 0 or > 9999)) || (!requiresSubIndex && item.SubIndex is not null)) { complete = false; continue; }
                    examined += 1 + (item.Index ?? 0) + (item.SubIndex ?? 0);
                    if (examined > 100000) throw new InvalidDataException();
                    var rule = Legal2026Occurrences.Contains(item.Field) ? "FR-PPF-G6-14" : "FR-PPF-G6-15";
                    var outcome = FindOccurrence(groups[i], item);
                    if (outcome is null) complete = false;
                    else if (outcome == false) issues.Add(new Issue("france-reporting-1.5", "error", $"The legally required reporting occurrence {item.Field} is missing or empty.", rule));
                }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Legal occurrence obligations are incomplete, ambiguous or do not match the report."));
        return new(complete, issues.AsReadOnly());
    }

    private static bool? FindOccurrence(XElement invoice, FrenchReportingLegalOccurrence item)
    {
        XElement? node = invoice;
        bool ambiguous = false;
        XElement? One(XElement? parent, string name)
        {
            if (parent is null) return null;
            var nodes = parent.Elements(name).Take(2).ToArray();
            if (nodes.Length > 1) { ambiguous = true; return null; }
            return nodes.SingleOrDefault();
        }
        XElement? At(XElement? parent, string name, int index)
        {
            if (parent is null) return null;
            return parent.Elements(name).Skip(index).FirstOrDefault();
        }
        switch (item.Field)
        {
            case "TG-16": node = One(invoice, "SellerTaxRepresentative"); break;
            case "TG-17": node = One(invoice, "Delivery"); break;
            case "TG-18": node = One(invoice, "InvoicePeriod"); break;
            case "TT-26": case "TT-27":
                node = One(At(invoice, "IncludedNote", item.Index!.Value), item.Field == "TT-26" ? "Subject" : "Content"); break;
            case "TT-30": case "TT-31":
                node = One(At(invoice, "ReferencedDocument", item.Index!.Value), item.Field == "TT-30" ? "ID" : "IssueDate"); break;
            case "TT-58": case "TT-59":
                node = One(One(At(invoice, "TaxSubTotal", item.Index!.Value), "TaxCategory"), item.Field == "TT-58" ? "TaxExemptionReason" : "TaxExemptionReasonCode"); break;
            case "TG-20": case "TG-21":
                var adjustments = invoice.Elements("AllowanceCharge").Take(10001).ToArray();
                if (adjustments.Length > 10000 || adjustments.Any(a => (string?)a.Attribute("ChargeIndicator") is not ("true" or "false" or "0" or "1"))) return null;
                node = adjustments.Where(a => item.Field == "TG-21" ? (string?)a.Attribute("ChargeIndicator") is "true" or "1" : (string?)a.Attribute("ChargeIndicator") is "false" or "0").Skip(item.Index!.Value).FirstOrDefault(); break;
            case "TG-24": node = At(invoice, "Line", item.Index!.Value); break;
            case "TT-61": case "TT-61-0": case "TT-61-1":
                node = At(At(invoice, "Line", item.Index!.Value), "Note", item.SubIndex!.Value);
                if (item.Field != "TT-61") node = One(node, item.Field == "TT-61-0" ? "Code" : "Comment");
                break;
        }
        if (ambiguous) return null;
        if (node is null) return false;
        if (item.Field.StartsWith("TG-", StringComparison.Ordinal) || item.Field == "TT-61") return true;
        if (node.HasElements) return null;
        return !string.IsNullOrWhiteSpace(node.Value);
    }
}
