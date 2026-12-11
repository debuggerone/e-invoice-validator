using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchLineVatRateCases
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        static string Cii(string profile, string category, string? rate) => "<r:CrossIndustryInvoice xmlns:r=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:a=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>" + profile + "</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeSettlement><a:ApplicableTradeTax><a:TypeCode>VAT</a:TypeCode><a:CategoryCode>" + category + "</a:CategoryCode>" + (rate is null ? "" : "<a:RateApplicablePercent>" + rate + "</a:RateApplicablePercent>") + "</a:ApplicableTradeTax></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>";
        static string Ubl(string profile, string category, string? rate) => "<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:CustomizationID>" + profile + "</cbc:CustomizationID><cac:InvoiceLine><cac:Item><cac:ClassifiedTaxCategory><cbc:ID>" + category + "</cbc:ID>" + (rate is null ? "" : "<cbc:Percent>" + rate + "</cbc:Percent>") + "<cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:ClassifiedTaxCategory></cac:Item></cac:InvoiceLine></Invoice>";
        static FrenchInvoice15BusinessResult Check(string document) => FrenchInvoice15LineVatRateSupplement.Check(Encoding.UTF8.GetBytes(document));
        foreach (var (category, rule, good, bad) in new[] { ("S", "BR-S-05", "20", "0"), ("E", "BR-E-05", "0", "1"), ("AE", "BR-AE-05", "0", "1"), ("K", "BR-IC-05", "0", "1"), ("G", "BR-G-05", "0", "1"), ("O", "BR-O-05", (string?)null, "0"), ("Z", "BR-Z-05", "0", "1"), ("L", "BR-IG-05", "0", "-1"), ("M", "BR-IP-05", "0", "-1") })
        foreach (var syntax in new[] { 0, 1 })
        {
            var valid = syntax == 0 ? Cii(En, category, good) : Ubl(En, category, good);
            var invalid = syntax == 0 ? Cii(En, category, bad) : Ubl(En, category, bad);
            check(Check(valid) is { Complete: true, Issues.Count: 0 } && Check(invalid).Issues.Any(i => i.Rule == rule && i.Severity == "error"), "Line VAT category enforces its source rate in CII and UBL");
            check(composite.CheckInvoice(Encoding.UTF8.GetBytes(invalid), false, null).Issues.Any(i => i.Rule == rule), "Composite retains line VAT category findings");
        }
        foreach (var profile in new[] { Ctc, Fx })
            check(Check(Cii(profile, "S", "0")).Issues.Any(i => i.Rule == "BR-S-05") && Check(Cii(profile, "Z", "1")) is { Complete: true, Issues.Count: 0 }, "Current rule matrix applies standard rate but excludes BR-Z-05 for extended profiles");
        var malformed = Cii(Ctc, "S", "invalid");
        var missing = Cii(Ctc, "S", null);
        var otherTax = Cii(Ctc, "S", "0").Replace("<a:TypeCode>VAT</a:TypeCode>", "<a:TypeCode>AAA</a:TypeCode>");
        var unknownTax = Cii(Ctc, "S", "0").Replace("<a:TypeCode>VAT</a:TypeCode>", "");
        check(!Check(malformed).Complete && Check(missing).Issues.Any(i => i.Rule == "BR-S-05") && Check(otherTax).Complete && !Check(otherTax).Issues.Any(i => i.Rule == "BR-S-05") && !Check(unknownTax).Complete, "Malformed or non-VAT tax treatments are not guessed");
    }
}
