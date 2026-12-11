using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchVatInclusiveAdjustmentCases
{
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        static string Cii(string profile, string flag, string net, string gross) => "<r:CrossIndustryInvoice xmlns:r=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:a=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\" xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>" + profile + "</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:InvoiceCurrencyCode>EUR</a:InvoiceCurrencyCode><a:SpecifiedTradeAllowanceCharge><a:ChargeIndicator><u:Indicator>" + flag + "</u:Indicator></a:ChargeIndicator><a:ActualAmount>" + net + "</a:ActualAmount><a:CategoryTradeTax><a:TypeCode>VAT</a:TypeCode><a:RateApplicablePercent>20</a:RateApplicablePercent><a:GrandTotalAmount>" + gross + "</a:GrandTotalAmount></a:CategoryTradeTax></a:SpecifiedTradeAllowanceCharge></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>";
        static string Ubl(string flag, string net) => "<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:CustomizationID>" + Ctc + "</cbc:CustomizationID><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode><cac:AllowanceCharge><cbc:ChargeIndicator>" + flag + "</cbc:ChargeIndicator><cbc:Amount>" + net + "</cbc:Amount><cac:TaxCategory><cbc:Percent>20</cbc:Percent><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:AllowanceCharge></Invoice>";
        static FrenchInvoice15VatInclusiveAdjustmentEvidence Evidence(string document, FrenchInvoice15VatInclusiveAdjustmentFact fact) =>
            new(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(document))), "EUR", new Dictionary<int, FrenchInvoice15VatInclusiveAdjustmentFact> { [0] = fact });
        static FrenchInvoice15BusinessResult Check(string document, FrenchInvoice15VatInclusiveAdjustmentEvidence? evidence) =>
            FrenchInvoice15VatInclusiveAdjustmentSupplement.Check(Encoding.UTF8.GetBytes(document), evidence);
        var fact = new FrenchInvoice15VatInclusiveAdjustmentFact(true, true);
        foreach (var profile in new[] { Ctc, Fx })
        foreach (var flag in new[] { "true", "false" })
        {
            var rule = profile == Ctc ? "BR-FREXT-20" : "BR-FXEXT-20";
            var valid = Cii(profile, flag, "10.00", "12.00");
            var mismatch = Cii(profile, flag, "10.01", "12.00");
            var rounded = Cii(profile, flag, "1.03", "1.23");
            var negative = Cii(profile, flag, "-1.03", "-1.23");
            check(Check(valid, Evidence(valid, fact)).Complete && Check(valid, Evidence(valid, fact)).Issues.Count == 0 &&
                Check(rounded, Evidence(rounded, fact)) is { Complete: true, Issues.Count: 0 } &&
                Check(negative, Evidence(negative, fact)) is { Complete: true, Issues.Count: 0 } &&
                Check(mismatch, Evidence(mismatch, fact)).Issues.Any(i => i.Rule == rule && i.Severity == "warning"),
                "VAT-inclusive document adjustments use source amounts and signed midpoint rounding");
            var start = mismatch.IndexOf("<a:SpecifiedTradeAllowanceCharge>", StringComparison.Ordinal);
            var end = mismatch.IndexOf("</a:SpecifiedTradeAllowanceCharge>", start, StringComparison.Ordinal) + "</a:SpecifiedTradeAllowanceCharge>".Length;
            var partialXml = mismatch.Replace("</a:ApplicableHeaderTradeSettlement>", mismatch[start..end] + "</a:ApplicableHeaderTradeSettlement>");
            var partial = Check(partialXml, Evidence(partialXml, fact));
            check(!partial.Complete && partial.Issues.Any(i => i.Rule == rule),
                "A known document adjustment mismatch survives missing evidence for another adjustment");
            var context = new FrenchInvoiceContext15Evidence(null, null, null) { VatInclusiveAdjustments = Evidence(mismatch, fact) };
            var combined = composite.CheckInvoice(Encoding.UTF8.GetBytes(mismatch), false, null, context: context);
            check(combined.Issues.Any(i => i.Rule == rule) && Check(valid, null).Complete && !Check(mismatch, null).Complete &&
                !Check(valid, Evidence(mismatch, fact)).Complete && Check(valid, Evidence(valid, fact with { VatCharged = null })).Complete &&
                Check(valid, Evidence(valid, fact with { VatCharged = false })).Complete,
                "VAT adjustment applicability is input-bound and composite diagnostics are preserved");
        }
        var ubl = Ubl("true", "10.00");
        var ublFact = fact with { UblInclusiveAmount = "12.00" };
        var duplicateScheme = ubl.Replace("</cac:TaxScheme>", "</cac:TaxScheme><cac:TaxScheme/>");
        check(Check(ubl, Evidence(ubl, ublFact)).Complete && !Check(ubl, Evidence(ubl, fact)).Complete &&
            !Check(ubl, Evidence(ubl, ublFact) with { CurrencyCode = "USD" }).Complete &&
            !Check(duplicateScheme, Evidence(duplicateScheme, ublFact)).Complete,
            "UBL requires a caller-supplied inclusive amount bound to the exact input and currency");
        var mismatchUbl = Ubl("false", "10.01");
        check(Check(mismatchUbl, Evidence(mismatchUbl, ublFact)).Issues.Any(i => i.Rule == "BR-FREXT-20"),
            "UBL allowance checks use the same VAT-inclusive formula");
    }
}
