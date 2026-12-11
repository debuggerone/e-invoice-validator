// Regression cases for negative invoice and credit evidence. These run with the smoke suite.

using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;
using EInvoice.Validation;

namespace SmokeCases.France;

internal static class FrenchCorrectionCases
{
    internal static void Run(Action<bool, string> check)
    {
        foreach (var cii in new[] { false, true })
        {
            for (var count = 0; count <= 2; count++)
            {
                var group = cii ? "<a:InvoiceReferencedDocument><a:IssuerAssignedID>OLD</a:IssuerAssignedID></a:InvoiceReferencedDocument>" :
                    "<cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>OLD</cbc:ID></cac:InvoiceDocumentReference></cac:BillingReference>";
                var refs = string.Concat(Enumerable.Repeat(group, count));
                var document = cii
                    ? $"<r:CrossIndustryInvoice {CiiNamespaces}><r:ExchangedDocument><a:TypeCode>380</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement>{refs}</a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>"
                    : $"<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" {UblNamespaces}><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode>{refs}</Invoice>";
                var result = FrenchChorusPro15Supplement.Check(Bytes(document), null);
                check(result.Issues.Any(i => i.Rule == "BR-FR-CPRO-20" && i.Severity == "error") == (count == 2),
                    "Chorus Pro limits optional prior-invoice groups to one in CII and UBL");
            }
        }
        var twoUblGroups = $"<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" {UblNamespaces}><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cac:BillingReference/><cac:BillingReference/></Invoice>";
        check(FrenchChorusPro15Supplement.Check(Bytes(twoUblGroups), null).Issues.Any(i => i.Rule == "BR-FR-CPRO-20"),
            "Chorus Pro counts UBL BG-3 groups even if their nested documents are missing");
        foreach (var cii in new[] { false, true })
        {
            var invoice = NegativeInvoice(cii);
            var cancellation = Evidence(invoice, FrenchNegativeInvoicePurpose.Cancellation);
            var calculation = Evidence(invoice, FrenchNegativeInvoicePurpose.BillingCalculation);
            check(FrenchCorrection15Supplement.Check(Bytes(invoice), cancellation).Complete &&
                  FrenchCorrection15Supplement.Check(Bytes(invoice), calculation).Complete &&
                  !FrenchCorrection15Supplement.Check(Bytes(invoice)).Complete,
                "Negative invoice requires document-bound purpose evidence");
            var missingReference = cii ? invoice.Replace(CiiReference, "") : invoice.Replace(UblReference, "");
            check(HasError(missingReference, Evidence(missingReference, FrenchNegativeInvoicePurpose.Cancellation)) &&
                  FrenchCorrection15Supplement.Check(Bytes(missingReference), Evidence(missingReference, FrenchNegativeInvoicePurpose.BillingCalculation)).Complete,
                "A cancellation needs a reference while a billing calculation may be exceptional");
            var positiveLine = cii
                ? "<a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeAgreement><a:NetPriceProductTradePrice><a:ChargeAmount>2</a:ChargeAmount></a:NetPriceProductTradePrice></a:SpecifiedLineTradeAgreement><a:SpecifiedLineTradeDelivery><a:BilledQuantity>1</a:BilledQuantity></a:SpecifiedLineTradeDelivery><a:SpecifiedLineTradeSettlement><a:SpecifiedTradeSettlementLineMonetarySummation><a:LineTotalAmount>2</a:LineTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem>"
                : "<cac:InvoiceLine><cbc:InvoicedQuantity>1</cbc:InvoicedQuantity><cbc:LineExtensionAmount>2</cbc:LineExtensionAmount><cac:Price><cbc:PriceAmount>2</cbc:PriceAmount></cac:Price></cac:InvoiceLine>";
            var mixedInvoice = cii ? invoice.Replace("<a:ApplicableHeaderTradeSettlement>", positiveLine + "<a:ApplicableHeaderTradeSettlement>") : invoice.Replace("</Invoice>", positiveLine + "</Invoice>");
            var mixedNoReference = cii ? mixedInvoice.Replace(CiiReference, "") : mixedInvoice.Replace(UblReference, "");
            check(FrenchCorrection15Supplement.Check(Bytes(mixedInvoice), Evidence(mixedInvoice, FrenchNegativeInvoicePurpose.Cancellation)).Complete &&
                FrenchCorrection15Supplement.Check(Bytes(mixedNoReference), Evidence(mixedNoReference, FrenchNegativeInvoicePurpose.BillingCalculation)).Complete &&
                HasError(mixedNoReference, Evidence(mixedNoReference, FrenchNegativeInvoicePurpose.Cancellation)),
                "Mixed negative invoices distinguish cancellations from billing calculations without forcing positive lines negative");
            var wrongQuantity = cii ? invoice.Replace(">-1</a:BilledQuantity>", ">1</a:BilledQuantity>") : invoice.Replace(">-1</cbc:InvoicedQuantity>", ">1</cbc:InvoicedQuantity>");
            check(HasError(wrongQuantity, Evidence(wrongQuantity, FrenchNegativeInvoicePurpose.Cancellation)), "Negative cancellation quantities must be negative");
            var wrongAdjustment = cii
                ? invoice.Replace("</a:ApplicableHeaderTradeSettlement>", "<a:SpecifiedTradeAllowanceCharge><a:ActualAmount>2</a:ActualAmount></a:SpecifiedTradeAllowanceCharge></a:ApplicableHeaderTradeSettlement>")
                : invoice.Replace("</Invoice>", "<cac:AllowanceCharge><cbc:Amount>2</cbc:Amount></cac:AllowanceCharge></Invoice>");
            check(HasError(wrongAdjustment, Evidence(wrongAdjustment, FrenchNegativeInvoicePurpose.Cancellation)), "Negative cancellation adjustments must be nonpositive");
            var wrongCurrency = cii
                ? invoice.Replace("<a:ApplicableHeaderTradeSettlement>", "<a:ApplicableHeaderTradeSettlement><a:InvoiceCurrencyCode>EUR</a:InvoiceCurrencyCode>").Replace("<a:LineTotalAmount>", "<a:LineTotalAmount currencyID=\"USD\">")
                : invoice.Replace("<cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode>", "<cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode>").Replace("<cbc:LineExtensionAmount>", "<cbc:LineExtensionAmount currencyID=\"USD\">");
            check(!FrenchCorrection15Supplement.Check(Bytes(wrongCurrency), Evidence(wrongCurrency, FrenchNegativeInvoicePurpose.Cancellation)).Complete,
                "Correction amount signs are not inferred across mismatched currencies");
            check(!FrenchCorrection15Supplement.Check(Bytes(invoice + " "), cancellation).Complete, "Evidence must match the exact input bytes");

            var credit = NegativeCredit(cii);
            var prior = new FrenchCorrectionPriorDocument("OLD", new DateOnly(2025, 12, 31), true, "380", -10m, true);
            var priorXml = cii ? invoice.Replace("<r:ExchangedDocument><a:TypeCode>380</a:TypeCode>", "<r:ExchangedDocument><a:ID>OLD</a:ID><a:TypeCode>380</a:TypeCode><a:IssueDateTime><u:DateTimeString format=\"102\">20251231</u:DateTimeString></a:IssueDateTime>") :
                invoice.Replace("<cbc:ID>INV</cbc:ID>", "<cbc:ID>OLD</cbc:ID><cbc:IssueDate>2025-12-31</cbc:IssueDate>");
            var derivedPrior = FrenchCorrectionPriorDocumentReader.Read(Bytes(priorXml), sellerMatches: true);
            check(derivedPrior.InvoiceId == prior.InvoiceId && derivedPrior.IssueDate == prior.IssueDate && derivedPrior.GrossAmount == -10m &&
                derivedPrior.NegativeLinesOutweighPositiveLines == true && derivedPrior.SourceSha256?.Length == 64,
                "A supplied prior invoice yields bound identity, gross sign and line-sign facts");
            var verified = Evidence(credit, FrenchNegativeInvoicePurpose.Unknown, prior) with { AllCancellationTargetsProvided = true };
            check(FrenchCorrection15Supplement.Check(Bytes(credit), verified with { CancellationTargets = [derivedPrior] }).Complete,
                "Prior-document XML facts can be used as authenticated cancellation evidence");
            check(FrenchCorrection15Supplement.Check(Bytes(credit), verified).Complete && !FrenchCorrection15Supplement.Check(Bytes(credit)).Complete,
                "Negative credit needs bound evidence of the cancelled negative invoice");
            check(!FrenchCorrection15Supplement.Check(Bytes(credit), verified with { AllCancellationTargetsProvided = false }).Complete &&
                  !FrenchCorrection15Supplement.Check(Bytes(credit), verified with { CancellationTargets = [prior with { InvoiceId = "OTHER" }] }).Complete &&
                  !FrenchCorrection15Supplement.Check(Bytes(credit), verified with { CancellationTargets = [prior with { SellerMatches = false }] }).Complete &&
                  !FrenchCorrection15Supplement.Check(Bytes(credit), verified with { CancellationTargets = [prior with { NegativeLinesOutweighPositiveLines = null }] }).Complete,
                "Incomplete, unrelated or unverified cancellation evidence cannot establish the result");
            check(HasError(credit, verified with { CancellationTargets = [prior with { DocumentType = "381", GrossAmount = 10m }] }) &&
                  HasError(credit, verified with { CancellationTargets = [prior with { GrossAmount = 10m }] }) &&
                  HasError(credit, verified with { CancellationTargets = [prior with { NegativeLinesOutweighPositiveLines = false }] }),
                "Negative credits cannot cancel a positive credit or an ineligible invoice");
            var positiveCredit = credit.Replace(">-10<", ">10<");
            var positiveFacts = Evidence(positiveCredit, FrenchNegativeInvoicePurpose.Unknown, prior with { GrossAmount = 10m }) with
                { AllCancellationTargetsProvided = true, IsCreditCancellation = true };
            check(FrenchCorrection15Supplement.Check(Bytes(positiveCredit), positiveFacts).Complete &&
                  HasError(positiveCredit, positiveFacts with { CancellationTargets = [prior] }) &&
                  !FrenchCorrection15Supplement.Check(Bytes(positiveCredit)).Complete &&
                  FrenchCorrection15Supplement.Check(Bytes(positiveCredit), positiveFacts with { IsCreditCancellation = false }).Complete,
                "Positive credit cancellation uses the referenced invoice's gross sign and explicit purpose");
            var grouped = cii ? credit.Replace("<r:ExchangedDocument>", "<r:ExchangedDocumentContext><a:BusinessProcessSpecifiedDocumentContextParameter><a:ID>S9</a:ID></a:BusinessProcessSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:ExchangedDocument>") :
                credit.Replace("<cbc:ID>CN</cbc:ID>", "<cbc:ProfileID>S9</cbc:ProfileID><cbc:ID>CN</cbc:ID>");
            check(!FrenchCorrection15Supplement.Check(Bytes(grouped), Evidence(grouped, FrenchNegativeInvoicePurpose.Unknown, prior) with { AllCancellationTargetsProvided = true }).Complete,
                "Grouped corrections require per-group evidence");
            var groupedCredit = GroupedNegativeCredit(cii);
            var groupEvidence = new FrenchCorrectionGroupEvidence("G1", cii ? null : -10m, true, [prior]);
            var groupedFacts = Evidence(groupedCredit, FrenchNegativeInvoicePurpose.Unknown) with { Groups = [groupEvidence] };
            check(FrenchCorrection15Supplement.Check(Bytes(groupedCredit), groupedFacts).Complete &&
                  !FrenchCorrection15Supplement.Check(Bytes(groupedCredit)).Complete &&
                  !FrenchCorrection15Supplement.Check(Bytes(groupedCredit), groupedFacts with { Groups = [groupEvidence with { LineId = "G2" }] }).Complete,
                "Grouped negative credits bind evidence to their own group reference and gross amount");
            check(HasError(groupedCredit, groupedFacts with { Groups = [groupEvidence with { CancellationTargets = [prior with { DocumentType = "381", GrossAmount = 10m }] }] }) &&
                  !FrenchCorrection15Supplement.Check(Bytes(groupedCredit), groupedFacts with { Groups = [groupEvidence with { CancellationTargets = [prior with { InvoiceId = "OTHER" }] }] }).Complete,
                "Grouped cancellation targets cannot be substituted across invoices");
            // The first group lacks evidence; the second has an independently invalid target.
            var lineStart = cii ? "<a:IncludedSupplyChainTradeLineItem>" : "<cac:CreditNoteLine>";
            var lineEnd = cii ? "</a:IncludedSupplyChainTradeLineItem>" : "</cac:CreditNoteLine>";
            var firstLineStart = groupedCredit.IndexOf(lineStart, StringComparison.Ordinal);
            var firstLineEnd = groupedCredit.IndexOf(lineEnd, firstLineStart, StringComparison.Ordinal) + lineEnd.Length;
            var secondGroupLine = groupedCredit[firstLineStart..firstLineEnd].Replace(">G1<", ">G2<");
            var twoGroups = groupedCredit.Insert(firstLineEnd, secondGroupLine);
            var secondFacts = groupEvidence with { LineId = "G2", CancellationTargets = [prior with { DocumentType = "381", GrossAmount = 10m }] };
            var incompleteWithError = FrenchCorrection15Supplement.Check(Bytes(twoGroups),
                Evidence(twoGroups, FrenchNegativeInvoicePurpose.Unknown) with { Groups = [secondFacts] });
            check(!incompleteWithError.Complete && incompleteWithError.Issues.Any(i => i.Severity == "error"),
                "An unknown correction group does not hide an independently invalid group");
            var groupedInvoice = GroupedNegativeInvoice(cii);
            var negativeGroup = new FrenchCorrectionGroupEvidence("G1", cii ? null : -10m, false, []) { NegativeInvoicePurpose = FrenchNegativeInvoicePurpose.Cancellation };
            var groupedInvoiceEvidence = Evidence(groupedInvoice, FrenchNegativeInvoicePurpose.Unknown) with { Groups = [negativeGroup] };
            check(FrenchCorrection15Supplement.Check(Bytes(groupedInvoice), groupedInvoiceEvidence).Complete &&
                !FrenchCorrection15Supplement.Check(Bytes(groupedInvoice)).Complete,
                "Grouped negative invoice lines use their own cancellation evidence");
            var badGroupReference = cii ? groupedInvoice.Replace(CiiReference, "") : groupedInvoice.Replace(UblReference, "");
            check(HasError(badGroupReference, Evidence(badGroupReference, FrenchNegativeInvoicePurpose.Unknown) with { Groups = [negativeGroup] }),
                "A negative cancellation group requires an applicable invoice reference or period");
            var taxGroupedInvoice = cii
                ? groupedInvoice.Replace(CiiReference, CiiReference + "<a:AdditionalReferencedDocument><a:IssuerAssignedID>F1</a:IssuerAssignedID><a:TypeCode>130</a:TypeCode><a:ReferenceTypeCode>AFL</a:ReferenceTypeCode></a:AdditionalReferencedDocument>")
                    .Replace("<a:ApplicableHeaderTradeSettlement>", "<a:ApplicableHeaderTradeSettlement><a:ApplicableTradeTax><a:CalculatedAmount>-2</a:CalculatedAmount><a:TypeCode>VAT</a:TypeCode><a:ExemptionReason>#F1#</a:ExemptionReason><a:BasisAmount>-10</a:BasisAmount></a:ApplicableTradeTax>")
                : groupedInvoice.Replace(UblReference, UblReference + "<cac:DocumentReference><cbc:ID schemeID=\"AFL\">F1</cbc:ID><cbc:DocumentTypeCode>130</cbc:DocumentTypeCode></cac:DocumentReference>")
                    .Replace("<cac:LegalMonetaryTotal>", "<cac:TaxTotal><cac:TaxSubtotal><cbc:TaxableAmount>-10</cbc:TaxableAmount><cbc:TaxAmount>-2</cbc:TaxAmount><cac:TaxCategory><cbc:TaxExemptionReason>#F1#</cbc:TaxExemptionReason><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal><cac:LegalMonetaryTotal>");
            var taxGroupFacts = Evidence(taxGroupedInvoice, FrenchNegativeInvoicePurpose.Unknown) with { Groups = [negativeGroup] };
            var positiveTaxGroup = cii ? taxGroupedInvoice.Replace("<a:CalculatedAmount>-2</a:CalculatedAmount>", "<a:CalculatedAmount>2</a:CalculatedAmount>") :
                taxGroupedInvoice.Replace("<cbc:TaxAmount>-2</cbc:TaxAmount>", "<cbc:TaxAmount>2</cbc:TaxAmount>");
            var untaggedTaxGroup = taxGroupedInvoice.Replace("#F1#", "unknown");
            check(FrenchCorrection15Supplement.Check(Bytes(taxGroupedInvoice), taxGroupFacts).Complete &&
                HasError(positiveTaxGroup, Evidence(positiveTaxGroup, FrenchNegativeInvoicePurpose.Unknown) with { Groups = [negativeGroup] }) &&
                !FrenchCorrection15Supplement.Check(Bytes(untaggedTaxGroup), Evidence(untaggedTaxGroup, FrenchNegativeInvoicePurpose.Unknown) with { Groups = [negativeGroup] }).Complete,
                "Tagged group VAT breakdowns are compared without assigning untagged taxes to a seller");
            var adjustedGroup = cii ? groupedInvoice.Replace("<a:ApplicableHeaderTradeSettlement>", "<a:ApplicableHeaderTradeSettlement><a:SpecifiedTradeAllowanceCharge><a:ActualAmount>-1</a:ActualAmount></a:SpecifiedTradeAllowanceCharge>") :
                groupedInvoice.Replace("<cac:LegalMonetaryTotal>", "<cac:AllowanceCharge><cbc:Amount>-1</cbc:Amount></cac:AllowanceCharge><cac:LegalMonetaryTotal>");
            check(!FrenchCorrection15Supplement.Check(Bytes(adjustedGroup), Evidence(adjustedGroup, FrenchNegativeInvoicePurpose.Unknown) with { Groups = [negativeGroup] }).Complete,
                "Unallocated document adjustments do not acquire an assumed grouped seller");
        }
        foreach (var cii in new[] { false, true })
        {
            var rebate = GlobalRebate(cii);
            var mapped = FrenchGlobalRebate15Mapping.Read(Bytes(rebate));
            check(mapped.InvoiceType == "381" && mapped.PreviousInvoiceId == "CONTRACT-1" && mapped.PreviousInvoiceDate == new DateOnly(2026, 1, 1),
                "Global rebate source fields map to the public-flow reference");
            var differentReference = cii ? rebate.Replace("<a:ApplicableHeaderTradeSettlement>", "<a:ApplicableHeaderTradeSettlement>" + CiiReference) :
                rebate.Replace("</CreditNote>", UblReference + "</CreditNote>");
            var conflictingReferenceRejected = false;
            try { FrenchGlobalRebate15Mapping.ReadForFlow(Bytes(differentReference)); } catch (InvalidDataException) { conflictingReferenceRejected = true; }
            check(conflictingReferenceRejected, "Global rebate flow mapping refuses to discard a different source reference");
            var matchingReference = differentReference.Replace(">OLD<", ">CONTRACT-1<").Replace("20251231", "20260101").Replace("2025-12-31", "2026-01-01");
            var unmodeledReference = cii ? matchingReference.Replace("<a:FormattedIssueDateTime>", "<a:TypeCode>380</a:TypeCode><a:FormattedIssueDateTime>") :
                matchingReference.Replace("<cbc:IssueDate>2026-01-01</cbc:IssueDate></cac:InvoiceDocumentReference>", "<cbc:IssueDate>2026-01-01</cbc:IssueDate><cbc:DocumentType>Additional</cbc:DocumentType></cac:InvoiceDocumentReference>");
            var unmodeledRejected = false;
            try { FrenchGlobalRebate15Mapping.ReadForFlow(Bytes(unmodeledReference)); } catch (InvalidDataException) { unmodeledRejected = true; }
            check(FrenchGlobalRebate15Mapping.ReadForFlow(Bytes(matchingReference)).PreviousInvoiceId == "CONTRACT-1" && unmodeledRejected,
                "Global rebate flow mapping preserves matching references and rejects unmodeled reference fields");
            if (cii)
            {
                var nativeRebate = rebate.Replace("<u:DateTimeString format=\"102\">20260101</u:DateTimeString>", "<u:DateTime>2026-01-01T00:00:00+14:00</u:DateTime>");
                check(FrenchGlobalRebate15Mapping.Read(Bytes(nativeRebate)).PreviousInvoiceDate == new DateOnly(2026, 1, 1),
                    "CII global rebate mapping preserves the calendar date stated in native date-time form");
            }
            if (!cii)
            {
                var offsetRebate = rebate.Replace("<cbc:StartDate>2026-01-01</cbc:StartDate>", "<cbc:StartDate>2026-01-01+14:00</cbc:StartDate>");
                check(FrenchGlobalRebate15Mapping.Read(Bytes(offsetRebate)).PreviousInvoiceDate == new DateOnly(2026, 1, 1),
                    "UBL global rebate mapping preserves the calendar date stated with an offset");
                var groupedRebate = rebate.Replace("<cbc:CreditNoteTypeCode>", "<cbc:ID>CN</cbc:ID><cbc:CreditNoteTypeCode>")
                    .Replace("</CreditNote>", "<cac:CreditNoteLine><cbc:ID>G1</cbc:ID><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>CN</cbc:ID><cbc:DocumentStatusCode>GROUP</cbc:DocumentStatusCode></cac:InvoiceDocumentReference></cac:BillingReference></cac:CreditNoteLine></CreditNote>");
                var extraMetadata = groupedRebate.Replace("</cac:InvoiceDocumentReference>", "<cbc:DocumentType>Unmapped</cbc:DocumentType></cac:InvoiceDocumentReference>");
                var metadataRejected = false;
                try { FrenchGlobalRebate15Mapping.ReadForFlow(Bytes(extraMetadata)); } catch (InvalidDataException) { metadataRejected = true; }
                check(FrenchGlobalRebate15Mapping.ReadForFlow(Bytes(groupedRebate)).InvoiceType == "381" && metadataRejected,
                    "Global rebate mapping distinguishes group metadata and rejects additional reference fields");
            }
            var invalid = cii ? rebate.Replace("20260101", "20261301") : rebate.Replace("2026-01-01", "2026-13-01");
            var rejected = false;
            try { FrenchGlobalRebate15Mapping.Read(Bytes(invalid)); } catch (InvalidDataException) { rejected = true; }
            check(rejected, "Global rebate mapping requires a valid period start");
            var ambiguous = cii ? rebate.Replace("<a:IssuerAssignedID>CONTRACT-1</a:IssuerAssignedID>", "<a:IssuerAssignedID>CONTRACT-1</a:IssuerAssignedID><a:IssuerAssignedID>CONTRACT-2</a:IssuerAssignedID>") :
                rebate.Replace("<cbc:ID>CONTRACT-1</cbc:ID>", "<cbc:ID>CONTRACT-1</cbc:ID><cbc:ID>CONTRACT-2</cbc:ID>");
            rejected = false;
            try { FrenchGlobalRebate15Mapping.Read(Bytes(ambiguous)); } catch (InvalidDataException) { rejected = true; }
            check(rejected, "Global rebate mapping refuses ambiguous contract identifiers");
        }
        foreach (var creditCii in new[] { false, true })
        foreach (var priorCii in new[] { false, true })
        {
            var credit = ComparisonInvoice(creditCii, true, "10", "2");
            var prior = ComparisonInvoice(priorCii, false, "10", "2");
            var match = new FrenchCorrectionAmountEvidence15(Hash(credit), Hash(prior), Bytes(prior), true, true, true,
                [new FrenchCorrectionLineMatch15("C1", "P1")]);
            var target = new FrenchCorrectionPriorDocument("OLD", new DateOnly(2025, 12, 31), true, "380", 12m, false);
            var boundEvidence = Evidence(credit, FrenchNegativeInvoicePurpose.Unknown, target) with
                { AllCancellationTargetsProvided = true, IsCreditCancellation = true, AmountEvidence = match };
            check(FrenchCorrectionAmountComparison15.Check(Bytes(credit), match).Complete &&
                FrenchCorrectionAmountComparison15.Check(Bytes(credit), match).Issues.Count == 0 &&
                FrenchCorrection15Supplement.CheckAmountEvidence(Bytes(credit), boundEvidence).Complete,
                "Corresponding credit and prior lines and totals can be checked across syntaxes");
            check(!FrenchCorrection15Supplement.CheckAmountEvidence(Bytes(credit), boundEvidence with { IsCreditCancellation = false }).Complete &&
                !FrenchCorrection15Supplement.CheckAmountEvidence(Bytes(credit), boundEvidence with { CancellationTargets = [target with { GrossAmount = 15m }] }).Complete,
                "Amount comparisons reject conflicts with enclosing cancellation evidence");
            var wrongLine = ComparisonInvoice(creditCii, true, "-10", "2");
            var wrongTax = ComparisonInvoice(creditCii, true, "10", "-2");
            check(FrenchCorrectionAmountComparison15.Check(Bytes(wrongLine), match with { InputSha256 = Hash(wrongLine) }).Issues.Any(i => i.Severity == "error") &&
                FrenchCorrectionAmountComparison15.Check(Bytes(wrongTax), match with { InputSha256 = Hash(wrongTax) }).Issues.Any(i => i.Severity == "error"),
                "Opposite matched line and tax-total signs are reported");
            check(!FrenchCorrectionAmountComparison15.Check(Bytes(credit), match with { PriorSha256 = new string('0', 64) }).Complete &&
                !FrenchCorrectionAmountComparison15.Check(Bytes(credit), match with { AllCreditLinesMatched = false }).Complete &&
                !FrenchCorrectionAmountComparison15.Check(Bytes(credit), match with { LineMatches = [new("C1", "UNKNOWN")] }).Complete,
                "Unbound prior XML and unverified or incomplete line matches remain incomplete");
            var groupedCredit = GroupedComparisonCredit(creditCii);
            var groupedMatch = match with { InputSha256 = Hash(groupedCredit), GroupLineId = "G1", GroupGrossAmount = creditCii ? null : 12m };
            var groupedAmountEvidence = Evidence(groupedCredit, FrenchNegativeInvoicePurpose.Unknown) with
            {
                Groups = [new FrenchCorrectionGroupEvidence("G1", creditCii ? null : 12m, true, [target]) { IsCreditCancellation = true }],
                AmountEvidence = groupedMatch
            };
            check(FrenchCorrectionAmountComparison15.Check(Bytes(groupedCredit), groupedMatch).Complete &&
                FrenchCorrection15Supplement.CheckAmountEvidence(Bytes(groupedCredit), groupedAmountEvidence).Complete &&
                !FrenchCorrectionAmountComparison15.Check(Bytes(groupedCredit), groupedMatch with { GroupLineId = "OTHER" }).Complete &&
                !FrenchCorrectionAmountComparison15.Check(Bytes(groupedCredit), groupedMatch with { GroupLineId = null }).Complete,
                "Grouped amount comparisons use the selected group's own lines, reference and totals");
            var lineOpen = creditCii ? "<a:IncludedSupplyChainTradeLineItem>" : "<cac:CreditNoteLine>";
            var lineClose = creditCii ? "</a:IncludedSupplyChainTradeLineItem>" : "</cac:CreditNoteLine>";
            var groupStart = groupedCredit.IndexOf(lineOpen, StringComparison.Ordinal);
            var groupEnd = groupedCredit.IndexOf(lineClose, groupStart, StringComparison.Ordinal) + lineClose.Length;
            var detailStart = groupedCredit.IndexOf(lineOpen, groupEnd, StringComparison.Ordinal);
            var detailEnd = groupedCredit.IndexOf(lineClose, detailStart, StringComparison.Ordinal) + lineClose.Length;
            var secondGroup = groupedCredit[groupStart..groupEnd].Replace(">G1<", ">G2<");
            var secondDetail = groupedCredit[detailStart..detailEnd].Replace(">G1<", ">G2<").Replace(">C1<", ">C2<");
            var twoGroupCredit = groupedCredit.Insert(detailEnd, secondGroup + secondDetail);
            var firstGroupMatch = groupedMatch with { InputSha256 = Hash(twoGroupCredit) };
            var secondGroupMatch = groupedMatch with { InputSha256 = Hash(twoGroupCredit), GroupLineId = "G2", LineMatches = [new("C2", "P1")] };
            var twoGroupEvidence = Evidence(twoGroupCredit, FrenchNegativeInvoicePurpose.Unknown) with
            {
                Groups = [new FrenchCorrectionGroupEvidence("G1", creditCii ? null : 12m, true, [target]) { IsCreditCancellation = true },
                          new FrenchCorrectionGroupEvidence("G2", creditCii ? null : 12m, true, [target]) { IsCreditCancellation = true }],
                AmountEvidence = firstGroupMatch, AdditionalAmountEvidence = [secondGroupMatch]
            };
            check(FrenchCorrection15Supplement.CheckAmountEvidence(Bytes(twoGroupCredit), twoGroupEvidence).Complete &&
                  !FrenchCorrection15Supplement.CheckAmountEvidence(Bytes(twoGroupCredit), twoGroupEvidence with
                    { AdditionalAmountEvidence = [secondGroupMatch with { GroupLineId = "UNKNOWN" }] }).Complete,
                "Grouped amount evidence is bound and compared separately for each root group");
            var noGroupTax = creditCii
                ? groupedCredit.Replace("<a:TaxTotalAmount currencyID=\"EUR\">2</a:TaxTotalAmount>", "")
                : groupedCredit.Replace("<cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">2</cbc:TaxAmount></cac:TaxTotal>", "");
            var wrongGroupLine = noGroupTax.Replace("<a:LineTotalAmount>10</a:LineTotalAmount>", "<a:LineTotalAmount>-10</a:LineTotalAmount>")
                .Replace("<cbc:LineExtensionAmount>10</cbc:LineExtensionAmount>", "<cbc:LineExtensionAmount>-10</cbc:LineExtensionAmount>");
            var incompleteGroup = FrenchCorrectionAmountComparison15.Check(Bytes(wrongGroupLine), groupedMatch with { InputSha256 = Hash(wrongGroupLine) });
            check(!incompleteGroup.Complete && incompleteGroup.Issues.Any(i => i.Severity == "error"),
                "A missing grouped tax total does not hide an independently matched line-sign error");
            var badGroupTax = groupedCredit.Replace(">2</cbc:TaxAmount>", ">-2</cbc:TaxAmount>").Replace(">2</a:TaxTotalAmount>", ">-2</a:TaxTotalAmount>");
            check(FrenchCorrectionAmountComparison15.Check(Bytes(badGroupTax), groupedMatch with { InputSha256 = Hash(badGroupTax) }).Issues.Any(i => i.Severity == "error"),
                "Grouped credit tax sign is compared with the referenced invoice");
        }
        foreach (var cii in new[] { false, true })
        {
            var credit = ComparisonInvoice(cii, true, "10", "2");
            var secondLine = cii
                ? "<a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>C2</a:LineID></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeSettlement><a:SpecifiedTradeSettlementLineMonetarySummation><a:LineTotalAmount>5</a:LineTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem>"
                : "<cac:CreditNoteLine><cbc:ID>C2</cbc:ID><cbc:LineExtensionAmount>5</cbc:LineExtensionAmount></cac:CreditNoteLine>";
            credit = cii ? credit.Replace("<a:ApplicableHeaderTradeSettlement>", secondLine + "<a:ApplicableHeaderTradeSettlement>")
                .Replace(CiiReference, CiiReference + CiiReference.Replace(">OLD<", ">OLD2<")) :
                credit.Replace("</CreditNote>", secondLine + "</CreditNote>").Replace(UblReference, UblReference + UblReference.Replace(">OLD<", ">OLD2<"));
            var prior1 = ComparisonInvoice(!cii, false, "10", "2");
            var prior2 = ComparisonInvoice(cii, false, "10", "2").Replace(">OLD<", ">OLD2<").Replace(">P1<", ">P2<");
            var first = new FrenchCorrectionAmountEvidence15(Hash(credit), Hash(prior1), Bytes(prior1), true, true, true, [new("C1", "P1")]);
            var second = new FrenchCorrectionAmountEvidence15(Hash(credit), Hash(prior2), Bytes(prior2), true, true, true, [new("C2", "P2")]);
            var targets = new[] { new FrenchCorrectionPriorDocument("OLD", new DateOnly(2025, 12, 31), true, "380", 12m, false),
                new FrenchCorrectionPriorDocument("OLD2", new DateOnly(2025, 12, 31), true, "380", 12m, false) };
            var multiple = Evidence(credit, FrenchNegativeInvoicePurpose.Unknown, targets) with
                { AllCancellationTargetsProvided = true, IsCreditCancellation = true, AmountEvidence = first, AdditionalAmountEvidence = [second] };
            check(FrenchCorrectionAmountComparison15.CheckMany(Bytes(credit), [first, second]).Complete &&
                FrenchCorrection15Supplement.CheckAmountEvidence(Bytes(credit), multiple).Complete,
                "A multi-invoice credit compares every explicitly matched line across both prior documents");
            check(!FrenchCorrectionAmountComparison15.CheckMany(Bytes(credit), [first, second with { LineMatches = [new("C1", "P2")] }]).Complete &&
                !FrenchCorrection15Supplement.CheckAmountEvidence(Bytes(credit), multiple with { AdditionalAmountEvidence = [] }).Complete,
                "Duplicate line matches or an omitted cancellation target remain incomplete");
            var oppositeTaxPrior = ComparisonInvoice(cii, false, "10", "-2").Replace(">OLD<", ">OLD2<").Replace(">P1<", ">P2<");
            var mixedPrior = second with { PriorInvoiceXml = Bytes(oppositeTaxPrior), PriorSha256 = Hash(oppositeTaxPrior) };
            var mixedFooter = FrenchCorrectionAmountComparison15.CheckMany(Bytes(credit), [first, mixedPrior]);
            check(!mixedFooter.Complete && !mixedFooter.Issues.Any(i => i.Severity == "error"),
                "Opposite prior footer signs leave an aggregate credit footer incomplete");
            var wrongSecondLine = credit.Replace(">5</a:LineTotalAmount>", ">-5</a:LineTotalAmount>")
                .Replace(">5</cbc:LineExtensionAmount>", ">-5</cbc:LineExtensionAmount>");
            var mixedWithLineError = FrenchCorrectionAmountComparison15.CheckMany(Bytes(wrongSecondLine),
                [first with { InputSha256 = Hash(wrongSecondLine) }, mixedPrior with { InputSha256 = Hash(wrongSecondLine) }]);
            check(!mixedWithLineError.Complete && mixedWithLineError.Issues.Any(i => i.Severity == "error"),
                "A matched line error survives an unrelated ambiguous footer");
            var otherCurrency = prior2.Replace(">EUR<", ">USD<").Replace("currencyID=\"EUR\"", "currencyID=\"USD\"");
            check(!FrenchCorrectionAmountComparison15.CheckMany(Bytes(credit), [first, second with { SellerMatches = false }]).Complete &&
                !FrenchCorrectionAmountComparison15.CheckMany(Bytes(credit), [first, second with { PriorInvoiceXml = Bytes(otherCurrency), PriorSha256 = Hash(otherCurrency) }]).Complete,
                "Unverified seller identity or different invoice currencies leave comparisons incomplete");
            var mixedTargets = targets.ToArray();
            mixedTargets[1] = mixedTargets[1] with { GrossAmount = -12m, NegativeLinesOutweighPositiveLines = true };
            check(!FrenchCorrection15Supplement.Check(Bytes(credit), multiple with { CancellationTargets = mixedTargets }).Complete,
                "A positive credit with mixed target gross signs is not rejected from an ambiguous aggregate alone");
        }
        var creditForComposite = NegativeCredit(false);
        var priorForComposite = new FrenchCorrectionPriorDocument("OLD", new DateOnly(2025, 12, 31), true, "381", 10m, true);
        var context = Evidence(creditForComposite, FrenchNegativeInvoicePurpose.Unknown, priorForComposite) with { AllCancellationTargetsProvided = true };
        var package = FrenchTestPackage.Create();
        var composite = new French15CompositeValidator(package);
        var outcome = composite.CheckInvoiceWithCorrectionEvidence(Bytes(creditForComposite), false, null, context);
        check(outcome.Outcome == "rejected" && outcome.InputSha256 == context.InputSha256.ToLowerInvariant() &&
            outcome.Issues.Any(i => i.Rule == "AFNOR-1.5-4.4.4" && i.Severity == "error"),
            "Composite preserves an established correction violation on the bound input");
    }

    private static bool HasError(string xml, FrenchCorrection15Evidence evidence) =>
        FrenchCorrection15Supplement.Check(Bytes(xml), evidence).Issues.Any(i => i.Rule == "AFNOR-1.5-4.4.4" && i.Severity == "error");
    private static byte[] Bytes(string xml) => Encoding.UTF8.GetBytes(xml);
    private static string Hash(string xml) => Convert.ToHexString(SHA256.HashData(Bytes(xml)));
    private static FrenchCorrection15Evidence Evidence(string xml, FrenchNegativeInvoicePurpose purpose, params FrenchCorrectionPriorDocument[] targets) =>
        new(Convert.ToHexString(SHA256.HashData(Bytes(xml))), purpose, targets);

    private const string UblReference = "<cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>OLD</cbc:ID><cbc:IssueDate>2025-12-31</cbc:IssueDate></cac:InvoiceDocumentReference></cac:BillingReference>";
    private const string CiiReference = "<a:InvoiceReferencedDocument><a:IssuerAssignedID>OLD</a:IssuerAssignedID><a:FormattedIssueDateTime><q:DateTimeString format=\"102\">20251231</q:DateTimeString></a:FormattedIssueDateTime></a:InvoiceReferencedDocument>";
    private const string UblNamespaces = "xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"";
    private const string CiiNamespaces = "xmlns:r=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:a=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\" xmlns:q=\"urn:un:unece:uncefact:data:standard:QualifiedDataType:100\" xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\"";
    private static string NegativeInvoice(bool cii) => cii
        ? $"<r:CrossIndustryInvoice {CiiNamespaces}><r:ExchangedDocument><a:TypeCode>380</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeAgreement><a:NetPriceProductTradePrice><a:ChargeAmount>10</a:ChargeAmount></a:NetPriceProductTradePrice></a:SpecifiedLineTradeAgreement><a:SpecifiedLineTradeDelivery><a:BilledQuantity>-1</a:BilledQuantity></a:SpecifiedLineTradeDelivery><a:SpecifiedLineTradeSettlement><a:SpecifiedTradeSettlementLineMonetarySummation><a:LineTotalAmount>-10</a:LineTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem><a:ApplicableHeaderTradeSettlement>{CiiReference}<a:SpecifiedTradeSettlementHeaderMonetarySummation><a:GrandTotalAmount>-10</a:GrandTotalAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>"
        : $"<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" {UblNamespaces}><cbc:ID>INV</cbc:ID><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode>{UblReference}<cac:LegalMonetaryTotal><cbc:TaxInclusiveAmount>-10</cbc:TaxInclusiveAmount></cac:LegalMonetaryTotal><cac:InvoiceLine><cbc:InvoicedQuantity>-1</cbc:InvoicedQuantity><cbc:LineExtensionAmount>-10</cbc:LineExtensionAmount><cac:Price><cbc:PriceAmount>10</cbc:PriceAmount></cac:Price></cac:InvoiceLine></Invoice>";
    private static string NegativeCredit(bool cii) => cii
        ? $"<r:CrossIndustryInvoice {CiiNamespaces}><r:ExchangedDocument><a:TypeCode>381</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement>{CiiReference}<a:SpecifiedTradeSettlementHeaderMonetarySummation><a:GrandTotalAmount>-10</a:GrandTotalAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>"
        : $"<CreditNote xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2\" {UblNamespaces}><cbc:ID>CN</cbc:ID><cbc:CreditNoteTypeCode>381</cbc:CreditNoteTypeCode>{UblReference}<cac:LegalMonetaryTotal><cbc:TaxInclusiveAmount>-10</cbc:TaxInclusiveAmount></cac:LegalMonetaryTotal></CreditNote>";
    private static string GroupedNegativeCredit(bool cii) => cii
        ? $"<r:CrossIndustryInvoice {CiiNamespaces}><r:ExchangedDocumentContext><a:BusinessProcessSpecifiedDocumentContextParameter><a:ID>S8</a:ID></a:BusinessProcessSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:ExchangedDocument><a:TypeCode>381</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>G1</a:LineID><a:LineStatusReasonCode>GROUP</a:LineStatusReasonCode></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeSettlement>{CiiReference}<a:SpecifiedTradeSettlementLineMonetarySummation><a:GrandTotalAmount>-10</a:GrandTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem><a:ApplicableHeaderTradeSettlement><a:SpecifiedTradeSettlementHeaderMonetarySummation><a:GrandTotalAmount>-10</a:GrandTotalAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>"
        : $"<CreditNote xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2\" {UblNamespaces}><cbc:ID>CN</cbc:ID><cbc:ProfileID>S8</cbc:ProfileID><cbc:CreditNoteTypeCode>381</cbc:CreditNoteTypeCode><cac:LegalMonetaryTotal><cbc:TaxInclusiveAmount>-10</cbc:TaxInclusiveAmount></cac:LegalMonetaryTotal><cac:CreditNoteLine><cbc:ID>G1</cbc:ID><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>CN</cbc:ID><cbc:DocumentStatusCode>GROUP</cbc:DocumentStatusCode></cac:InvoiceDocumentReference></cac:BillingReference>{UblReference}</cac:CreditNoteLine></CreditNote>";
    private static string GroupedNegativeInvoice(bool cii) => cii
        ? $"<r:CrossIndustryInvoice {CiiNamespaces}><r:ExchangedDocumentContext><a:BusinessProcessSpecifiedDocumentContextParameter><a:ID>S8</a:ID></a:BusinessProcessSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:ExchangedDocument><a:TypeCode>380</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>G1</a:LineID><a:LineStatusReasonCode>GROUP</a:LineStatusReasonCode></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeSettlement>{CiiReference}<a:SpecifiedTradeSettlementLineMonetarySummation><a:GrandTotalAmount>-10</a:GrandTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem><a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>L1</a:LineID><a:ParentLineID>G1</a:ParentLineID><a:LineStatusReasonCode>DETAIL</a:LineStatusReasonCode></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeAgreement><a:NetPriceProductTradePrice><a:ChargeAmount>10</a:ChargeAmount></a:NetPriceProductTradePrice></a:SpecifiedLineTradeAgreement><a:SpecifiedLineTradeDelivery><a:BilledQuantity>-1</a:BilledQuantity></a:SpecifiedLineTradeDelivery><a:SpecifiedLineTradeSettlement><a:SpecifiedTradeSettlementLineMonetarySummation><a:LineTotalAmount>-10</a:LineTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem><a:ApplicableHeaderTradeSettlement><a:SpecifiedTradeSettlementHeaderMonetarySummation><a:GrandTotalAmount>-10</a:GrandTotalAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>"
        : $"<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" {UblNamespaces}><cbc:ID>INV</cbc:ID><cbc:ProfileID>S8</cbc:ProfileID><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cac:LegalMonetaryTotal><cbc:TaxInclusiveAmount>-10</cbc:TaxInclusiveAmount></cac:LegalMonetaryTotal><cac:InvoiceLine><cbc:ID>G1</cbc:ID><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>INV</cbc:ID><cbc:DocumentStatusCode>GROUP</cbc:DocumentStatusCode></cac:InvoiceDocumentReference></cac:BillingReference>{UblReference}</cac:InvoiceLine><cac:InvoiceLine><cbc:ID>L1</cbc:ID><cbc:InvoicedQuantity>-1</cbc:InvoicedQuantity><cbc:LineExtensionAmount>-10</cbc:LineExtensionAmount><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>INV</cbc:ID><cbc:DocumentStatusCode>DETAIL</cbc:DocumentStatusCode></cac:InvoiceDocumentReference><cac:BillingReferenceLine><cbc:ID>G1</cbc:ID></cac:BillingReferenceLine></cac:BillingReference><cac:Price><cbc:PriceAmount>10</cbc:PriceAmount></cac:Price></cac:InvoiceLine></Invoice>";
    private static string GlobalRebate(bool cii) => cii
        ? $"<r:CrossIndustryInvoice {CiiNamespaces}><r:ExchangedDocument><a:TypeCode>262</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeAgreement><a:ContractReferencedDocument><a:IssuerAssignedID>CONTRACT-1</a:IssuerAssignedID></a:ContractReferencedDocument></a:ApplicableHeaderTradeAgreement><a:ApplicableHeaderTradeSettlement><a:BillingSpecifiedPeriod><a:StartDateTime><u:DateTimeString format=\"102\">20260101</u:DateTimeString></a:StartDateTime></a:BillingSpecifiedPeriod></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>"
        : $"<CreditNote xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2\" {UblNamespaces}><cbc:CreditNoteTypeCode>262</cbc:CreditNoteTypeCode><cac:InvoicePeriod><cbc:StartDate>2026-01-01</cbc:StartDate></cac:InvoicePeriod><cac:ContractDocumentReference><cbc:ID>CONTRACT-1</cbc:ID></cac:ContractDocumentReference></CreditNote>";
    private static string ComparisonInvoice(bool cii, bool credit, string line, string tax) => cii
        ? $"<r:CrossIndustryInvoice {CiiNamespaces}><r:ExchangedDocument><a:ID>{(credit ? "CN" : "OLD")}</a:ID><a:TypeCode>{(credit ? "381" : "380")}</a:TypeCode><a:IssueDateTime><u:DateTimeString format=\"102\">20251231</u:DateTimeString></a:IssueDateTime></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>{(credit ? "C1" : "P1")}</a:LineID></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeSettlement><a:SpecifiedTradeSettlementLineMonetarySummation><a:LineTotalAmount>{line}</a:LineTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem><a:ApplicableHeaderTradeSettlement><a:InvoiceCurrencyCode>EUR</a:InvoiceCurrencyCode>{(credit ? CiiReference : "")}<a:SpecifiedTradeSettlementHeaderMonetarySummation><a:LineTotalAmount>10</a:LineTotalAmount><a:TaxBasisTotalAmount>10</a:TaxBasisTotalAmount><a:TaxTotalAmount currencyID=\"EUR\">{tax}</a:TaxTotalAmount><a:GrandTotalAmount>12</a:GrandTotalAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>"
        : $"<{(credit ? "CreditNote" : "Invoice")} xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:{(credit ? "CreditNote" : "Invoice")}-2\" {UblNamespaces}><cbc:ID>{(credit ? "CN" : "OLD")}</cbc:ID><cbc:IssueDate>2025-12-31</cbc:IssueDate><cbc:{(credit ? "CreditNoteTypeCode" : "InvoiceTypeCode")}>{(credit ? "381" : "380")}</cbc:{(credit ? "CreditNoteTypeCode" : "InvoiceTypeCode")}><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode>{(credit ? UblReference : "")}<cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">{tax}</cbc:TaxAmount></cac:TaxTotal><cac:LegalMonetaryTotal><cbc:LineExtensionAmount>10</cbc:LineExtensionAmount><cbc:TaxExclusiveAmount>10</cbc:TaxExclusiveAmount><cbc:TaxInclusiveAmount>12</cbc:TaxInclusiveAmount></cac:LegalMonetaryTotal><cac:{(credit ? "CreditNoteLine" : "InvoiceLine")}><cbc:ID>{(credit ? "C1" : "P1")}</cbc:ID><cbc:LineExtensionAmount>{line}</cbc:LineExtensionAmount></cac:{(credit ? "CreditNoteLine" : "InvoiceLine")}></{(credit ? "CreditNote" : "Invoice")}>";
    private static string GroupedComparisonCredit(bool cii) => cii
        ? $"<r:CrossIndustryInvoice {CiiNamespaces}><r:ExchangedDocumentContext><a:BusinessProcessSpecifiedDocumentContextParameter><a:ID>S8</a:ID></a:BusinessProcessSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:ExchangedDocument><a:ID>CN</a:ID><a:TypeCode>381</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>G1</a:LineID><a:LineStatusReasonCode>GROUP</a:LineStatusReasonCode></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeSettlement>{CiiReference}<a:SpecifiedTradeSettlementLineMonetarySummation><a:LineTotalAmount>10</a:LineTotalAmount><a:TaxTotalAmount currencyID=\"EUR\">2</a:TaxTotalAmount><a:GrandTotalAmount currencyID=\"EUR\">12</a:GrandTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem><a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>C1</a:LineID><a:ParentLineID>G1</a:ParentLineID><a:LineStatusReasonCode>DETAIL</a:LineStatusReasonCode></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeSettlement><a:SpecifiedTradeSettlementLineMonetarySummation><a:LineTotalAmount>10</a:LineTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem><a:ApplicableHeaderTradeSettlement><a:InvoiceCurrencyCode>EUR</a:InvoiceCurrencyCode></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>"
        : $"<CreditNote xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2\" {UblNamespaces}><cbc:ID>CN</cbc:ID><cbc:ProfileID>S8</cbc:ProfileID><cbc:CreditNoteTypeCode>381</cbc:CreditNoteTypeCode><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode><cac:CreditNoteLine><cbc:ID>G1</cbc:ID><cbc:LineExtensionAmount>10</cbc:LineExtensionAmount><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>CN</cbc:ID><cbc:DocumentStatusCode>GROUP</cbc:DocumentStatusCode></cac:InvoiceDocumentReference></cac:BillingReference>{UblReference}<cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">2</cbc:TaxAmount></cac:TaxTotal></cac:CreditNoteLine><cac:CreditNoteLine><cbc:ID>C1</cbc:ID><cbc:LineExtensionAmount>10</cbc:LineExtensionAmount><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>CN</cbc:ID><cbc:DocumentStatusCode>DETAIL</cbc:DocumentStatusCode></cac:InvoiceDocumentReference><cac:BillingReferenceLine><cbc:ID>G1</cbc:ID></cac:BillingReferenceLine></cac:BillingReference></cac:CreditNoteLine></CreditNote>";
}
