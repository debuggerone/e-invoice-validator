using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchVatInclusiveTotalCases
{
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        static string Cii(string profile, string total) => "<r:CrossIndustryInvoice xmlns:r=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:a=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\" xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>" + profile + "</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeSettlement><a:SpecifiedTradeSettlementLineMonetarySummation><a:GrandTotalAmount>120.00</a:GrandTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem><a:ApplicableHeaderTradeSettlement><a:InvoiceCurrencyCode>EUR</a:InvoiceCurrencyCode><a:SpecifiedTradeAllowanceCharge><a:ChargeIndicator><u:Indicator>false</u:Indicator></a:ChargeIndicator><a:CategoryTradeTax><a:TypeCode>VAT</a:TypeCode><a:GrandTotalAmount>12.00</a:GrandTotalAmount></a:CategoryTradeTax></a:SpecifiedTradeAllowanceCharge><a:SpecifiedTradeSettlementHeaderMonetarySummation><a:GrandTotalAmount>" + total + "</a:GrandTotalAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>";
        static string Ubl(string total) => "<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:CustomizationID>" + Ctc + "</cbc:CustomizationID><cbc:ID>INV</cbc:ID><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode><cac:AllowanceCharge><cbc:ChargeIndicator>false</cbc:ChargeIndicator></cac:AllowanceCharge><cac:LegalMonetaryTotal><cbc:TaxInclusiveAmount>" + total + "</cbc:TaxInclusiveAmount></cac:LegalMonetaryTotal><cac:InvoiceLine><cbc:ID>L1</cbc:ID></cac:InvoiceLine></Invoice>";
        static FrenchInvoice15VatInclusiveTotalEvidence Evidence(string document) => new(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(document))), "EUR", true);
        static FrenchInvoice15BusinessResult Check(string document, FrenchInvoice15VatInclusiveTotalEvidence? evidence) => FrenchInvoice15VatInclusiveTotalSupplement.Check(Encoding.UTF8.GetBytes(document), evidence);
        foreach (var profile in new[] { Ctc, Fx })
        {
            var valid = Cii(profile, "108.00");
            var wrong = Cii(profile, "107.99");
            var rule = profile == Ctc ? "BR-FREXT-23" : "BR-FXEXT-23";
            check(Check(valid, Evidence(valid)) is { Complete: true, Issues.Count: 0 } && Check(wrong, Evidence(wrong)).Issues.Any(i => i.Rule == rule && i.Severity == "information"), "VAT-inclusive total includes the line and subtracts the allowance");
            check(!Check(valid, Evidence(wrong)).Complete && !Check(valid, Evidence(valid) with { CurrencyCode = "USD" }).Complete && !Check(valid, null).Complete, "VAT-inclusive total requires input-bound method and currency evidence");
            var context = new FrenchInvoiceContext15Evidence(null, null, null) { VatInclusiveTotal = Evidence(wrong) };
            check(composite.CheckInvoice(Encoding.UTF8.GetBytes(wrong), false, null, context: context).Issues.Any(i => i.Rule == rule), "Composite preserves VAT-inclusive total findings");
        }
        var ubl = Ubl("108.00");
        var ublEvidence = Evidence(ubl) with { UblLineAmounts = new Dictionary<string, string> { ["L1"] = "120.00" }, UblAdjustmentAmounts = new Dictionary<int, string> { [0] = "12.00" } };
        check(Check(ubl, ublEvidence) is { Complete: true, Issues.Count: 0 } && !Check(ubl, ublEvidence with { UblAdjustmentAmounts = null }).Complete && !Check(ubl, ublEvidence with { UblLineAmounts = new Dictionary<string, string> { ["L1"] = "120.00", ["extra"] = "1.00" } }).Complete, "UBL inclusive total requires exactly the supplied contributor amounts");
    }
}
