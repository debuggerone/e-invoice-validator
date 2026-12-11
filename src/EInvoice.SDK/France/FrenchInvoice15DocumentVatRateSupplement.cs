using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks mapped document adjustment VAT rates against the applicable French invoice category rules.</summary>
public static class FrenchInvoice15DocumentVatRateSupplement
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string BasicWl = "urn:factur-x.eu:1p0:basicwl";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) return Incomplete();
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            var isUbl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!isCii && !isUbl) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            var profile = profiles[0].Value;
            if (profile != En && profile != Ctc && !(isCii && profile is (BasicWl or Basic or Fx))) return Incomplete();
            XElement[] adjustments;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Length == 1 ? tx[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray() : [];
                if (settlements.Length != 1) return Incomplete();
                adjustments = settlements[0].Elements(ram + "SpecifiedTradeAllowanceCharge").Take(10001).ToArray();
            }
            else adjustments = root.Elements(cac + "AllowanceCharge").Take(10001).ToArray();
            if (adjustments.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            foreach (var adjustment in adjustments)
            {
                var containers = isCii ? adjustment.Elements(ram + "ChargeIndicator").Take(2).ToArray() : [];
                var flags = isCii ? containers.Length == 1 ? containers[0].Elements(udt + "Indicator").Take(2).ToArray() : [] : adjustment.Elements(cbc + "ChargeIndicator").Take(2).ToArray();
                if (flags.Length != 1 || flags[0].HasElements || flags[0].Value.Trim() is not ("true" or "false" or "1" or "0")) { complete = false; continue; }
                var charge = flags[0].Value.Trim() is "true" or "1";
                var taxes = adjustment.Elements(isCii ? ram + "CategoryTradeTax" : cac + "TaxCategory").Take(10001).ToArray();
                if (taxes.Length > 10000 || taxes.Any(tax => !FrenchInvoice15VatAssignment.TryIsVatTax(tax, isCii, out _))) { complete = false; continue; }
                var vat = taxes.Where(tax => FrenchInvoice15VatAssignment.TryIsVatTax(tax, isCii, out var isVat) && isVat).Take(2).ToArray();
                if (vat.Length == 0) continue;
                if (vat.Length > 1) { complete = false; continue; }
                var categories = vat[0].Elements(isCii ? ram + "CategoryCode" : cbc + "ID").Take(2).ToArray();
                if (categories.Length != 1 || categories[0].HasElements || string.IsNullOrWhiteSpace(categories[0].Value)) { complete = false; continue; }
                var category = categories[0].Value;
                var prefix = category switch { "S" => "BR-S-", "E" => "BR-E-", "AE" => "BR-AE-", "K" => "BR-IC-", "G" => "BR-G-", "O" => "BR-O-", "Z" => "BR-Z-", "L" when profile != BasicWl => "BR-IG-", "M" when profile != BasicWl => "BR-IP-", _ => null };
                var rule = prefix is null ? null : prefix + (charge ? "07" : "06");
                if (rule is null) continue;
                var rates = vat[0].Elements(isCii ? ram + "RateApplicablePercent" : cbc + "Percent").Take(2).ToArray();
                if (category != "O" && (rates.Length > 1 || rates.Any(rate => rate.HasElements))) { complete = false; continue; }
                var invalid = category == "O" ? rates.Length != 0 : rates.Length == 0;
                if (rates.Length == 1 && category != "O")
                {
                    if (!FrenchInvoice15VatInclusiveSupplement.Number(rates[0], 6, null, out var value)) { complete = false; continue; }
                    invalid = category == "S" ? value <= 0 : category is ("L" or "M") ? value < 0 : value != 0;
                }
                if (!invalid) continue;
                var position = (IXmlLineInfo)vat[0];
                issues.Add(new Issue("france-invoice-1.5", "error", category == "O" ? "An out-of-scope document adjustment must not specify a VAT rate." : "The document adjustment VAT rate does not meet its VAT category requirement.", rule)
                {
                    Line = position.HasLineInfo() ? position.LineNumber : null,
                    Column = position.HasLineInfo() ? position.LinePosition : null
                });
                if (issues.Count >= 1000) { complete = false; break; }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "Some document adjustment VAT rates could not be assessed unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.5", "information", "Document adjustment VAT rates could not be assessed.")]);
}
