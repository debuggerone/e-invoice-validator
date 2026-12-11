// Checks selected VAT-inclusive line calculations using source data and method evidence.

using System.Globalization;
using System.Numerics;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks VAT-inclusive line recommendations and source-consistent calculations.</summary>
public static class FrenchInvoice15VatInclusiveSupplement
{
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
    private static readonly BigInteger Scale = new(1_000_000);

    public static FrenchInvoice15BusinessResult Check(byte[] xml, IReadOnlyDictionary<string, FrenchInvoice15VatInclusiveLine>? lineEvidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (lineEvidence?.Count > 10000) return Incomplete();
        var supplied = lineEvidence is null ? new Dictionary<string, FrenchInvoice15VatInclusiveLine>(StringComparer.Ordinal) : new Dictionary<string, FrenchInvoice15VatInclusiveLine>(lineEvidence, StringComparer.Ordinal);
        if (supplied.Any(entry => string.IsNullOrWhiteSpace(entry.Key) || entry.Value is null)) return Incomplete();
        xml = (byte[])xml.Clone();
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
            // UBL 2.1 has no assigned XML mappings for these amounts; only explicitly
            // supplied, input-bound amounts can be used in that syntax.
            if (root.Name != cii + "CrossIndustryInvoice") return lineEvidence is null ? Incomplete() : FrenchInvoice15UblVatInclusiveSupplement.Check(root, xml, supplied);
            if (supplied.Values.Any(value => value.UblAmounts is not null)) return Incomplete();
            var profiles = root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements || profiles[0].Value is not (Ctc or Fx)) return Incomplete();
            var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
            if (transactions.Length != 1) return Incomplete();
            var currencies = transactions[0].Elements(ram + "ApplicableHeaderTradeSettlement").Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
            if (currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value)) return Incomplete();
            var currency = currencies[0].Value;
            var lines = transactions[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
            if (lines.Length > 10000) return Incomplete();
            var indexed = new Dictionary<string, (XElement Line, string? Subtype)>(StringComparer.Ordinal);
            foreach (var line in lines)
            {
                var docs = line.Elements(ram + "AssociatedDocumentLineDocument").Take(2).ToArray();
                if (docs.Length != 1) return Incomplete();
                var ids = docs[0].Elements(ram + "LineID").Take(2).ToArray();
                var statuses = docs[0].Elements(ram + "LineStatusReasonCode").Take(2).ToArray();
                if (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value) ||
                    statuses.Length > 1 || statuses.Any(s => s.HasElements || s.Value is not ("DETAIL" or "GROUP" or "INFORMATION")) ||
                    !indexed.TryAdd(ids[0].Value, (line, statuses.SingleOrDefault()?.Value))) return Incomplete();
            }
            if (supplied.Keys.Any(key => !indexed.ContainsKey(key))) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            var rule18 = profiles[0].Value == Ctc ? "BR-FREXT-18" : "BR-FXEXT-18";
            var rule19 = profiles[0].Value == Ctc ? "BR-FREXT-19" : "BR-FXEXT-19";
            foreach (var (lineId, entry) in indexed)
            {
                if (entry.Subtype is "GROUP" or "INFORMATION") continue;
                supplied.TryGetValue(lineId, out var evidence);
                if (evidence is { UsesVatInclusiveMethod: false }) continue;
                var line = entry.Line;
                var agreements = line.Elements(ram + "SpecifiedLineTradeAgreement").Take(2).ToArray();
                var deliveries = line.Elements(ram + "SpecifiedLineTradeDelivery").Take(2).ToArray();
                var settlements = line.Elements(ram + "SpecifiedLineTradeSettlement").Take(2).ToArray();
                if (settlements.Length != 1) { complete = false; continue; }
                var totals = settlements[0].Elements(ram + "SpecifiedTradeSettlementLineMonetarySummation").Take(2).ToArray();
                var grossElements = totals.Length == 1 ? totals[0].Elements(ram + "GrandTotalAmount").Take(2).ToArray() : [];
                var netElements = totals.Length == 1 ? totals[0].Elements(ram + "LineTotalAmount").Take(2).ToArray() : [];
                var grossOk = grossElements.Length == 1 && Number(grossElements[0], 2, currency, out _);
                var gross = BigInteger.Zero;
                if (grossOk) Number(grossElements[0], 2, currency, out gross);
                void Warn(string rule, string message)
                {
                    var location = (IXmlLineInfo)line;
                    issues.Add(new Issue("france-invoice-1.5", "warning", message, rule)
                    {
                        Line = location.HasLineInfo() ? location.LineNumber : null,
                        Column = location.HasLineInfo() ? location.LinePosition : null
                    });
                }
                var calculationOk = agreements.Length == 1 && deliveries.Length == 1 && grossOk;
                XElement[] prices = calculationOk ? agreements[0].Elements(ram + "NetPriceProductTradePrice").Take(10001).ToArray() : [];
                if (prices.Length > 10000 || prices.Any(p => p.Elements(ram + "TypeCode").Take(2).Count() > 1 ||
                    p.Elements(ram + "TypeCode").Any(c => c.HasElements || string.IsNullOrWhiteSpace(c.Value)))) calculationOk = false;
                prices = prices.Where(p => !p.Elements(ram + "TypeCode").Any()).Take(2).ToArray();
                var quantityElements = calculationOk ? deliveries[0].Elements(ram + "BilledQuantity").Take(2).ToArray() : [];
                var baseElements = prices.Length == 1 ? prices[0].Elements(ram + "BasisQuantity").Take(2).ToArray() : [];
                var inclusiveTaxes = prices.Length == 1 ? prices[0].Elements(ram + "IncludedTradeTax").Take(2).ToArray() : [];
                var inclusive = inclusiveTaxes.Length == 1 ? inclusiveTaxes[0].Elements(ram + "GrandTotalAmount").Take(2).ToArray() : [];
                var inclusiveTypes = inclusiveTaxes.Length == 1 ? inclusiveTaxes[0].Elements(ram + "TypeCode").Take(2).ToArray() : [];
                BigInteger price = 0, quantity = 0, basis = Scale, adjustmentSum = 0;
                if (prices.Length != 1 || quantityElements.Length != 1 || baseElements.Length > 1 || inclusive.Length != 1 ||
                    inclusiveTypes.Length != 1 || inclusiveTypes[0].HasElements || inclusiveTypes[0].Value != "VAT" ||
                    !Number(inclusive[0], 6, currency, out price) || !Number(quantityElements[0], 4, null, out quantity)) calculationOk = false;
                if (baseElements.Length == 1 && (!Number(baseElements[0], 4, null, out basis) || basis <= 0)) calculationOk = false;
                var baseUnit = baseElements.Length == 1 ? (string?)baseElements[0].Attribute("unitCode") : null;
                var qtyUnit = quantityElements.Length == 1 ? (string?)quantityElements[0].Attribute("unitCode") : null;
                if (baseUnit is not null && (string.IsNullOrWhiteSpace(baseUnit) || string.IsNullOrWhiteSpace(qtyUnit) || baseUnit != qtyUnit)) calculationOk = false;
                var adjustments = settlements[0].Elements(ram + "SpecifiedTradeAllowanceCharge").Take(10001).ToArray();
                if (adjustments.Length > 10000) calculationOk = false;
                foreach (var adjustment in adjustments)
                {
                    var indicators = adjustment.Elements(ram + "ChargeIndicator").Take(2).ToArray();
                    var flags = indicators.Length == 1 ? indicators[0].Elements(udt + "Indicator").Take(2).ToArray() : [];
                    var taxes = adjustment.Elements(ram + "CategoryTradeTax").Take(2).ToArray();
                    var values = taxes.Length == 1 ? taxes[0].Elements(ram + "GrandTotalAmount").Take(2).ToArray() : [];
                    var types = taxes.Length == 1 ? taxes[0].Elements(ram + "TypeCode").Take(2).ToArray() : [];
                    if (flags.Length != 1 || flags[0].HasElements || flags[0].Value.Trim() is not ("true" or "1" or "false" or "0") ||
                        types.Length != 1 || types[0].HasElements || types[0].Value != "VAT" ||
                        values.Length != 1 || !Number(values[0], 2, currency, out var amount)) { calculationOk = false; continue; }
                    adjustmentSum += flags[0].Value.Trim() is "true" or "1" ? amount : -amount;
                }
                if (calculationOk)
                {
                    var rounded = CompareRounded(price * quantity + adjustmentSum * basis, basis * 10_000, gross / 10_000);
                    if (rounded is null) complete = false;
                    else if (rounded == false)
                    {
                        if (evidence is { UsesVatInclusiveMethod: true }) Warn(rule18, "The VAT-inclusive line total differs from the rounded price, quantity and adjustments.");
                        else complete = false;
                    }
                }
                else complete = false;

                if (evidence?.VatCharged == false) continue;
                var taxGroups = settlements[0].Elements(ram + "ApplicableTradeTax").Take(10001).ToArray();
                if (taxGroups.Length > 10000 || taxGroups.Any(t => t.Elements(ram + "TypeCode").Take(2).ToArray() is not [var type] ||
                    type.HasElements || string.IsNullOrWhiteSpace(type.Value))) { complete = false; continue; }
                var taxesForVat = taxGroups.Where(t => (string?)t.Element(ram + "TypeCode") == "VAT").Take(2).ToArray();
                var rates = taxesForVat.Length == 1 ? taxesForVat[0].Elements(ram + "RateApplicablePercent").Take(2).ToArray() : [];
                if (!grossOk || netElements.Length != 1 || !Number(netElements[0], 2, currency, out var net) ||
                    rates.Length != 1 || !Number(rates[0], 2, null, out var rate) || rate < 0) { complete = false; continue; }
                var match = CompareRounded(gross * 100 * Scale, (100 * Scale + rate) * 10_000, net / 10_000);
                if (match is null) complete = false;
                else if (match == false)
                {
                    if (evidence is { UsesVatInclusiveMethod: true, VatCharged: true }) Warn(rule19, "The line net amount differs from the rounded VAT-inclusive amount divided by the VAT factor.");
                    else complete = false;
                }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "At least one VAT-inclusive line calculation requires unambiguous inputs or context."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException) { return Incomplete(); }
    }

    // XP Z12-012:2026 section 4.4.6 rounds midpoint ties away from zero.
    internal static bool? CompareRounded(BigInteger numerator, BigInteger denominator, BigInteger actualCents)
    {
        if (denominator <= 0) return null;
        var quotient = BigInteger.DivRem(numerator, denominator, out var remainder);
        var twiceRemainder = BigInteger.Abs(remainder) * 2;
        var rounded = twiceRemainder >= denominator ? quotient + numerator.Sign : quotient;
        return actualCents == rounded;
    }

    internal static bool Number(XElement element, int fractionDigits, string? expectedCurrency, out BigInteger value)
    {
        value = 0;
        var actualCurrency = (string?)element.Attribute("currencyID");
        if (element.HasElements || (expectedCurrency is not null && actualCurrency is not null && actualCurrency != expectedCurrency)) return false;
        return Number(element.Value, fractionDigits, out value);
    }

    internal static bool Number(string? text, int fractionDigits, out BigInteger value)
    {
        value = 0;
        if (text is null || !FrenchCdar15Supplement.ValidAmount(text, fractionDigits) ||
            !decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)) return false;
        value = new BigInteger(amount * 1_000_000m);
        return true;
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "VAT-inclusive line calculations require bound method evidence and unambiguous inputs.")]);
}
