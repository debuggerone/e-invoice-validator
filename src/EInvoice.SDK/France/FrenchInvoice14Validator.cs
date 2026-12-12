using System.Security.Cryptography;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Selected 1.4 checks and the exact authenticated official baseline used.</summary>
public sealed record FrenchInvoice14Result(string Outcome, string BaselineManifestSha256, string? InputSha256, Result Baseline, FrenchInvoice15BusinessResult AddressCheck)
{
    /// <summary>The selected party name and address checks; AddressCheck remains available for compatibility.</summary>
    public FrenchInvoice15BusinessResult PartyCheck => AddressCheck;
    /// <summary>Selected checks of preceding invoice references.</summary>
    public FrenchInvoice15BusinessResult? PriorReferenceCheck { get; init; }
    /// <summary>Selected checks of deliver-to address countries.</summary>
    public FrenchInvoice15BusinessResult? DeliveryAddressCheck { get; init; }
    /// <summary>Selected checks of item attribute names and values.</summary>
    public FrenchInvoice15BusinessResult? ItemAttributeCheck { get; init; }
    /// <summary>Selected checks of supporting-document references.</summary>
    public FrenchInvoice15BusinessResult? SupportingReferenceCheck { get; init; }
    /// <summary>Selected checks of header invoice periods.</summary>
    public FrenchInvoice15BusinessResult? InvoicePeriodCheck { get; init; }
    /// <summary>Selected checks of mandatory invoice header fields.</summary>
    public FrenchInvoice15BusinessResult? HeaderCheck { get; init; }
    /// <summary>Selected checks of mandatory invoice line fields.</summary>
    public FrenchInvoice15BusinessResult? LineCheck { get; init; }
    /// <summary>Published extended GROUP-line net amount checks.</summary>
    public FrenchInvoice15BusinessResult? LineNetGroupCheck { get; init; }
    /// <summary>Published invoice-line net amount format checks.</summary>
    public FrenchInvoice15BusinessResult? LineNetFormatCheck { get; init; }
    /// <summary>Published category-specific invoice-line VAT rate checks.</summary>
    public FrenchInvoice15BusinessResult? LineVatRateCheck { get; init; }
    /// <summary>Published invoice-line gross unit-price checks.</summary>
    public FrenchInvoice15BusinessResult? GrossPriceCheck { get; init; }
    /// <summary>Published invoice-line price allowance checks.</summary>
    public FrenchInvoice15BusinessResult? PriceAllowanceCheck { get; init; }
    /// <summary>Selected checks of mandatory invoice totals.</summary>
    public FrenchInvoice15BusinessResult? TotalsCheck { get; init; }
    /// <summary>Published invoice net-total reconciliation.</summary>
    public FrenchInvoice15BusinessResult? NetTotalCheck { get; init; }
    /// <summary>Published invoice gross-total reconciliation.</summary>
    public FrenchInvoice15BusinessResult? GrossTotalCheck { get; init; }
    /// <summary>Selected checks of mandatory VAT breakdown fields.</summary>
    public FrenchInvoice15BusinessResult? VatBreakdownCheck { get; init; }
    /// <summary>Published VAT exemption-code list checks.</summary>
    public FrenchInvoice15BusinessResult? VatExemptionCodeCheck { get; init; }
    /// <summary>Published VAT breakdown amount and calculation checks.</summary>
    public FrenchInvoice15BusinessResult? VatAmountCheck { get; init; }
    /// <summary>Published prohibitions on VAT exemption reasons.</summary>
    public FrenchInvoice15BusinessResult? VatReasonProhibitionCheck { get; init; }
    /// <summary>Selected checks of payment instruction and account presence.</summary>
    public FrenchInvoice15BusinessResult? PaymentCheck { get; init; }
    /// <summary>Selected checks of seller identification presence.</summary>
    public FrenchInvoice15BusinessResult? SellerIdentifierCheck { get; init; }
    /// <summary>Selected checks of line adjustment field presence.</summary>
    public FrenchInvoice15BusinessResult? LineAdjustmentCheck { get; init; }
    /// <summary>Selected checks of document adjustment field presence.</summary>
    public FrenchInvoice15BusinessResult? DocumentAdjustmentCheck { get; init; }
    /// <summary>Selected checks of accounting-currency VAT-total presence.</summary>
    public FrenchInvoice15BusinessResult? AccountingVatCheck { get; init; }
    /// <summary>Selected checks of billing framework presence and compatibility.</summary>
    public FrenchInvoice15BusinessResult? ProcessCheck { get; init; }
    /// <summary>Selected checks of invoice line periods.</summary>
    public FrenchInvoice15BusinessResult? LinePeriodCheck { get; init; }
    /// <summary>Selected checks of due date and payment terms presence.</summary>
    public FrenchInvoice15BusinessResult? PayableTermsCheck { get; init; }
    /// <summary>Published payable amount reconciliation.</summary>
    public FrenchInvoice15BusinessResult? PayableCalculationCheck { get; init; }
    /// <summary>Selected checks of payment card information.</summary>
    public FrenchInvoice15BusinessResult? CardCheck { get; init; }
    /// <summary>Selected checks of required and unique invoice note subjects and text presence.</summary>
    public FrenchInvoice15BusinessResult? NoteSubjectCheck { get; init; }
    /// <summary>Selected checks of identifier scheme presence.</summary>
    public FrenchInvoice15BusinessResult? IdentifierSchemeCheck { get; init; }
    /// <summary>Selected checks of invoiced-object identifier uniqueness.</summary>
    public FrenchInvoice15BusinessResult? ObjectReferenceCheck { get; init; }
    /// <summary>Selected checks of global rebate credit references.</summary>
    public FrenchInvoice15BusinessResult? RebateReferenceCheck { get; init; }
    /// <summary>Selected checks of corrective invoice references.</summary>
    public FrenchInvoice15BusinessResult? CorrectionReferenceCheck { get; init; }
    /// <summary>Selected checks of credit invoice references.</summary>
    public FrenchInvoice15BusinessResult? CreditReferenceCheck { get; init; }
    /// <summary>Selected checks of euro accounting requirements.</summary>
    public FrenchInvoice15BusinessResult? EuroAccountingCheck { get; init; }
    /// <summary>Selected checks of already-paid invoice totals and date.</summary>
    public FrenchInvoice15BusinessResult? PaidProcessCheck { get; init; }
    /// <summary>Selected checks of due-date ordering.</summary>
    public FrenchInvoice15BusinessResult? DueDateCheck { get; init; }
    /// <summary>Selected checks of party identifier values and scope.</summary>
    public FrenchInvoice15BusinessResult? PartyIdentifierCheck { get; init; }
    /// <summary>Context-dependent checks, when caller-authenticated context was supplied.</summary>
    public FrenchInvoice14ExternalResult? ExternalContextCheck { get; init; }
    /// <summary>Context-dependent B2B seller and buyer routing requirements.</summary>
    public FrenchInvoice15BusinessResult? RoutingCheck { get; init; }
    /// <summary>BR-FR-CO-16, incomplete unless the required authenticated franchise facts are supplied.</summary>
    public FrenchInvoice15BusinessResult? FranchiseCheck { get; init; }
    /// <summary>BR-FR-CO-06 advance-payment date applicability and evidence.</summary>
    public FrenchInvoice15BusinessResult? AdvancePaymentCheck { get; init; }
    /// <summary>Separately selected Chorus Pro checks; these are not part of the authenticated 1.4 ruleset.</summary>
    public FrenchChorusPro15Result? ChorusProCheck { get; init; }
    /// <summary>The selected checks do not establish complete French 1.4 conformance.</summary>
    public bool Full14CoverageEstablished => false;
}

