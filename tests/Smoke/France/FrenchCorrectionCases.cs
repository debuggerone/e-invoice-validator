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
            var groupedInvoice = GroupedNegativeInvoice(cii);
            var negativeGroup = new FrenchCorrectionGroupEvidence("G1", cii ? null : -10m, false, []) { NegativeInvoicePurpose = FrenchNegativeInvoicePurpose.Cancellation };
            var groupedInvoiceEvidence = Evidence(groupedInvoice, FrenchNegativeInvoicePurpose.Unknown) with { Groups = [negativeGroup] };
            check(FrenchCorrection15Supplement.Check(Bytes(groupedInvoice), groupedInvoiceEvidence).Complete &&
                !FrenchCorrection15Supplement.Check(Bytes(groupedInvoice)).Complete,
                "Grouped negative invoice lines use their own cancellation evidence");
            var badGroupReference = cii ? groupedInvoice.Replace(CiiReference, "") : groupedInvoice.Replace(UblReference, "");
            check(HasError(badGroupReference, Evidence(badGroupReference, FrenchNegativeInvoicePurpose.Unknown) with { Groups = [negativeGroup] }),
                "A negative cancellation group requires an applicable invoice reference or period");
        }
        foreach (var cii in new[] { false, true })
        {
            var rebate = GlobalRebate(cii);
            var mapped = FrenchGlobalRebate15Mapping.Read(Bytes(rebate));
            check(mapped.InvoiceType == "381" && mapped.PreviousInvoiceId == "CONTRACT-1" && mapped.PreviousInvoiceDate == new DateOnly(2026, 1, 1),
                "Global rebate source fields map to the public-flow reference");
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
            var badGroupTax = groupedCredit.Replace(">2</cbc:TaxAmount>", ">-2</cbc:TaxAmount>").Replace(">2</a:TaxTotalAmount>", ">-2</a:TaxTotalAmount>");
            check(FrenchCorrectionAmountComparison15.Check(Bytes(badGroupTax), groupedMatch with { InputSha256 = Hash(badGroupTax) }).Issues.Any(i => i.Severity == "error"),
                "Grouped credit tax sign is compared with the referenced invoice");
        }
        var creditForComposite = NegativeCredit(false);
        var priorForComposite = new FrenchCorrectionPriorDocument("OLD", new DateOnly(2025, 12, 31), true, "381", 10m, true);
        var context = Evidence(creditForComposite, FrenchNegativeInvoicePurpose.Unknown, priorForComposite) with { AllCancellationTargetsProvided = true };
        var package = new LoadedRulePackage(new ProfileRuleRegistry([]), "france-invoice", "1.4.0.04", new string('0', 64));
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
