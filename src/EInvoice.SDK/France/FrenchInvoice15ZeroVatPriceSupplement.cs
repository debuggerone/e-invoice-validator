// Checks selected unambiguous paired CII prices and price adjustments.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks zero-rate VAT-inclusive pairs and exact matches at nonzero rates.</summary>
public static class FrenchInvoice15ZeroVatPriceSupplement
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                var profiles = root.Elements(cbc + "CustomizationID").Take(2).ToArray();
                return profiles.Length == 1 && !profiles[0].HasElements && profiles[0].Value == En ? new(true, []) : Incomplete();
            }
            if (root.Name != cii + "CrossIndustryInvoice") return Incomplete();
            var profilesCii = root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray();
            if (profilesCii.Length != 1 || profilesCii[0].HasElements) return Incomplete();
            var profile = profilesCii[0].Value;
            if (profile is En or Basic) return new(true, []);
            if (profile is not (Ctc or Fx)) return Incomplete();
            var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
            if (transactions.Length != 1) return Incomplete();
            var currencies = transactions[0].Elements(ram + "ApplicableHeaderTradeSettlement").Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
            if (currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value)) return Incomplete();
            var lines = transactions[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
            if (lines.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            foreach (var line in lines)
            {
                var agreements = line.Elements(ram + "SpecifiedLineTradeAgreement").Take(2).ToArray();
                if (agreements.Length > 1) { complete = false; continue; }
                if (agreements.Length == 0) continue;
                var settlements = line.Elements(ram + "SpecifiedLineTradeSettlement").Take(2).ToArray();
                var taxes = settlements.Length == 1 ? settlements[0].Elements(ram + "ApplicableTradeTax").Take(10001).ToArray() : [];
                bool zeroRate = false;
                System.Numerics.BigInteger lineRate = 0;
                string? lineCategory = null;
                var rateKnown = settlements.Length == 1 && taxes.Length <= 10000 && taxes.All(tax =>
                    tax.Elements(ram + "TypeCode").Take(2).ToArray() is [var type] && !type.HasElements && !string.IsNullOrWhiteSpace(type.Value));
                if (rateKnown)
                {
                    var vat = taxes.Where(tax => (string?)tax.Element(ram + "TypeCode") == "VAT").Take(2).ToArray();
                    var rates = vat.Length == 1 ? vat[0].Elements(ram + "RateApplicablePercent").Take(2).ToArray() : [];
                    var categories = vat.Length == 1 ? vat[0].Elements(ram + "CategoryCode").Take(2).ToArray() : [];
                    rateKnown = rates.Length == 1 && categories.Length <= 1 &&
                        !categories.Any(category => category.HasElements || string.IsNullOrWhiteSpace(category.Value)) &&
                        FrenchInvoice15VatInclusiveSupplement.Number(rates[0], 2, null, out lineRate) && lineRate >= 0;
                    lineCategory = categories.Length == 1 ? categories[0].Value : null;
                    zeroRate = rateKnown && lineRate == 0;
                }
                void Pair(XElement owner, XName exclusiveName, XName taxName)
                {
                    var taxGroups = owner.Elements(taxName).Take(10001).ToArray();
                    if (taxGroups.Length > 10000 || taxGroups.Any(tax => tax.Elements(ram + "TypeCode").Take(2).ToArray() is not [var type] ||
                        type.HasElements || string.IsNullOrWhiteSpace(type.Value))) { complete = false; return; }
                    var vat = taxGroups.Where(tax => (string?)tax.Element(ram + "TypeCode") == "VAT").Take(2).ToArray();
                    if (vat.Length == 0) return;
                    var exclusive = owner.Elements(exclusiveName).Take(2).ToArray();
                    var inclusive = vat.Length == 1 ? vat[0].Elements(ram + "GrandTotalAmount").Take(2).ToArray() : [];
                    var rates = vat.Length == 1 ? vat[0].Elements(ram + "RateApplicablePercent").Take(2).ToArray() : [];
                    var categories = vat.Length == 1 ? vat[0].Elements(ram + "CategoryCode").Take(2).ToArray() : [];
                    if (vat.Length != 1 || exclusive.Length != 1 || inclusive.Length != 1 ||
                        rates.Length > 1 || (rates.Length == 1 && (!FrenchInvoice15VatInclusiveSupplement.Number(rates[0], 2, null, out var localRate) || !rateKnown || localRate != lineRate)) ||
                        categories.Length > 1 || (categories.Length == 1 && (categories[0].HasElements || string.IsNullOrWhiteSpace(categories[0].Value) || categories[0].Value != lineCategory)) ||
                        !FrenchInvoice15VatInclusiveSupplement.Number(exclusive[0], 6, currencies[0].Value, out var withoutVat) ||
                        !FrenchInvoice15VatInclusiveSupplement.Number(inclusive[0], 6, currencies[0].Value, out var withVat) || !rateKnown)
                    { complete = false; return; }
                    if (!zeroRate)
                    {
                        // Exact equality establishes consistency without choosing a rounding rule.
                        if (lineCategory is null || withoutVat * (100_000_000 + lineRate) != withVat * 100_000_000) complete = false;
                        return;
                    }
                    if (withoutVat == withVat) return;
                    // With no specified unit-price rounding scale, a difference
                    // is decisive only when the possible rounding intervals do not overlap.
                    static System.Numerics.BigInteger Quantum(XElement amount)
                    {
                        var point = amount.Value.IndexOf('.');
                        var digits = point < 0 ? 0 : amount.Value.Length - point - 1;
                        return System.Numerics.BigInteger.Pow(10, 6 - digits);
                    }
                    var exclusiveQuantum = Quantum(exclusive[0]);
                    var inclusiveQuantum = Quantum(inclusive[0]);
                    if (System.Numerics.BigInteger.Abs(2 * (withoutVat - withVat)) <= exclusiveQuantum + inclusiveQuantum)
                    { complete = false; return; }
                    if (issues.Count >= 1000) { complete = false; return; }
                    var position = (IXmlLineInfo)owner;
                    issues.Add(new Issue("france-invoice-1.5", "information", "A price or price adjustment including VAT differs from its corresponding amount at a zero VAT rate.", profile == Fx ? "BR-FXEXT-26" : "BR-FREXT-26")
                    {
                        Line = position.HasLineInfo() ? position.LineNumber : null,
                        Column = position.HasLineInfo() ? position.LinePosition : null
                    });
                }
                foreach (var name in new[] { "NetPriceProductTradePrice", "GrossPriceProductTradePrice" })
                {
                    var groups = agreements[0].Elements(ram + name).Take(10001).ToArray();
                    if (groups.Length > 10000 || groups.Any(group => group.Elements(ram + "TypeCode").Take(2).Count() > 1 ||
                        group.Elements(ram + "TypeCode").Any(code => code.HasElements || string.IsNullOrWhiteSpace(code.Value)))) { complete = false; continue; }
                    if (groups.Where(group => group.Elements(ram + "TypeCode").Any()).Any(group => group.Elements(ram + "IncludedTradeTax").Any() ||
                        group.Elements(ram + "AppliedTradeAllowanceCharge").Elements(ram + "CategoryTradeTax").Any())) complete = false;
                    var applied = groups.Where(group => !group.Elements(ram + "TypeCode").Any()).Take(2).ToArray();
                    if (applied.Length > 1) { complete = false; continue; }
                    if (applied.Length == 0) continue;
                    var bases = applied[0].Elements(ram + "BasisQuantity").Take(2).ToArray();
                    if (bases.Length > 1 || (bases.Length == 1 && (!FrenchInvoice15VatInclusiveSupplement.Number(bases[0], 4, null, out var basis) || basis <= 0 ||
                        string.IsNullOrWhiteSpace((string?)bases[0].Attribute("unitCode"))))) { complete = false; continue; }
                    Pair(applied[0], ram + "ChargeAmount", ram + "IncludedTradeTax");
                    if (name != "GrossPriceProductTradePrice") continue;
                    var adjustments = applied[0].Elements(ram + "AppliedTradeAllowanceCharge").Take(10001).ToArray();
                    if (adjustments.Length > 10000) { complete = false; continue; }
                    foreach (var adjustment in adjustments)
                    {
                        var indicators = adjustment.Elements(ram + "ChargeIndicator").Take(2).ToArray();
                        var flags = indicators.Length == 1 ? indicators[0].Elements(udt + "Indicator").Take(2).ToArray() : [];
                        if (flags.Length != 1 || flags[0].HasElements || flags[0].Value.Trim() is not ("true" or "false" or "1" or "0"))
                        { complete = false; continue; }
                        Pair(adjustment, ram + "ActualAmount", ram + "CategoryTradeTax");
                    }
                }
                if (issues.Count >= 1000) { complete = false; break; }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "Some VAT-inclusive price pairs require unambiguous inputs or additional treatment and rounding criteria."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "VAT-inclusive price pairs could not be assessed for this invoice.")]);
}
