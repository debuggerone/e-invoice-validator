using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchStandardVatTaxableSumCases
{
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        static string Tax() => "<a:TypeCode>VAT</a:TypeCode><a:CategoryCode>S</a:CategoryCode><a:RateApplicablePercent>20</a:RateApplicablePercent>";
        static string Cii(string profile, string vat, string currency = "EUR", bool allowance = false, bool logistics = false) => "<r:CrossIndustryInvoice xmlns:r=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:a=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\" xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>" + profile + "</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeSettlement><a:ApplicableTradeTax>" + Tax() + "</a:ApplicableTradeTax><a:SpecifiedTradeSettlementLineMonetarySummation><a:LineTotalAmount>100.00</a:LineTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem><a:ApplicableHeaderTradeSettlement><a:InvoiceCurrencyCode>" + currency + "</a:InvoiceCurrencyCode><a:ApplicableTradeTax>" + Tax() + "<a:BasisAmount>100.00</a:BasisAmount><a:CalculatedAmount>" + vat + "</a:CalculatedAmount></a:ApplicableTradeTax>" + (allowance ? "<a:SpecifiedTradeAllowanceCharge><a:ChargeIndicator><u:Indicator>false</u:Indicator></a:ChargeIndicator><a:ActualAmount>1.00</a:ActualAmount><a:CategoryTradeTax>" + Tax() + "</a:CategoryTradeTax></a:SpecifiedTradeAllowanceCharge>" : "") + (logistics ? "<a:SpecifiedLogisticsServiceCharge><a:AppliedAmount>1.00</a:AppliedAmount><a:AppliedTradeTax>" + Tax() + "</a:AppliedTradeTax></a:SpecifiedLogisticsServiceCharge>" : "") + "</a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>";
        static string Ubl(string vat) => "<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:CustomizationID>" + Ctc + "</cbc:CustomizationID><cbc:ID>INV</cbc:ID><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode><cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">" + vat + "</cbc:TaxAmount><cac:TaxSubtotal><cbc:TaxableAmount>100.00</cbc:TaxableAmount><cbc:TaxAmount>" + vat + "</cbc:TaxAmount><cac:TaxCategory><cbc:ID>S</cbc:ID><cbc:Percent>20</cbc:Percent><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal><cac:InvoiceLine><cbc:ID>L1</cbc:ID><cbc:LineExtensionAmount>100.00</cbc:LineExtensionAmount><cac:Item><cac:ClassifiedTaxCategory><cbc:ID>S</cbc:ID><cbc:Percent>20</cbc:Percent><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:ClassifiedTaxCategory></cac:Item></cac:InvoiceLine></Invoice>";
        static FrenchInvoice15BusinessResult Check(string value) => FrenchInvoice15StandardVatTaxableSum.Check(Encoding.UTF8.GetBytes(value));
        foreach (var (profile, rule) in new[] { (Ctc, "BR-FREXT-S-08"), (Fx, "BR-FXEXT-S-08") })
        {
            var valid = Cii(profile, "20.00").Replace("<a:BasisAmount>100.00", "<a:BasisAmount>100.01");
            var wrong = Cii(profile, "20.00").Replace("<a:BasisAmount>100.00", "<a:BasisAmount>100.02");
            check(Check(valid) is { Complete: true, Issues.Count: 0 } && Check(wrong).Issues.Any(i => i.Rule == rule) && composite.CheckInvoice(Encoding.UTF8.GetBytes(wrong), false, null).Issues.Any(i => i.Rule == rule), "Standard taxable sum uses the source contributor-count boundary");
            var adjusted = Cii(profile, "20.00", allowance: true).Replace("<a:BasisAmount>100.00", "<a:BasisAmount>98.98");
            var badAdjusted = adjusted.Replace("<a:BasisAmount>98.98", "<a:BasisAmount>98.97");
            check(Check(adjusted) is { Complete: true, Issues.Count: 0 } && Check(badAdjusted).Issues.Any(i => i.Rule == rule), "Document allowances subtract and expand the tolerance");
            var multiRate = Cii(profile, "20.00").Replace("</a:IncludedSupplyChainTradeLineItem>", "</a:IncludedSupplyChainTradeLineItem><a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeSettlement><a:ApplicableTradeTax><a:TypeCode>VAT</a:TypeCode><a:CategoryCode>S</a:CategoryCode><a:RateApplicablePercent>10</a:RateApplicablePercent></a:ApplicableTradeTax><a:SpecifiedTradeSettlementLineMonetarySummation><a:LineTotalAmount>1.00</a:LineTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem>");
            var withReason = Cii(profile, "20.00").Replace("<a:CategoryCode>S</a:CategoryCode>", "<a:CategoryCode>S</a:CategoryCode><a:ExemptionReason>Reason</a:ExemptionReason>");
            check(!Check(multiRate).Complete && !Check(withReason).Complete, "Multiple rates and reason-aware alternatives stay incomplete");
        }
        var logistics = Cii(Fx, "20.00", logistics: true).Replace("<a:BasisAmount>100.00", "<a:BasisAmount>101.00");
        check(Check(logistics) is { Complete: true, Issues.Count: 0 }, "Factur-X logistics add to the taxable sum");
        var ubl = Ubl("20.00").Replace("<cbc:TaxableAmount>100.00", "<cbc:TaxableAmount>100.02");
        check(Check(ubl).Issues.Any(i => i.Rule == "BR-FREXT-S-08") && Check(Ubl("20.00")) is { Complete: true, Issues.Count: 0 }, "UBL standard taxable sums use mapped line amounts");
    }
}
