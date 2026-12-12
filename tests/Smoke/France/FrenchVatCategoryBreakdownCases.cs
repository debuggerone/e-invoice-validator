using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchVatCategoryBreakdownCases
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string BasicWl = "urn:factur-x.eu:1p0:basicwl";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        static string Cii(string profile, string category, string? amount, string? reason) => "<r:CrossIndustryInvoice xmlns:r=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:a=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>" + profile + "</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:ApplicableTradeTax><a:TypeCode>VAT</a:TypeCode><a:CategoryCode>" + category + "</a:CategoryCode>" + (amount is null ? "" : "<a:CalculatedAmount>" + amount + "</a:CalculatedAmount>") + (reason is null ? "" : "<a:ExemptionReason>" + reason + "</a:ExemptionReason>") + "</a:ApplicableTradeTax></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>";
        static string Ubl(string syntax, string profile, string category, string? amount, string? reason) => "<" + syntax + " xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:" + syntax + "-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:CustomizationID>" + profile + "</cbc:CustomizationID><cac:TaxTotal><cac:TaxSubtotal>" + (amount is null ? "" : "<cbc:TaxAmount>" + amount + "</cbc:TaxAmount>") + "<cac:TaxCategory><cbc:ID>" + category + "</cbc:ID>" + (reason is null ? "" : "<cbc:TaxExemptionReason>" + reason + "</cbc:TaxExemptionReason>") + "<cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal></" + syntax + ">";
        static FrenchInvoice15BusinessResult Check(string value) => FrenchInvoice15VatCategoryBreakdownSupplement.Check(Encoding.UTF8.GetBytes(value));
        foreach (var (category, rule) in new[] { ("Z", "BR-Z-09"), ("E", "BR-E-09"), ("AE", "BR-AE-09"), ("K", "BR-IC-09"), ("G", "BR-G-09"), ("O", "BR-O-09") })
        foreach (var syntax in new[] { "CII", "Invoice", "CreditNote" })
        {
            var reason = category is "E" or "AE" or "K" or "G" or "O" ? "Exempt" : null;
            var valid = syntax == "CII" ? Cii(En, category, "0.00", reason) : Ubl(syntax, En, category, "0.00", reason);
            var invalid = syntax == "CII" ? Cii(En, category, "1.00", reason) : Ubl(syntax, En, category, "1.00", reason);
            var missing = syntax == "CII" ? Cii(En, category, null, reason) : Ubl(syntax, En, category, null, reason);
            check(!Check(valid).Issues.Any(i => i.Rule == rule) && Check(invalid).Issues.Any(i => i.Rule == rule) && Check(missing).Issues.Any(i => i.Rule == rule), "Zero-tax VAT categories require zero amounts in both invoice syntaxes");
            check(composite.CheckInvoice(Encoding.UTF8.GetBytes(invalid), false, null).Issues.Any(i => i.Rule == rule), "Composite retains VAT breakdown zero-amount findings");
        }
        foreach (var profile in new[] { BasicWl, Ctc, Fx })
            check(Check(Cii(profile, "G", "1.00", null)).Issues.Any(i => i.Rule == "BR-G-09") && Check(Cii(profile, "E", "0.00", null)).Issues.Any(i => i.Rule == "BR-E-10"), "Zero-tax and exempt-reason rules apply across CII profiles");
        foreach (var category in new[] { "S", "Z" })
        {
            var rule = category == "S" ? "BR-S-10" : "BR-Z-10";
            check(Check(Cii(En, category, "0.00", "Reason")).Issues.Any(i => i.Rule == rule) && !Check(Cii(Ctc, category, "0.00", "Reason")).Issues.Any(i => i.Rule == rule), "Reason prohibitions follow the profile matrix");
        }
        check(Check(Cii(En, "L", "0.00", "Reason")).Issues.Any(i => i.Rule == "BR-IG-10") &&
            !Check(Cii(Ctc, "L", "0.00", "Reason")).Issues.Any(i => i.Rule == "BR-IG-10") &&
            Check(Cii(Ctc, "M", "0.00", "Reason")).Issues.Any(i => i.Rule == "BR-IP-10") &&
            !Check(Cii(BasicWl, "M", "0.00", "Reason")).Issues.Any(i => i.Rule == "BR-IP-10"), "Island-tax exemption-reason prohibitions follow profile applicability");
        check(Check(Ubl("Invoice", Ctc, "E", "0.00", null)).Issues.Any(i => i.Rule == "BR-E-10") &&
            !Check(Ubl("Invoice", Ctc, "E", "0.00", "Exempt")).Issues.Any(i => i.Rule == "BR-E-10") &&
            !Check(Cii(Ctc, "G", "invalid", null)).Complete && Check(Cii(Ctc, "G", "1.00", null).Replace("<a:TypeCode>VAT</a:TypeCode>", "<a:TypeCode>AAA</a:TypeCode>")).Issues.Count == 0,
            "Exemption presence, invalid numeric values and non-VAT taxes are distinguished");
    }
}
