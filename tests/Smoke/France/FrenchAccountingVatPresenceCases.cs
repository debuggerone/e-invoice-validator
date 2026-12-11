using System.Text;
using EInvoice.SDK.France;
using EInvoice.Validation;

namespace SmokeCases.France;

internal static class FrenchAccountingVatPresenceCases
{
    internal static void Run(Action<bool, string> check, LoadedRulePackage package)
    {
        const string ubl = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:CustomizationID>urn:cen.eu:en16931:2017</cbc:CustomizationID><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode><cbc:TaxCurrencyCode>USD</cbc:TaxCurrencyCode><cac:TaxTotal><cbc:TaxAmount currencyID="USD">4.00</cbc:TaxAmount></cac:TaxTotal></Invoice>""";
        const string cii = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>urn:cen.eu:en16931:2017</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:InvoiceCurrencyCode>EUR</a:InvoiceCurrencyCode><a:TaxCurrencyCode>USD</a:TaxCurrencyCode><a:SpecifiedTradeSettlementHeaderMonetarySummation><a:TaxTotalAmount currencyID="USD">4.00</a:TaxTotalAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var credit = ubl.Replace("<Invoice ", "<CreditNote ").Replace("</Invoice>", "</CreditNote>").Replace("schema:xsd:Invoice-2", "schema:xsd:CreditNote-2");
        foreach (var xml in new[] { ubl, credit, cii })
        {
            FrenchInvoice15BusinessResult Check(string text) => FrenchInvoice15AccountingVatPresence.Check(Encoding.UTF8.GetBytes(text));
            var valid = Check(xml);
            var missing = Check(xml.Replace("currencyID=\"USD\"", "currencyID=\"EUR\""));
            var unknownCurrency = Check(xml.Replace(" currencyID=\"USD\"", ""));
            var sameCurrency = Check(xml.Replace("<cbc:TaxCurrencyCode>USD", "<cbc:TaxCurrencyCode>EUR").Replace("<a:TaxCurrencyCode>USD", "<a:TaxCurrencyCode>EUR"));
            var noAccounting = Check(xml.Replace("<cbc:TaxCurrencyCode>USD</cbc:TaxCurrencyCode>", "").Replace("<a:TaxCurrencyCode>USD</a:TaxCurrencyCode>", ""));
            var unknownProfile = Check(xml.Replace("urn:cen.eu:en16931:2017", "urn:unknown"));
            var composite = new French15CompositeValidator(package).CheckInvoice(Encoding.UTF8.GetBytes(xml.Replace("currencyID=\"USD\"", "currencyID=\"EUR\"")), false, null);
            check(valid.Complete && valid.Issues.Count == 0 && missing.Issues.Any(i => i.Rule == "BR-53" && i.Severity == "error") &&
                !unknownCurrency.Complete && !unknownCurrency.Issues.Any(i => i.Severity == "error") && !sameCurrency.Complete &&
                noAccounting.Complete && noAccounting.Issues.Count == 0 && !unknownProfile.Complete &&
                composite.Outcome == "rejected" && composite.Issues.Any(i => i.Rule == "BR-53" && i.Severity == "error"),
                "BR-53 binds the selected accounting total to supported syntax, profile and currency");
        }
        var minimum = cii.Replace("urn:cen.eu:en16931:2017", "urn:factur-x.eu:1p0:minimum").Replace("currencyID=\"USD\"", "currencyID=\"EUR\"");
        var minimumResult = FrenchInvoice15AccountingVatPresence.Check(Encoding.UTF8.GetBytes(minimum));
        check(minimumResult.Complete && minimumResult.Issues.Count == 0, "BR-53 does not apply to the Factur-X MINIMUM profile");
        var vat = "<cac:TaxSubtotal><cbc:TaxAmount currencyID=\"USD\">1.00</cbc:TaxAmount><cac:TaxCategory><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal>";
        var other = vat.Replace(">VAT<", ">OTH<");
        var otherResult = FrenchInvoice15AccountingVatPresence.Check(Encoding.UTF8.GetBytes(ubl.Replace("</cac:TaxTotal>", other + "</cac:TaxTotal>")));
        var mixedResult = FrenchInvoice15AccountingVatPresence.Check(Encoding.UTF8.GetBytes(ubl.Replace("</cac:TaxTotal>", vat + other + "</cac:TaxTotal>")));
        check(otherResult.Complete && otherResult.Issues.Any(i => i.Rule == "BR-53" && i.Severity == "error") && !mixedResult.Complete,
            "BR-53 excludes other taxes and leaves nonzero mixed totals unresolved");
    }
}
