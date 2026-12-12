// Checks the 1.4 delivery/completion-date condition using authenticated invoice facts.
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Whether the delivery/completion date is known and different, and whether the invoice is periodic or summary.</summary>
public sealed record FrenchReporting14DeliveryTimingContext(bool? DeliveryDateKnownAndDifferent, bool? IsPeriodicOrSummary);
/// <summary>Facts indexed by invoice/transaction group and bound to the exact report.</summary>
public sealed record FrenchReporting14DeliveryTimingEvidence(string InputSha256, IReadOnlyDictionary<int, FrenchReporting14DeliveryTimingContext> ByGroup);

internal static class FrenchReporting14DeliveryTimingCheck
{
    internal static FrenchReporting15Result Check(byte[] xml, string hash, XmlInputLimits limits, FrenchReporting14DeliveryTimingEvidence? evidence)
    {
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            var bound = evidence?.ByGroup is { Count: <= 10000 } && string.Equals(evidence.InputSha256, hash, StringComparison.OrdinalIgnoreCase);
            if (evidence is not null && !bound) complete = false;
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length == 0)
            {
                if (evidence is not null) complete = false;
            }
            else
            {
                if (reports.Length != 1) throw new InvalidDataException();
                var groups = reports[0].Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
                if (groups.Length is 0 or > 10000) throw new InvalidDataException();
                if (bound && evidence!.ByGroup.Keys.Any(i => i < 0 || i >= groups.Length || groups[i].Name != XName.Get("Invoice"))) complete = false;
                for (var index = 0; index < groups.Length; index++)
                {
                    var invoice = groups[index];
                    if (invoice.Name != XName.Get("Invoice")) continue;
                    FrenchReporting14DeliveryTimingContext? fact = null;
                    if (bound) evidence!.ByGroup.TryGetValue(index, out fact);
                    if (fact?.DeliveryDateKnownAndDifferent == false) continue;
                    if (fact?.DeliveryDateKnownAndDifferent is null) { complete = false; continue; }
                    var deliveries = invoice.Elements("Delivery").Take(2).ToArray();
                    var periods = invoice.Elements("InvoicePeriod").Take(2).ToArray();
                    if (deliveries.Length > 1 || periods.Length > 1) { complete = false; continue; }
                    var dates = deliveries.Elements("Date").Take(2).ToArray();
                    var starts = periods.Elements("StartDate").Take(2).ToArray();
                    var ends = periods.Elements("EndDate").Take(2).ToArray();
                    if (dates.Length > 1 || starts.Length > 1 || ends.Length > 1 || dates.Concat(starts).Concat(ends).Any(d => d.HasElements || d.Attributes().Any(a => !a.IsNamespaceDeclaration)))
                    { complete = false; continue; }
                    bool IsDate(XElement value) => DateOnly.TryParseExact(value.Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
                    if (dates.Length == 1)
                    {
                        if (!IsDate(dates[0])) complete = false;
                        continue;
                    }
                    if (starts.Length + ends.Length > 0)
                    {
                        if (fact.IsPeriodicOrSummary is null || starts.Concat(ends).Any(d => !IsDate(d))) { complete = false; continue; }
                        if (fact.IsPeriodicOrSummary == true) continue;
                    }
                    issues.Add(new Issue("france-reporting-1.4", "error", "A known different delivery or completion date requires a delivery date or an applicable periodic invoice period.", "FR-PPF-G1-38"));
                    if (issues.Count >= 998) { complete = false; break; }
                }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.4", "information", "Delivery-date facts are missing, ambiguous or not bound to this report.", "FR-PPF-G1-38"));
        return new(complete, issues.AsReadOnly());
    }
}
