using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchVatPresenceCases
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        static string Tax(string kind, string category) => "<a:" + kind + "><a:TypeCode>VAT</a:TypeCode><a:CategoryCode>" + category + "</a:CategoryCode></a:" + kind + ">";
        static string Cii(string profile, string category, int breakdowns, string? subtype = null, bool logistics = false) => "<r:CrossIndustryInvoice xmlns:r=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:a=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>" + profile + "</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:SupplyChainTradeTransaction>" + (logistics ? "" : "<a:IncludedSupplyChainTradeLineItem>" + (subtype is null ? "" : "<a:AssociatedDocumentLineDocument><a:LineStatusReasonCode>" + subtype + "</a:LineStatusReasonCode></a:AssociatedDocumentLineDocument>") + "<a:SpecifiedLineTradeSettlement>" + Tax("ApplicableTradeTax", category) + "</a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem>") + "<a:ApplicableHeaderTradeSettlement>" + string.Concat(Enumerable.Repeat(Tax("ApplicableTradeTax", category), breakdowns)) + (logistics ? "<a:SpecifiedLogisticsServiceCharge>" + Tax("AppliedTradeTax", category) + "</a:SpecifiedLogisticsServiceCharge>" : "") + "</a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>";
        static string Ubl(string profile, string category, bool breakdown) => "<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:CustomizationID>" + profile + "</cbc:CustomizationID><cbc:ID>INV</cbc:ID><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode>" + (breakdown ? "<cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">0</cbc:TaxAmount><cac:TaxSubtotal><cac:TaxCategory><cbc:ID>" + category + "</cbc:ID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal>" : "") + "<cac:InvoiceLine><cbc:ID>L1</cbc:ID><cac:Item><cac:ClassifiedTaxCategory><cbc:ID>" + category + "</cbc:ID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:ClassifiedTaxCategory></cac:Item></cac:InvoiceLine></Invoice>";
        static FrenchInvoice15BusinessResult Check(string value) => FrenchInvoice15VatPresenceSupplement.Check(Encoding.UTF8.GetBytes(value));
        foreach (var (category, suffix) in new[] { ("S", "S"), ("Z", "Z"), ("E", "E"), ("AE", "AE"), ("K", "IC"), ("G", "G"), ("O", "O"), ("L", "IG"), ("M", "IP") })
        {
            foreach (var (profile, prefix) in new[] { (En, "BR-"), (Ctc, "BR-FREXT-"), (Fx, "BR-FXEXT-") })
            {
                var rule = prefix + suffix + "-01";
                var valid = Cii(profile, category, 1);
                var missing = Cii(profile, category, 0);
                check(Check(valid) is { Complete: true, Issues.Count: 0 } && Check(missing).Issues.Any(i => i.Rule == rule), "Used CII VAT categories require matching breakdowns");
                check(composite.CheckInvoice(Encoding.UTF8.GetBytes(missing), false, null).Issues.Any(i => i.Rule == rule), "Composite retains VAT presence findings");
                var duplicate = Check(Cii(profile, category, 2));
                var exactlyOne = profile == En && category is not ("S" or "L" or "M");
                check(duplicate.Issues.Any(i => i.Rule == rule) == exactlyOne, "Core exact-one and extended at-least-one requirements differ");
            }
            check(Check(Ubl(Ctc, category, false)).Issues.Any(i => i.Rule == "BR-FREXT-" + suffix + "-01") && Check(Ubl(Ctc, category, true)) is { Complete: true, Issues.Count: 0 }, "UBL VAT categories use mapped line and breakdown groups");
            check(Check(Cii(Ctc, category, 0, "GROUP")) is { Complete: true, Issues.Count: 0 } && Check(Cii(Fx, category, 0, logistics: true)).Issues.Any(i => i.Rule == "BR-FXEXT-" + suffix + "-01"), "Extended groups are excluded and Factur-X logistics are included");
        }
        var missingType = Cii(Ctc, "S", 1).Replace("<a:TypeCode>VAT</a:TypeCode>", "");
        check(!Check(missingType).Complete && !Check(missingType).Issues.Any(i => i.Rule == "BR-FREXT-S-01"), "Ambiguous tax types do not produce guessed findings");
    }
}
