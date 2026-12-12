// Combines a verified historical French package with the implemented 1.5 supplemental checks.

using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Combined diagnostics with explicit baseline identity and coverage state.</summary>
public sealed record French15CompositeResult(string Outcome, string BaselineManifestSha256, IReadOnlyList<Issue> Issues)
{
    /// <summary>The current composite does not yet establish complete AFNOR 1.5 coverage.</summary>
    public bool Full15CoverageEstablished => false;
    public string? CodeListDescriptorSha256 { get; init; }
    /// <summary>Identity of the caller-authenticated currency precision descriptor, when supplied.</summary>
    public string? CurrencyPrecisionDescriptorSha256 { get; init; }
    /// <summary>SHA-256 of the captured input bytes; this identifies but does not authenticate the document.</summary>
    public string? InputSha256 { get; init; }
    /// <summary>Whether an explicitly selected exchange schema completed its check on the captured input.</summary>
    public bool SelectedSchemaChecked { get; init; }
    /// <summary>Identity of the authenticated schema descriptor, when available.</summary>
    public string? SchemaDescriptorSha256 { get; init; }
    /// <summary>Classification of supporting-document purposes in the captured invoice, when assessed.</summary>
    public FrenchAttachmentClassificationResult? AttachmentClassification { get; init; }
}

/// <summary>
/// Runs a verified, explicitly versioned French package and the selected 1.5 checks together. Passing these
/// checks does not claim complete current-edition compliance; absent findings remain incomplete.
/// </summary>
public sealed class French15CompositeValidator
{
    private readonly LoadedRulePackage package;
    private readonly Validator validator;
    private readonly XmlInputLimits inputLimits;
    internal XmlInputLimits InputLimits => inputLimits;
    private readonly FrenchExchangeSchemaValidator? invoiceSchema;

    public French15CompositeValidator(LoadedRulePackage package, Validator? validator = null) : this(package, validator, validator?.InputLimits ?? (package?.Standard == "france-invoice" ? FrenchInvoiceIntakePolicy.DefaultInvoiceXmlLimits : new XmlInputLimits())) { }

    /// <summary>Creates a French validator with explicit bounded XML input limits.</summary>
    public French15CompositeValidator(LoadedRulePackage package, Validator? validator, XmlInputLimits inputLimits) : this(package, validator, inputLimits, null) { }

