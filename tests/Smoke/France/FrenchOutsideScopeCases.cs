using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchOutsideScopeCases
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string BasicWl = "urn:factur-x.eu:1p0:basicwl";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        static string Tax(string kind, string cat) => "<a:" + kind + "><a:TypeCode>VAT</a:TypeCode><a:CategoryCode>" + cat + "</a:CategoryCode></a:" + kind + ">";
        static string Cii(string profile, bool outside, bool second, bool line, bool allowance, bool charge) {
            var o = outside ? Tax("ApplicableTradeTax", "O") : "";
            var s = second ? Tax("ApplicableTradeTax", "S") : "";
            var l = line ? "<a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeSettlement>" + Tax("ApplicableTradeTax", "S") + "</a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem>" : "";
            string Adj(bool enabled, string flag) => !enabled ? "" : "<a:SpecifiedTradeAllowanceCharge><a:ChargeIndicator><u:Indicator>" + flag + "</u:Indicator></a:ChargeIndicator>" + Tax("CategoryTradeTax", "S") + "</a:SpecifiedTradeAllowanceCharge>";
            return "<r:CrossIndustryInvoice xmlns:r=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:a=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\" xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>" + profile + "</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:SupplyChainTradeTransaction>" + l + "<a:ApplicableHeaderTradeSettlement>" + o + s + Adj(allowance, "false") + Adj(charge, "true") + "</a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>";
        }
        static FrenchInvoice15BusinessResult Check(string value) => FrenchInvoice15OutsideScopeSupplement.Check(Encoding.UTF8.GetBytes(value));
        var all = Cii(En, true, true, true, true, true);
        var result = Check(all);
        foreach (var rule in new[] { "BR-O-11", "BR-O-12", "BR-O-13", "BR-O-14" })
            check(result.Issues.Any(i => i.Rule == rule) && composite.CheckInvoice(Encoding.UTF8.GetBytes(all), false, null).Issues.Any(i => i.Rule == rule), "Core out-of-scope VAT exclusions are independently reported");
        check(Check(Cii(En, false, true, true, true, true)) is { Complete: true, Issues.Count: 0 } &&
            !Check(Cii(Ctc, true, true, true, true, true)).Issues.Any(i => i.Rule is "BR-O-11" or "BR-O-12" or "BR-O-13" or "BR-O-14") &&
            !Check(Cii(BasicWl, true, false, true, false, false)).Issues.Any(i => i.Rule == "BR-O-12"), "Out-of-scope exclusions follow applicability and profile");
        var ubl = "<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:CustomizationID>" + En + "</cbc:CustomizationID><cac:TaxTotal><cac:TaxSubtotal><cac:TaxCategory><cbc:ID>O</cbc:ID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal><cac:AllowanceCharge><cbc:ChargeIndicator>true</cbc:ChargeIndicator><cac:TaxCategory><cbc:ID>S</cbc:ID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:AllowanceCharge></Invoice>";
        check(Check(ubl).Issues.Any(i => i.Rule == "BR-O-14"), "UBL out-of-scope breakdown checks document charges");
        var ambiguous = all.Replace("<u:Indicator>false</u:Indicator>", "<u:Indicator>unknown</u:Indicator>");
        check(!Check(ambiguous).Complete && Check(ambiguous).Issues.Any(i => i.Rule == "BR-O-11") && !Check(ambiguous).Issues.Any(i => i.Rule == "BR-O-13"), "Unknown adjustment indicator does not suppress independent exclusions");
    }
}
