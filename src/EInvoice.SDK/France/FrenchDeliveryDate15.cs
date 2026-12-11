// Binds independently established delivery facts to mapped invoice dates and periods.
using System.Globalization;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>One actual delivery or service completion. Null line ID identifies a header-level delivery.</summary>
public sealed record FrenchActualDelivery15(string? LineId, DateOnly Date);

/// <summary>Caller-authenticated facts about all deliveries for the exact invoice bytes.</summary>
public sealed record FrenchDeliveryDates15Evidence(string InputSha256, bool AllDeliveriesProvided, IReadOnlyList<FrenchActualDelivery15> Deliveries)
{
    /// <summary>Whether the invoice is periodic or recapitulatory; required before a billing period can stand for delivery dates.</summary>
    public bool? IsPeriodicInvoice { get; init; }
    public DateOnly? PeriodStart { get; init; }
    public DateOnly? PeriodEnd { get; init; }
}

/// <summary>Checks BR-FR-CO-17 against authenticated actual delivery facts; it does not establish those facts.</summary>
public static class FrenchDeliveryDate15
{
    public static FrenchBusinessContext15Result Check(byte[] xml, FrenchBusinessContext15Evidence? context)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (context is null || xml.Length > FrenchBoundedXml.Limits.MaxBytes) return Missing();
        var snapshot = (byte[])xml.Clone();
        try
        {
            var actualIssueDate = FrenchInvoiceContext15.ReadIssueDate(snapshot);
            if (actualIssueDate is null) return Missing();
            var evidence = context.DeliveryDates;
            if (evidence is null)
            {
                // The old boolean establishes only whether a date is needed, not its value.
                if (context.DeliveryDateKnownAndDifferent == false) return new(true, []);
                if (context.DeliveryDateKnownAndDifferent == true && FrenchInvoiceContext15.HasDeliveryDateOrPeriod(snapshot) == false)
                    return new(true, [Error("A known different delivery or completion date must be supplied.")]);
                return Missing();
            }
            var digest = Convert.ToHexString(SHA256.HashData(snapshot));
            if (!string.Equals(evidence.InputSha256, digest, StringComparison.OrdinalIgnoreCase) || evidence.Deliveries is null || evidence.Deliveries.Count > 10000)
                return Missing();
            var root = FrenchBoundedXml.Load(snapshot);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            if (!isCii && root.Name != XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") &&
                root.Name != XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2")) return Missing();
            bool DateValue(XElement field, out DateOnly date)
            {
                date = default;
                if (!isCii) return FrenchInvoice15DateSupplement.TryReadUblDate(field, out date);
                return !field.HasElements && (string?)field.Attribute("format") == "102" &&
                    DateOnly.TryParseExact(field.Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
            }
            var header = new List<DateOnly>();
            var lines = new Dictionary<string, List<DateOnly>>(StringComparer.Ordinal);
            var ambiguousLines = new HashSet<string>(StringComparer.Ordinal);
            var complete = evidence.AllDeliveriesProvided;
            var headerAmbiguous = false;
            void ParseDeliveries(IEnumerable<XElement> nodes, List<DateOnly> dates, ref bool ambiguous)
            {
                var count = 0;
                foreach (var delivery in nodes.Take(10001))
                {
                    if (++count > 10000) { ambiguous = true; break; }
                    var containers = isCii ? delivery.Elements(ram + "ActualDeliverySupplyChainEvent").Elements(ram + "OccurrenceDateTime").Take(2).ToArray() : [];
                    var fields = isCii ? containers.Elements(udt + "DateTimeString").Take(2).ToArray() : delivery.Elements(cbc + "ActualDeliveryDate").Take(2).ToArray();
                    if (containers.Length > 1 || (containers.Length == 1 && fields.Length != 1) || fields.Length > 1) { ambiguous = true; continue; }
                    if (fields.Length == 1)
                    {
                        if (DateValue(fields[0], out var date)) dates.Add(date);
                        else ambiguous = true;
                    }
                }
            }
            IEnumerable<XElement> lineElements, periods;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                if (tx.Length != 1) return Missing();
                ParseDeliveries(tx[0].Elements(ram + "ApplicableHeaderTradeDelivery"), header, ref headerAmbiguous);
                lineElements = tx[0].Elements(ram + "IncludedSupplyChainTradeLineItem");
                periods = tx[0].Elements(ram + "ApplicableHeaderTradeSettlement").Elements(ram + "BillingSpecifiedPeriod");
            }
            else
            {
                ParseDeliveries(root.Elements(cac + "Delivery"), header, ref headerAmbiguous);
                lineElements = root.Elements(root.Name.LocalName == "Invoice" ? cac + "InvoiceLine" : cac + "CreditNoteLine");
                periods = root.Elements(cac + "InvoicePeriod");
            }
            var totalLines = 0;
            foreach (var line in lineElements.Take(10001))
            {
                if (++totalLines > 10000) { complete = false; break; }
                var ids = (isCii ? line.Elements(ram + "AssociatedDocumentLineDocument").Elements(ram + "LineID") : line.Elements(cbc + "ID")).Take(2).ToArray();
                if (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value)) { complete = false; continue; }
                var key = ids[0].Value;
                if (lines.ContainsKey(key)) { ambiguousLines.Add(key); complete = false; continue; }
                var values = new List<DateOnly>();
                var ambiguous = false;
                ParseDeliveries(isCii ? line.Elements(ram + "SpecifiedLineTradeDelivery") : line.Elements(cac + "Delivery"), values, ref ambiguous);
                lines.Add(key, values);
                if (ambiguous) { ambiguousLines.Add(key); complete = false; }
            }
            var suppliedDates = evidence.Deliveries.Where(fact => fact is not null).Select(fact => fact.Date).ToHashSet();
            var suppliedLineDates = evidence.Deliveries.Where(fact => fact is not null && fact.LineId is not null)
                .Select(fact => (fact.LineId, fact.Date)).ToHashSet();
            foreach (var date in header)
                if (!suppliedDates.Contains(date)) complete = false;
            foreach (var line in lines)
                foreach (var date in line.Value)
                    if (!suppliedLineDates.Contains((line.Key, date))) complete = false;
            var periodFields = periods.Take(2).ToArray();
            var periodAmbiguous = periodFields.Length > 1;
            DateOnly? periodStart = null, periodEnd = null;
            if (periodFields.Length == 1)
            {
                var starts = isCii ? periodFields[0].Elements(ram + "StartDateTime").Elements(udt + "DateTimeString").Take(2).ToArray() : periodFields[0].Elements(cbc + "StartDate").Take(2).ToArray();
                var ends = isCii ? periodFields[0].Elements(ram + "EndDateTime").Elements(udt + "DateTimeString").Take(2).ToArray() : periodFields[0].Elements(cbc + "EndDate").Take(2).ToArray();
                if ((isCii && (periodFields[0].Elements(ram + "StartDateTime").Take(2).Count() != 1 || periodFields[0].Elements(ram + "EndDateTime").Take(2).Count() != 1)) ||
                    starts.Length != 1 || ends.Length != 1 || !DateValue(starts[0], out var start) || !DateValue(ends[0], out var end) || start > end) periodAmbiguous = true;
                else { periodStart = start; periodEnd = end; }
            }
            if (headerAmbiguous || periodAmbiguous) complete = false;
            var periodMatches = evidence.IsPeriodicInvoice == true && periodStart is not null && periodStart == evidence.PeriodStart && periodEnd == evidence.PeriodEnd;
            if (periodFields.Length > 0 && evidence.IsPeriodicInvoice == true && evidence.PeriodStart is not null &&
                evidence.PeriodEnd is not null && !periodMatches) complete = false;
            var unknownPeriod = periodFields.Length > 0 && (periodAmbiguous || evidence.IsPeriodicInvoice is null ||
                (evidence.IsPeriodicInvoice == true && !periodMatches));
            if (evidence.PeriodStart is DateOnly suppliedStart && evidence.PeriodEnd is DateOnly suppliedEnd && suppliedStart > suppliedEnd) complete = false;
            var issues = new List<Issue>();
            var seen = new HashSet<(string?, DateOnly)>();
            foreach (var fact in evidence.Deliveries)
            {
                if (fact is null || fact.LineId is not null && string.IsNullOrWhiteSpace(fact.LineId)) { complete = false; continue; }
                if (!seen.Add((fact.LineId, fact.Date))) continue;
                if (fact.LineId is not null && (!lines.ContainsKey(fact.LineId) || ambiguousLines.Contains(fact.LineId))) { complete = false; continue; }
                if (fact.Date == actualIssueDate) continue;
                if (header.Contains(fact.Date) || (fact.LineId is not null && lines[fact.LineId].Contains(fact.Date)) ||
                    (periodMatches && fact.Date >= periodStart!.Value && fact.Date <= periodEnd!.Value)) continue;
                if (headerAmbiguous || unknownPeriod) { complete = false; continue; }
                if (issues.Count < 999) issues.Add(Error("An independently established delivery or completion date is not represented by the mapped invoice date or applicable period."));
                else complete = false;
            }
            if (evidence.Deliveries.Count == 0) complete = false;
            if (!complete) issues.Add(new Issue("france-business-context-1.5", "information", "Delivery-date evidence or invoice mapping is incomplete or ambiguous.", "BR-FR-CO-17"));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Missing(); }
    }

    private static Issue Error(string message) => new("france-business-context-1.5", "error", message, "BR-FR-CO-17");
    private static FrenchBusinessContext15Result Missing() => new(false, [new Issue("france-business-context-1.5", "information", "Delivery-date evidence or invoice mapping is incomplete or ambiguous.", "BR-FR-CO-17")]);
}
