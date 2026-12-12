using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Published 1.4 prohibitions on exemption reasons for selected VAT categories.</summary>
public static class FrenchInvoice14VatReasonProhibition
{
    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            if (!isCii && root.Name != XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") && root.Name != XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2")) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            const string en = "urn:cen.eu:en16931:2017";
            const string ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
            const string extended = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
            const string basicWl = "urn:factur-x.eu:1p0:basicwl";
            var profile = profiles[0].Value;
            if (profile is not (en or ctc) && !(isCii && profile is (extended or basicWl))) return Incomplete();
            // These prohibitions are disabled in CII EXTENDED-CTC-FR and
            // Factur-X EXTENDED. UBL CTC retains only the L and M rules.
            if (isCii && profile is (ctc or extended)) return new(true, []);
            XElement[] taxes;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (tx.Length != 1 || settlements.Length > 1) return Incomplete();
                taxes = settlements.Elements(ram + "ApplicableTradeTax").Take(10001).ToArray();
            }
            else taxes = root.Elements(cac + "TaxTotal").Elements(cac + "TaxSubtotal").Elements(cac + "TaxCategory").Take(10001).ToArray();
            if (taxes.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            foreach (var tax in taxes)
            {
                var categories = tax.Elements(isCii ? ram + "CategoryCode" : cbc + "ID").Take(10001).ToArray();
                if (categories.Length > 10000) { complete = false; continue; }
                foreach (var field in categories.Take(10000))
                {
                    if (field.HasElements) { complete = false; continue; }
                    var category = isCii ? field.Value : field.Value.Trim(' ', '\t', '\r', '\n');
                    var rule = category switch { "S" => "BR-S-10", "Z" => "BR-Z-10", "L" => "BR-AF-10", "M" => "BR-AG-10", _ => null };
                    if (rule is null || (!isCii && profile == ctc && category is "S" or "Z")) continue;
                    if (!(isCii && (profile == basicWl || category is "S" or "Z")))
                    {
                        if (!FrenchInvoice14VatScheme.TryClassify(tax, isCii, out var vat)) { complete = false; continue; }
                        if (!vat) continue;
                    }
                    if (!tax.Elements(isCii ? ram + "ExemptionReason" : cbc + "TaxExemptionReason").Any() &&
                        !tax.Elements(isCii ? ram + "ExemptionReasonCode" : cbc + "TaxExemptionReasonCode").Any()) continue;
                    if (issues.Count >= 999) { complete = false; continue; }
                    issues.Add(new Issue("france-invoice-1.4", "error", "This VAT category must not have an exemption reason or reason code.", rule));
                }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some VAT exemption reason contexts are ambiguous."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.4", "information", "VAT exemption reason prohibitions could not be assessed unambiguously.")]);
}
