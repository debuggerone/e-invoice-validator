// Regression cases for CII VAT-inclusive line recommendations.

using System.Text;
using System.Security.Cryptography;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchVatInclusiveCases
{
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        var evidence = new Dictionary<string, FrenchInvoice15VatInclusiveLine> { ["L1"] = new(true, true) };
        foreach (var profile in new[] { Ctc, Fx })
        {
            var rule18 = profile == Ctc ? "BR-FREXT-18" : "BR-FXEXT-18";
            var rule19 = profile == Ctc ? "BR-FREXT-19" : "BR-FXEXT-19";
            var good = Document(profile);
            var valid = Check(good, evidence);
            check(valid.Complete && valid.Issues.Count == 0, "VAT-inclusive calculations match");
            var badPrice = Check(Document(profile, grossPrice: "6.10"), evidence);
            check(badPrice.Complete && Has(badPrice, rule18) && !Has(badPrice, rule19), "VAT-inclusive gross calculation uses price and quantity");
            var badNet = Check(Document(profile, net: "10.01"), evidence);
            check(badNet.Complete && Has(badNet, rule19) && !Has(badNet, rule18), "VAT-inclusive net calculation uses the VAT rate");
            var adjustments = Check(Document(profile, gross: "10.80", net: "9.00", charge: "1.20", allowance: "2.40"), evidence);
            check(adjustments.Complete && adjustments.Issues.Count == 0, "VAT-inclusive charges and allowances retain their signs");
            var negative = Check(Document(profile, gross: "-12.00", net: "-10.00", quantity: "-2"), evidence);
            check(negative.Complete && negative.Issues.Count == 0, "Negative quantities and amounts are supported");
            var nonEur = Check(good.Replace(">EUR<", ">USD<"), evidence);
            check(nonEur.Complete && nonEur.Issues.Count == 0, "Inclusive-price recommendations use the declared non-EUR currency");
            var midpoint = Check(Document(profile, gross: "10.05", net: "8.38", grossPrice: "10.05", quantity: "1"), evidence);
            check(midpoint.Complete && !Has(midpoint, rule19), "Positive midpoint rounds away from zero");
            var negativeMidpoint = Check(Document(profile, gross: "-10.05", net: "-8.38", grossPrice: "10.05", quantity: "-1"), evidence);
            check(negativeMidpoint.Complete && !Has(negativeMidpoint, rule19), "Negative midpoint rounds away from zero");
            var incorrectNegativeMidpoint = Check(Document(profile, gross: "-10.05", net: "-8.37", grossPrice: "10.05", quantity: "-1"), evidence);
            check(incorrectNegativeMidpoint.Complete && Has(incorrectNegativeMidpoint, rule19), "Negative midpoint is not rounded towards zero");
            var noVat = new Dictionary<string, FrenchInvoice15VatInclusiveLine> { ["L1"] = new(true, false) };
            var lineMidpoint = Check(Document(profile, gross: "5.03", grossPrice: "5.025", quantity: "1"), noVat);
            var lineNegativeMidpoint = Check(Document(profile, gross: "-5.03", grossPrice: "5.025", quantity: "-1"), noVat);
            var lineWrongMidpoint = Check(Document(profile, gross: "-5.02", grossPrice: "5.025", quantity: "-1"), noVat);
            var negativeZeroMidpoint = Check(Document(profile, gross: "-0.01", grossPrice: "0.005", quantity: "-1"), noVat);
            check(lineMidpoint.Complete && lineNegativeMidpoint.Complete && lineWrongMidpoint.Complete &&
                negativeZeroMidpoint.Complete && !Has(negativeZeroMidpoint, rule18) &&
                !Has(lineMidpoint, rule18) && !Has(lineNegativeMidpoint, rule18) && Has(lineWrongMidpoint, rule18),
                "Inclusive line amount midpoint rounding is symmetric around zero");
            var noMethod = Check(good, null);
            check(noMethod.Complete && noMethod.Issues.All(i => i.Severity != "warning") && !Check(Document(profile, grossPrice: "6.10"), null).Complete, "Source-consistent line calculations need no method assumption; unknown-applicability mismatches remain incomplete");
            var noVatStatus = Check(good, new Dictionary<string, FrenchInvoice15VatInclusiveLine> { ["L1"] = new(true, null) });
            check(noVatStatus.Complete && !Has(noVatStatus, rule19) && !Check(Document(profile, net: "10.01"), new Dictionary<string, FrenchInvoice15VatInclusiveLine> { ["L1"] = new(true, null) }).Complete, "Source-consistent net amounts need no VAT treatment assumption");
            var notInclusive = Check(Document(profile, grossPrice: "99"), new Dictionary<string, FrenchInvoice15VatInclusiveLine> { ["L1"] = new(false, null) });
            check(notInclusive.Complete && notInclusive.Issues.Count == 0, "An explicitly non-inclusive line is not assessed as inclusive");
            var noGrossAdjustment = Document(profile, charge: "1.20").Replace("<ram:CategoryTradeTax><ram:TypeCode>VAT</ram:TypeCode><ram:GrandTotalAmount>1.20</ram:GrandTotalAmount></ram:CategoryTradeTax>", "");
            var incompleteAdjustment = Check(noGrossAdjustment, evidence);
            check(!incompleteAdjustment.Complete && !Has(incompleteAdjustment, rule18), "Missing inclusive adjustment does not produce a guessed result");
            var invalidBasis = Check(Document(profile, basis: "0"), evidence);
            check(!invalidBasis.Complete && !Has(invalidBasis, rule18), "A zero price basis is incomplete");
            var mismatchedCurrency = Check(good.Replace("<ram:GrandTotalAmount>6.00", "<ram:GrandTotalAmount currencyID=\"USD\">6.00"), evidence);
            check(!mismatchedCurrency.Complete && !Has(mismatchedCurrency, rule18), "Inclusive prices cannot use a different currency");
            var nonVatPrice = Check(good.Replace("<ram:IncludedTradeTax><ram:TypeCode>VAT</ram:TypeCode>", "<ram:IncludedTradeTax><ram:TypeCode>OTH</ram:TypeCode>"), evidence);
            check(!nonVatPrice.Complete && !Has(nonVatPrice, rule18), "A non-VAT tax amount is not treated as a VAT-inclusive price");
            var duplicateRate = Check(good.Replace("<ram:RateApplicablePercent>20</ram:RateApplicablePercent>", "<ram:RateApplicablePercent>20</ram:RateApplicablePercent><ram:RateApplicablePercent>10</ram:RateApplicablePercent>"), evidence);
            check(!duplicateRate.Complete && !Has(duplicateRate, rule19), "Duplicate VAT rates are not silently selected");
            var wrongLine = Check(good, new Dictionary<string, FrenchInvoice15VatInclusiveLine> { ["other"] = new(true, true) });
            check(!wrongLine.Complete && wrongLine.Issues.All(i => i.Severity != "warning"), "Evidence must bind to an invoice line");
        }
        var ctx = new FrenchInvoiceContext15Evidence(null, null, null) { VatInclusiveLines = evidence };
        var compositeResult = composite.CheckInvoice(Encoding.UTF8.GetBytes(Document(Ctc, grossPrice: "6.10")), false, null, context: ctx);
        check(compositeResult.Issues.Any(i => i.Rule == "BR-FREXT-18" && i.Severity == "warning"), "The composite applies supplied VAT-inclusive evidence");
        var ubl = "<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\"/>";
        check(!Check(ubl, evidence).Complete, "Unassigned UBL inclusive-price mappings remain incomplete");
        foreach (var syntax in new[] { "Invoice", "CreditNote" })
        {
            var ublInvoice = UblDocument(syntax);
            var ublEvidence = UblEvidence(ublInvoice, "12.00", "6.00", []);
            var ublValid = Check(ublInvoice, ublEvidence);
            check(ublValid.Complete && ublValid.Issues.Count == 0, "UBL calculations use input-bound external inclusive amounts");
            var wrongUnit = Check(ublInvoice, UblEvidence(ublInvoice, "12.00", "6.10", []));
            check(wrongUnit.Complete && Has(wrongUnit, "BR-FREXT-18") && !Has(wrongUnit, "BR-FREXT-19"), "UBL inclusive unit price is compared with quantity");
            var wrongGross = Check(ublInvoice, UblEvidence(ublInvoice, "12.02", "6.00", []));
            check(wrongGross.Complete && Has(wrongGross, "BR-FREXT-18") && Has(wrongGross, "BR-FREXT-19"), "UBL gross amount affects both recommendations");
            var onlyGross = Check(ublInvoice, UblEvidence(ublInvoice, "12.02", null, []));
            check(!onlyGross.Complete && !Has(onlyGross, "BR-FREXT-18") && Has(onlyGross, "BR-FREXT-19"), "UBL net calculation remains independent when unit-price evidence is absent");
            var adjusted = UblDocument(syntax, net: "9.00", adjustments: true);
            var adjustedResult = Check(adjusted, UblEvidence(adjusted, "10.80", "6.00", ["1.20", "2.40"]));
            check(adjustedResult.Complete && adjustedResult.Issues.Count == 0, "UBL external adjustments use XML order and indicators");
            var missingAdjustment = Check(adjusted, UblEvidence(adjusted, "10.80", "6.00", ["1.20"]));
            check(!missingAdjustment.Complete && !Has(missingAdjustment, "BR-FREXT-18"), "Missing UBL adjustment evidence cannot produce a calculated warning");
            var tampered = Check(ublInvoice.Replace("<cbc:ID>INV-1", "<cbc:ID>INV-2"), ublEvidence);
            check(!tampered.Complete && tampered.Issues.All(i => i.Severity != "warning"), "UBL amounts are bound to exact invoice bytes");
            var currencyConflict = new Dictionary<string, FrenchInvoice15VatInclusiveLine>
            {
                ["L1"] = new(true, true) { UblAmounts = new(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ublInvoice))), "USD", "12.00", "6.00", []) }
            };
            check(!Check(ublInvoice, currencyConflict).Complete, "External UBL amounts must use the invoice currency");
            var midpointInvoice = UblDocument(syntax, net: "-8.38", quantity: "-1");
            var midpointResult = Check(midpointInvoice, UblEvidence(midpointInvoice, "-10.05", "10.05", []));
            check(midpointResult.Complete && midpointResult.Issues.Count == 0, "UBL negative midpoint rounds away from zero");
        }
    }

    private static FrenchInvoice15BusinessResult Check(string xml, IReadOnlyDictionary<string, FrenchInvoice15VatInclusiveLine>? evidence) =>
        FrenchInvoice15VatInclusiveSupplement.Check(Encoding.UTF8.GetBytes(xml), evidence);
    private static bool Has(FrenchInvoice15BusinessResult result, string rule) => result.Issues.Any(i => i.Rule == rule && i.Severity == "warning");

    private static IReadOnlyDictionary<string, FrenchInvoice15VatInclusiveLine> UblEvidence(string xml, string? lineAmount, string? unitPrice, IReadOnlyList<string>? adjustments) =>
        new Dictionary<string, FrenchInvoice15VatInclusiveLine>
        {
            ["L1"] = new(true, true)
            {
                UblAmounts = new(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(xml))), "EUR", lineAmount, unitPrice, adjustments)
            }
        };

    private static string UblDocument(string syntax, string net = "10.00", string quantity = "2", bool adjustments = false)
    {
        var quantityName = syntax == "Invoice" ? "InvoicedQuantity" : "CreditedQuantity";
        var adjustmentXml = adjustments ? "<cac:AllowanceCharge><cbc:ChargeIndicator>true</cbc:ChargeIndicator></cac:AllowanceCharge><cac:AllowanceCharge><cbc:ChargeIndicator>false</cbc:ChargeIndicator></cac:AllowanceCharge>" : "";
        return "<" + syntax + " xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:" + syntax + "-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:CustomizationID>" + Ctc + "</cbc:CustomizationID><cbc:ID>INV-1</cbc:ID><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode><cac:" + syntax + "Line><cbc:ID>L1</cbc:ID><cbc:" + quantityName + " unitCode=\"C62\">" + quantity + "</cbc:" + quantityName + "><cbc:LineExtensionAmount currencyID=\"EUR\">" + net + "</cbc:LineExtensionAmount>" + adjustmentXml + "<cac:Item><cac:ClassifiedTaxCategory><cbc:Percent>20</cbc:Percent><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:ClassifiedTaxCategory></cac:Item><cac:Price><cbc:BaseQuantity unitCode=\"C62\">1</cbc:BaseQuantity></cac:Price></cac:" + syntax + "Line></" + syntax + ">";
    }

    private static string Document(string profile, string gross = "12.00", string net = "10.00", string grossPrice = "6.00", string quantity = "2", string basis = "1", string? charge = null, string? allowance = null)
    {
        string Adjustment(bool chargeFlag, string? value) => value is null ? "" :
            "<ram:SpecifiedTradeAllowanceCharge><ram:ChargeIndicator><udt:Indicator>" + (chargeFlag ? "true" : "false") + "</udt:Indicator></ram:ChargeIndicator><ram:CategoryTradeTax><ram:TypeCode>VAT</ram:TypeCode><ram:GrandTotalAmount>" + value + "</ram:GrandTotalAmount></ram:CategoryTradeTax></ram:SpecifiedTradeAllowanceCharge>";
        return "<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:ram=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\" xmlns:udt=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\"><rsm:ExchangedDocumentContext><ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>" + profile + "</ram:ID></ram:GuidelineSpecifiedDocumentContextParameter></rsm:ExchangedDocumentContext><rsm:SupplyChainTradeTransaction><ram:IncludedSupplyChainTradeLineItem><ram:AssociatedDocumentLineDocument><ram:LineID>L1</ram:LineID></ram:AssociatedDocumentLineDocument><ram:SpecifiedLineTradeAgreement><ram:NetPriceProductTradePrice><ram:ChargeAmount>5.00</ram:ChargeAmount><ram:BasisQuantity unitCode=\"C62\">" + basis + "</ram:BasisQuantity><ram:IncludedTradeTax><ram:TypeCode>VAT</ram:TypeCode><ram:GrandTotalAmount>" + grossPrice + "</ram:GrandTotalAmount></ram:IncludedTradeTax></ram:NetPriceProductTradePrice></ram:SpecifiedLineTradeAgreement><ram:SpecifiedLineTradeDelivery><ram:BilledQuantity unitCode=\"C62\">" + quantity + "</ram:BilledQuantity></ram:SpecifiedLineTradeDelivery><ram:SpecifiedLineTradeSettlement><ram:ApplicableTradeTax><ram:TypeCode>VAT</ram:TypeCode><ram:RateApplicablePercent>20</ram:RateApplicablePercent></ram:ApplicableTradeTax>" + Adjustment(true, charge) + Adjustment(false, allowance) + "<ram:SpecifiedTradeSettlementLineMonetarySummation><ram:LineTotalAmount>" + net + "</ram:LineTotalAmount><ram:GrandTotalAmount>" + gross + "</ram:GrandTotalAmount></ram:SpecifiedTradeSettlementLineMonetarySummation></ram:SpecifiedLineTradeSettlement></ram:IncludedSupplyChainTradeLineItem><ram:ApplicableHeaderTradeSettlement><ram:InvoiceCurrencyCode>EUR</ram:InvoiceCurrencyCode></ram:ApplicableHeaderTradeSettlement></rsm:SupplyChainTradeTransaction></rsm:CrossIndustryInvoice>";
    }
}
