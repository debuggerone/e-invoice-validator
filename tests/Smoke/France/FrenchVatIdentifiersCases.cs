using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchVatIdentifiersCases
{
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
    private const string BasicWl = "urn:factur-x.eu:1p0:basicwl";
    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        static string Cii(string profile, string category, int position, string parties) {
            var tax = "<a:TypeCode>VAT</a:TypeCode><a:CategoryCode>" + category + "</a:CategoryCode>";
            var line = position == 2 ? "<a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeSettlement><a:ApplicableTradeTax>" + tax + "</a:ApplicableTradeTax></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem>" : "";
            var adjustment = position == 2 ? "" : "<a:SpecifiedTradeAllowanceCharge><a:ChargeIndicator><u:Indicator>" + (position == 4 ? "true" : "false") + "</u:Indicator></a:ChargeIndicator><a:CategoryTradeTax>" + tax + "</a:CategoryTradeTax></a:SpecifiedTradeAllowanceCharge>";
            return "<r:CrossIndustryInvoice xmlns:r=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:a=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\" xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>" + profile + "</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:SupplyChainTradeTransaction>" + line + "<a:ApplicableHeaderTradeAgreement>" + parties + "</a:ApplicableHeaderTradeAgreement><a:ApplicableHeaderTradeSettlement>" + adjustment + "</a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>";
        }
        static string Ubl(string category, int position, string parties) {
            var tax = "<cbc:ID>" + category + "</cbc:ID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme>";
            var line = position == 2 ? "<cac:InvoiceLine><cac:Item><cac:ClassifiedTaxCategory>" + tax + "</cac:ClassifiedTaxCategory></cac:Item></cac:InvoiceLine>" : "";
            var adjustment = position == 2 ? "" : "<cac:AllowanceCharge><cbc:ChargeIndicator>" + (position == 4 ? "true" : "false") + "</cbc:ChargeIndicator><cac:TaxCategory>" + tax + "</cac:TaxCategory></cac:AllowanceCharge>";
            return "<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:CustomizationID>" + Ctc + "</cbc:CustomizationID>" + parties + adjustment + line + "</Invoice>";
        }
        static FrenchInvoice15BusinessResult Check(string value) => FrenchInvoice15VatIdentifiersSupplement.Check(Encoding.UTF8.GetBytes(value));
        const string ciiParties = "<a:SellerTradeParty><a:SpecifiedTaxRegistration><a:ID schemeID=\"VA\">FR123</a:ID></a:SpecifiedTaxRegistration></a:SellerTradeParty><a:BuyerTradeParty><a:SpecifiedTaxRegistration><a:ID schemeID=\"VA\">FR456</a:ID></a:SpecifiedTaxRegistration></a:BuyerTradeParty>";
        const string ublParties = "<cac:AccountingSupplierParty><cac:Party><cac:PartyTaxScheme><cbc:CompanyID>FR123</cbc:CompanyID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:PartyTaxScheme></cac:Party></cac:AccountingSupplierParty><cac:AccountingCustomerParty><cac:Party><cac:PartyTaxScheme><cbc:CompanyID>FR456</cbc:CompanyID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:PartyTaxScheme></cac:Party></cac:AccountingCustomerParty>";
        foreach (var (category, suffix) in new[] { ("S", "S"), ("Z", "Z"), ("E", "E"), ("AE", "AE"), ("K", "IC"), ("G", "G"), ("L", "IG"), ("M", "IP") })
        foreach (var position in new[] { 2, 3, 4 })
        foreach (var syntax in new[] { 0, 1 })
        {
            var rule = "BR-" + suffix + "-0" + position;
            var valid = syntax == 0 ? Cii(Ctc, category, position, ciiParties) : Ubl(category, position, ublParties);
            var invalid = syntax == 0 ? Cii(Ctc, category, position, "") : Ubl(category, position, "");
            check(Check(valid) is { Complete: true, Issues.Count: 0 } && Check(invalid).Issues.Any(i => i.Rule == rule), "VAT category requires the mapped party identifiers for each contributor type");
            check(composite.CheckInvoice(Encoding.UTF8.GetBytes(invalid), false, null).Issues.Any(i => i.Rule == rule), "Composite retains category-dependent identifier findings");
        }
        const string ciiFiscal = "<a:SellerTradeParty><a:SpecifiedTaxRegistration><a:ID schemeID=\"FC\">123</a:ID></a:SpecifiedTaxRegistration></a:SellerTradeParty>";
        const string buyerLegal = "<a:BuyerTradeParty><a:SpecifiedLegalOrganization><a:ID>456</a:ID></a:SpecifiedLegalOrganization></a:BuyerTradeParty>";
        Console.Error.WriteLine("VAT identifier fixtures: " + System.Text.Json.JsonSerializer.Serialize(new { reverse = Check(Cii(Fx, "AE", 3, ciiFiscal + buyerLegal)), outOfScope = Check(Cii("urn:cen.eu:en16931:2017", "O", 3, "")) }));
        check(Check(Cii(Fx, "AE", 3, ciiFiscal + buyerLegal)) is { Complete: true, Issues.Count: 0 } && Check(Cii(Ctc, "K", 3, ciiFiscal + buyerLegal)).Issues.Any(i => i.Rule == "BR-IC-03"), "Reverse charge permits fiscal and buyer legal IDs; intra-community supply requires VAT IDs");
        check(Check(Cii(BasicWl, "S", 3, "")).Issues.Any(i => i.Rule == "BR-S-03"), "Document adjustment checks apply to BASIC-WL");
        check(!Check(Cii(BasicWl, "L", 3, "")).Issues.Any(i => i.Rule == "BR-IG-03") && Check(Cii(Ctc, "L", 3, "")).Issues.Any(i => i.Rule == "BR-IG-03"), "Island-tax identifier rules follow the profile matrix");
        const string en = "urn:cen.eu:en16931:2017";
        foreach (var position in new[] { 3, 4 })
        {
            var rule = "BR-O-0" + position;
            check(Check(Cii(en, "O", position, ciiParties)).Issues.Any(i => i.Rule == rule) && Check(Cii(en, "O", position, "")) is { Complete: true, Issues.Count: 0 } &&
                !Check(Cii(Ctc, "O", position, ciiParties)).Issues.Any(i => i.Rule == rule), "Out-of-scope document VAT identifier prohibitions follow the profile matrix");
        }
        var unknown = Cii(Ctc, "S", 2, ciiFiscal.Replace(" schemeID=\"FC\"", ""));
        check(!Check(unknown).Complete && !Check(unknown).Issues.Any(i => i.Rule == "BR-S-02"), "An unclassified registration leaves the requirement incomplete");
    }
}
