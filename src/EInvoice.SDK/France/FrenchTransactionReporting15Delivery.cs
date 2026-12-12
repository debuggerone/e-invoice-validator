// Checks contextual reporting delivery-address requirements against a captured report.
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Authenticated supply and address facts; a null line index selects invoice-level delivery.</summary>
public sealed record FrenchReportingDeliveryContext(bool? IsServiceOnly, bool? DeliveryDiffersFromBilling, int? LineIndex)
{
    /// <summary>All applicable delivery locations: null selects the header, integers select zero-based lines. Do not combine with LineIndex.</summary>
    public IReadOnlyList<int?>? LocationLineIndexes { get; init; }
    /// <summary>Whether the independently known delivery or completion date differs from the invoice date.</summary>
    public bool? DeliveryDateKnownAndDifferent { get; init; }
}
/// <summary>Delivery facts indexed by invoice/transaction group order and bound to the exact report.</summary>
public sealed record FrenchReportingDeliveryEvidence(string InputSha256, IReadOnlyDictionary<int, FrenchReportingDeliveryContext> ByGroup);

public static partial class FrenchTransactionReporting15Validator
{
    /// <summary>Checks G1.38 presence using authenticated date context bound to the exact report.</summary>
    public static FrenchReporting15Result CheckDeliveryDate(byte[] xml, FrenchReportingDeliveryEvidence? evidence)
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
            if (evidence?.ByGroup.Keys.Any(key => key < 0 || key >= groups.Length || groups[key].Name != XName.Get("Invoice")) == true) complete = false;
            for (var index = 0; index < groups.Length; index++)
            {
                if (groups[index].Name != XName.Get("Invoice")) continue;
                FrenchReportingDeliveryContext? context = null;
                evidence?.ByGroup.TryGetValue(index, out context);
                if (context?.DeliveryDateKnownAndDifferent == false) continue;
                if (context?.DeliveryDateKnownAndDifferent is null) { complete = false; continue; }
                var deliveries = groups[index].Elements("Delivery").Take(2).ToArray();
                var periods = groups[index].Elements("InvoicePeriod").Take(2).ToArray();
                if (deliveries.Length > 1 || periods.Length > 1) { complete = false; continue; }
                var dates = deliveries.Elements("Date").Concat(periods.Elements().Where(e => e.Name == XName.Get("StartDate") || e.Name == XName.Get("EndDate"))).Take(7).ToArray();
                if (dates.Any(d => d.HasElements || string.IsNullOrWhiteSpace(d.Value)) || dates.GroupBy(d => d.Name).Any(g => g.Count() > 1)) { complete = false; continue; }
                if (dates.Any(d => !DateOnly.TryParseExact(d.Value, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _))) { complete = false; continue; }
                if (dates.Length == 0)
                    issues.Add(new Issue("france-reporting-1.5", "error", "A known different delivery or completion date requires a delivery date or invoice period.", "FR-PPF-G1-38"));
                if (issues.Count >= 998) { complete = false; break; }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Delivery-date context is missing, ambiguous or does not match the report."));
        return new(complete, issues.AsReadOnly());
    }

    /// <summary>Checks G6.30 using a control date and independently authenticated delivery context.</summary>
    public static FrenchReporting15Result CheckDelivery(byte[] xml, DateOnly controlDate, FrenchReportingDeliveryEvidence? evidence)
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
            if (evidence?.ByGroup.Keys.Any(key => key < 0 || key >= groups.Length || groups[key].Name != XName.Get("Invoice")) == true) complete = false;
            if (controlDate < new DateOnly(2027, 9, 1)) return new(true, []);
            var inspectedLocations = 0;
            for (var index = 0; index < groups.Length; index++)
            {
                if (groups[index].Name != XName.Get("Invoice")) continue;
                FrenchReportingDeliveryContext? context = null;
                evidence?.ByGroup.TryGetValue(index, out context);
                if (context?.IsServiceOnly == true || context?.DeliveryDiffersFromBilling == false) continue;
                if (context?.IsServiceOnly is null || context.DeliveryDiffersFromBilling is null) { complete = false; continue; }
                var selectors = context.LocationLineIndexes ?? new int?[] { context.LineIndex };
                if (selectors.Count is 0 or > 10000 || (context.LocationLineIndexes is not null && context.LineIndex is not null) ||
                    selectors.Distinct().Count() != selectors.Count) { complete = false; continue; }
                var lines = groups[index].Elements("Line").Take(10001).ToArray();
                if (lines.Length > 10000) { complete = false; continue; }
                foreach (var lineIndex in selectors)
                {
                    if (++inspectedLocations > 10000) throw new InvalidDataException();
                    if (lineIndex is int selected && (selected < 0 || selected >= lines.Length)) { complete = false; continue; }
                    var owner = lineIndex is int line ? lines[line] : groups[index];
                    var deliveries = owner.Elements("Delivery").Take(2).ToArray();
                    var locations = deliveries.Length == 1 ? deliveries[0].Elements("Location").Take(2).ToArray() : Array.Empty<XElement>();
                    if (deliveries.Length > 1 || locations.Length > 1) { complete = false; continue; }
                    var invalid = locations.Length == 0;
                    if (!invalid)
                    {
                        foreach (var name in new[] { "LineOne", "CityName", "PostalZone", "CountryId" })
                        {
                            var values = locations[0].Elements(name).Take(2).ToArray();
                            if (values.Length > 1 || values.Any(value => value.HasElements)) { complete = false; invalid = false; break; }
                            if (values.Length == 0 || string.IsNullOrWhiteSpace(values[0].Value) || values[0].Value.Trim() == "-") invalid = true;
                        }
                    }
                    if (invalid) issues.Add(new Issue("france-reporting-1.5", "error", "A differing goods delivery address requires street, city, postal code and country.", "FR-PPF-G6-30"));
                    if (issues.Count >= 998) { complete = false; break; }
                }
                if (issues.Count >= 998) { complete = false; break; }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Delivery context is missing, ambiguous or does not match the report."));
        return new(complete, issues.AsReadOnly());
    }
}
