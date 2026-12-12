// Checks VAT-on-debits reporting using explicit business context.
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Authenticated facts about the aggregate transaction and seller VAT option.</summary>
public sealed record FrenchReportingVatOptionContext(bool? IsServiceOrMixed, bool? SellerOptedForDebits);
/// <summary>Facts indexed by zero-based invoice/transaction group order and bound to the exact report.</summary>
public sealed record FrenchReportingVatOptionEvidence(string InputSha256, IReadOnlyDictionary<int, FrenchReportingVatOptionContext> ByGroup);

public static partial class FrenchTransactionReporting15Validator
{
    /// <summary>Checks the G1.67 required tax-due-date field with supplied business context.</summary>
    public static FrenchReporting15Result CheckVatOption(byte[] xml, FrenchReportingVatOptionEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException();
            var snapshot = (byte[])xml.Clone();
            var hash = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
            if (evidence is not null && (evidence.ByGroup is null || evidence.ByGroup.Count > 10000 ||
                !string.Equals(evidence.InputSha256, hash, StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException();
            var root = FrenchBoundedXml.Load(snapshot);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length != 1) throw new InvalidDataException();
            var groups = reports[0].Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
            if (groups.Length is 0 or > 10000) throw new InvalidDataException();
            // Unused facts cannot establish applicability, but do not invalidate
            // separately bound facts for other transaction groups.
            if (evidence?.ByGroup.Keys.Any(key => key < 0 || key >= groups.Length || groups[key].Name != XName.Get("Transactions")) == true)
                complete = false;
            for (var index = 0; index < groups.Length; index++)
            {
                if (groups[index].Name != XName.Get("Transactions")) continue;
                var categories = groups[index].Elements("CategoryCode").Take(2).ToArray();
                if (categories.Length != 1 || categories[0].HasElements || string.IsNullOrWhiteSpace(categories[0].Value)) { complete = false; continue; }
                FrenchReportingVatOptionContext? context = null;
                evidence?.ByGroup.TryGetValue(index, out context);
                var isService = categories[0].Value == "TPS1" ? true : context?.IsServiceOrMixed;
                if (categories[0].Value == "TPS1" && context?.IsServiceOrMixed == false) { complete = false; continue; }
                if (isService == false || context?.SellerOptedForDebits == false) continue;
                if (isService is null || context?.SellerOptedForDebits is null) { complete = false; continue; }
                var due = groups[index].Elements("TaxDueDateTypeCode").Take(2).ToArray();
                if (due.Length > 1 || due.Any(e => e.HasElements)) { complete = false; continue; }
                if (due.Length == 0 || string.IsNullOrWhiteSpace(due[0].Value))
                    issues.Add(new Issue("france-reporting-1.5", "error", "This service transaction requires the VAT due-date option.", "FR-PPF-G1-67"));
                if (issues.Count >= 998) { complete = false; break; }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "VAT-on-debits context is missing, ambiguous or does not match the report."));
        return new(complete, issues.AsReadOnly());
    }
}
