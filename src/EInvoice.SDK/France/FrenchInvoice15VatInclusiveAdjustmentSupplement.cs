// Checks VAT-inclusive document allowances and charges using input-bound method evidence.
using System.Numerics;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks BR-FXEXT-20 and BR-FREXT-20 for VAT-inclusive document adjustments.</summary>
public static class FrenchInvoice15VatInclusiveAdjustmentSupplement
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
    private static readonly BigInteger Scale = new(1_000_000);

    public static FrenchInvoice15BusinessResult Check(byte[] xml, FrenchInvoice15VatInclusiveAdjustmentEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) return Incomplete();
        xml = (byte[])xml.Clone();
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            var isUbl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!isCii && !isUbl) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray()
                : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            var profile = profiles[0].Value;
            if (profile == En || (isCii && profile == Basic)) return new(true, []);
            if (profile != Ctc && !(isCii && profile == Fx)) return Incomplete();
            XElement[] adjustments, currencies;
            if (isCii)
            {
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = transactions.Length == 1 ? transactions[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray() : [];
                if (settlements.Length != 1) return Incomplete();
                adjustments = settlements[0].Elements(ram + "SpecifiedTradeAllowanceCharge").Take(10001).ToArray();
                currencies = settlements[0].Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
            }
            else
            {
                adjustments = root.Elements(cac + "AllowanceCharge").Take(10001).ToArray();
                currencies = root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray();
            }
            if (adjustments.Length > 10000) return Incomplete();
            var usable = evidence is not null && evidence.Adjustments is not null && evidence.Adjustments.Count <= 10000 &&
                string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase) &&
                currencies.Length == 1 && !currencies[0].HasElements && !string.IsNullOrWhiteSpace(currencies[0].Value) && evidence.CurrencyCode == currencies[0].Value;
            var complete = evidence is null || usable;
            var seen = new HashSet<int>();
            var issues = new List<Issue>();
            bool SourceConsistent(XElement adjustment)
            {
                if (!isCii || currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value)) return false;
                var containers = adjustment.Elements(ram + "ChargeIndicator").Take(2).ToArray();
                var flags = containers.Length == 1 ? containers[0].Elements(udt + "Indicator").Take(2).ToArray() : [];
                var net = adjustment.Elements(ram + "ActualAmount").Take(2).ToArray();
                var groups = adjustment.Elements(ram + "CategoryTradeTax").Take(10001).ToArray();
                if (flags.Length != 1 || flags[0].HasElements || flags[0].Value.Trim() is not ("true" or "false" or "1" or "0") ||
                    groups.Length > 10000 || groups.Any(t => t.Elements(ram + "TypeCode").Take(2).ToArray() is not [var type] || type.HasElements || string.IsNullOrWhiteSpace(type.Value))) return false;
                var vat = groups.Where(t => (string?)t.Element(ram + "TypeCode") == "VAT").Take(2).ToArray();
                var rates = vat.Length == 1 ? vat[0].Elements(ram + "RateApplicablePercent").Take(2).ToArray() : [];
                var gross = vat.Length == 1 ? vat[0].Elements(ram + "GrandTotalAmount").Take(2).ToArray() : [];
                if (net.Length != 1 || rates.Length != 1 || gross.Length != 1 ||
                    !FrenchInvoice15VatInclusiveSupplement.Number(net[0], 2, currencies[0].Value, out var netAmount) ||
                    !FrenchInvoice15VatInclusiveSupplement.Number(rates[0], 2, null, out var rate) || rate < 0 ||
                    !FrenchInvoice15VatInclusiveSupplement.Number(gross[0], 2, currencies[0].Value, out var inclusive)) return false;
                return FrenchInvoice15VatInclusiveSupplement.CompareRounded(inclusive * 100 * Scale, (100 * Scale + rate) * 10_000, netAmount / 10_000) == true;
            }
            for (var index = 0; index < adjustments.Length; index++)
            {
                var adjustment = adjustments[index];
                FrenchInvoice15VatInclusiveAdjustmentFact? fact = null;
                if (usable && evidence!.Adjustments!.TryGetValue(index, out fact)) seen.Add(index);
                if (fact is null)
                {
                    if (!seen.Contains(index) && SourceConsistent(adjustment)) continue;
                    complete = false;
                    continue;
                }
                if (!fact.UsesVatInclusiveMethod)
                {
                    if (fact.UblInclusiveAmount is not null) complete = false;
                    continue;
                }
                if (isCii && fact.UblInclusiveAmount is not null) { complete = false; continue; }
                if (fact.VatCharged is null)
                {
                    if (SourceConsistent(adjustment)) continue;
                    complete = false;
                    continue;
                }
                if (fact.VatCharged == false) continue;
                var containers = isCii ? adjustment.Elements(ram + "ChargeIndicator").Take(2).ToArray() : [];
                var flags = isCii ? (containers.Length == 1 ? containers[0].Elements(udt + "Indicator").Take(2).ToArray() : []) : adjustment.Elements(cbc + "ChargeIndicator").Take(2).ToArray();
                var net = adjustment.Elements(isCii ? ram + "ActualAmount" : cbc + "Amount").Take(2).ToArray();
                var taxes = isCii ? adjustment.Elements(ram + "CategoryTradeTax").Take(10001).ToArray() : adjustment.Elements(cac + "TaxCategory").Take(10001).ToArray();
                if (flags.Length != 1 || flags[0].HasElements || flags[0].Value.Trim() is not ("true" or "false" or "1" or "0") ||
                    taxes.Length > 10000 || taxes.Any(tax =>
                    {
                        var schemes = isCii ? [] : tax.Elements(cac + "TaxScheme").Take(2).ToArray();
                        var types = isCii ? tax.Elements(ram + "TypeCode").Take(2).ToArray() :
                            schemes.Length == 1 ? schemes[0].Elements(cbc + "ID").Take(2).ToArray() : [];
                        return types.Length != 1 || types[0].HasElements || string.IsNullOrWhiteSpace(types[0].Value);
                    })) { complete = false; continue; }
                var vat = taxes.Where(tax => isCii ? (string?)tax.Element(ram + "TypeCode") == "VAT" :
                    (string?)tax.Element(cac + "TaxScheme")?.Element(cbc + "ID") == "VAT").Take(2).ToArray();
                var rates = vat.Length == 1 ? vat[0].Elements(isCii ? ram + "RateApplicablePercent" : cbc + "Percent").Take(2).ToArray() : [];
                var gross = isCii && vat.Length == 1 ? vat[0].Elements(ram + "GrandTotalAmount").Take(2).ToArray() : [];
                BigInteger inclusive = 0;
                if (net.Length != 1 || rates.Length != 1 || vat.Length != 1 || currencies.Length != 1 ||
                    !FrenchInvoice15VatInclusiveSupplement.Number(net[0], 2, currencies[0].Value, out var netAmount) ||
                    !FrenchInvoice15VatInclusiveSupplement.Number(rates[0], 2, null, out var rate) || rate < 0 ||
                    (isCii ? gross.Length != 1 || !FrenchInvoice15VatInclusiveSupplement.Number(gross[0], 2, currencies[0].Value, out inclusive) :
                        !FrenchInvoice15VatInclusiveSupplement.Number(fact.UblInclusiveAmount, 2, out inclusive)))
                { complete = false; continue; }
                var result = FrenchInvoice15VatInclusiveSupplement.CompareRounded(inclusive * 100 * Scale, (100 * Scale + rate) * 10_000, netAmount / 10_000);
                if (result is null) { complete = false; continue; }
                if (result == false)
                {
                    var position = (IXmlLineInfo)adjustment;
                    issues.Add(new Issue("france-invoice-1.5", "warning", "The document adjustment differs from its rounded VAT-inclusive amount divided by the VAT factor.", profile == Fx ? "BR-FXEXT-20" : "BR-FREXT-20")
                    {
                        Line = position.HasLineInfo() ? position.LineNumber : null,
                        Column = position.HasLineInfo() ? position.LinePosition : null
                    });
                    if (issues.Count >= 1000) { complete = false; break; }
                }
            }
            if (usable && evidence!.Adjustments!.Keys.Any(index => index < 0 || !seen.Contains(index))) complete = false;
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "Some document adjustments require input-bound VAT-inclusive facts or unambiguous amounts."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "VAT-inclusive document adjustments could not be assessed.")]);
}