    /// <summary>Creates a French validator with an explicitly selected trusted invoice exchange schema.</summary>
    public French15CompositeValidator(LoadedRulePackage package, Validator? validator, XmlInputLimits inputLimits, FrenchExchangeSchemaValidator? invoiceSchema)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(inputLimits);
        if (inputLimits.MaxBytes is < 1 or > XmlInputLimits.HardMaxBytes || inputLimits.MaxCharacters is < 1 or > XmlInputLimits.HardMaxBytes ||
            inputLimits.MaxNodes is < 1 or > XmlInputLimits.HardMaxNodes || inputLimits.MaxDepth is < 1 or > XmlInputLimits.HardMaxDepth)
            throw new ArgumentOutOfRangeException(nameof(inputLimits));
        if (validator is not null && validator.InputLimits != inputLimits)
            throw new ArgumentException("The core validator and French supplement input limits must match.", nameof(inputLimits));
        if (package.Standard is not ("france-invoice" or "france-cdar") ||
            (package.Version != "1.4.0.04" && !(package.Standard == "france-invoice" && package.Version == "1.5-partial-facturx-1.10.0")))
            throw new ArgumentException("A supported verified French package is required.", nameof(package));
        if (package.Version == "1.4.0.04" && !package.IsAuthenticatedSnapshot)
            throw new ArgumentException("Historical French packages require an authenticated manifest snapshot.", nameof(package));
        if (package.Version == "1.5-partial-facturx-1.10.0" &&
            (!package.IsVerifiedSnapshot || package.ManifestSha256 != "f52ade3468797e2d0fc7a75ae25850e5bb8fc2a46037d4133ce0e55ece8c450e"))
            throw new ArgumentException("The pinned French 1.5 partial composite is required.", nameof(package));
        this.package = package;
        this.inputLimits = inputLimits;
        if (invoiceSchema is not null && package.Standard != "france-invoice")
            throw new ArgumentException("An invoice exchange schema requires an invoice package.", nameof(invoiceSchema));
        this.invoiceSchema = invoiceSchema;
        this.validator = validator ?? new Validator(new SaxonSchematron(40_000_000, inputLimits), null, inputLimits);
    }

    /// <summary>Preserves the original invoice-check signature for existing compiled callers.</summary>
    public French15CompositeResult CheckInvoice(byte[] xml, bool processedAsB2CInternational, bool? sellerSirenListedInDirectory,
        French15CodeLists? codeLists, bool addressedToChorusPro, bool? buyerEndpointListedInDirectory,
        FrenchInvoiceContext15Evidence? context, bool? sellerInFranchise, FrenchBusinessContext15Evidence? businessContext,
        IReadOnlyDictionary<string, string>? groupGrossAmounts, IReadOnlyDictionary<int, FrenchNoteMeaning>? noteMeanings, bool? processedAsB2B,
        bool? expectsLifecycleStatuses, bool? sellerDirectoryActive, bool? buyerDirectoryActive,
        IReadOnlyDictionary<string, string>? deliverySirens, IReadOnlyDictionary<string, bool>? requiredNoteContent, string? chorusBuyerSiren) =>
        CheckInvoiceWithChorusDirectory(xml, processedAsB2CInternational, sellerSirenListedInDirectory, codeLists, addressedToChorusPro,
            buyerEndpointListedInDirectory, context, sellerInFranchise, businessContext, groupGrossAmounts, noteMeanings, processedAsB2B,
            expectsLifecycleStatuses, sellerDirectoryActive, buyerDirectoryActive, deliverySirens, requiredNoteContent, chorusBuyerSiren);

    /// <summary>Checks an invoice with explicitly supplied processing and directory context.</summary>
    public French15CompositeResult CheckInvoice(byte[] xml, bool processedAsB2CInternational, bool? sellerSirenListedInDirectory,
        French15CodeLists? codeLists = null, bool addressedToChorusPro = false, bool? buyerEndpointListedInDirectory = null,
        FrenchInvoiceContext15Evidence? context = null, bool? sellerInFranchise = null, FrenchBusinessContext15Evidence? businessContext = null,
        IReadOnlyDictionary<string, string>? groupGrossAmounts = null, IReadOnlyDictionary<int, FrenchNoteMeaning>? noteMeanings = null, bool? processedAsB2B = null,
        bool? expectsLifecycleStatuses = null, bool? sellerDirectoryActive = null, bool? buyerDirectoryActive = null,
        IReadOnlyDictionary<string, string>? deliverySirens = null, IReadOnlyDictionary<string, bool>? requiredNoteContent = null, string? chorusBuyerSiren = null, DateOnly? actualPaymentDate = null,
        string? sellerLegalSiren = null, string? buyerLegalSiren = null) =>
        CheckInvoiceWithChorusDirectory(xml, processedAsB2CInternational, sellerSirenListedInDirectory, codeLists, addressedToChorusPro,
            buyerEndpointListedInDirectory, context, sellerInFranchise, businessContext, groupGrossAmounts, noteMeanings, processedAsB2B,
            expectsLifecycleStatuses, sellerDirectoryActive, buyerDirectoryActive, deliverySirens, requiredNoteContent, chorusBuyerSiren,
            sellerLegalSiren: sellerLegalSiren, buyerLegalSiren: buyerLegalSiren, actualPaymentDate: actualPaymentDate);

    /// <summary>Checks an invoice with additional authenticated Chorus Pro directory requirements.</summary>
    public French15CompositeResult CheckInvoiceWithChorusDirectory(byte[] xml, bool processedAsB2CInternational, bool? sellerSirenListedInDirectory,
        French15CodeLists? codeLists = null, bool addressedToChorusPro = false, bool? buyerEndpointListedInDirectory = null,
        FrenchInvoiceContext15Evidence? context = null, bool? sellerInFranchise = null, FrenchBusinessContext15Evidence? businessContext = null,
        IReadOnlyDictionary<string, string>? groupGrossAmounts = null, IReadOnlyDictionary<int, FrenchNoteMeaning>? noteMeanings = null, bool? processedAsB2B = null,
        bool? expectsLifecycleStatuses = null, bool? sellerDirectoryActive = null, bool? buyerDirectoryActive = null,
        IReadOnlyDictionary<string, string>? deliverySirens = null, IReadOnlyDictionary<string, bool>? requiredNoteContent = null, string? chorusBuyerSiren = null,
        FrenchChorusDirectoryEvidence? chorusDirectoryEvidence = null, string? sellerLegalSiren = null, string? buyerLegalSiren = null, DateOnly? actualPaymentDate = null)
    {
        if (package.Standard != "france-invoice") throw new InvalidOperationException("An invoice rule package is required.");
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > inputLimits.MaxBytes)
            return new("incomplete", package.ManifestSha256, [new Issue("france-1.5", "error", "Invoice exceeds the input byte limit.")]) { CodeListDescriptorSha256 = codeLists?.DescriptorSha256 };
        using var limitScope = FrenchBoundedXml.UseLimits(inputLimits);
        // All baseline and supplemental checks must assess the same captured bytes,
        // even if the caller changes its original buffer while validation runs.
        xml = (byte[])xml.Clone();
        var inputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(xml)).ToLowerInvariant();
        var attachmentClassification = FrenchAttachmentClassification.Extract(xml);
        if (processedAsB2CInternational && processedAsB2B == true)
            throw new ArgumentException("B2B and international B2C processing contexts cannot both be asserted.");
        var chorusNoteScope = addressedToChorusPro ? true : FrenchChorusScope15.IsB2gIndicated(xml);
        var useChorus = addressedToChorusPro || chorusNoteScope == true;
        var baseline = package.Registry.Validate(xml, package.Version, validator);
        // This composite uses the current Factur-X 1.10 XSD; a schema rejection
        // from that explicitly selected package is a current-format rejection.
        if (baseline.RejectedDuringSchema && package.Version == "1.5-partial-facturx-1.10.0")
        {
            var independentChorus = useChorus ? FrenchChorusPro15Supplement.Check(xml, buyerEndpointListedInDirectory, chorusBuyerSiren, chorusDirectoryEvidence) : null;
            var findings = (independentChorus?.Issues ?? []).Concat(baseline.Issues).Take(1000).ToArray();
            return new("rejected", package.ManifestSha256, findings) { CodeListDescriptorSha256 = codeLists?.DescriptorSha256, InputSha256 = inputSha256, AttachmentClassification = attachmentClassification };
        }
        // An older schema or a technical baseline failure cannot establish the 1.5
        // outcome. Independent current-edition checks can still establish a rejection.
        var amount = FrenchInvoice15AmountSupplement.Check(xml);
        var business = FrenchInvoice15BusinessSupplement.Check(xml, sellerInFranchise, deliverySirens, requireFranchiseContext: true,
            sellerLegalSiren: sellerLegalSiren, buyerLegalSiren: buyerLegalSiren);
        var requiredNotes = FrenchInvoice15NotesSupplement.Check(xml);
        var cardinality = FrenchInvoice15CardinalitySupplement.Check(xml);
        var lineAdjustments = FrenchInvoice15LineAdjustmentSupplement.Check(xml);
        var adjustmentMeanings = FrenchInvoice15AdjustmentMeaningSupplement.Check(xml, context?.AdjustmentMeanings);
        var lineDetails = FrenchInvoice15LineDetailsSupplement.Check(xml);
        var priorReferences = FrenchInvoice15PriorReferenceSupplement.Check(xml);
        var deliveryAddress = FrenchInvoice15DeliveryAddressSupplement.Check(xml);
        var supportingReferences = FrenchInvoice15SupportingReferenceSupplement.Check(xml);
        var invoicePeriod = FrenchInvoice15InvoicePeriodSupplement.Check(xml);
        var documentAdjustmentReasons = FrenchInvoice15DocumentAdjustmentReasonSupplement.Check(xml);
        var taxPoint = FrenchInvoice15TaxPointSupplement.Check(xml);
        var partyAddresses14 = FrenchInvoice14PartyAddressSupplement.Check(xml);
        var priceBasis = FrenchInvoice15PriceBasisSupplement.Check(xml);
        var effectivePrices = FrenchInvoice15EffectivePriceSupplement.Check(xml, context?.EffectivePrices);
        var zeroVatPrices = FrenchInvoice15ZeroVatPriceSupplement.Check(xml, context?.TypedPriceVat);
        var vatBreakdowns = FrenchInvoice15VatBreakdownSupplement.Check(xml, context?.VatBreakdowns);
        var vatInclusiveAdjustments = FrenchInvoice15VatInclusiveAdjustmentSupplement.Check(xml, context?.VatInclusiveAdjustments);
        var vatInclusiveTotal = FrenchInvoice15VatInclusiveTotalSupplement.Check(xml, context?.VatInclusiveTotal);
        var vatTaxableTotal = FrenchInvoice15VatTaxableTotalSupplement.Check(xml, context?.VatInclusiveTotal);
        var vatContributors = FrenchInvoice15VatContributorSupplement.Check(xml, context?.VatInclusiveTotal);
        var vatAllocation = FrenchInvoice15VatAllocationSupplement.Check(xml, context?.VatInclusiveTotal);
        var processingDate = context?.ValidationDate ?? businessContext?.ValidationDate;
        var datesConflict = context?.ValidationDate is DateOnly suppliedDate && businessContext is not null && suppliedDate != businessContext.ValidationDate;
        var precisionTable = context?.CurrencyPrecisionTable;
        var lineCalculation = precisionTable is not null && codeLists is not null && !string.Equals(precisionTable.SourceArchiveSha256, codeLists.SourceArchiveSha256, StringComparison.OrdinalIgnoreCase)
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.5", "information", "Currency precision and code-list source identities do not match.")])
            : datesConflict && precisionTable is not null
                ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.5", "information", "The supplied processing dates conflict for currency precision.")])
                : FrenchInvoice15LineCalculationSupplement.Check(xml, context?.CurrencyPrecision, precisionTable, processingDate);
        var standardVatCalculation = precisionTable is not null && codeLists is not null && !string.Equals(precisionTable.SourceArchiveSha256, codeLists.SourceArchiveSha256, StringComparison.OrdinalIgnoreCase)
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.5", "information", "Currency precision and code-list source identities do not match.")])
            : datesConflict && precisionTable is not null
                ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.5", "information", "The supplied processing dates conflict for currency precision.")])
                : FrenchInvoice15StandardVatCalculation.Check(xml, context?.CurrencyPrecision, precisionTable, processingDate);
        var standardVatTaxableSum = FrenchInvoice15StandardVatTaxableSum.Check(xml);
        var vatInclusiveEvidence = context?.VatInclusiveLines;
        var vatInclusiveLines = FrenchInvoice15VatInclusiveSupplement.Check(xml, vatInclusiveEvidence);
        var priceChanges = FrenchInvoice15PriceChangeSupplement.Check(xml, context?.PriceChangeLines);
        var profilePeriod = datesConflict
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.5", "information", "The supplied processing dates conflict.")])
            : FrenchInvoice15ProfilePeriod.Check(xml, processingDate);
        var payable = FrenchInvoice15PayableSupplement.Check(xml);
        var payment = FrenchInvoice15PaymentSupplement.Check(xml);
        var depositPayment = businessContext?.DepositPaymentEvidence is { } depositEvidence
            ? FrenchInvoice15DepositPaymentSupplement.CheckWithEvidence(xml, depositEvidence, businessContext.DepositDateKnownAndDifferent, businessContext.DepositPaymentDate)
            : FrenchInvoice15DepositPaymentSupplement.Check(xml, businessContext?.DepositDateKnownAndDifferent, businessContext?.DepositPaymentDate);
        var processType = FrenchInvoice15ProcessTypeSupplement.Check(xml);
        var dueDate = FrenchInvoice15DueDateSupplement.Check(xml);
        var accountingCurrency = FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(xml, context?.AccountingVat);
        var accountingVatPresence = FrenchInvoice15AccountingVatPresence.CheckWithEvidence(xml, context?.AccountingVat);
        var paidProcess = businessContext?.PaidPaymentEvidence is { } paidEvidence
            ? FrenchInvoice15PaidProcessSupplement.CheckWithEvidence(xml, paidEvidence, actualPaymentDate)
            : FrenchInvoice15PaidProcessSupplement.Check(xml, actualPaymentDate);
        var lineTotals = FrenchExtendedLineTotals15Supplement.Check(xml);
        var groupTotals = FrenchExtendedGroupTotals15Supplement.Check(xml);
        var adjustmentTotals = FrenchExtendedAdjustmentTotals15Supplement.Check(xml);
        var totals = FrenchInvoice15TotalsSupplement.Check(xml);
        var textLimits = FrenchInvoice15TextLimits.Check(xml);
        FrenchInvoice15BusinessResult? requiredNoteReview;
        if (context?.RequiredNoteContent is not null && requiredNoteContent is not null)
        {
            var independent = FrenchInvoice15NotesSupplement.CheckRequiredContent(xml, new Dictionary<string, bool>());
            requiredNoteReview = new(false, independent.Issues.Concat([new Issue("france-invoice-1.5", "information", "Conflicting required-note reviews were supplied.", "BR-FR-05")]).ToArray());
        }
        else requiredNoteReview = context?.RequiredNoteContent is not null ? FrenchInvoice15NotesSupplement.CheckRequiredContentWithEvidence(xml, context.RequiredNoteContent)
            : requiredNoteContent is null ? null : FrenchInvoice15NotesSupplement.CheckRequiredContent(xml, requiredNoteContent);
        var identity = FrenchInvoice15IdentitySupplement.Check(xml);
        var parties = FrenchInvoice15PartyRequirements.Check(xml);
        var dates = FrenchInvoice15DateSupplement.CheckWithEvidence(xml, context, includeIssueDate: false);
        var routing = FrenchInvoice15RoutingSupplement.CheckWithSirenClassification(xml, processedAsB2B, sellerLegalSiren, buyerLegalSiren);
        var lifecycleAddresses = FrenchInvoice15RoutingSupplement.CheckLifecycleAddresses(xml, expectsLifecycleStatuses);
        FrenchInvoice15BusinessResult DirectoryCheck(bool seller, FrenchInvoice15DirectoryEvidence? evidence, bool? legacyActive, string? classifiedSiren)
        {
            if (evidence is null)
                return FrenchInvoice15DirectorySupplement.CheckWithSirenClassification(xml, seller ? legacyActive : null, seller ? null : legacyActive,
                    processedAsB2B, checkSeller: seller, checkBuyer: !seller, sellerSiren: seller ? classifiedSiren : null, buyerSiren: seller ? null : classifiedSiren);
            if (legacyActive is not null || (classifiedSiren is not null && classifiedSiren != evidence.Siren))
            {
                var independent = FrenchInvoice15DirectorySupplement.CheckWithSirenClassification(xml, null, null, processedAsB2B, checkSeller: seller, checkBuyer: !seller);
                return new(false, independent.Issues.Concat([new Issue("france-invoice-1.5", "information", "Conflicting directory evidence was supplied.", seller ? "BR-FR-10" : "BR-FR-11")]).ToArray());
            }
            return FrenchInvoice15DirectorySupplement.CheckWithEvidence(xml, evidence, seller, processedAsB2B);
        }
        var sellerDirectory = DirectoryCheck(true, context?.SellerDirectory, sellerDirectoryActive, sellerLegalSiren);
        var buyerDirectory = DirectoryCheck(false, context?.BuyerDirectory, buyerDirectoryActive, buyerLegalSiren);
        var multiSeller = FrenchMultiSeller15Supplement.Check(xml, groupGrossAmounts);
        var multiStructure = FrenchMultiSeller15Structure.Check(xml);
        var creditReference = FrenchInvoice15CreditReference.Check(xml);
        var correction = FrenchCorrection15Supplement.Check(xml);
        var vat = FrenchVatRate15Supplement.Check(xml, processedAsB2CInternational);
        var vatDebits = FrenchVatDebitOption15Supplement.Check(xml, businessContext?.IsServiceSupply, businessContext?.SellerOptedVatOnDebits);
        var vatCategory = FrenchVatCategory15Supplement.CheckWithEvidence(xml, context?.VatCategory);
        var lineVatRates = FrenchInvoice15LineVatRateSupplement.Check(xml);
        var documentVatRates = FrenchInvoice15DocumentVatRateSupplement.Check(xml);
        var vatCategoryBreakdown = FrenchInvoice15VatCategoryBreakdownSupplement.Check(xml);
        var vatPresence = FrenchInvoice15VatPresenceSupplement.Check(xml);
        var vatIdentifiers = FrenchInvoice15VatIdentifiersSupplement.Check(xml);
        var outsideScope = FrenchInvoice15OutsideScopeSupplement.Check(xml);
        var entity = FrenchSingleTaxableEntity15Supplement.CheckWithAssociation(xml, sellerSirenListedInDirectory, businessContext?.SingleTaxableEntityAssociation);
        var codes = codeLists is null ? null : French15CodeListChecks.Check(xml, codeLists);
        var chorus = useChorus ? FrenchChorusPro15Supplement.Check(xml, buyerEndpointListedInDirectory, chorusBuyerSiren, chorusDirectoryEvidence) : null;
        FrenchInvoiceContext15Result? contextResult = null;
        if (context is not null)
        {
            try
            {
                var actualDate = FrenchInvoiceContext15.ReadIssueDate(xml);
                if (context.InvoiceDate is not null && context.InvoiceDate != actualDate)
                    throw new InvalidDataException("The supplied invoice date does not match the invoice.");
                var boundDuplicate = FrenchInvoiceContext15.BindDuplicate(xml, context);
                contextResult = FrenchInvoiceContext15.Check(actualDate, context.ValidationDate, boundDuplicate);
            }
            catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException)
            {
                contextResult = new(false, [new Issue("france-invoice-context-1.5", "information", "The invoice date context could not be bound unambiguously to the document.")]);
            }
        }
        var deliveryAddressResult = FrenchDeliveryAddress15.Check(xml, businessContext);
        var deliveryDateResult = FrenchDeliveryDate15.Check(xml, businessContext);
        FrenchBusinessContext15Result? businessContextResult = null;
        if (businessContext is not null)
        {
            try
            {
                var actualType = FrenchInvoiceContext15.ReadDocumentType(xml);
                var actualPaymentDueDate = FrenchInvoiceContext15.HasPaymentDueDate(xml);
                var actualDeliveryDateOrPeriod = FrenchInvoiceContext15.HasDeliveryDateOrPeriod(xml);
                if (businessContext.InvoiceType is not null && businessContext.InvoiceType != actualType)
                    throw new InvalidDataException("The supplied document type does not match the invoice.");
                if (actualPaymentDueDate is null || businessContext.HasPaymentDueDate != actualPaymentDueDate)
                    throw new InvalidDataException("The supplied payment due date presence does not match the invoice.");
                if (actualDeliveryDateOrPeriod is null || businessContext.HasDeliveryDateOrPeriod != actualDeliveryDateOrPeriod)
                    throw new InvalidDataException("The supplied delivery date or period presence does not match the invoice.");
                var boundContext = FrenchBusinessContext15.BindInvoiceWithoutDelivery(xml, businessContext with { InvoiceType = actualType, HasPaymentDueDate = actualPaymentDueDate.Value, HasDeliveryDateOrPeriod = actualDeliveryDateOrPeriod.Value });
                var checkedContext = FrenchBusinessContext15.CheckWithoutDelivery(boundContext);
                businessContextResult = checkedContext with { Issues = checkedContext.Issues.Where(issue => issue.Rule != "BR-FR-14").ToArray() };
            }
            catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException)
            {
                businessContextResult = new(false, [new Issue("france-business-context-1.5", "information", "The business context could not be bound unambiguously to the invoice.")]);
            }
        }
        var noteResult = context?.NoteMeanings is not null && noteMeanings is not null
            ? new FrenchNoteMeaning15Result(false, [new Issue("france-note-context-1.5", "information", "Conflicting note classification inputs were supplied.")])
            : context?.NoteMeanings is not null ? FrenchNoteMeaning15.CheckInvoiceXmlWithEvidence(xml, context.NoteMeanings)
            : noteMeanings is null ? null : FrenchNoteMeaning15.CheckInvoiceXml(xml, noteMeanings);
        // These rules changed in 1.5. Their historical assertions are replaced by the
        // current supplemental implementations, including explicit directory context.
        var historical = baseline.Issues.Where(i => !IsReplacedInvoiceRule(i.Rule) &&
            !(useChorus && MatchesRule(i.Rule, "BR-FR-CPRO-19")));
        var result = Combine(historical, [(amount.Issues, amount.Complete), (business.Issues, business.Complete), (requiredNotes.Issues, requiredNotes.Complete), (cardinality.Issues, cardinality.Complete), (lineAdjustments.Issues, lineAdjustments.Complete), (adjustmentMeanings.Issues, adjustmentMeanings.Complete), (lineDetails.Issues, lineDetails.Complete), (priorReferences.Issues, priorReferences.Complete), (deliveryAddress.Issues, deliveryAddress.Complete), (supportingReferences.Issues, supportingReferences.Complete), (invoicePeriod.Issues, invoicePeriod.Complete), (documentAdjustmentReasons.Issues, documentAdjustmentReasons.Complete), (taxPoint.Issues, taxPoint.Complete), (partyAddresses14.Issues, partyAddresses14.Complete), (priceBasis.Issues, priceBasis.Complete), (effectivePrices.Issues, effectivePrices.Complete), (zeroVatPrices.Issues, zeroVatPrices.Complete), (vatBreakdowns.Issues, vatBreakdowns.Complete), (vatInclusiveAdjustments.Issues, vatInclusiveAdjustments.Complete), (vatInclusiveTotal.Issues, vatInclusiveTotal.Complete), (vatTaxableTotal.Issues, vatTaxableTotal.Complete), (vatContributors.Issues, vatContributors.Complete), (vatAllocation.Issues, vatAllocation.Complete), (lineCalculation.Issues, lineCalculation.Complete), (standardVatCalculation.Issues, standardVatCalculation.Complete), (standardVatTaxableSum.Issues, standardVatTaxableSum.Complete), (vatInclusiveLines.Issues, vatInclusiveLines.Complete), (priceChanges.Issues, priceChanges.Complete), (profilePeriod.Issues, profilePeriod.Complete), (payable.Issues, payable.Complete), (payment.Issues, payment.Complete), (depositPayment.Issues, depositPayment.Complete), (processType.Issues, processType.Complete), (dueDate.Issues, dueDate.Complete), (accountingCurrency.Issues, accountingCurrency.Complete), (accountingVatPresence.Issues, accountingVatPresence.Complete), (paidProcess.Issues, paidProcess.Complete), (lineTotals.Issues, lineTotals.Complete), (groupTotals.Issues, groupTotals.Complete), (adjustmentTotals.Issues, adjustmentTotals.Complete), (totals.Issues, totals.Complete), (textLimits.Issues, textLimits.Complete), (requiredNoteReview?.Issues ?? [], requiredNoteReview?.Complete ?? false), (identity.Issues, identity.Complete), (parties.Issues, parties.Complete), (dates.Issues, dates.Complete), (routing.Issues, routing.Complete), (lifecycleAddresses.Issues, lifecycleAddresses.Complete), (sellerDirectory.Issues, sellerDirectory.Complete), (buyerDirectory.Issues, buyerDirectory.Complete),
            (multiSeller.Issues, multiSeller.Complete), (multiStructure.Issues, multiStructure.Complete), (creditReference.Issues, creditReference.Complete), (correction.Issues, correction.Complete), (vat.Issues, vat.Complete), (vatDebits.Issues, vatDebits.Complete), (vatCategory.Issues, vatCategory.Complete), (lineVatRates.Issues, lineVatRates.Complete), (documentVatRates.Issues, documentVatRates.Complete), (vatCategoryBreakdown.Issues, vatCategoryBreakdown.Complete), (vatPresence.Issues, vatPresence.Complete), (vatIdentifiers.Issues, vatIdentifiers.Complete), (outsideScope.Issues, outsideScope.Complete), (entity.Issues, entity.Complete),
            (codes?.Issues ?? [], codes?.Complete ?? false), (chorus?.Issues ?? [], chorus?.Complete ?? false),
            (chorusNoteScope is null ? [new Issue("france-invoice-1.5", "information", "Chorus Pro applicability could not be determined from the invoice notes.")] : [], chorusNoteScope is not null),
            (contextResult?.Issues ?? [], contextResult?.Complete ?? false), (deliveryAddressResult.Issues, deliveryAddressResult.Complete), (deliveryDateResult.Issues, deliveryDateResult.Complete), (businessContextResult?.Issues ?? [], businessContextResult?.Complete ?? false),
            (noteResult?.Issues ?? [], noteResult?.Complete ?? false)]) with
        {
            CodeListDescriptorSha256 = codeLists?.DescriptorSha256,
            CurrencyPrecisionDescriptorSha256 = precisionTable?.DescriptorSha256,
            AttachmentClassification = attachmentClassification,
            InputSha256 = inputSha256
        };
        return invoiceSchema is null ? result : ApplySelectedSchema(result, invoiceSchema.CheckInvoice(xml, inputLimits), invoiceSchema.DescriptorSha256);
    }

    /// <summary>Checks an invoice and document-bound negative-correction evidence on the same captured bytes.</summary>
    /// <remarks>The caller is responsible for authenticating the external cancellation facts.</remarks>
    public French15CompositeResult CheckInvoiceWithCorrectionEvidence(byte[] xml, bool processedAsB2CInternational, bool? sellerSirenListedInDirectory,
        FrenchCorrection15Evidence? correctionEvidence, French15CodeLists? codeLists = null, bool addressedToChorusPro = false,
        bool? buyerEndpointListedInDirectory = null, FrenchInvoiceContext15Evidence? context = null, bool? sellerInFranchise = null,
        FrenchBusinessContext15Evidence? businessContext = null, IReadOnlyDictionary<string, string>? groupGrossAmounts = null,
        IReadOnlyDictionary<int, FrenchNoteMeaning>? noteMeanings = null, bool? processedAsB2B = null, bool? expectsLifecycleStatuses = null,
        bool? sellerDirectoryActive = null, bool? buyerDirectoryActive = null, IReadOnlyDictionary<string, string>? deliverySirens = null,
        IReadOnlyDictionary<string, bool>? requiredNoteContent = null, string? chorusBuyerSiren = null,
        FrenchChorusDirectoryEvidence? chorusDirectoryEvidence = null, string? sellerLegalSiren = null, string? buyerLegalSiren = null,
        DateOnly? actualPaymentDate = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > inputLimits.MaxBytes)
            return new("incomplete", package.ManifestSha256, [new Issue("france-1.5", "information", "Invoice exceeds the input byte limit.")]);
        var snapshot = (byte[])xml.Clone();
        var result = CheckInvoiceWithChorusDirectory(snapshot, processedAsB2CInternational, sellerSirenListedInDirectory, codeLists,
            addressedToChorusPro, buyerEndpointListedInDirectory, context, sellerInFranchise, businessContext, groupGrossAmounts,
            noteMeanings, processedAsB2B, expectsLifecycleStatuses, sellerDirectoryActive, buyerDirectoryActive, deliverySirens,
            requiredNoteContent, chorusBuyerSiren, chorusDirectoryEvidence, sellerLegalSiren, buyerLegalSiren, actualPaymentDate);
        using var limitScope = FrenchBoundedXml.UseLimits(inputLimits);
        var correction = FrenchCorrection15Supplement.Check(snapshot, correctionEvidence);
        var hasAmountEvidence = correctionEvidence is not null && (correctionEvidence.AmountEvidence is not null ||
            correctionEvidence.AdditionalAmountEvidence is null || correctionEvidence.AdditionalAmountEvidence.Count > 0);
        var amountComparison = hasAmountEvidence ? FrenchCorrection15Supplement.CheckAmountEvidence(snapshot, correctionEvidence!) : null;
        var decisive = correction.Issues.Any(i => i.Severity == "error" && i.Rule == "AFNOR-1.5-4.4.4") ||
            (amountComparison is not null && amountComparison.Issues.Any(i => i.Severity == "error"));
        var combined = correction.Issues.Concat(amountComparison?.Issues ?? []).Concat(result.Issues.Where(i => i.Rule != "AFNOR-1.5-4.4.4" || i.Stage != "france-invoice-1.5")).Take(1001).ToArray();
        if (combined.Length > 1000)
        {
            var retained = combined.Take(999).ToList();
            var existingError = result.Outcome == "rejected" ? result.Issues.FirstOrDefault(i => i.Severity == "error") : null;
            if (existingError is not null && !retained.Contains(existingError)) retained[^1] = existingError;
            retained.Add(new Issue("france-1.5", "information", "Combined diagnostics were truncated at 1000 entries."));
            combined = retained.ToArray();
        }
        return result with { Outcome = decisive ? "rejected" : result.Outcome, Issues = Array.AsReadOnly(combined) };
    }

    /// <summary>Checks CDAR and an explicitly selected trusted exchange schema on the same captured bytes.</summary>
    public French15CompositeResult CheckCdarWithSchema(byte[] xml, bool addressedToPublicPlatform, FrenchExchangeSchemaValidator schema,
        string? originalFileName = null, string? sbdhInstanceId = null, string? invoiceSellerId = null, French15CodeLists? codeLists = null,
        bool? rejectedAtEmission = null, IReadOnlyDictionary<string, DateOnly>? invoiceDates = null,
        IReadOnlyDictionary<string, string>? invoiceSellerIds = null, IReadOnlyDictionary<string, FrenchReportingPeriod15>? reportingPeriods = null,
        bool? isB2g = null) =>
        CheckCdarWithSchemaAndTimestampEvidence(xml, addressedToPublicPlatform, schema, null, originalFileName, sbdhInstanceId,
            invoiceSellerId, codeLists, rejectedAtEmission, invoiceDates, invoiceSellerIds, reportingPeriods, isB2g);

    /// <summary>Checks CDAR and a selected schema with independently authenticated status time-basis evidence.</summary>
    public French15CompositeResult CheckCdarWithSchemaAndTimestampEvidence(byte[] xml, bool addressedToPublicPlatform, FrenchExchangeSchemaValidator schema,
        bool? timestampIsCet, string? originalFileName = null, string? sbdhInstanceId = null, string? invoiceSellerId = null, French15CodeLists? codeLists = null,
        bool? rejectedAtEmission = null, IReadOnlyDictionary<string, DateOnly>? invoiceDates = null,
        IReadOnlyDictionary<string, string>? invoiceSellerIds = null, IReadOnlyDictionary<string, FrenchReportingPeriod15>? reportingPeriods = null,
        bool? isB2g = null, IReadOnlyDictionary<int, FrenchCdarTransportEvidence15>? transportEvidence = null,
        IReadOnlyDictionary<int, FrenchCdarInvoiceEvidence15>? invoiceEvidence = null, IReadOnlyDictionary<string, bool>? parisTimestampEvidence = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(schema);
        if (xml.Length > inputLimits.MaxBytes)
            return new("incomplete", package.ManifestSha256, [new Issue("france-1.5", "information", "CDAR message exceeds the input byte limit.")]);
        var snapshot = (byte[])xml.Clone();
        var result = CheckCdarWithTimestampEvidence(snapshot, addressedToPublicPlatform, timestampIsCet, originalFileName, sbdhInstanceId, invoiceSellerId,
            codeLists, rejectedAtEmission, invoiceDates, invoiceSellerIds, reportingPeriods, isB2g, transportEvidence, invoiceEvidence, parisTimestampEvidence);
        return ApplySelectedSchema(result, schema.CheckCdar(snapshot, inputLimits), schema.DescriptorSha256);
    }

    /// <summary>Checks the same captured message with a selected schema and caller-authenticated reason and time evidence.</summary>
    public French15CompositeResult CheckCdarWithSchemaAndEvidence(byte[] xml, bool addressedToPublicPlatform, FrenchExchangeSchemaValidator schema,
        FrenchCdar15ReasonEvidence? reasonEvidence = null, bool? timestampIsCet = null,
        string? originalFileName = null, string? sbdhInstanceId = null, string? invoiceSellerId = null, French15CodeLists? codeLists = null,
        bool? rejectedAtEmission = null, IReadOnlyDictionary<string, DateOnly>? invoiceDates = null,
        IReadOnlyDictionary<string, string>? invoiceSellerIds = null, IReadOnlyDictionary<string, FrenchReportingPeriod15>? reportingPeriods = null,
        bool? isB2g = null, FrenchStatusSubject? statusSubject = null, bool? emittedByPublicPlatform = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(schema);
        if (xml.Length > inputLimits.MaxBytes)
            return new("incomplete", package.ManifestSha256, [new Issue("france-1.5", "information", "CDAR message exceeds the input byte limit.")]);
        var snapshot = (byte[])xml.Clone();
        var result = CheckCdarWithEvidence(snapshot, addressedToPublicPlatform, reasonEvidence, timestampIsCet, originalFileName, sbdhInstanceId,
            invoiceSellerId, codeLists, rejectedAtEmission, invoiceDates, invoiceSellerIds, reportingPeriods, isB2g, statusSubject, emittedByPublicPlatform);
        return ApplySelectedSchema(result, schema.CheckCdar(snapshot, inputLimits), schema.DescriptorSha256);
    }

    /// <summary>Checks CDAR and a selected schema with all supplied authenticated evidence.</summary>
    public French15CompositeResult CheckCdarWithSchemaAndAllEvidence(byte[] xml, bool addressedToPublicPlatform, FrenchExchangeSchemaValidator schema,
        FrenchCdar15ReasonEvidence? reasonEvidence = null, bool? timestampIsCet = null,
        string? originalFileName = null, string? sbdhInstanceId = null, string? invoiceSellerId = null, French15CodeLists? codeLists = null,
        bool? rejectedAtEmission = null, IReadOnlyDictionary<string, DateOnly>? invoiceDates = null, IReadOnlyDictionary<string, string>? invoiceSellerIds = null,
        IReadOnlyDictionary<string, FrenchReportingPeriod15>? reportingPeriods = null, bool? isB2g = null, FrenchStatusSubject? statusSubject = null, bool? emittedByPublicPlatform = null,
        IReadOnlyDictionary<int, FrenchCdarTransportEvidence15>? transportEvidence = null, IReadOnlyDictionary<int, FrenchCdarInvoiceEvidence15>? invoiceEvidence = null, IReadOnlyDictionary<string, bool>? parisTimestampEvidence = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(schema);
        if (xml.Length > inputLimits.MaxBytes)
            return new("incomplete", package.ManifestSha256, [new Issue("france-1.5", "information", "CDAR message exceeds the input byte limit.")]);
        var snapshot = (byte[])xml.Clone();
        var result = CheckCdarWithAllEvidence(snapshot, addressedToPublicPlatform, reasonEvidence, timestampIsCet, originalFileName, sbdhInstanceId, invoiceSellerId,
            codeLists, rejectedAtEmission, invoiceDates, invoiceSellerIds, reportingPeriods, isB2g, statusSubject, emittedByPublicPlatform, transportEvidence, invoiceEvidence, parisTimestampEvidence);
        return ApplySelectedSchema(result, schema.CheckCdar(snapshot, inputLimits), schema.DescriptorSha256);
    }

    /// <summary>Checks the captured CDAR, selected schema and subject-bound reference and platform evidence.</summary>
    public French15CompositeResult CheckCdarWithSchemaAndReferenceContext(byte[] xml, bool addressedToPublicPlatform, FrenchExchangeSchemaValidator schema,
        FrenchCdarReferenceEvidence15? referenceEvidence, FrenchCdarPlatformEvidence15? platformEvidence,
        FrenchCdar15ReasonEvidence? reasonEvidence = null, bool? timestampIsCet = null,
        string? originalFileName = null, string? sbdhInstanceId = null, string? invoiceSellerId = null, French15CodeLists? codeLists = null,
        bool? rejectedAtEmission = null, IReadOnlyDictionary<string, DateOnly>? invoiceDates = null, IReadOnlyDictionary<string, string>? invoiceSellerIds = null,
        IReadOnlyDictionary<string, FrenchReportingPeriod15>? reportingPeriods = null, bool? isB2g = null, FrenchStatusSubject? statusSubject = null, bool? emittedByPublicPlatform = null,
        IReadOnlyDictionary<int, FrenchCdarTransportEvidence15>? transportEvidence = null, IReadOnlyDictionary<int, FrenchCdarInvoiceEvidence15>? invoiceEvidence = null, IReadOnlyDictionary<string, bool>? parisTimestampEvidence = null) =>
        CheckCdarWithSchemaAndStatusTime(xml, addressedToPublicPlatform, schema, referenceEvidence, platformEvidence, null, reasonEvidence, timestampIsCet,
            originalFileName, sbdhInstanceId, invoiceSellerId, codeLists, rejectedAtEmission, invoiceDates, invoiceSellerIds, reportingPeriods, isB2g,
            statusSubject, emittedByPublicPlatform, transportEvidence, invoiceEvidence, parisTimestampEvidence);

    /// <summary>Checks a selected schema and message-bound status time-basis evidence.</summary>
    public French15CompositeResult CheckCdarWithSchemaAndStatusTime(byte[] xml, bool addressedToPublicPlatform, FrenchExchangeSchemaValidator schema,
        FrenchCdarReferenceEvidence15? referenceEvidence, FrenchCdarPlatformEvidence15? platformEvidence, FrenchCdarStatusTime15Evidence? statusTimeEvidence,
        FrenchCdar15ReasonEvidence? reasonEvidence = null, bool? timestampIsCet = null,
        string? originalFileName = null, string? sbdhInstanceId = null, string? invoiceSellerId = null, French15CodeLists? codeLists = null,
        bool? rejectedAtEmission = null, IReadOnlyDictionary<string, DateOnly>? invoiceDates = null, IReadOnlyDictionary<string, string>? invoiceSellerIds = null,
        IReadOnlyDictionary<string, FrenchReportingPeriod15>? reportingPeriods = null, bool? isB2g = null, FrenchStatusSubject? statusSubject = null, bool? emittedByPublicPlatform = null,
        IReadOnlyDictionary<int, FrenchCdarTransportEvidence15>? transportEvidence = null, IReadOnlyDictionary<int, FrenchCdarInvoiceEvidence15>? invoiceEvidence = null, IReadOnlyDictionary<string, bool>? parisTimestampEvidence = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(schema);
        if (xml.Length > inputLimits.MaxBytes)
            return new("incomplete", package.ManifestSha256, [new Issue("france-1.5", "information", "CDAR message exceeds the input byte limit.")]);
        var snapshot = (byte[])xml.Clone();
        var result = CheckCdarWithStatusTime(snapshot, addressedToPublicPlatform, referenceEvidence, platformEvidence, statusTimeEvidence, reasonEvidence, timestampIsCet,
            originalFileName, sbdhInstanceId, invoiceSellerId, codeLists, rejectedAtEmission, invoiceDates, invoiceSellerIds, reportingPeriods, isB2g,
            statusSubject, emittedByPublicPlatform, transportEvidence, invoiceEvidence, parisTimestampEvidence);
        return ApplySelectedSchema(result, schema.CheckCdar(snapshot, inputLimits), schema.DescriptorSha256);
    }

    private static French15CompositeResult ApplySelectedSchema(French15CompositeResult result, FrenchSchemaCheckResult schemaResult, string? descriptorSha256)
    {
        var schemaError = schemaResult.Complete && !schemaResult.SchemaConformant
            ? schemaResult.Issues.FirstOrDefault(issue => issue.Severity == "error") ?? new Issue("xsd", "error", "The selected CDAR schema rejected the input.")
            : null;
        var issues = schemaResult.Issues.Concat(result.Issues).Take(1001).ToArray();
        if (schemaError is not null && issues.Length < 1000 && !issues.Contains(schemaError)) issues = [.. issues, schemaError];
        if (issues.Length > 1000)
        {
            var retained = issues.Take(999).ToList();
            if (schemaError is not null && !retained.Contains(schemaError)) retained[^1] = schemaError;
            var existingError = result.Outcome == "rejected" ? result.Issues.FirstOrDefault(i => i.Severity == "error") : null;
            if (existingError is not null && !retained.Contains(existingError)) retained[^2] = existingError;
            retained.Add(new Issue("france-1.5", "information", "Combined diagnostics were truncated at 1000 entries."));
            issues = retained.ToArray();
        }
        return result with { Outcome = schemaError is null ? result.Outcome : "rejected", Issues = Array.AsReadOnly(issues), SelectedSchemaChecked = schemaResult.Complete, SchemaDescriptorSha256 = descriptorSha256 };
    }

    /// <summary>Preserves the original CDAR-check signature for existing compiled callers.</summary>
    public French15CompositeResult CheckCdar(byte[] xml, bool addressedToPublicPlatform, string? originalFileName, string? sbdhInstanceId,
        string? invoiceSellerId, French15CodeLists? codeLists, bool? rejectedAtEmission,
        IReadOnlyDictionary<string, DateOnly>? invoiceDates, IReadOnlyDictionary<string, string>? invoiceSellerIds,
        IReadOnlyDictionary<string, FrenchReportingPeriod15>? reportingPeriods) =>
        CheckCdar(xml, addressedToPublicPlatform, originalFileName, sbdhInstanceId, invoiceSellerId, codeLists, rejectedAtEmission,
            invoiceDates, invoiceSellerIds, reportingPeriods, isB2g: null);

    /// <summary>Checks CDAR with the recipient and, where needed, original transport context.</summary>
    public French15CompositeResult CheckCdar(byte[] xml, bool addressedToPublicPlatform, string? originalFileName = null, string? sbdhInstanceId = null,
        string? invoiceSellerId = null, French15CodeLists? codeLists = null, bool? rejectedAtEmission = null,
        IReadOnlyDictionary<string, DateOnly>? invoiceDates = null, IReadOnlyDictionary<string, string>? invoiceSellerIds = null,
        IReadOnlyDictionary<string, FrenchReportingPeriod15>? reportingPeriods = null, bool? isB2g = null) =>
        CheckCdarWithEvidence(xml, addressedToPublicPlatform, null, null, originalFileName, sbdhInstanceId, invoiceSellerId,
            codeLists, rejectedAtEmission, invoiceDates, invoiceSellerIds, reportingPeriods, isB2g);

    /// <summary>Checks CDAR with caller-authenticated, message-bound reason and timestamp evidence.</summary>
    public French15CompositeResult CheckCdarWithEvidence(byte[] xml, bool addressedToPublicPlatform,
        FrenchCdar15ReasonEvidence? reasonEvidence = null, bool? timestampIsCet = null,
        string? originalFileName = null, string? sbdhInstanceId = null, string? invoiceSellerId = null, French15CodeLists? codeLists = null,
        bool? rejectedAtEmission = null, IReadOnlyDictionary<string, DateOnly>? invoiceDates = null,
        IReadOnlyDictionary<string, string>? invoiceSellerIds = null, IReadOnlyDictionary<string, FrenchReportingPeriod15>? reportingPeriods = null,
        bool? isB2g = null, FrenchStatusSubject? statusSubject = null, bool? emittedByPublicPlatform = null) =>
        CheckCdarWithAllEvidence(xml, addressedToPublicPlatform, reasonEvidence, timestampIsCet, originalFileName, sbdhInstanceId, invoiceSellerId, codeLists, rejectedAtEmission, invoiceDates, invoiceSellerIds, reportingPeriods, isB2g, statusSubject, emittedByPublicPlatform);

    /// <summary>Checks CDAR using authenticated evidence of whether its status timestamp uses CET.</summary>
    /// <remarks>The caller must bind the evidence to the captured message; null means the time basis is unknown.</remarks>
    public French15CompositeResult CheckCdarWithTimestampEvidence(byte[] xml, bool addressedToPublicPlatform, bool? timestampIsCet,
        string? originalFileName = null, string? sbdhInstanceId = null, string? invoiceSellerId = null, French15CodeLists? codeLists = null,
        bool? rejectedAtEmission = null, IReadOnlyDictionary<string, DateOnly>? invoiceDates = null,
        IReadOnlyDictionary<string, string>? invoiceSellerIds = null, IReadOnlyDictionary<string, FrenchReportingPeriod15>? reportingPeriods = null,
        bool? isB2g = null, IReadOnlyDictionary<int, FrenchCdarTransportEvidence15>? transportEvidence = null,
        IReadOnlyDictionary<int, FrenchCdarInvoiceEvidence15>? invoiceEvidence = null, IReadOnlyDictionary<string, bool>? parisTimestampEvidence = null) =>
        CheckCdarWithAllEvidence(xml, addressedToPublicPlatform, null, timestampIsCet, originalFileName, sbdhInstanceId, invoiceSellerId, codeLists, rejectedAtEmission, invoiceDates, invoiceSellerIds, reportingPeriods, isB2g, null, null, transportEvidence, invoiceEvidence, parisTimestampEvidence);

    /// <summary>Checks CDAR using all supplied authenticated evidence.</summary>
    public French15CompositeResult CheckCdarWithAllEvidence(byte[] xml, bool addressedToPublicPlatform, FrenchCdar15ReasonEvidence? reasonEvidence = null, bool? timestampIsCet = null,
        string? originalFileName = null, string? sbdhInstanceId = null, string? invoiceSellerId = null, French15CodeLists? codeLists = null,
        bool? rejectedAtEmission = null, IReadOnlyDictionary<string, DateOnly>? invoiceDates = null, IReadOnlyDictionary<string, string>? invoiceSellerIds = null,
        IReadOnlyDictionary<string, FrenchReportingPeriod15>? reportingPeriods = null, bool? isB2g = null, FrenchStatusSubject? statusSubject = null, bool? emittedByPublicPlatform = null,
        IReadOnlyDictionary<int, FrenchCdarTransportEvidence15>? transportEvidence = null, IReadOnlyDictionary<int, FrenchCdarInvoiceEvidence15>? invoiceEvidence = null, IReadOnlyDictionary<string, bool>? parisTimestampEvidence = null) =>
        CheckCdarWithReferenceContext(xml, addressedToPublicPlatform, null, null, reasonEvidence, timestampIsCet, originalFileName, sbdhInstanceId, invoiceSellerId,
            codeLists, rejectedAtEmission, invoiceDates, invoiceSellerIds, reportingPeriods, isB2g, statusSubject, emittedByPublicPlatform, transportEvidence, invoiceEvidence, parisTimestampEvidence);

    /// <summary>Checks CDAR using subject-bound reference and accredited-platform evidence.</summary>
    public French15CompositeResult CheckCdarWithReferenceContext(byte[] xml, bool addressedToPublicPlatform,
        FrenchCdarReferenceEvidence15? referenceEvidence, FrenchCdarPlatformEvidence15? platformEvidence,
        FrenchCdar15ReasonEvidence? reasonEvidence = null, bool? timestampIsCet = null,
        string? originalFileName = null, string? sbdhInstanceId = null, string? invoiceSellerId = null, French15CodeLists? codeLists = null,
        bool? rejectedAtEmission = null, IReadOnlyDictionary<string, DateOnly>? invoiceDates = null, IReadOnlyDictionary<string, string>? invoiceSellerIds = null,
        IReadOnlyDictionary<string, FrenchReportingPeriod15>? reportingPeriods = null, bool? isB2g = null, FrenchStatusSubject? statusSubject = null, bool? emittedByPublicPlatform = null,
        IReadOnlyDictionary<int, FrenchCdarTransportEvidence15>? transportEvidence = null, IReadOnlyDictionary<int, FrenchCdarInvoiceEvidence15>? invoiceEvidence = null, IReadOnlyDictionary<string, bool>? parisTimestampEvidence = null) =>
        CheckCdarWithStatusTime(xml, addressedToPublicPlatform, referenceEvidence, platformEvidence, null, reasonEvidence, timestampIsCet,
            originalFileName, sbdhInstanceId, invoiceSellerId, codeLists, rejectedAtEmission, invoiceDates, invoiceSellerIds, reportingPeriods, isB2g,
            statusSubject, emittedByPublicPlatform, transportEvidence, invoiceEvidence, parisTimestampEvidence);

    /// <summary>Checks CDAR and reconciles independently authenticated status time-basis facts.</summary>
    public French15CompositeResult CheckCdarWithStatusTime(byte[] xml, bool addressedToPublicPlatform,
        FrenchCdarReferenceEvidence15? referenceEvidence, FrenchCdarPlatformEvidence15? platformEvidence, FrenchCdarStatusTime15Evidence? statusTimeEvidence,
        FrenchCdar15ReasonEvidence? reasonEvidence = null, bool? timestampIsCet = null,
        string? originalFileName = null, string? sbdhInstanceId = null, string? invoiceSellerId = null, French15CodeLists? codeLists = null,
        bool? rejectedAtEmission = null, IReadOnlyDictionary<string, DateOnly>? invoiceDates = null, IReadOnlyDictionary<string, string>? invoiceSellerIds = null,
        IReadOnlyDictionary<string, FrenchReportingPeriod15>? reportingPeriods = null, bool? isB2g = null, FrenchStatusSubject? statusSubject = null, bool? emittedByPublicPlatform = null,
        IReadOnlyDictionary<int, FrenchCdarTransportEvidence15>? transportEvidence = null, IReadOnlyDictionary<int, FrenchCdarInvoiceEvidence15>? invoiceEvidence = null, IReadOnlyDictionary<string, bool>? parisTimestampEvidence = null)
    {
        if (package.Standard != "france-cdar") throw new InvalidOperationException("A CDAR rule package is required.");
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > inputLimits.MaxBytes)
            return new("incomplete", package.ManifestSha256, [new Issue("france-1.5", "error", "CDAR message exceeds the input byte limit.")]) { CodeListDescriptorSha256 = codeLists?.DescriptorSha256 };
        using var limitScope = FrenchBoundedXml.UseLimits(inputLimits);
        xml = (byte[])xml.Clone();
        var inputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(xml)).ToLowerInvariant();
        if (invoiceSellerId is not null && invoiceSellerIds is not null) throw new ArgumentException("Supply one seller context form.");
        if (transportEvidence is not null && (originalFileName is not null || sbdhInstanceId is not null))
            throw new ArgumentException("Supply one transport context form.");
        if (invoiceEvidence is not null && (invoiceSellerId is not null || invoiceSellerIds is not null || invoiceDates is not null))
            throw new ArgumentException("Supply one invoice evidence form.");
        var platformProfile = addressedToPublicPlatform || emittedByPublicPlatform == true || statusSubject is not null
            ? FrenchCdarPublicProfile.Check(xml, statusSubject) : null;
        if (FrenchCdarPublicStatuses.HasNonInvoiceObject(xml) || (statusSubject is not null && statusSubject != FrenchStatusSubject.Invoice))
        {
            var statusResult = statusSubject is null || platformProfile is not { Complete: true } || platformProfile.Issues.Any(i => i.Severity == "error")
                ? new FrenchCdar15SupplementResult(false, [new Issue("france-cdar-1.5", "information", "A consistent, independently established public-platform status subject and profile are required.", "FR-PPF-G7-09")])
                : FrenchCdarPublicStatuses.CheckWithEvidence(xml, statusSubject.Value, emittedByPublicPlatform, addressedToPublicPlatform, reasonEvidence);
            var notes = statusSubject is null || platformProfile is not { Complete: true } || platformProfile.Issues.Any(i => i.Severity == "error")
                ? null : FrenchCdarPublicErrorNotes.Check(xml, statusSubject.Value, reasonEvidence);
            var subjectReady = statusSubject is not null && platformProfile is { Complete: true } && !platformProfile.Issues.Any(i => i.Severity == "error");
            var reportingSubject = statusSubject is FrenchStatusSubject.EReportingIn or FrenchStatusSubject.EReportingRe;
            var reportingResult = reportingPeriods is null || !subjectReady || !reportingSubject ? null : FrenchCdar15Supplement.CheckReportingPeriods(xml, reportingPeriods);
            var referenceResult = !subjectReady ? null : FrenchCdar15ReferenceContext.Check(xml, statusSubject!.Value, referenceEvidence);
            var partyResult = !subjectReady ? null : FrenchCdar15PublicPartyContext.Check(xml, statusSubject!.Value, addressedToPublicPlatform, emittedByPublicPlatform, platformEvidence, referenceEvidence);
            var cardinality = !subjectReady ? null : FrenchCdar15Cardinality.Check(xml, addressedToPublicPlatform || emittedByPublicPlatform == true);
            var singleObject = subjectReady && (addressedToPublicPlatform || emittedByPublicPlatform == true) ? FrenchCdar15Cardinality.CheckSingleObject(xml, statusSubject!.Value) : null;
            var publicPartyIdentifiers = !subjectReady ? null : FrenchCdar15PartyIdentifiers.Check(xml, codeLists);
            var paris = !subjectReady ? null : FrenchCdar15TimestampContext.Check(xml, addressedToPublicPlatform || emittedByPublicPlatform == true, parisTimestampEvidence);
            var unitCodes = subjectReady && (addressedToPublicPlatform || emittedByPublicPlatform == true) ? FrenchCdarPublicUnitCodes.Check(xml, codeLists) : null;
            var attachments = addressedToPublicPlatform ? FrenchCdarPublicStatuses.CheckAttachments(xml) : null;
            var amountCodes = addressedToPublicPlatform ? FrenchCdarPublicStatuses.CheckAmountCodes(xml) : null;
            var contextConflict = reportingPeriods is not null && (!subjectReady || !reportingSubject) ?
                new FrenchCdar15SupplementResult(false, [new Issue("france-cdar-1.5", "information", "Reporting-period evidence cannot be applied without a matching reporting subject.", "FR-PPF-G7-35")]) : null;
            var statusTimeConflict = statusTimeEvidence is null ? null : new FrenchCdar15SupplementResult(false,
                [new Issue("france-cdar-1.5", "information", "Invoice lifecycle status time evidence cannot be applied to this subject.", "BR-FR-CDV-18")]);
            return Combine([], [(platformProfile?.Issues ?? [], platformProfile?.Complete ?? false), (statusResult.Issues, statusResult.Complete),
                (notes?.Issues ?? [], notes?.Complete ?? false), (reportingResult?.Issues ?? [], reportingResult?.Complete ?? false),
                (referenceResult?.Issues ?? [], referenceResult?.Complete ?? false), (partyResult?.Issues ?? [], partyResult?.Complete ?? false),
                (cardinality?.Issues ?? [], cardinality?.Complete ?? false), (singleObject?.Issues ?? [], singleObject?.Complete ?? false), (publicPartyIdentifiers?.Issues ?? [], publicPartyIdentifiers?.Complete ?? false),
                (paris?.Issues ?? [], paris?.Complete ?? false), (unitCodes?.Issues ?? [], unitCodes?.Complete ?? false), (attachments?.Issues ?? [], attachments?.Complete ?? false), (amountCodes?.Issues ?? [], amountCodes?.Complete ?? false), (contextConflict?.Issues ?? [], contextConflict?.Complete ?? false), (statusTimeConflict?.Issues ?? [], statusTimeConflict?.Complete ?? false)]) with
            {
                CodeListDescriptorSha256 = codeLists?.DescriptorSha256,
                InputSha256 = inputSha256
            };
        }
        var baseline = package.Registry.Validate(xml, package.Version, validator);
        // Keep historical diagnostics, but do not suppress independent 1.5 checks
        // when the older schema rejects or the baseline cannot complete.
        var additional = FrenchCdar15Supplement.Check(xml, addressedToPublicPlatform, reasonEvidence);
        if (!addressedToPublicPlatform && emittedByPublicPlatform == true && platformProfile is { Complete: true } &&
            !platformProfile.Issues.Any(i => i.Severity == "error") && additional.Issues.Any(i => i.Rule == "BR-FR-CDV-02" && i.Severity == "error"))
            additional = new(false, additional.Issues.Where(i => i.Rule != "BR-FR-CDV-02").Append(new Issue("france-cdar-1.5", "information",
                "The invoice profile rules and public-platform sender context require reconciliation.", "BR-FR-CDV-02")).ToArray());
        var (timestamp, publicExchangeContext) = FrenchCdar15StatusTimeEvidence.CheckForComposite(xml, statusTimeEvidence,
            addressedToPublicPlatform, emittedByPublicPlatform, timestampIsCet, parisTimestampEvidence);
        var publicExchange = publicExchangeContext == true;
        var singleInvoiceObject = publicExchange ? FrenchCdar15Cardinality.CheckSingleObject(xml, FrenchStatusSubject.Invoice) : null;
        var publicUnitCodes = publicExchange ? FrenchCdarPublicUnitCodes.Check(xml, codeLists) : null;
        var cdarCardinality = FrenchCdar15Cardinality.Check(xml, publicExchange);
        var parisTimestamps = FrenchCdar15TimestampContext.CheckWithoutStatusBasis(xml, publicExchange, parisTimestampEvidence);
        var partyIdentifiers = FrenchCdar15PartyIdentifiers.Check(xml, codeLists);
        var publicParties = FrenchCdar15PartyIdentifiers.CheckPublicInvoiceSiren(xml, addressedToPublicPlatform);
        var publicIssuer = FrenchCdar15PartyIdentifiers.CheckPublicIssuerContext(xml, addressedToPublicPlatform, isB2g);
        var referenceContext = platformProfile is { Complete: true } && !platformProfile.Issues.Any(i => i.Severity == "error") && statusSubject == FrenchStatusSubject.Invoice
            ? FrenchCdar15ReferenceContext.Check(xml, FrenchStatusSubject.Invoice, referenceEvidence) : null;
        var platformContext = platformProfile is { Complete: true } && !platformProfile.Issues.Any(i => i.Severity == "error") && statusSubject == FrenchStatusSubject.Invoice
            ? FrenchCdar15PublicPartyContext.Check(xml, FrenchStatusSubject.Invoice, addressedToPublicPlatform, emittedByPublicPlatform, platformEvidence, referenceEvidence) : null;
        var reference = transportEvidence is null ? FrenchCdar15Supplement.CheckIrreceivableReference(xml, originalFileName, sbdhInstanceId) :
            FrenchCdar15Supplement.CheckIrreceivableReferences(xml, transportEvidence);
        var publicNotes = platformProfile is null ? null : FrenchCdarPublicErrorNotes.Check(xml, FrenchStatusSubject.Invoice, reasonEvidence);
        var seller = invoiceSellerIds is not null ? FrenchCdar15Supplement.CheckSellerReferences(xml, invoiceSellerIds) :
            invoiceSellerId is null ? null : FrenchCdar15Supplement.CheckSellerReference(xml, invoiceSellerId);
        var dates = invoiceDates is null ? null : FrenchCdar15Supplement.CheckInvoiceDates(xml, invoiceDates);
        var invoiceFacts = invoiceEvidence is null ? null : FrenchCdar15Supplement.CheckInvoiceReferences(xml, invoiceEvidence);
        var periods = reportingPeriods is null ? null : new FrenchCdar15SupplementResult(false, [new Issue("france-cdar-1.5", "information", "Reporting-period evidence cannot be applied to an invoice reference.", "FR-PPF-G7-35")]);
        var b2gReasons = FrenchCdarB2gRefusalReasons.Check(xml, isB2g, codeLists, reasonEvidence);
        var codes = codeLists is null ? null : French15CodeListChecks.Check(xml, codeLists, rejectedAtEmission, reasonEvidence);
        var historical = baseline.Issues.Where(i => !MatchesRule(i.Rule, "BR-FR-CDV-02") && !MatchesRule(i.Rule, "BR-FR-CDV-10") && !MatchesRule(i.Rule, "BR-FR-CDV-14") &&
            !MatchesRule(i.Rule, "BR-FR-CDV-CL-01") && !MatchesRule(i.Rule, "BR-FR-CDV-CL-02") &&
            !MatchesRule(i.Rule, "BR-FR-CDV-CL-04") && !MatchesRule(i.Rule, "BR-FR-CDV-CL-05") &&
            !MatchesRule(i.Rule, "BR-FR-CDV-CL-06") && !MatchesRule(i.Rule, "BR-FR-CDV-CL-11") &&
            !(codes?.Complete == true && MatchesRule(i.Rule, "BR-FR-CDV-CL-09")));
        return Combine(historical, [(platformProfile?.Issues ?? [], platformProfile?.Complete ?? false), (publicNotes?.Issues ?? [], publicNotes?.Complete ?? false), (additional.Issues, additional.Complete), (cdarCardinality.Issues, cdarCardinality.Complete), (singleInvoiceObject?.Issues ?? [], singleInvoiceObject?.Complete ?? false), (timestamp.Issues, timestamp.Complete), (parisTimestamps.Issues, parisTimestamps.Complete), (publicUnitCodes?.Issues ?? [], publicUnitCodes?.Complete ?? false), (partyIdentifiers.Issues, partyIdentifiers.Complete), (publicParties.Issues, publicParties.Complete), (publicIssuer.Issues, publicIssuer.Complete), (reference.Issues, reference.Complete),
            (seller?.Issues ?? [], seller?.Complete ?? false), (codes?.Issues ?? [], codes?.Complete ?? false),
            (dates?.Issues ?? [], dates?.Complete ?? false), (invoiceFacts?.Issues ?? [], invoiceFacts?.Complete ?? false),
            (referenceContext?.Issues ?? [], referenceContext?.Complete ?? false), (platformContext?.Issues ?? [], platformContext?.Complete ?? false),
            (periods?.Issues ?? [], periods?.Complete ?? false), (b2gReasons.Issues, b2gReasons.Complete)]) with
        {
            CodeListDescriptorSha256 = codeLists?.DescriptorSha256,
            InputSha256 = inputSha256
        };
    }

    private French15CompositeResult Combine(IEnumerable<Issue> baseline, (IReadOnlyList<Issue> Issues, bool Complete)[] supplements)
    {
        var decisiveIssue = supplements.SelectMany(s => s.Issues.Where(i => i.Severity is not ("warning" or "information") &&
            (s.Complete || IsIndependentlyEstablishedRule(i.Rule) ||
             (i.Stage == "france-cdar-1.5" && i.Rule is not null)))).FirstOrDefault();
        // Current findings take precedence over historical diagnostics when the
        // output is truncated. Determine rejection before applying the output cap.
        var current = supplements.SelectMany(x => x.Issues);
        var issues = current.Concat(baseline.Select(issue => issue with { Stage = "baseline:" + issue.Stage })).Take(1001).ToArray();
        if (issues.Length > 1000)
        {
            var retained = issues.Take(999).ToList();
            if (decisiveIssue is not null && !retained.Any(i => ReferenceEquals(i, decisiveIssue)))
                retained[^1] = decisiveIssue;
            retained.Add(new Issue("france-1.5", "information", "Combined diagnostics were truncated at 1000 entries."));
            issues = retained.ToArray();
        }
        return new(decisiveIssue is not null ? "rejected" : "incomplete", package.ManifestSha256, issues);
    }

    // These checks retain individually established violations even when a different
    // field or reference cannot be assessed. Unclassified technical failures must
    // never turn an incomplete validation into a rejection.
    private static bool IsIndependentlyEstablishedRule(string? rule) =>
        rule is "AFNOR-1.5-4.4.4" or "BR-01" or "BR-02" or "BR-03" or "BR-05" or "BR-06" or "BR-07" or "BR-08" or "BR-09" or "BR-10" or "BR-11" or "BR-18" or "BR-19" or "BR-20" or "BR-27" or "BR-28" or "BR-29" or "BR-30" or "BR-31" or "BR-32" or "BR-33" or "BR-36" or "BR-37" or "BR-38" or "BR-CO-19" or "BR-CO-20" or "BR-64" or "BR-65" or "BR-41" or "BR-42" or "BR-43" or "BR-44" or "BR-48" or "BR-FREXT-BR-44" or "BR-FXEXT-BR-44" or "BR-FXEXT-13" or "BR-FXEXT-14" or "BR-49" or "BR-50" or "BR-51" or "BR-52" or "BR-53" or "BR-54" or "BR-55" or "BR-56" or "BR-57" or "BR-61" or "BR-CO-03" or "BR-CO-04" or "BR-CO-07" or "BR-CO-08" or "BR-FREXT-CO-08" or "BR-FXEXT-CO-08" or "BR-CO-10" or "BR-CO-11" or "BR-CO-12" or "BR-CO-13" or "BR-CO-14" or "BR-CO-15" or "BR-CO-25" or "BR-CO-26" or "BR-FR-01" or "BR-FR-02" or "BR-FR-03" or "BR-FR-04" or "BR-FR-05" or "BR-FR-06" or "BR-FR-07" or "BR-FR-08" or "BR-FR-09" or "BR-FR-12" or "BR-FR-13" or "BR-FR-14" or "BR-FR-15" or "BR-FR-16" or "BR-FR-18" or "BR-FR-20" or
            "BR-FR-23" or "BR-FR-24" or "BR-FR-25" or "BR-FR-26" or "BR-FR-27" or "BR-FR-28" or "BR-FR-29" or "BR-FR-30" or "BR-FR-31" or "BR-FR-32" or
            "BR-FR-CO-01" or "BR-FR-CO-02" or "BR-FR-CO-06" or "BR-FR-CO-09" or "BR-FR-CO-10" or "BR-FR-CO-11" or "BR-FR-CO-12" or "BR-FR-CO-13" or "BR-FR-CO-14" or "BR-FR-CO-15" or "BR-FR-CO-16" or "BR-FR-CO-17" or "BR-FR-CO-18" or "BR-FR-BD-13" or
            "BR-FR-DEC-01" or "BR-FR-DEC-02" or "BR-FR-DEC-03" or "BR-FR-DEC-04" or "BR-FREXT-08" or "BR-FXEXT-08" or "BR-FREXT-CO-10" or "BR-FREXT-CO-11" or "BR-FREXT-CO-12" or "BR-FREXT-CO-13" or "BR-FREXT-CO-15" or "BR-FXEXT-CO-10" or "BR-FXEXT-CO-11" or "BR-FXEXT-CO-12" or "BR-FXEXT-CO-13" or "BR-FXEXT-CO-15" or "BR-FXEXT-CO-16" or
            "BR-FR-MV-01" or "BR-FR-MV-02" or "BR-FR-MV-03" or "BR-FR-MV-04" or "BR-FR-MV-05" or "BR-FR-MV-06" or
            "BR-FR-MV-07" or "BR-FR-MV-08" or "BR-FR-MV-09" or "BR-FR-MV-10" or "BR-FR-MV-11" or "BR-FR-MV-12" or
            "BR-FR-MV-13" or "BR-FR-MV-14" or "BR-FR-BD-02" or "BR-FR-BD-14" or
            "BR-FR-CPRO-01" or "BR-FR-CPRO-02" or "BR-FR-CPRO-03" or "BR-FR-CPRO-04" or "BR-FR-CPRO-05" or "BR-FR-CPRO-06" or "BR-FR-CPRO-07" or "BR-FR-CPRO-08" or "BR-FR-CPRO-09" or "BR-FR-CPRO-10" or "BR-FR-CPRO-11" or "BR-FR-CPRO-12" or "BR-FR-CPRO-13" or "BR-FR-CPRO-14" or "BR-FR-CPRO-15" or "BR-FR-CPRO-17" or "BR-FR-CPRO-18" or "BR-FR-CPRO-19" or "BR-FR-CPRO-20" or "BR-FR-CPRO-21" or "BR-FR-CPRO-22" or "BR-FR-CPRO-23" or "BR-FR-CPRO-24" or "BR-FR-CPRO-25" or "BR-FR-CPRO-26" or "BR-FR-CPRO-27" or "BR-FR-CPRO-28" or "BR-FR-CPRO-29" or "BR-FR-CPRO-30" or "BR-FR-CPRO-31" or "BR-FR-CPRO-32" or "BR-FR-CPRO-33" or "BR-FR-CPRO-34" or "BR-FR-CPRO-35" or "BR-FR-CPRO-36" or "BR-FR-CPRO-37" or "BR-FR-CPRO-38" or "BR-FR-CPRO-39" or "BR-FR-CPRO-40" or "BR-FR-CPRO-41" or "BR-FR-CPRO-42" or "BR-FR-CPRO-43" or "BR-FR-CPRO-44" or "BR-FR-CPRO-45" or "BR-FR-CPRO-46" or "BR-FR-CPRO-47" or "BR-FR-CPRO-48" or "BR-FR-CPRO-49" or "BR-FR-CPRO-50" or "BR-FR-CPRO-51" or "BR-FR-CPRO-52" or "BR-FR-CPRO-53" or "BR-FR-CPRO-54" or "BR-FR-CPRO-55" or "BR-FR-CPRO-56" or "BR-FR-CPRO-57" or
            "FR-PPF-G7-31" or "FR-PPF-G7-35" or "BR-FR-CDV-13" or "CDAR-SENDER-REASON-POLICY" ||
        (rule is not null && (rule.StartsWith("AFNOR-1.5-CODE-", StringComparison.Ordinal) || rule.StartsWith("AFNOR-1.5-LENGTH-", StringComparison.Ordinal) ||
                              rule.StartsWith("AFNOR-CARDINALITY-", StringComparison.Ordinal)));

    private static bool IsReplacedInvoiceRule(string? id) =>
        MatchesRule(id, "BR-53") || MatchesRule(id, "BR-FR-16") || MatchesRule(id, "BR-FR-20") || MatchesRule(id, "BR-FR-24") ||
        MatchesRule(id, "BR-FR-CO-05") || MatchesRule(id, "BR-FR-CO-13") || MatchesRule(id, "BR-FR-CO-14") || MatchesRule(id, "BR-FR-CO-15") ||
        MatchesRule(id, "BR-FR-BD-13") || MatchesRule(id, "BR-FR-BD-14") || MatchesRule(id, "BR-FR-MV-03") ||
        MatchesRule(id, "BR-FR-MV-05") || MatchesRule(id, "BR-FR-MV-06") || MatchesRule(id, "BR-FR-MV-07") ||
        MatchesRule(id, "BR-FR-MV-08") || MatchesRule(id, "BR-FR-MV-09") || MatchesRule(id, "BR-FR-MV-10") ||
        MatchesRule(id, "BR-FR-MV-11") || MatchesRule(id, "BR-FR-MV-12") || MatchesRule(id, "BR-FR-MV-14");

    private static bool MatchesRule(string? id, string prefix) =>
        id == prefix || (id is not null && id.StartsWith(prefix + "_", StringComparison.Ordinal));
}
