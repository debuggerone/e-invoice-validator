using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks mapped line VAT rates against the applicable French invoice category rules.</summary>
public static class FrenchInvoice15LineVatRateSupplement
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
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            var isUbl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!isCii && !isUbl) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            var profile = profiles[0].Value;
            if (isCii && profile == BasicWl) return new(true, []);
            if (profile != En && profile != Ctc && !(isCii && profile is (Basic or Fx))) return Incomplete();
            XElement[] lines;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                if (tx.Length != 1) return Incomplete();
                lines = tx[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
            }
            else lines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
            if (lines.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            foreach (var line in lines)
            {
                var parents = isCii ? line.Elements(ram + "SpecifiedLineTradeSettlement").Take(2).ToArray() : line.Elements(cac + "Item").Take(2).ToArray();
                if (parents.Length == 0) continue;
                if (parents.Length > 1) { complete = false; continue; }
                var taxes = parents[0].Elements(isCii ? ram + "ApplicableTradeTax" : cac + "ClassifiedTaxCategory").Take(10001).ToArray();
                if (taxes.Length > 10000 || taxes.Any(tax => !FrenchInvoice15VatAssignment.TryIsVatTax(tax, isCii, out _))) { complete = false; continue; }
                var vat = taxes.Where(tax => FrenchInvoice15VatAssignment.TryIsVatTax(tax, isCii, out var isVat) && isVat).Take(2).ToArray();
                if (vat.Length == 0) continue;
                if (vat.Length > 1) { complete = false; continue; }
                var categories = vat[0].Elements(isCii ? ram + "CategoryCode" : cbc + "ID").Take(2).ToArray();
                if (categories.Length != 1 || categories[0].HasElements || string.IsNullOrWhiteSpace(categories[0].Value)) { complete = false; continue; }
                var category = categories[0].Value;
                var rule = category switch { "S" => "BR-S-05", "E" => "BR-E-05", "AE" => "BR-AE-05", "K" => "BR-IC-05", "G" => "BR-G-05", "O" => "BR-O-05", "L" => "BR-IG-05", "M" => "BR-IP-05", "Z" when profile is En or Basic => "BR-Z-05", _ => null };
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
                issues.Add(new Issue("france-invoice-1.5", "error", category == "O" ? "An out-of-scope invoice line must not specify a VAT rate." : "The invoice line VAT rate does not meet its VAT category requirement.", rule)
                {
                    Line = position.HasLineInfo() ? position.LineNumber : null,
                    Column = position.HasLineInfo() ? position.LinePosition : null
                });
                if (issues.Count >= 1000) { complete = false; break; }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "Some line VAT rates could not be assessed unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.5", "information", "Line VAT rates could not be assessed.")]);
}
