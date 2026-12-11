using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchStandardVatCalculationCases
{
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        static string Tax() => "<a:TypeCode>VAT</a:TypeCode><a:CategoryCode>S</a:CategoryCode><a:RateApplicablePercent>20</a:RateApplicablePercent>";
        static string Cii(string profile, string vat, string currency = "EUR", bool allowance = false, bool logistics = false) => "<r:CrossIndustryInvoice xmlns:r=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:a=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\" xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>" + profile + "</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeSettlement><a:ApplicableTradeTax>" + Tax() + "</a:ApplicableTradeTax><a:SpecifiedTradeSettlementLineMonetarySummation><a:LineTotalAmount>100.00</a:LineTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem><a:ApplicableHeaderTradeSettlement><a:InvoiceCurrencyCode>" + currency + "</a:InvoiceCurrencyCode><a:ApplicableTradeTax>" + Tax() + "<a:BasisAmount>100.00</a:BasisAmount><a:CalculatedAmount>" + vat + "</a:CalculatedAmount></a:ApplicableTradeTax>" + (allowance ? "<a:SpecifiedTradeAllowanceCharge><a:ChargeIndicator><u:Indicator>false</u:Indicator></a:ChargeIndicator><a:ActualAmount>1.00</a:ActualAmount><a:CategoryTradeTax>" + Tax() + "</a:CategoryTradeTax></a:SpecifiedTradeAllowanceCharge>" : "") + (logistics ? "<a:SpecifiedLogisticsServiceCharge><a:AppliedAmount>1.00</a:AppliedAmount><a:AppliedTradeTax>" + Tax() + "</a:AppliedTradeTax></a:SpecifiedLogisticsServiceCharge>" : "") + "</a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>";
        static string Ubl(string vat) => "<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:CustomizationID>" + Ctc + "</cbc:CustomizationID><cbc:ID>INV</cbc:ID><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode><cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">" + vat + "</cbc:TaxAmount><cac:TaxSubtotal><cbc:TaxableAmount>100.00</cbc:TaxableAmount><cbc:TaxAmount>" + vat + "</cbc:TaxAmount><cac:TaxCategory><cbc:ID>S</cbc:ID><cbc:Percent>20</cbc:Percent><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal><cac:InvoiceLine><cbc:ID>L1</cbc:ID><cbc:LineExtensionAmount>100.00</cbc:LineExtensionAmount><cac:Item><cac:ClassifiedTaxCategory><cbc:ID>S</cbc:ID><cbc:Percent>20</cbc:Percent><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:ClassifiedTaxCategory></cac:Item></cac:InvoiceLine></Invoice>";
        static FrenchInvoice15BusinessResult Check(string value, FrenchInvoice15CurrencyPrecision? precision = null) => FrenchInvoice15StandardVatCalculation.Check(Encoding.UTF8.GetBytes(value), precision);
        foreach (var (profile, rule) in new[] { (Ctc, "BR-FREXT-S-09"), (Fx, "BR-FXEXT-S-09") })
        {
            var valid = Cii(profile, "20.01");
            var wrong = Cii(profile, "20.02");
            check(Check(valid) is { Complete: true, Issues.Count: 0 } && Check(wrong).Issues.Any(i => i.Rule == rule) && composite.CheckInvoice(Encoding.UTF8.GetBytes(wrong), false, null).Issues.Any(i => i.Rule == rule), "Standard VAT uses the contributor-count boundary and composite integration");
            check(Check(Cii(profile, "20.02", allowance: true)) is { Complete: true, Issues.Count: 0 } && Check(Cii(profile, "20.03", allowance: true)).Issues.Any(i => i.Rule == rule), "A matching document adjustment expands the source tolerance");
            check(Check(Cii(profile, "21.00", "JPY"), new("JPY", 0)) is { Complete: true, Issues.Count: 0 } && Check(Cii(profile, "22.00", "JPY"), new("JPY", 0)).Issues.Any(i => i.Rule == rule) && !Check(Cii(profile, "21.00", "JPY")).Complete, "Currency minor-unit precision determines the tolerance");
        }
        check(Check(Cii(Fx, "20.02", logistics: true)) is { Complete: true, Issues.Count: 0 }, "Factur-X logistics count as contributors");
        var ubl = Ubl("20.02");
        check(Check(ubl).Issues.Any(i => i.Rule == "BR-FREXT-S-09") && Check(Ubl("20.01")) is { Complete: true, Issues.Count: 0 }, "UBL standard VAT uses mapped subtotals and line amounts");
        var ambiguous = Cii(Ctc, "20.02").Replace("<a:CategoryCode>S</a:CategoryCode>", "<a:CategoryCode>S</a:CategoryCode><a:CategoryCode>Z</a:CategoryCode>");
        check(!Check(ambiguous).Complete && !Check(ambiguous).Issues.Any(i => i.Rule == "BR-FREXT-S-09"), "Ambiguous VAT categories do not produce guessed tolerance findings");
    }
}
