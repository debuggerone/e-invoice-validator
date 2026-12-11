using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchVatInclusiveTotalCases
{
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        static string Cii(string profile, string total) => "<r:CrossIndustryInvoice xmlns:r=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:a=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\" xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>" + profile + "</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeSettlement><a:SpecifiedTradeSettlementLineMonetarySummation><a:GrandTotalAmount>120.00</a:GrandTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem><a:ApplicableHeaderTradeSettlement><a:InvoiceCurrencyCode>EUR</a:InvoiceCurrencyCode><a:SpecifiedTradeAllowanceCharge><a:ChargeIndicator><u:Indicator>false</u:Indicator></a:ChargeIndicator><a:CategoryTradeTax><a:TypeCode>VAT</a:TypeCode><a:GrandTotalAmount>12.00</a:GrandTotalAmount></a:CategoryTradeTax></a:SpecifiedTradeAllowanceCharge><a:SpecifiedTradeSettlementHeaderMonetarySummation><a:GrandTotalAmount>" + total + "</a:GrandTotalAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>";
        static string Ubl(string total) => "<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:CustomizationID>" + Ctc + "</cbc:CustomizationID><cbc:ID>INV</cbc:ID><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode><cac:AllowanceCharge><cbc:ChargeIndicator>false</cbc:ChargeIndicator></cac:AllowanceCharge><cac:LegalMonetaryTotal><cbc:TaxInclusiveAmount>" + total + "</cbc:TaxInclusiveAmount></cac:LegalMonetaryTotal><cac:InvoiceLine><cbc:ID>L1</cbc:ID></cac:InvoiceLine></Invoice>";
        static FrenchInvoice15VatInclusiveTotalEvidence Evidence(string document) => new(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(document))), "EUR", true);
        static FrenchInvoice15BusinessResult Check(string document, FrenchInvoice15VatInclusiveTotalEvidence? evidence) => FrenchInvoice15VatInclusiveTotalSupplement.Check(Encoding.UTF8.GetBytes(document), evidence);
        foreach (var profile in new[] { Ctc, Fx })
        {
            var valid = Cii(profile, "108.00");
            var wrong = Cii(profile, "107.99");
            var rule = profile == Ctc ? "BR-FREXT-23" : "BR-FXEXT-23";
            check(Check(valid, Evidence(valid)) is { Complete: true, Issues.Count: 0 } && Check(wrong, Evidence(wrong)).Issues.Any(i => i.Rule == rule && i.Severity == "information"), "VAT-inclusive total includes the line and subtracts the allowance");
            check(!Check(valid, Evidence(wrong)).Complete && !Check(valid, Evidence(valid) with { CurrencyCode = "USD" }).Complete &&
                Check(valid, null) is { Complete: true, Issues.Count: 0 } && !Check(wrong, null).Complete &&
                Check(valid, Evidence(valid) with { UsesVatInclusiveTotalMethod = null }).Complete,
                "A source-exact total needs no method assumption; unknown-applicability mismatches remain incomplete");
            var context = new FrenchInvoiceContext15Evidence(null, null, null) { VatInclusiveTotal = Evidence(wrong) };
            check(composite.CheckInvoice(Encoding.UTF8.GetBytes(wrong), false, null, context: context).Issues.Any(i => i.Rule == rule), "Composite preserves VAT-inclusive total findings");
        }
        var logisticsTax = "<a:AppliedTradeTax><a:TypeCode>VAT</a:TypeCode><a:GrandTotalAmount>6.00</a:GrandTotalAmount></a:AppliedTradeTax>";
        var logistics = Cii(Fx, "114.00").Replace("<a:SpecifiedTradeSettlementHeaderMonetarySummation>", "<a:SpecifiedLogisticsServiceCharge>" + logisticsTax + "</a:SpecifiedLogisticsServiceCharge><a:SpecifiedTradeSettlementHeaderMonetarySummation>");
        check(Check(logistics, Evidence(logistics)) is { Complete: true, Issues.Count: 0 }, "Factur-X logistics inclusive amounts contribute to the total");
        var ambiguous = logistics.Replace(logisticsTax, logisticsTax + "<a:AppliedTradeTax><a:TypeCode>AAA</a:TypeCode></a:AppliedTradeTax>");
        var authenticated = Evidence(ambiguous) with { CiiLogisticsAmounts = new Dictionary<int, string> { [0] = "6.00" } };
        check(!Check(ambiguous, Evidence(ambiguous)).Complete && Check(ambiguous, authenticated) is { Complete: true, Issues.Count: 0 } &&
            !Check(ambiguous, authenticated with { InputSha256 = Evidence(logistics).InputSha256 }).Complete &&
            !Check(ambiguous, authenticated with { CiiLogisticsAmounts = new Dictionary<int, string> { [1] = "6.00" } }).Complete,
            "Ambiguous logistics amounts require evidence bound to the exact input and charge position");
        var wrongLogistics = authenticated with { CiiLogisticsAmounts = new Dictionary<int, string> { [0] = "5.99" } };
        check(Check(ambiguous, wrongLogistics).Issues.Any(i => i.Rule == "BR-FXEXT-23"), "Authenticated logistics totals participate in the Factur-X equation");
        var ctcLogistics = Cii(Ctc, "108.00").Replace("<a:SpecifiedTradeSettlementHeaderMonetarySummation>", "<a:SpecifiedLogisticsServiceCharge>" + logisticsTax + "</a:SpecifiedLogisticsServiceCharge><a:SpecifiedTradeSettlementHeaderMonetarySummation>");
        check(Check(ctcLogistics, Evidence(ctcLogistics)) is { Complete: true, Issues.Count: 0 }, "CTC total equation does not include Factur-X-only logistics amounts");
        foreach (var profile in new[] { Ctc, Fx })
        {
            var nonVatAdjustment = Cii(profile, "108.00").Replace("<a:TypeCode>VAT</a:TypeCode>", "<a:TypeCode>AAA</a:TypeCode>");
            check(Check(nonVatAdjustment, Evidence(nonVatAdjustment)) is { Complete: true, Issues.Count: 0 }, "A single non-VAT adjustment tax group provides the mapped inclusive amount");
            var multipleAmounts = nonVatAdjustment.Replace("</a:CategoryTradeTax>", "</a:CategoryTradeTax><a:CategoryTradeTax><a:TypeCode>VAT</a:TypeCode><a:GrandTotalAmount>1.00</a:GrandTotalAmount></a:CategoryTradeTax>");
            check(!Check(multipleAmounts, Evidence(multipleAmounts)).Complete, "Multiple adjustment totals remain ambiguous");
        }
        var nonVatLogistics = logistics.Replace(logisticsTax, logisticsTax.Replace("<a:TypeCode>VAT</a:TypeCode>", "<a:TypeCode>AAA</a:TypeCode>"));
        check(Check(nonVatLogistics, Evidence(nonVatLogistics)) is { Complete: true, Issues.Count: 0 }, "A single logistics tax group provides its mapped inclusive amount");
        foreach (var profile in new[] { Ctc, Fx })
        {
            var taxableInvoice = Cii(profile, "108.00").Replace("<a:SpecifiedTradeAllowanceCharge>", "<a:ApplicableTradeTax><a:TypeCode>VAT</a:TypeCode><a:BasisAmount>100.00</a:BasisAmount></a:ApplicableTradeTax><a:SpecifiedTradeAllowanceCharge>").Replace("<a:GrandTotalAmount>108.00</a:GrandTotalAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation>", "<a:TaxBasisTotalAmount>100.00</a:TaxBasisTotalAmount><a:GrandTotalAmount>108.00</a:GrandTotalAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation>");
            var taxableEvidence = Evidence(taxableInvoice) with { AllAmountsAssignedToVatBreakdowns = true };
            check(FrenchInvoice15VatTaxableTotalSupplement.Check(Encoding.UTF8.GetBytes(taxableInvoice), taxableEvidence) is { Complete: true, Issues.Count: 0 }, "VAT taxable totals reconcile when all amounts are assigned");
            check(FrenchInvoice15VatTaxableTotalSupplement.Check(Encoding.UTF8.GetBytes(taxableInvoice), null) is { Complete: true, Issues.Count: 0 }, "An exact CII taxable total needs no applicability evidence");

            var mismatch = taxableInvoice.Replace("<a:TaxBasisTotalAmount>100.00", "<a:TaxBasisTotalAmount>100.02");
            var mismatchEvidence = Evidence(mismatch) with { AllAmountsAssignedToVatBreakdowns = true };
            var result = FrenchInvoice15VatTaxableTotalSupplement.Check(Encoding.UTF8.GetBytes(mismatch), mismatchEvidence);
            check(result.Issues.Any(i => i.Rule == (profile == Ctc ? "BR-FREXT-24" : "BR-FXEXT-24")) && !FrenchInvoice15VatTaxableTotalSupplement.Check(Encoding.UTF8.GetBytes(mismatch), Evidence(mismatch)).Complete, "VAT taxable reconciliation requires assignment evidence and observes tolerance");
        }
        foreach (var profile in new[] { Ctc, Fx })
        {
            var contributorInvoice = Cii(profile, "108.00");
            var contributorEvidence = Evidence(contributorInvoice) with { EveryContributorAssignedExactlyOnce = true };
            check(FrenchInvoice15VatContributorSupplement.Check(Encoding.UTF8.GetBytes(contributorInvoice), contributorEvidence) is { Complete: true, Issues.Count: 0 }, "VAT contributors have inclusive source values and authenticated assignment");
            var missingLine = contributorInvoice.Replace("<a:GrandTotalAmount>120.00</a:GrandTotalAmount>", "");
            var missingEvidence = Evidence(missingLine) with { EveryContributorAssignedExactlyOnce = true };
            var rule = profile == Ctc ? "BR-FREXT-25" : "BR-FXEXT-25";
            check(FrenchInvoice15VatContributorSupplement.Check(Encoding.UTF8.GetBytes(missingLine), missingEvidence).Issues.Any(i => i.Rule == rule), "Missing CII inclusive line amount is reported");
            var partial = FrenchInvoice15VatContributorSupplement.Check(Encoding.UTF8.GetBytes(missingLine), Evidence(missingLine));
            check(!partial.Complete && partial.Issues.Any(i => i.Rule == rule), "Missing source amount survives absent assignment evidence");
            var noAssignment = FrenchInvoice15VatContributorSupplement.Check(Encoding.UTF8.GetBytes(contributorInvoice), Evidence(contributorInvoice));
            var wrongAssignment = FrenchInvoice15VatContributorSupplement.Check(Encoding.UTF8.GetBytes(contributorInvoice), contributorEvidence with { EveryContributorAssignedExactlyOnce = false });
            check(!noAssignment.Complete && wrongAssignment.Issues.Any(i => i.Rule == rule), "Assignment must be authenticated and exactly once");
        }
        foreach (var profile in new[] { Ctc, Fx })
        {
            var mappedTax = "<a:TypeCode>VAT</a:TypeCode><a:CategoryCode>S</a:CategoryCode><a:RateApplicablePercent>20.00</a:RateApplicablePercent>";
            var sourceAssigned = Cii(profile, "108.00").Replace("<a:SpecifiedTradeSettlementLineMonetarySummation>", "<a:ApplicableTradeTax>" + mappedTax + "</a:ApplicableTradeTax><a:SpecifiedTradeSettlementLineMonetarySummation>")
                .Replace("<a:SpecifiedTradeAllowanceCharge>", "<a:ApplicableTradeTax>" + mappedTax + "</a:ApplicableTradeTax><a:SpecifiedTradeAllowanceCharge>")
                .Replace("<a:TypeCode>VAT</a:TypeCode><a:GrandTotalAmount>12.00", mappedTax + "<a:GrandTotalAmount>12.00");
            check(FrenchInvoice15VatContributorSupplement.Check(Encoding.UTF8.GetBytes(sourceAssigned), Evidence(sourceAssigned)) is { Complete: true, Issues.Count: 0 }, "Unique source category and rate assign each contributor without external assignment evidence");
            check(FrenchInvoice15VatContributorSupplement.Check(Encoding.UTF8.GetBytes(sourceAssigned), null) is { Complete: true, Issues.Count: 0 }, "Source-complete VAT contributors need no method assertion");
            var missingWithoutMethod = sourceAssigned.Replace("<a:GrandTotalAmount>120.00</a:GrandTotalAmount>", "");
            var unresolved = FrenchInvoice15VatContributorSupplement.Check(Encoding.UTF8.GetBytes(missingWithoutMethod), null);
            check(!unresolved.Complete && !unresolved.Issues.Any(i => i.Rule is "BR-FREXT-25" or "BR-FXEXT-25"), "A missing amount without known method remains incomplete");

            var allocated = sourceAssigned.Replace("<a:ApplicableTradeTax>" + mappedTax + "</a:ApplicableTradeTax><a:SpecifiedTradeAllowanceCharge>", "<a:ApplicableTradeTax>" + mappedTax + "<a:GrandTotalAmount>108.00</a:GrandTotalAmount></a:ApplicableTradeTax><a:SpecifiedTradeAllowanceCharge>");
            check(FrenchInvoice15VatAllocationSupplement.Check(Encoding.UTF8.GetBytes(allocated), Evidence(allocated)) is { Complete: true, Issues.Count: 0 }, "VAT-inclusive breakdown sums its assigned line and allowance");
            check(FrenchInvoice15VatAllocationSupplement.Check(Encoding.UTF8.GetBytes(allocated), null) is { Complete: true, Issues.Count: 0 }, "A source-exact VAT breakdown requires no method evidence");
            var otherHeaderTax = "<a:ApplicableTradeTax><a:TypeCode>AAA</a:TypeCode><a:BasisAmount>5.00</a:BasisAmount></a:ApplicableTradeTax>";
            var otherLineTax = "<a:ApplicableTradeTax><a:TypeCode>AAA</a:TypeCode></a:ApplicableTradeTax>";
            var mixedTaxes = allocated.Replace("<a:ApplicableHeaderTradeSettlement>", "<a:ApplicableHeaderTradeSettlement>" + otherHeaderTax)
                .Replace("<a:SpecifiedTradeSettlementLineMonetarySummation>", otherLineTax + "<a:SpecifiedTradeSettlementLineMonetarySummation>")
                .Replace("</a:SpecifiedTradeAllowanceCharge>", "<a:CategoryTradeTax><a:TypeCode>AAA</a:TypeCode></a:CategoryTradeTax></a:SpecifiedTradeAllowanceCharge>");
            check(FrenchInvoice15VatAllocationSupplement.Check(Encoding.UTF8.GetBytes(mixedTaxes), null) is { Complete: true, Issues.Count: 0 } &&
                FrenchInvoice15VatContributorSupplement.Check(Encoding.UTF8.GetBytes(mixedTaxes), Evidence(mixedTaxes)) is { Complete: true, Issues.Count: 0 },
                "Explicit non-VAT tax groups do not prevent unique VAT allocation");
            var ambiguousNonVat = mixedTaxes.Replace("<a:CategoryTradeTax><a:TypeCode>AAA</a:TypeCode></a:CategoryTradeTax>", "<a:CategoryTradeTax><a:TypeCode>AAA</a:TypeCode><a:GrandTotalAmount>1.00</a:GrandTotalAmount></a:CategoryTradeTax>");
            check(!FrenchInvoice15VatAllocationSupplement.Check(Encoding.UTF8.GetBytes(ambiguousNonVat), null).Complete, "A non-VAT contributor amount does not get silently assigned to VAT");


            var taxableFromSource = allocated.Replace(mappedTax + "<a:GrandTotalAmount>108.00</a:GrandTotalAmount></a:ApplicableTradeTax>", mappedTax + "<a:BasisAmount>100.00</a:BasisAmount><a:GrandTotalAmount>108.00</a:GrandTotalAmount></a:ApplicableTradeTax>")
                .Replace("<a:SpecifiedTradeSettlementHeaderMonetarySummation>", "<a:SpecifiedTradeSettlementHeaderMonetarySummation><a:TaxBasisTotalAmount>100.00</a:TaxBasisTotalAmount>");
            check(FrenchInvoice15VatTaxableTotalSupplement.Check(Encoding.UTF8.GetBytes(taxableFromSource), Evidence(taxableFromSource)) is { Complete: true, Issues.Count: 0 }, "Taxable total uses source-derived contributor assignment");
            var conflictingTotalEvidence = Evidence(taxableFromSource) with { AllAmountsAssignedToVatBreakdowns = false };
            check(!FrenchInvoice15VatTaxableTotalSupplement.Check(Encoding.UTF8.GetBytes(taxableFromSource), conflictingTotalEvidence).Complete, "Conflicting taxable assignment evidence remains incomplete");

            var badAllocation = allocated.Replace("<a:GrandTotalAmount>108.00</a:GrandTotalAmount></a:ApplicableTradeTax>", "<a:GrandTotalAmount>107.99</a:GrandTotalAmount></a:ApplicableTradeTax>");
            var allocationRule = profile == Ctc ? "BR-FREXT-21" : "BR-FXEXT-21";
            check(!FrenchInvoice15VatAllocationSupplement.Check(Encoding.UTF8.GetBytes(badAllocation), null).Complete, "A VAT breakdown mismatch without method context remains incomplete");

            check(FrenchInvoice15VatAllocationSupplement.Check(Encoding.UTF8.GetBytes(badAllocation), Evidence(badAllocation)).Issues.Any(i => i.Rule == allocationRule), "VAT-inclusive breakdown mismatch is reported");

            var duplicateBreakdown = sourceAssigned.Replace("</a:ApplicableHeaderTradeSettlement>", "<a:ApplicableTradeTax>" + mappedTax + "</a:ApplicableTradeTax></a:ApplicableHeaderTradeSettlement>");
            check(!FrenchInvoice15VatContributorSupplement.Check(Encoding.UTF8.GetBytes(duplicateBreakdown), Evidence(duplicateBreakdown)).Complete, "Duplicate breakdown keys leave source assignment ambiguous");
            var mismatchedRate = sourceAssigned.Replace(mappedTax + "<a:GrandTotalAmount>12.00", mappedTax.Replace("20.00", "10.00") + "<a:GrandTotalAmount>12.00");
            check(!FrenchInvoice15VatContributorSupplement.Check(Encoding.UTF8.GetBytes(mismatchedRate), Evidence(mismatchedRate)).Complete, "A contributor without a matching VAT rate requires assignment evidence");
            var conflicting = Evidence(sourceAssigned) with { EveryContributorAssignedExactlyOnce = false };
            check(!FrenchInvoice15VatContributorSupplement.Check(Encoding.UTF8.GetBytes(sourceAssigned), conflicting).Complete, "Conflicting source and caller assignment evidence remains incomplete");
        }
        foreach (var category in new[] { "E", "AE", "G", "K", "O", "L", "M" })
        {
            var mappedTax = "<a:TypeCode>VAT</a:TypeCode><a:CategoryCode>" + category + "</a:CategoryCode>" + (category == "O" ? "" : "<a:RateApplicablePercent>0.00</a:RateApplicablePercent>") + "<a:ExemptionReasonCode>VATEX-TEST</a:ExemptionReasonCode><a:ExemptionReason>Same reason</a:ExemptionReason>";
            var sourceAssigned = Cii(Ctc, "108.00").Replace("<a:SpecifiedTradeSettlementLineMonetarySummation>", "<a:ApplicableTradeTax>" + mappedTax + "</a:ApplicableTradeTax><a:SpecifiedTradeSettlementLineMonetarySummation>")
                .Replace("<a:SpecifiedTradeAllowanceCharge>", "<a:ApplicableTradeTax>" + mappedTax + "</a:ApplicableTradeTax><a:SpecifiedTradeAllowanceCharge>")
                .Replace("<a:TypeCode>VAT</a:TypeCode><a:GrandTotalAmount>12.00", mappedTax + "<a:GrandTotalAmount>12.00");
            check(FrenchInvoice15VatContributorSupplement.Check(Encoding.UTF8.GetBytes(sourceAssigned), Evidence(sourceAssigned)) is { Complete: true, Issues.Count: 0 }, "Additional VAT categories derive unique assignment including exemption reasons");
            var differingReason = sourceAssigned.Replace(mappedTax + "<a:GrandTotalAmount>12.00", mappedTax.Replace("Same reason", "Different reason") + "<a:GrandTotalAmount>12.00");
            check(!FrenchInvoice15VatContributorSupplement.Check(Encoding.UTF8.GetBytes(differingReason), Evidence(differingReason)).Complete, "Exemption reason mismatch does not infer assignment");
            var noReason = mappedTax.Replace("<a:ExemptionReasonCode>VATEX-TEST</a:ExemptionReasonCode><a:ExemptionReason>Same reason</a:ExemptionReason>", "");
            var partialReason = sourceAssigned.Replace("<a:ApplicableTradeTax>" + mappedTax + "</a:ApplicableTradeTax><a:SpecifiedTradeSettlementLineMonetarySummation>", "<a:ApplicableTradeTax>" + noReason + "</a:ApplicableTradeTax><a:SpecifiedTradeSettlementLineMonetarySummation>");
            check(FrenchInvoice15VatContributorSupplement.Check(Encoding.UTF8.GetBytes(partialReason), Evidence(partialReason)) is { Complete: true, Issues.Count: 0 }, "Omitted line reason selects the sole compatible VAT breakdown");
            var ambiguousReason = partialReason.Replace("</a:ApplicableHeaderTradeSettlement>", "<a:ApplicableTradeTax>" + mappedTax.Replace("VATEX-TEST", "VATEX-OTHER").Replace("Same reason", "Other reason") + "</a:ApplicableTradeTax></a:ApplicableHeaderTradeSettlement>");
            check(!FrenchInvoice15VatContributorSupplement.Check(Encoding.UTF8.GetBytes(ambiguousReason), Evidence(ambiguousReason)).Complete, "Omitted reason cannot choose between compatible breakdowns");

        }
        var ubl = Ubl("108.00");
        var ublCategory = "<cbc:ID>S</cbc:ID><cbc:Percent>20.00</cbc:Percent><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme>";
        var assignedUbl = ubl.Replace("</cac:AllowanceCharge>", "<cac:TaxCategory>" + ublCategory + "</cac:TaxCategory></cac:AllowanceCharge>")
            .Replace("<cac:LegalMonetaryTotal>", "<cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">20.00</cbc:TaxAmount><cac:TaxSubtotal><cbc:TaxAmount>20.00</cbc:TaxAmount><cac:TaxCategory>" + ublCategory + "</cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal><cac:LegalMonetaryTotal>")
            .Replace("</cac:InvoiceLine>", "<cac:Item><cac:ClassifiedTaxCategory>" + ublCategory + "</cac:ClassifiedTaxCategory></cac:Item></cac:InvoiceLine>");
        var exemptCategory = ublCategory.Replace("<cbc:ID>S</cbc:ID>", "<cbc:ID>E</cbc:ID>").Replace("20.00</cbc:Percent>", "0.00</cbc:Percent>") + "<cbc:TaxExemptionReasonCode>VATEX-TEST</cbc:TaxExemptionReasonCode><cbc:TaxExemptionReason>Same reason</cbc:TaxExemptionReason>";
        var exemptUbl = assignedUbl.Replace(ublCategory, exemptCategory);
        var exemptEvidence = Evidence(exemptUbl) with { UblLineAmounts = new Dictionary<string, string> { ["L1"] = "120.00" }, UblAdjustmentAmounts = new Dictionary<int, string> { [0] = "12.00" } };
        check(FrenchInvoice15VatContributorSupplement.Check(Encoding.UTF8.GetBytes(exemptUbl), exemptEvidence) is { Complete: true, Issues.Count: 0 }, "UBL exemption categories use source reason and code for assignment");
        var assignedUblEvidence = Evidence(assignedUbl) with { UblLineAmounts = new Dictionary<string, string> { ["L1"] = "120.00" }, UblAdjustmentAmounts = new Dictionary<int, string> { [0] = "12.00" } };
        check(FrenchInvoice15VatContributorSupplement.Check(Encoding.UTF8.GetBytes(assignedUbl), assignedUblEvidence with { UsesVatInclusiveTotalMethod = null }) is { Complete: true, Issues.Count: 0 }, "External UBL inclusive values and source assignment need no method assertion when complete");

        var allocationEvidence = assignedUblEvidence with { UblBreakdownAmounts = new Dictionary<int, string> { [0] = "108.00" } };
        check(FrenchInvoice15VatAllocationSupplement.Check(Encoding.UTF8.GetBytes(assignedUbl), allocationEvidence with { UsesVatInclusiveTotalMethod = null }) is { Complete: true, Issues.Count: 0 }, "Externally supplied UBL inclusive values can establish an exact breakdown without method context");
        var nonVatSubtotal = "<cac:TaxSubtotal><cbc:TaxAmount>0.00</cbc:TaxAmount><cac:TaxCategory><cac:TaxScheme><cbc:ID>AAA</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal>";
        var mixedUbl = assignedUbl.Replace("<cac:TaxSubtotal>", nonVatSubtotal + "<cac:TaxSubtotal>");
        var mixedUblEvidence = Evidence(mixedUbl) with { UblLineAmounts = new Dictionary<string, string> { ["L1"] = "120.00" }, UblAdjustmentAmounts = new Dictionary<int, string> { [0] = "12.00" }, UblBreakdownAmounts = new Dictionary<int, string> { [1] = "108.00" } };
        check(FrenchInvoice15VatAllocationSupplement.Check(Encoding.UTF8.GetBytes(mixedUbl), mixedUblEvidence) is { Complete: true, Issues.Count: 0 } &&
            !FrenchInvoice15VatAllocationSupplement.Check(Encoding.UTF8.GetBytes(mixedUbl), mixedUblEvidence with { UblBreakdownAmounts = new Dictionary<int, string> { [0] = "108.00" } }).Complete,
            "UBL VAT evidence keeps original subtotal positions when non-VAT subtotals are present");


        var sourceTaxableUbl = assignedUbl.Replace("<cac:TaxSubtotal>", "<cac:TaxSubtotal><cbc:TaxableAmount>100.00</cbc:TaxableAmount>").Replace("<cac:LegalMonetaryTotal>", "<cac:LegalMonetaryTotal><cbc:TaxExclusiveAmount>100.00</cbc:TaxExclusiveAmount>");
        check(FrenchInvoice15VatTaxableTotalSupplement.Check(Encoding.UTF8.GetBytes(sourceTaxableUbl), Evidence(sourceTaxableUbl)) is { Complete: true, Issues.Count: 0 }, "UBL taxable totals use source-derived assignment");

        check(FrenchInvoice15VatAllocationSupplement.Check(Encoding.UTF8.GetBytes(assignedUbl), allocationEvidence) is { Complete: true, Issues.Count: 0 } && !FrenchInvoice15VatAllocationSupplement.Check(Encoding.UTF8.GetBytes(assignedUbl), assignedUblEvidence).Complete, "UBL inclusive breakdown calculation requires a source-bound external amount");

        check(FrenchInvoice15VatContributorSupplement.Check(Encoding.UTF8.GetBytes(assignedUbl), assignedUblEvidence) is { Complete: true, Issues.Count: 0 }, "UBL contributor assignment follows unique source category and rate");
        var taxableUbl = ubl.Replace("<cac:LegalMonetaryTotal>", "<cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">20.00</cbc:TaxAmount><cac:TaxSubtotal><cbc:TaxableAmount>100.00</cbc:TaxableAmount><cbc:TaxAmount>20.00</cbc:TaxAmount><cac:TaxCategory><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal><cac:LegalMonetaryTotal><cbc:TaxExclusiveAmount>100.00</cbc:TaxExclusiveAmount>");
        var taxableUblEvidence = Evidence(taxableUbl) with { AllAmountsAssignedToVatBreakdowns = true };
        check(FrenchInvoice15VatTaxableTotalSupplement.Check(Encoding.UTF8.GetBytes(taxableUbl), taxableUblEvidence) is { Complete: true, Issues.Count: 0 }, "UBL VAT taxable totals use invoice-currency VAT subtotals");
        check(FrenchInvoice15VatTaxableTotalSupplement.Check(Encoding.UTF8.GetBytes(taxableUbl), null) is { Complete: true, Issues.Count: 0 }, "An exact UBL taxable total needs no applicability evidence");

        var ublEvidence = Evidence(ubl) with { UblLineAmounts = new Dictionary<string, string> { ["L1"] = "120.00" }, UblAdjustmentAmounts = new Dictionary<int, string> { [0] = "12.00" } };
        check(Check(ubl, ublEvidence) is { Complete: true, Issues.Count: 0 } && !Check(ubl, ublEvidence with { UblAdjustmentAmounts = null }).Complete && !Check(ubl, ublEvidence with { UblLineAmounts = new Dictionary<string, string> { ["L1"] = "120.00", ["extra"] = "1.00" } }).Complete, "UBL inclusive total requires exactly the supplied contributor amounts");
    }
}
