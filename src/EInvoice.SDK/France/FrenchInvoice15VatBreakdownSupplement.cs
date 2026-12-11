// Checks the VAT-inclusive breakdown relationship using source amounts and a bound calculation method.
using System.Numerics;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks selected BR-FXEXT-22 and BR-FREXT-22 VAT-inclusive breakdown relationships.</summary>
public static class FrenchInvoice15VatBreakdownSupplement
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    public static FrenchInvoice15BusinessResult Check(byte[] xml, FrenchInvoice15VatBreakdownEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) return Incomplete();
        xml = (byte[])xml.Clone();
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            var isUbl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!isCii && !isUbl) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            var profile = profiles[0].Value;
            if (profile == En || (isCii && profile == Basic)) return new(true, []);
            if (profile != Ctc && !(isCii && profile == Fx)) return Incomplete();
            XElement[] taxes, currencies;
            if (isCii)
            {
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = transactions.Length == 1 ? transactions[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray() : [];
                if (settlements.Length != 1) return Incomplete();
                taxes = settlements[0].Elements(ram + "ApplicableTradeTax").Take(10001).ToArray();
                currencies = settlements[0].Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
            }
            else
            {
                currencies = root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray();
                if (currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value) ||
                    !FrenchInvoice15UblVatTotal.TrySelect(root.Elements(cac + "TaxTotal").Take(10001).ToArray(), currencies[0].Value, out var selected) || selected?.Parent is null) return Incomplete();
                taxes = selected.Parent.Elements(cac + "TaxSubtotal").Take(10001).ToArray();
            }
            if (taxes.Length > 10000) return Incomplete();
            var usable = evidence is not null && evidence.Breakdowns is not null && evidence.Breakdowns.Count <= 10000 &&
                string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase);
            var complete = evidence is null || usable;
            var seen = new HashSet<int>();
            var issues = new List<Issue>();
            for (var index = 0; index < taxes.Length; index++)
            {
                var tax = taxes[index];
                var type = isCii ? tax.Elements(ram + "TypeCode").Take(2).ToArray() : tax.Elements(cac + "TaxCategory").Elements(cac + "TaxScheme").Elements(cbc + "ID").Take(2).ToArray();
                if (type.Length != 1 || type[0].HasElements || string.IsNullOrWhiteSpace(type[0].Value)) { complete = false; continue; }
                if (type[0].Value != "VAT") continue;
                var gross = isCii ? tax.Elements(ram + "GrandTotalAmount").Take(2).ToArray() : [];
                if (isCii && gross.Length == 0) continue;
                if (gross.Length > 1) { complete = false; continue; }
                FrenchInvoice15VatBreakdownFact? fact = null;
                if (usable && evidence!.Breakdowns!.TryGetValue(index, out fact)) seen.Add(index);
                if (fact?.PartOfVatInclusiveCalculation is null)
                {
                    // Equality is valid whether or not this amount is used in the
                    // inclusive calculation, and for every published method.
                    if (isCii && fact?.Method is null && fact?.UblInclusiveAmount is null &&
                        currencies.Length == 1 && !currencies[0].HasElements && !string.IsNullOrWhiteSpace(currencies[0].Value))
                    {
                        var sourceBasis = tax.Elements(ram + "BasisAmount").Take(2).ToArray();
                        var sourceVat = tax.Elements(ram + "CalculatedAmount").Take(2).ToArray();
                        if (sourceBasis.Length == 1 && sourceVat.Length == 1 &&
                            FrenchInvoice15VatInclusiveSupplement.Number(gross[0], 2, currencies[0].Value, out var sourceInclusive) &&
                            FrenchInvoice15VatInclusiveSupplement.Number(sourceBasis[0], 2, currencies[0].Value, out var sourceNet) &&
                            FrenchInvoice15VatInclusiveSupplement.Number(sourceVat[0], 2, currencies[0].Value, out var sourceTax) &&
                            sourceInclusive == sourceNet + sourceTax) continue;
                    }
                    complete = false;
                    continue;
                }
                if (isCii && fact.UblInclusiveAmount is not null) { complete = false; continue; }
                if (fact.PartOfVatInclusiveCalculation == false)
                {
                    if (fact.Method is not null) complete = false;
                    continue;
                }
                if (currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value)) { complete = false; continue; }
                var basis = tax.Elements(isCii ? ram + "BasisAmount" : cbc + "TaxableAmount").Take(2).ToArray();
                var amount = tax.Elements(isCii ? ram + "CalculatedAmount" : cbc + "TaxAmount").Take(2).ToArray();
                BigInteger inclusive = 0;
                var inclusiveValid = isCii ? FrenchInvoice15VatInclusiveSupplement.Number(gross[0], 2, currencies[0].Value, out inclusive) :
                    evidence!.CurrencyCode == currencies[0].Value && FrenchInvoice15VatInclusiveSupplement.Number(fact.UblInclusiveAmount, 2, out inclusive);
                if (basis.Length != 1 || amount.Length != 1 || !inclusiveValid ||
                    !FrenchInvoice15VatInclusiveSupplement.Number(basis[0], 2, currencies[0].Value, out var net) ||
                    !FrenchInvoice15VatInclusiveSupplement.Number(amount[0], 2, currencies[0].Value, out var vat))
                { complete = false; continue; }
                var delta = BigInteger.Abs(inclusive - net - vat);
                var tolerance = fact.Method switch
                {
                    "tax-first" or "net-first-difference" => 0,
                    "net-first-independent" or "independent" when profile == Fx => 10_000,
                    _ => -1
                };
                if (fact.Method is not null && tolerance < 0) { complete = false; continue; }
                if (delta == 0) continue;
                if (tolerance < 0 && profile == Ctc) tolerance = 0; // Both published French methods preserve equality.
                if (tolerance < 0 && delta <= 10_000) { complete = false; continue; }
                if (delta <= tolerance) continue;
                var position = (IXmlLineInfo)tax;
                issues.Add(new Issue("france-invoice-1.5", "information", "The VAT-inclusive breakdown differs from its taxable and VAT amounts beyond the applicable method tolerance.", profile == Fx ? "BR-FXEXT-22" : "BR-FREXT-22")
                {
                    Line = position.HasLineInfo() ? position.LineNumber : null,
                    Column = position.HasLineInfo() ? position.LinePosition : null
                });
                if (issues.Count >= 1000) { complete = false; break; }
            }
            if (usable && evidence!.Breakdowns!.Keys.Any(index => index < 0 || !seen.Contains(index))) complete = false;
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "Some VAT breakdowns require input-bound calculation-method evidence or unambiguous amounts."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "The VAT-inclusive breakdown relationship could not be assessed.")]);
}
