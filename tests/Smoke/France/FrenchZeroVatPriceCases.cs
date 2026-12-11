// Regression cases for zero-VAT price-pair comparisons.

using System.Text;
using System.Security.Cryptography;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchZeroVatPriceCases
{
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        FrenchInvoice15BusinessResult Check(string document) => FrenchInvoice15ZeroVatPriceSupplement.Check(Encoding.UTF8.GetBytes(document));
        foreach (var profile in new[] { Ctc, Fx })
        {
            var rule = profile == Ctc ? "BR-FREXT-26" : "BR-FXEXT-26";
            var xml = Document(profile);
            var valid = Check(xml);
            check(valid.Complete && valid.Issues.Count == 0, "All zero-VAT applied price and adjustment pairs match");
            foreach (var amount in new[] { "10.00", "11.00", "2.00", "1.00" })
            {
                var mismatch = Check(xml.Replace("<ram:GrandTotalAmount>" + amount + "</ram:GrandTotalAmount>", "<ram:GrandTotalAmount>99.00</ram:GrandTotalAmount>"));
                check(mismatch.Complete && mismatch.Issues.Any(i => i.Rule == rule && i.Severity == "information"),
                    "A zero-VAT mismatch is reported for each price or adjustment pair");
            }
            var nonzero = Check(xml.Replace("<ram:RateApplicablePercent>0</ram:RateApplicablePercent>", "<ram:RateApplicablePercent>20</ram:RateApplicablePercent>"));
            var exactNonzeroXml = xml.Replace("<ram:RateApplicablePercent>0</ram:RateApplicablePercent>", "<ram:RateApplicablePercent>20</ram:RateApplicablePercent>")
                .Replace("<ram:CategoryCode>Z</ram:CategoryCode>", "<ram:CategoryCode>S</ram:CategoryCode>")
                .Replace("<ram:GrandTotalAmount>10.00</ram:GrandTotalAmount>", "<ram:GrandTotalAmount>12.00</ram:GrandTotalAmount>")
                .Replace("<ram:GrandTotalAmount>11.00</ram:GrandTotalAmount>", "<ram:GrandTotalAmount>13.20</ram:GrandTotalAmount>")
                .Replace("<ram:GrandTotalAmount>2.00</ram:GrandTotalAmount>", "<ram:GrandTotalAmount>2.40</ram:GrandTotalAmount>")
                .Replace("<ram:GrandTotalAmount>1.00</ram:GrandTotalAmount>", "<ram:GrandTotalAmount>1.20</ram:GrandTotalAmount>");
            var exactNonzero = Check(exactNonzeroXml);
            var nonzeroRounded = Check(exactNonzeroXml.Replace("<ram:GrandTotalAmount>12.00</ram:GrandTotalAmount>", "<ram:GrandTotalAmount>12.01</ram:GrandTotalAmount>"));
            var unknownCategory = Check(exactNonzeroXml.Replace("<ram:CategoryCode>S</ram:CategoryCode>", ""));
            check(exactNonzero.Complete && exactNonzero.Issues.Count == 0 && !nonzeroRounded.Complete && !unknownCategory.Complete &&
                !nonzeroRounded.Issues.Any(i => i.Rule == rule), "Exact nonzero-VAT price and adjustment pairs are consistent without assuming rounding");
            var outsideScope = xml.Replace("<ram:CategoryCode>Z</ram:CategoryCode>", "<ram:CategoryCode>O</ram:CategoryCode>").Replace("<ram:RateApplicablePercent>0</ram:RateApplicablePercent>", "");
            var outsideBad = outsideScope.Replace("<ram:GrandTotalAmount>10.00</ram:GrandTotalAmount>", "<ram:GrandTotalAmount>9.00</ram:GrandTotalAmount>");
            var outsideRate = outsideScope.Replace("<ram:CategoryCode>O</ram:CategoryCode>", "<ram:CategoryCode>O</ram:CategoryCode><ram:RateApplicablePercent>0</ram:RateApplicablePercent>");
            check(Check(outsideScope) is { Complete: true, Issues.Count: 0 } && Check(outsideBad).Issues.Any(i => i.Rule == rule) && !Check(outsideRate).Complete,
                "Outside-scope VAT category derives no VAT from the required absent rate");
            var noRate = Check(xml.Replace("<ram:RateApplicablePercent>0</ram:RateApplicablePercent>", ""));
            var duplicateVat = Check(xml.Replace("<ram:IncludedTradeTax>", "<ram:IncludedTradeTax><ram:TypeCode>VAT</ram:TypeCode><ram:GrandTotalAmount>1</ram:GrandTotalAmount></ram:IncludedTradeTax><ram:IncludedTradeTax>"));
            var typed = Check(xml.Replace("<ram:GrossPriceProductTradePrice>", "<ram:GrossPriceProductTradePrice><ram:TypeCode>AAK</ram:TypeCode>"));
            var localDifferentRate = Check(xml.Replace("<ram:CategoryTradeTax><ram:TypeCode>VAT</ram:TypeCode>", "<ram:CategoryTradeTax><ram:TypeCode>VAT</ram:TypeCode><ram:RateApplicablePercent>20</ram:RateApplicablePercent>"));
            var roundingAmbiguous = Check(xml.Replace("<ram:GrandTotalAmount>10.00</ram:GrandTotalAmount>", "<ram:GrandTotalAmount>10.004</ram:GrandTotalAmount>"));
            check(!nonzero.Complete && !noRate.Complete && !duplicateVat.Complete && !typed.Complete && !localDifferentRate.Complete &&
                !roundingAmbiguous.Complete && !roundingAmbiguous.Issues.Any(i => i.Rule == rule) &&
                !nonzero.Issues.Any(i => i.Rule == rule), "Unresolved VAT treatments, rounding and typed prices remain incomplete");
            var mixed = xml.Replace("<ram:GrandTotalAmount>10.00</ram:GrandTotalAmount>", "<ram:GrandTotalAmount>9.00</ram:GrandTotalAmount>")
                .Replace("<ram:ActualAmount>2.00</ram:ActualAmount>", "<ram:ActualAmount>bad</ram:ActualAmount>");
            var partial = Check(mixed);
            check(!partial.Complete && partial.Issues.Any(i => i.Rule == rule), "An independent price mismatch survives an ambiguous adjustment");
        }
        var fxSource = Document(Fx).Replace("<ram:IncludedSupplyChainTradeLineItem>", "<ram:IncludedSupplyChainTradeLineItem><ram:AssociatedDocumentLineDocument><ram:LineID>L1</ram:LineID></ram:AssociatedDocumentLineDocument>");
        const string typedNet = "<ram:NetPriceProductTradePrice><ram:TypeCode>AAK</ram:TypeCode><ram:ChargeAmount>10.00</ram:ChargeAmount><ram:IncludedTradeTax><ram:TypeCode>VAT</ram:TypeCode><ram:GrandTotalAmount>12.00</ram:GrandTotalAmount></ram:IncludedTradeTax></ram:NetPriceProductTradePrice>";
        const string typedGross = "<ram:GrossPriceProductTradePrice><ram:TypeCode>AAL</ram:TypeCode><ram:ChargeAmount>11.00</ram:ChargeAmount><ram:AppliedTradeAllowanceCharge><ram:ChargeIndicator><udt:Indicator>false</udt:Indicator></ram:ChargeIndicator><ram:ActualAmount>2.00</ram:ActualAmount><ram:CategoryTradeTax><ram:TypeCode>VAT</ram:TypeCode><ram:GrandTotalAmount>2.00</ram:GrandTotalAmount></ram:CategoryTradeTax></ram:AppliedTradeAllowanceCharge><ram:IncludedTradeTax><ram:TypeCode>VAT</ram:TypeCode><ram:GrandTotalAmount>11.00</ram:GrandTotalAmount></ram:IncludedTradeTax></ram:GrossPriceProductTradePrice>";
        var typedXml = fxSource.Replace("</ram:SpecifiedLineTradeAgreement>", typedNet + typedGross + "</ram:SpecifiedLineTradeAgreement>");
        FrenchInvoice15TypedPriceVatEvidence Evidence(string document) => new(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(document))), "EUR",
            new Dictionary<string, FrenchInvoice15TypedPriceVatLine> { ["L1"] = new(
                new Dictionary<string, FrenchInvoice15TypedPriceVatTreatment> { ["AAK"] = new("20", "S") },
                new Dictionary<string, FrenchInvoice15TypedPriceVatTreatment> { ["AAL"] = new("0", "Z") }) });
        FrenchInvoice15BusinessResult TypedCheck(string document, FrenchInvoice15TypedPriceVatEvidence? evidence) =>
            FrenchInvoice15ZeroVatPriceSupplement.Check(Encoding.UTF8.GetBytes(document), evidence);
        var typedValid = TypedCheck(typedXml, Evidence(typedXml));
        var mismatchXml = typedXml.Replace("<ram:GrandTotalAmount>2.00</ram:GrandTotalAmount></ram:CategoryTradeTax>", "<ram:GrandTotalAmount>9.00</ram:GrandTotalAmount></ram:CategoryTradeTax>");
        var typedMismatch = TypedCheck(mismatchXml, Evidence(mismatchXml));
        var nonzeroMismatch = typedXml.Replace("<ram:GrandTotalAmount>12.00</ram:GrandTotalAmount>", "<ram:GrandTotalAmount>12.01</ram:GrandTotalAmount>");
        check(typedValid.Complete && typedValid.Issues.Count == 0 && !TypedCheck(typedXml, null).Complete &&
            !TypedCheck(typedXml, Evidence(mismatchXml)).Complete && typedMismatch.Complete &&
            typedMismatch.Issues.Any(i => i.Rule == "BR-FXEXT-26" && i.Message.Contains("caller-supplied", StringComparison.Ordinal)) &&
            !TypedCheck(nonzeroMismatch, Evidence(nonzeroMismatch)).Complete,
            "Typed net and gross price pairs use input-bound treatment without assuming a historical VAT rate or rounding");
        var sourceNet = typedNet.Replace("<ram:TypeCode>VAT</ram:TypeCode>", "<ram:TypeCode>VAT</ram:TypeCode><ram:CategoryCode>S</ram:CategoryCode><ram:RateApplicablePercent>20</ram:RateApplicablePercent>");
        var sourceGross = typedGross.Replace("<ram:TypeCode>VAT</ram:TypeCode>", "<ram:TypeCode>VAT</ram:TypeCode><ram:CategoryCode>Z</ram:CategoryCode><ram:RateApplicablePercent>0</ram:RateApplicablePercent>");
        var sourceTyped = fxSource.Replace("</ram:SpecifiedLineTradeAgreement>", sourceNet + sourceGross + "</ram:SpecifiedLineTradeAgreement>");
        var outsideTypedGross = sourceGross.Replace("<ram:CategoryCode>Z</ram:CategoryCode><ram:RateApplicablePercent>0</ram:RateApplicablePercent>", "<ram:CategoryCode>O</ram:CategoryCode>");
        var outsideTypedXml = fxSource.Replace("</ram:SpecifiedLineTradeAgreement>", sourceNet + outsideTypedGross + "</ram:SpecifiedLineTradeAgreement>");
        check(TypedCheck(outsideTypedXml, null) is { Complete: true, Issues.Count: 0 }, "Typed outside-scope source treatment is inferred without a rate");
        var sourceOnly = TypedCheck(sourceTyped, null);
        var sourceMismatchXml = sourceTyped.Replace("<ram:GrandTotalAmount>2.00</ram:GrandTotalAmount></ram:CategoryTradeTax>", "<ram:GrandTotalAmount>9.00</ram:GrandTotalAmount></ram:CategoryTradeTax>");
        var sourceMismatch = TypedCheck(sourceMismatchXml, null);
        var conflictingTreatment = sourceTyped.Replace("<ram:CategoryCode>Z</ram:CategoryCode><ram:RateApplicablePercent>0</ram:RateApplicablePercent><ram:GrandTotalAmount>2.00", "<ram:CategoryCode>S</ram:CategoryCode><ram:RateApplicablePercent>20</ram:RateApplicablePercent><ram:GrandTotalAmount>2.00");
        check(sourceOnly.Complete && sourceOnly.Issues.Count == 0 && sourceMismatch.Complete &&
            sourceMismatch.Issues.Any(i => i.Rule == "BR-FXEXT-26" && i.Message.Contains("source VAT treatment", StringComparison.Ordinal)) &&
            !TypedCheck(conflictingTreatment, null).Complete,
            "Typed prices with explicit consistent source VAT treatments can be checked without external evidence");
        var staleEvidence = Evidence(typedXml);
        var independent = TypedCheck(sourceMismatchXml, staleEvidence);
        check(!independent.Complete && independent.Issues.Any(i => i.Rule == "BR-FXEXT-26" && i.Message.Contains("source VAT treatment", StringComparison.Ordinal)),
            "Source-established typed price findings survive stale unrelated evidence");
        var typedContext = new FrenchInvoiceContext15Evidence(null, null, null) { TypedPriceVat = Evidence(mismatchXml) };
        var compositeTyped = composite.CheckInvoice(Encoding.UTF8.GetBytes(mismatchXml), false, null, context: typedContext);
        check(compositeTyped.Issues.Any(i => i.Rule == "BR-FXEXT-26" && i.Message.Contains("caller-supplied", StringComparison.Ordinal)),
            "The composite retains independently identified typed-price findings");
        var duplicateTyped = typedXml.Replace("</ram:SpecifiedLineTradeAgreement>", typedNet + "</ram:SpecifiedLineTradeAgreement>");
        var unrelatedEvidence = Evidence(typedXml) with { Lines = new Dictionary<string, FrenchInvoice15TypedPriceVatLine> { ["OTHER"] = Evidence(typedXml).Lines["L1"] } };
        var partialTyped = mismatchXml.Replace("<ram:GrandTotalAmount>10.00</ram:GrandTotalAmount>", "<ram:GrandTotalAmount>9.00</ram:GrandTotalAmount>");
        var partialResult = TypedCheck(partialTyped, Evidence(partialTyped));
        check(!TypedCheck(duplicateTyped, Evidence(duplicateTyped)).Complete && !TypedCheck(typedXml, unrelatedEvidence).Complete &&
            partialResult.Issues.Count(i => i.Rule == "BR-FXEXT-26") >= 2,
            "Duplicate or unrelated typed facts are incomplete while independent findings remain available");
        var ubl = "<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:CustomizationID>" + Ctc + "</cbc:CustomizationID></Invoice>";
        check(!Check(ubl).Complete, "Unmapped UBL inclusive price fields are not inferred");
    }

    private static string Document(string profile)
    {
        string Inclusive(string amount) => "<ram:IncludedTradeTax><ram:TypeCode>VAT</ram:TypeCode><ram:GrandTotalAmount>" + amount + "</ram:GrandTotalAmount></ram:IncludedTradeTax>";
        string Adjustment(string flag, string amount) => "<ram:AppliedTradeAllowanceCharge><ram:ChargeIndicator><udt:Indicator>" + flag + "</udt:Indicator></ram:ChargeIndicator><ram:ActualAmount>" + amount + "</ram:ActualAmount><ram:CategoryTradeTax><ram:TypeCode>VAT</ram:TypeCode><ram:GrandTotalAmount>" + amount + "</ram:GrandTotalAmount></ram:CategoryTradeTax></ram:AppliedTradeAllowanceCharge>";
        return "<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:ram=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\" xmlns:udt=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\"><rsm:ExchangedDocumentContext><ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>" + profile + "</ram:ID></ram:GuidelineSpecifiedDocumentContextParameter></rsm:ExchangedDocumentContext><rsm:SupplyChainTradeTransaction><ram:IncludedSupplyChainTradeLineItem><ram:SpecifiedLineTradeAgreement><ram:NetPriceProductTradePrice><ram:ChargeAmount>10.00</ram:ChargeAmount>" + Inclusive("10.00") + "</ram:NetPriceProductTradePrice><ram:GrossPriceProductTradePrice><ram:ChargeAmount>11.00</ram:ChargeAmount>" + Adjustment("false", "2.00") + Adjustment("true", "1.00") + Inclusive("11.00") + "</ram:GrossPriceProductTradePrice></ram:SpecifiedLineTradeAgreement><ram:SpecifiedLineTradeSettlement><ram:ApplicableTradeTax><ram:TypeCode>VAT</ram:TypeCode><ram:CategoryCode>Z</ram:CategoryCode><ram:RateApplicablePercent>0</ram:RateApplicablePercent></ram:ApplicableTradeTax></ram:SpecifiedLineTradeSettlement></ram:IncludedSupplyChainTradeLineItem><ram:ApplicableHeaderTradeSettlement><ram:InvoiceCurrencyCode>EUR</ram:InvoiceCurrencyCode></ram:ApplicableHeaderTradeSettlement></rsm:SupplyChainTradeTransaction></rsm:CrossIndustryInvoice>";
    }
}
