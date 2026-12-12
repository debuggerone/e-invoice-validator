using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks selected published 1.4 euro accounting requirements for non-EUR invoices (BR-FR-CO-12).</summary>
public static class FrenchInvoice14EuroAccountingSupplement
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
            var isUbl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!isCii && !isUbl) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            var profile = profiles[0].Value;
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile is ("urn:factur-x.eu:1p0:basicwl" or "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic" or "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"))) return Incomplete();
            XElement[] currencies, accounting, amounts;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                var totals = settlements.Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Take(2).ToArray();
                if (tx.Length != 1 || settlements.Length != 1 || totals.Length > 1) return Incomplete();
                currencies = settlements.Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
                accounting = settlements.Elements(ram + "TaxCurrencyCode").Take(2).ToArray();
                amounts = totals.Elements(ram + "TaxTotalAmount").Take(10001).ToArray();
            }
            else
            {
                currencies = root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray();
                accounting = root.Elements(cbc + "TaxCurrencyCode").Take(2).ToArray();
                amounts = root.Elements(cac + "TaxTotal").Elements(cbc + "TaxAmount").Take(10001).ToArray();
            }
            if (currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value)) return Incomplete();
            if (currencies[0].Value == "EUR") return new(true, []);
            var issues = new List<Issue>();
            var complete = true;
            void Missing(string message) => issues.Add(new Issue("france-invoice-1.4", "error", message, "BR-FR-CO-12"));
            if (accounting.Length > 1 || accounting.Any(c => c.HasElements)) complete = false;
            else if (accounting.Length == 0 || accounting[0].Value != "EUR") Missing("A non-euro invoice requires EUR as its VAT accounting currency.");
            if (amounts.Length > 10000 || amounts.Any(a => a.HasElements || string.IsNullOrWhiteSpace((string?)a.Attribute("currencyID")))) complete = false;
            else
            {
                var euros = amounts.Where(a => (string?)a.Attribute("currencyID") == "EUR").Take(2).ToArray();
                if (euros.Length == 0) Missing("A non-euro invoice requires a VAT total expressed in EUR.");
                else if (euros.Length > 1 || !FrenchCdar15Supplement.ValidAmount(euros[0].Value)) complete = false;
                else if (!isCii)
                {
                    var group = euros[0].Parent;
                    if (group is null || group.Elements(cbc + "TaxAmount").Take(2).Count() != 1) complete = false;
                    else
                    {
                        var subtotals = group.Elements(cac + "TaxSubtotal").Take(10001).ToArray();
                        // The core profile maps an unclassified accounting total by
                        // currency; extended profiles can contain non-VAT taxes.
                        if (subtotals.Length > 10000 || (subtotals.Length == 0 && profile != "urn:cen.eu:en16931:2017")) complete = false;
                        else foreach (var subtotal in subtotals)
                        {
                            var categories = subtotal.Elements(cac + "TaxCategory").Take(2).ToArray();
                            if (categories.Length != 1 || !FrenchInvoice14VatScheme.TryClassify(categories[0], false, out var vat) || !vat) { complete = false; break; }
                        }
                    }
                }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "The euro accounting currency or VAT total could not be established unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Euro accounting requirements could not be assessed unambiguously.")]);
}