/// <summary>Runs a pinned, authenticated published 1.4 invoice package and selected 1.4 checks.</summary>
public sealed class FrenchInvoice14Validator
{
    private readonly LoadedRulePackage package;
    private readonly Validator validator;

    public FrenchInvoice14Validator(LoadedRulePackage package, Validator? validator = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        if (package.Standard != "france-invoice" || package.Version != "1.4.0.04" || !package.IsAuthenticatedSnapshot)
            throw new ArgumentException("An authenticated published French invoice 1.4.0.04 package is required.", nameof(package));
        this.package = package;
        var limits = validator?.InputLimits ?? FrenchInvoiceIntakePolicy.DefaultInvoiceXmlLimits;
        this.validator = validator ?? new Validator(new SaxonSchematron(40_000_000, limits), null, limits);
    }

    public FrenchInvoice14Result Check(byte[] xml) => Check(xml, null, null);

    /// <remarks>The caller is responsible for authenticating the supplied payment evidence.</remarks>
    public FrenchInvoice14Result Check(byte[] xml, FrenchInvoice14PaymentEvidence? paymentEvidence) => Check(xml, paymentEvidence, null);

    /// <remarks>The caller authenticates all supplied facts; their hashes bind them to the captured invoice.</remarks>
    public FrenchInvoice14Result Check(byte[] xml, FrenchInvoice14PaymentEvidence? paymentEvidence, FrenchInvoice14ExternalEvidence? externalEvidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        // Bound the allocation before capturing the bytes shared by both checks.
        if (xml.Length > validator.InputLimits.MaxBytes)
        {
            var issue = new Issue("france-invoice-1.4", "information", "Invoice exceeds the input byte limit.");
            return new("incomplete", package.ManifestSha256, null, new Result([issue], false), new(false, []));
        }
        using var limitScope = FrenchBoundedXml.UseLimits(validator.InputLimits);
        var snapshot = (byte[])xml.Clone();
        var hash = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
        var chorus = CheckChorus(snapshot, hash, externalEvidence);
        var baseline = package.Registry.Validate(snapshot, package.Version, validator);
        // A missing registered identity means this package did not select a rule set
        // for the input; never turn that mismatch into a supplemental rejection.
        var party = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Party checks require a matching baseline profile.")])
            : FrenchInvoice14PartyAddressSupplement.Check(snapshot);
        var priorReferences = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Prior-reference checks require a matching baseline profile.")])
            : FrenchInvoice14PriorReferenceSupplement.Check(snapshot);
        var delivery = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Delivery-address checks require a matching baseline profile.")])
            : FrenchInvoice14DeliveryAddressSupplement.Check(snapshot);
        var attributes = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Item-attribute checks require a matching baseline profile.")])
            : FrenchInvoice14ItemAttributeSupplement.Check(snapshot);
        var supporting = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Supporting-reference checks require a matching baseline profile.")])
            : FrenchInvoice14SupportingReferenceSupplement.Check(snapshot);
        var period = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Invoice-period checks require a matching baseline profile.")])
            : FrenchInvoice14InvoicePeriodSupplement.Check(snapshot);
        var header = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Header checks require a matching baseline profile.")])
            : FrenchInvoice14HeaderSupplement.Check(snapshot);
        var lines = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Line checks require a matching baseline profile.")])
            : FrenchInvoice14LineSupplement.Check(snapshot);
        var lineVatRates = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Line VAT rate checks require a matching baseline profile.")])
            : FrenchInvoice14LineVatRates.Check(snapshot);
        var grossPrice = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Gross price checks require a matching baseline profile.")])
            : FrenchInvoice14GrossPrice.Check(snapshot);
        var priceAllowance = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Price allowance checks require a matching baseline profile.")])
            : FrenchInvoice14PriceAllowance.Check(snapshot);
        var lineNetGroups = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "GROUP line net checks require a matching baseline profile.")])
            : FrenchInvoice14LineNetGroups.Check(snapshot);
        var lineNetFormat = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Line-net format checks require a matching baseline profile.")])
            : FrenchInvoice14LineNetFormat.Check(snapshot);
        var totals = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Totals checks require a matching baseline profile.")])
            : FrenchInvoice14TotalsPresenceSupplement.Check(snapshot);
        var netTotal = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Net total checks require a matching baseline profile.")])
            : FrenchInvoice14NetTotal.Check(snapshot);
        var grossTotal = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Gross total checks require a matching baseline profile.")])
            : FrenchInvoice14GrossTotal.Check(snapshot);
        var vatBreakdowns = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "VAT-breakdown checks require a matching baseline profile.")])
            : FrenchInvoice14VatBreakdownPresence.Check(snapshot);
        var vatReasonProhibition = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "VAT reason checks require a matching baseline profile.")])
            : FrenchInvoice14VatReasonProhibition.Check(snapshot);
        var payableCalculation = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Payable reconciliation requires a matching baseline profile.")])
            : FrenchInvoice14PayableCalculation.Check(snapshot);
        var vatAmount = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "VAT amount checks require a matching baseline profile.")])
            : FrenchInvoice14VatAmount.Check(snapshot);
        var vatExemptionCodes = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "VAT exemption-code checks require a matching baseline profile.")])
            : FrenchInvoice14VatExemptionCodes.Check(snapshot);
        var payment = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Payment checks require a matching baseline profile.")])
            : FrenchInvoice14PaymentPresenceSupplement.Check(snapshot);
        var sellerIdentifier = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Seller identifier checks require a matching baseline profile.")])
            : FrenchInvoice14SellerIdentifierSupplement.Check(snapshot);
        var lineAdjustments = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Line adjustment checks require a matching baseline profile.")])
            : FrenchInvoice14LineAdjustmentSupplement.Check(snapshot);
        var documentAdjustments = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Document adjustment checks require a matching baseline profile.")])
            : FrenchInvoice14DocumentAdjustmentSupplement.Check(snapshot);
        var accountingVat = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Accounting VAT checks require a matching baseline profile.")])
            : FrenchInvoice14AccountingVatPresence.Check(snapshot);
        var process = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Billing framework checks require a matching baseline profile.")])
            : FrenchInvoice14ProcessPresence.Check(snapshot);
        var linePeriods = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Line period checks require a matching baseline profile.")])
            : FrenchInvoice14LinePeriodSupplement.Check(snapshot);
        var payableTerms = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Payable terms checks require a matching baseline profile.")])
            : FrenchInvoice14PayableTermsSupplement.Check(snapshot);
        var cards = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Card checks require a matching baseline profile.")])
            : FrenchInvoice14CardPresenceSupplement.Check(snapshot);
        var notes = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Note subject checks require a matching baseline profile.")])
            : FrenchInvoice14NoteSubjectSupplement.Check(snapshot);
        var schemes = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Identifier scheme checks require a matching baseline profile.")])
            : FrenchInvoice14IdentifierSchemeSupplement.Check(snapshot);
        var objects = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Object reference checks require a matching baseline profile.")])
            : FrenchInvoice14ObjectReferenceSupplement.Check(snapshot);
        var rebate = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Global rebate checks require a matching baseline profile.")])
            : FrenchInvoice14RebateReferenceSupplement.Check(snapshot);
        var correction = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Corrective reference checks require a matching baseline profile.")])
            : FrenchInvoice14CorrectionReferenceSupplement.Check(snapshot);
        var credit = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Credit reference checks require a matching baseline profile.")])
            : FrenchInvoice14CreditReferenceSupplement.Check(snapshot);
        var euroAccounting = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Euro accounting checks require a matching baseline profile.")])
            : FrenchInvoice14EuroAccountingSupplement.Check(snapshot);
        var paidProcess = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Paid-process checks require a matching baseline profile.")])
            : FrenchInvoice14PaidProcessSupplement.Check(snapshot, paymentEvidence);
        var dueDate = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Due-date checks require a matching baseline profile.")])
            : FrenchInvoice14DueDateSupplement.Check(snapshot);
        var partyIdentifiers = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Party identifier checks require a matching baseline profile.")])
            : FrenchInvoice14PartyIdentifiers.Check(snapshot);
        var external = externalEvidence is null ? null : baseline.Profile is null
            ? FrenchInvoice14ExternalContext.Check(snapshot, null)
            : FrenchInvoice14ExternalContext.Check(snapshot, externalEvidence);
        // Only invoice-bound facts may establish whether routing rules apply.
        var routingFacts = externalEvidence is not null &&
            string.Equals(externalEvidence.InputSha256, hash, StringComparison.OrdinalIgnoreCase)
                ? externalEvidence.Parties : null;
        var routing = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Routing checks require a matching baseline profile.")])
            : FrenchInvoice15RoutingSupplement.CheckWithSirenClassification(snapshot, routingFacts?.ProcessedAsB2B, routingFacts?.SellerSiren, routingFacts?.BuyerSiren);
        routing = new FrenchInvoice15BusinessResult(routing.Complete,
            routing.Issues.Select(issue => issue with { Stage = "france-invoice-1.4" }).ToArray());
        // The franchise status is external to the invoice. Do not silently
        // accept a missing context as evidence that the rule does not apply.
        var franchise = external is not null && external.Rules.TryGetValue("BR-FR-CO-16", out var franchiseResult)
            ? franchiseResult
            : new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Authenticated franchise evidence is required.", "BR-FR-CO-16")]);
        // The invoice type establishes non-applicability for ordinary invoices;
        // advance invoices still need authenticated payment-date knowledge.
        var advance = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Advance-payment checks require a matching baseline profile.", "BR-FR-CO-06")])
            : external is not null && external.Rules.TryGetValue("BR-FR-CO-06", out var advanceResult)
                ? advanceResult
                : FrenchInvoice15DepositPaymentSupplement.Check(snapshot, null, null);
        advance = new FrenchInvoice15BusinessResult(advance.Complete,
            advance.Issues.Select(issue => issue with { Stage = "france-invoice-1.4" }).ToArray());
        var independentFailure = (chorus?.Issues.Any(i => i.Severity == "error") ?? false) || routing.Issues.Any(i => i.Severity == "error" && i.Rule is "BR-FR-21" or "BR-FR-22") || advance.Issues.Any(i => i.Rule == "BR-FR-CO-06" && i.Severity == "error") || party.Issues.Any(i => i.Rule is "BR-06" or "BR-07" or "BR-08" or "BR-09" or "BR-10" or "BR-11" or "BR-18" or "BR-19" or "BR-20" or "BR-56" or "BR-CL-14" && i.Severity == "error") ||
            priorReferences.Issues.Any(i => i.Rule == "BR-55" && i.Severity == "error") ||
            delivery.Issues.Any(i => i.Rule == "BR-57" && i.Severity == "error") ||
            attributes.Issues.Any(i => i.Rule is "BR-54" or "BR-FR-27" or "BR-FR-28" && i.Severity == "error") ||
            supporting.Issues.Any(i => i.Rule == "BR-52" && i.Severity == "error") ||
            period.Issues.Any(i => i.Rule is "BR-29" or "BR-CO-19" && i.Severity == "error") ||
            header.Issues.Any(i => i.Rule is "BR-02" or "BR-03" or "BR-04" or "BR-05" && i.Severity == "error") ||
            priceAllowance.Issues.Any(i => i.Severity == "error" && i.Rule is "BR-FR-DEC-03_BT-147" or "UBL-SR-37" or "BR-FREXT-CL-19-GP" or "BR-CL-19" or "BR-CL-20" or "BR-FREXT-CL-20" or "BR-FREXT-CL-20-TAX" or "BR-FREXT-CL-20-LISTID" or "FX-SCH-A-000530" or "FX-SCH-A-000531" or "FX-SCH-A-001033" or "FX-SCH-A-001034" or "FX-SCH-A-001035" or "FX-SCH-A-001036") ||
            grossPrice.Issues.Any(i => i.Severity == "error" && i.Rule is "BR-28" or "BR-FR-DEC-03_BT-148") ||
            lineVatRates.Issues.Any(i => i.Severity == "error" && i.Rule is "BR-FR-DEC-04_BT-152" or "BR-S-05" or "BR-Z-05" or "BR-E-05" or "BR-AE-05" or "BR-IC-05" or "BR-G-05" or "BR-O-05" or "BR-AF-05" or "BR-AG-05") ||
            lineNetGroups.Issues.Any(i => i.Severity == "error" && i.Rule is "BR-FREXT-08" or "BR-FREXT-12" or "BR-FXEXT-08" or "BR-FXEXT-12") ||
            lineNetFormat.Issues.Any(i => i.Severity == "error" && i.Rule is "BR-FR-DEC-01_BT-131" or "BR-DEC-23") ||
            lines.Issues.Any(i => i.Rule is "BR-16" or "BR-21" or "BR-22" or "BR-23" or "BR-24" or "BR-25" or "BR-26" or "BR-CO-04" or "BR-FREXT-CO-04" or "BR-FXEXT-CO-04" or "BR-CL-18" or "FX-SCH-A-001128" or "BR-FREXT-BR-22" or "BR-FREXT-BR-23" or "BR-FREXT-BR-24" or "BR-FREXT-BR-26" or "BR-FXEXT-BR-22" or "BR-FXEXT-BR-23" or "BR-FXEXT-BR-24" or "BR-FXEXT-BR-26" or "BR-FREXT-22" or "BR-FREXT-23" or "BR-FREXT-24" or "BR-FREXT-26" && i.Severity == "error") ||
            grossTotal.Issues.Any(i => i.Severity == "error" && i.Rule is "BR-CO-15" or "BR-FREXT-CO-15" or "BR-FXEXT-CO-15") ||
            netTotal.Issues.Any(i => i.Severity == "error" && i.Rule is "BR-CO-13" or "BR-FREXT-CO-13" or "BR-FXEXT-CO-13") ||
            totals.Issues.Any(i => i.Rule is "BR-12" or "BR-13" or "BR-14" or "BR-15" && i.Severity == "error") ||
            vatReasonProhibition.Issues.Any(i => i.Severity == "error" && i.Rule is "BR-S-10" or "BR-Z-10" or "BR-AF-10" or "BR-AG-10") ||
            vatAmount.Issues.Any(i => i.Severity == "error" && i.Rule is "BR-CO-17" or "BR-AE-09" or "BR-E-09" or "BR-G-09" or "BR-IC-09" or "BR-O-09" or "BR-Z-09" or "BR-S-09" or "BR-AF-09" or "BR-AG-09") ||
            vatExemptionCodes.Issues.Any(i => i.Severity == "error" && i.Rule is "BR-CL-22" or "FX-SCH-A-000181" or "FX-SCH-A-000855" or "FX-SCH-A-000956" or "FX-SCH-A-000967" or "FX-SCH-A-000976" or "FX-SCH-A-001065" or "FX-SCH-A-001130") ||
            vatBreakdowns.Issues.Any(i => i.Rule is "BR-45" or "BR-46" or "BR-47" or "BR-48" or "BR-CO-18" or "BR-E-10" or "BR-AE-10" or "BR-O-10" or "BR-G-10" or "BR-IC-10" && i.Severity == "error") ||
            payableCalculation.Issues.Any(i => i.Severity == "error" && i.Rule is "BR-CO-16" or "BR-FXEXT-CO-16") ||
            payment.Issues.Any(i => i.Rule is "BR-49" or "BR-50" or "BR-61" && i.Severity == "error") ||
            sellerIdentifier.Issues.Any(i => i.Rule == "BR-CO-26" && i.Severity == "error") ||
            lineAdjustments.Issues.Any(i => i.Rule is "BR-41" or "BR-42" or "BR-43" or "BR-44" or "BR-FREXT-BR-44" or "BR-FXEXT-BR-44" && i.Severity == "error") ||
            documentAdjustments.Issues.Any(i => i.Rule is "BR-31" or "BR-32" or "BR-33" or "BR-36" or "BR-37" or "BR-38" or "BR-FREXT-BR-38" or "BR-FXEXT-BR-38" && i.Severity == "error") ||
            accountingVat.Issues.Any(i => i.Rule == "BR-53" && i.Severity == "error") ||
            process.Issues.Any(i => i.Rule is "BR-FR-08" or "BR-FR-CO-08" && i.Severity == "error") ||
            linePeriods.Issues.Any(i => i.Rule is "BR-CO-20" or "BR-30" && i.Severity == "error") ||
            payableTerms.Issues.Any(i => i.Rule == "BR-CO-25" && i.Severity == "error") ||
            cards.Issues.Any(i => i.Rule == "BR-51" && i.Severity == "error") ||
            notes.Issues.Any(i => i.Rule is "BR-FR-05" or "BR-FR-06" && i.Severity == "error") ||
            schemes.Issues.Any(i => i.Rule is "BR-62" or "BR-63" or "BR-64" or "BR-65" && i.Severity == "error") ||
            objects.Issues.Any(i => i.Rule is "BR-FR-29" or "BR-FR-30" && i.Severity == "error") ||
            rebate.Issues.Any(i => i.Rule == "BR-FR-CO-03" && i.Severity == "error") ||
            correction.Issues.Any(i => i.Rule == "BR-FR-CO-04" && i.Severity == "error") ||
            credit.Issues.Any(i => i.Rule == "BR-FR-CO-05" && i.Severity == "error") ||
            euroAccounting.Issues.Any(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error") ||
            paidProcess.Issues.Any(i => i.Rule == "BR-FR-CO-09" && i.Severity == "error") ||
            dueDate.Issues.Any(i => i.Rule == "BR-FR-CO-07" && i.Severity == "error") ||
            partyIdentifiers.Issues.Any(i => i.Rule is "BR-CL-11" or "BR-CO-09" or "BR-FR-09" or "BR-FR-23" or "BR-FR-24" or "BR-FR-25" or "BR-FR-32" or "BR-FR-CO-10" or "BR-FR-CO-11" && i.Severity == "error") ||
            (external is not null && external.Rules.Values.SelectMany(result => result.Issues).Any(i => i.Severity == "error" &&
                i.Rule is "BR-FR-07" or "BR-FR-10" or "BR-FR-11" or "BR-FR-12" or "BR-FR-13" or "BR-FR-21" or "BR-FR-22" or "BR-FR-14" or "BR-FR-CO-01" or "BR-FR-CO-02" or "BR-FR-CO-06" or "BR-FR-CO-13" or "BR-FR-CO-16" or "BR-FR-CO-17"));
        var outcome = baseline.Outcome == "rejected" || independentFailure ? "rejected" :
            baseline.Outcome == "valid" && party.Complete && priorReferences.Complete && delivery.Complete && attributes.Complete && supporting.Complete && period.Complete && header.Complete && lines.Complete && lineNetGroups.Complete && lineNetFormat.Complete && lineVatRates.Complete && grossPrice.Complete && priceAllowance.Complete && totals.Complete && netTotal.Complete && grossTotal.Complete && vatBreakdowns.Complete && vatExemptionCodes.Complete && vatAmount.Complete && vatReasonProhibition.Complete && payment.Complete && sellerIdentifier.Complete && lineAdjustments.Complete && documentAdjustments.Complete && accountingVat.Complete && process.Complete && linePeriods.Complete && payableTerms.Complete && payableCalculation.Complete && cards.Complete && notes.Complete && schemes.Complete && objects.Complete && rebate.Complete && correction.Complete && credit.Complete && euroAccounting.Complete && paidProcess.Complete && dueDate.Complete && partyIdentifiers.Complete && routing.Complete && franchise.Complete && advance.Complete && (external?.Complete ?? true) ? "valid" : "incomplete";
        if (outcome == "valid" && chorus is { Complete: false }) outcome = "incomplete";
        return new FrenchInvoice14Result(outcome, package.ManifestSha256, hash, baseline, party) { PriorReferenceCheck = priorReferences, DeliveryAddressCheck = delivery, ItemAttributeCheck = attributes, SupportingReferenceCheck = supporting, InvoicePeriodCheck = period, HeaderCheck = header, LineCheck = lines, LineNetFormatCheck = lineNetFormat, LineNetGroupCheck = lineNetGroups, LineVatRateCheck = lineVatRates, GrossPriceCheck = grossPrice, PriceAllowanceCheck = priceAllowance, TotalsCheck = totals, NetTotalCheck = netTotal, GrossTotalCheck = grossTotal, VatBreakdownCheck = vatBreakdowns, VatExemptionCodeCheck = vatExemptionCodes, VatAmountCheck = vatAmount, VatReasonProhibitionCheck = vatReasonProhibition, PaymentCheck = payment, SellerIdentifierCheck = sellerIdentifier, LineAdjustmentCheck = lineAdjustments, DocumentAdjustmentCheck = documentAdjustments, AccountingVatCheck = accountingVat, ProcessCheck = process, LinePeriodCheck = linePeriods, PayableTermsCheck = payableTerms, PayableCalculationCheck = payableCalculation, CardCheck = cards, NoteSubjectCheck = notes, IdentifierSchemeCheck = schemes, ObjectReferenceCheck = objects, RebateReferenceCheck = rebate, CorrectionReferenceCheck = correction, CreditReferenceCheck = credit, EuroAccountingCheck = euroAccounting, PaidProcessCheck = paidProcess, DueDateCheck = dueDate, PartyIdentifierCheck = partyIdentifiers, RoutingCheck = routing, FranchiseCheck = franchise, AdvancePaymentCheck = advance, ExternalContextCheck = external, ChorusProCheck = chorus };
    }

    internal static FrenchChorusPro15Result? CheckChorus(byte[] invoice, string inputHash, FrenchInvoice14ExternalEvidence? context)
    {
        if (context?.ChorusPro is not { } chorus) return null;
        if (!string.Equals(context.InputSha256, inputHash, StringComparison.OrdinalIgnoreCase))
            return new(false, [new Issue("france-chorus-pro", "information", "Chorus Pro evidence is not bound to this invoice.")]);
        return FrenchChorusPro15Supplement.Check(invoice, chorus.BuyerEndpointListed, chorus.BuyerSiren, chorus.Directory);
    }
}
