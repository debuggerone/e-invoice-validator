using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchDocumentVatRateCases
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string BasicWl = "urn:factur-x.eu:1p0:basicwl";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        static string Cii(string profile, string category, string flag, string? rate) => "<r:CrossIndustryInvoice xmlns:r=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:a=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\" xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>" + profile + "</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:SpecifiedTradeAllowanceCharge><a:ChargeIndicator><u:Indicator>" + flag + "</u:Indicator></a:ChargeIndicator><a:CategoryTradeTax><a:TypeCode>VAT</a:TypeCode><a:CategoryCode>" + category + "</a:CategoryCode>" + (rate is null ? "" : "<a:RateApplicablePercent>" + rate + "</a:RateApplicablePercent>") + "</a:CategoryTradeTax></a:SpecifiedTradeAllowanceCharge></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>";
        static string Ubl(string syntax, string profile, string category, string flag, string? rate) => "<" + syntax + " xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:" + syntax + "-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:CustomizationID>" + profile + "</cbc:CustomizationID><cac:AllowanceCharge><cbc:ChargeIndicator>" + flag + "</cbc:ChargeIndicator><cac:TaxCategory><cbc:ID>" + category + "</cbc:ID>" + (rate is null ? "" : "<cbc:Percent>" + rate + "</cbc:Percent>") + "<cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:AllowanceCharge></" + syntax + ">";
        static FrenchInvoice15BusinessResult Check(string value) => FrenchInvoice15DocumentVatRateSupplement.Check(Encoding.UTF8.GetBytes(value));
        foreach (var (category, prefix, good, bad) in new[] { ("S", "BR-S-", "20", "0"), ("E", "BR-E-", "0", "1"), ("AE", "BR-AE-", "0", "1"), ("K", "BR-IC-", "0", "1"), ("G", "BR-G-", "0", "1"), ("O", "BR-O-", (string?)null, "0"), ("Z", "BR-Z-", "0", "1"), ("L", "BR-IG-", "0", "-1"), ("M", "BR-IP-", "0", "-1") })
        foreach (var flag in new[] { "false", "true" })
        foreach (var syntax in new[] { "CII", "Invoice", "CreditNote" })
        {
            var rule = prefix + (flag == "true" ? "07" : "06");
            var valid = syntax == "CII" ? Cii(En, category, flag, good) : Ubl(syntax, En, category, flag, good);
            var invalid = syntax == "CII" ? Cii(En, category, flag, bad) : Ubl(syntax, En, category, flag, bad);
            check(Check(valid) is { Complete: true, Issues.Count: 0 } && Check(invalid).Issues.Any(i => i.Rule == rule && i.Severity == "error"), "Document VAT category enforces its allowance or charge rate");
            check(composite.CheckInvoice(Encoding.UTF8.GetBytes(invalid), false, null).Issues.Any(i => i.Rule == rule), "Composite retains document VAT rate findings");
        }
        foreach (var profile in new[] { BasicWl, Ctc, Fx })
            check(Check(Cii(profile, "S", "false", "0")).Issues.Any(i => i.Rule == "BR-S-06") && Check(Cii(profile, "Z", "true", "1")).Issues.Any(i => i.Rule == "BR-Z-07"), "Document rate rules apply across recognized CII profiles");
        check(!Check(Cii(BasicWl, "L", "false", "-1")).Issues.Any(i => i.Rule == "BR-IG-06") && Check(Cii(Ctc, "L", "false", "-1")).Issues.Any(i => i.Rule == "BR-IG-06"), "Island-tax adjustment rates follow the profile matrix");
        var malformed = Cii(Ctc, "S", "false", "invalid");
        var missing = Cii(Ctc, "S", "false", null);
        var otherTax = Cii(Ctc, "S", "true", "0").Replace("<a:TypeCode>VAT</a:TypeCode>", "<a:TypeCode>AAA</a:TypeCode>");
        var unknownFlag = Cii(Ctc, "S", "other", "0");
        check(!Check(malformed).Complete && Check(missing).Issues.Any(i => i.Rule == "BR-S-06") && Check(otherTax).Complete && !Check(otherTax).Issues.Any(i => i.Rule == "BR-S-07") && !Check(unknownFlag).Complete, "Malformed rates and ambiguous indicators remain incomplete");
    }
}
