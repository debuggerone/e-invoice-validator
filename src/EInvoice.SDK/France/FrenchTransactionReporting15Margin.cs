// Checks reported margin-scheme amounts against independently established facts.
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Expected taxable margin for a rate, expressed in the report currency after the applicable rounding.</summary>
public sealed record FrenchReportingMarginRate(string Rate, string TaxableMargin);

/// <summary>Expected aggregate taxable margin and rate breakdown established outside the report.</summary>
public sealed record FrenchReportingMarginGroup(string CurrencyCode, string TotalTaxableMargin, IReadOnlyList<FrenchReportingMarginRate> Rates);

/// <summary>Caller-authenticated facts indexed by transaction-group position and bound to the exact report.</summary>
public sealed record FrenchReportingMarginEvidence(string InputSha256, IReadOnlyDictionary<int, FrenchReportingMarginGroup> ByGroup);

public static partial class FrenchTransactionReporting15Validator
{
    /// <summary>Checks G1.57 against independently established, already-rounded margin amounts.</summary>
    /// <remarks>The hash binds the facts to the report; the caller must authenticate the economics, rate assignments, currency and rounding.</remarks>
    public static FrenchReporting15Result CheckMargin(byte[] xml, FrenchReportingMarginEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException();
            var snapshot = (byte[])xml.Clone();
            var root = FrenchBoundedXml.Load(snapshot);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length != 1) throw new InvalidDataException();
            var groups = reports[0].Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
            if (groups.Length is 0 or > 10000) throw new InvalidDataException();
            var bound = evidence is not null && evidence.ByGroup is not null && evidence.ByGroup.Count <= 10000 &&
                string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(snapshot)), StringComparison.OrdinalIgnoreCase);
            if (evidence is not null && !bound) complete = false;
            var used = new HashSet<int>();
            var examined = 0;
            void Error(string message)
            {
                if (issues.Count < 998) issues.Add(new Issue("france-reporting-1.5", "error", message, "FR-PPF-G1-57"));
                else complete = false;
            }
            for (var i = 0; i < groups.Length; i++)
            {
                if (groups[i].Name != XName.Get("Transactions")) continue;
                var categories = groups[i].Elements("CategoryCode").Take(2).ToArray();
                if (categories.Length != 1 || categories[0].HasElements || string.IsNullOrWhiteSpace(categories[0].Value)) { complete = false; continue; }
                if (categories[0].Value != "TMA1") continue;
                FrenchReportingMarginGroup? facts = null;
                if (bound && evidence!.ByGroup!.TryGetValue(i, out facts)) used.Add(i);
                if (facts is null || facts.Rates is null || facts.Rates.Count > 10000) { complete = false; continue; }
                var currencies = groups[i].Elements("TransactionsCurrency").Take(2).ToArray();
                if (currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value) ||
                    !string.Equals(currencies[0].Value, facts.CurrencyCode, StringComparison.Ordinal)) { complete = false; continue; }
                var totals = groups[i].Elements("TaxExclusiveAmount").Take(2).ToArray();
                if (totals.Length != 1 || totals[0].HasElements || !TryNumeric(totals[0].Value, 2, out var total) ||
                    facts.TotalTaxableMargin is null || !TryNumeric(facts.TotalTaxableMargin, 2, out var expectedTotal)) complete = false;
                else if (total != expectedTotal) Error("The aggregate taxable amount differs from the authenticated margin total.");

                var byRate = new Dictionary<decimal, decimal>();
                var ambiguousRates = new HashSet<decimal>();
                foreach (var item in facts.Rates)
                {
                    if (++examined > 10000) { complete = false; break; }
                    if (item is null || item.Rate is null || item.TaxableMargin is null ||
                        !TryNumeric(item.Rate, 6, out var rate) || rate < 0 || !TryNumeric(item.TaxableMargin, 2, out var expected))
                    { complete = false; continue; }
                    if (!byRate.TryAdd(rate, expected)) ambiguousRates.Add(rate);
                }
                if (ambiguousRates.Count != 0) complete = false;
                var seenRates = new HashSet<decimal>();
                var subtotalRates = new Dictionary<decimal, List<XElement>>();
                foreach (var subtotal in groups[i].Elements("TaxSubtotal").Take(10001))
                {
                    if (++examined > 10000) { complete = false; break; }
                    var rates = subtotal.Elements("TaxPercent").Take(2).ToArray();
                    if (rates.Length != 1 || rates[0].HasElements || !TryNumeric(rates[0].Value, 6, out var rate) || rate < 0)
                    { complete = false; continue; }
                    if (!subtotalRates.TryGetValue(rate, out var matches)) subtotalRates.Add(rate, matches = []);
                    matches.Add(subtotal);
                }
                if (subtotalRates.Count == 0) complete = false;
                foreach (var (rate, subtotals) in subtotalRates)
                {
                    if (subtotals.Count != 1 || ambiguousRates.Contains(rate) || !byRate.TryGetValue(rate, out var expected))
                    { complete = false; continue; }
                    seenRates.Add(rate);
                    var amounts = subtotals[0].Elements("TaxableAmount").Take(2).ToArray();
                    if (amounts.Length != 1 || amounts[0].HasElements || !TryNumeric(amounts[0].Value, 2, out var amount)) complete = false;
                    else if (amount != expected) Error("A taxable amount differs from the authenticated margin for its VAT rate.");
                }
                if (byRate.Keys.Any(rate => !seenRates.Contains(rate))) complete = false;
                if (issues.Count >= 998) { complete = false; break; }
            }
            if (bound && evidence!.ByGroup!.Keys.Any(i => !used.Contains(i))) complete = false;
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Margin facts, rates or amounts are missing, ambiguous or not bound to the report.", "FR-PPF-G1-57"));
        return new(complete, issues.AsReadOnly());
    }
}
