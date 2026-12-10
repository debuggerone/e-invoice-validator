// Combines a verified historical French package with the implemented 1.5 supplemental checks.

using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Combined diagnostics with explicit baseline identity and coverage state.</summary>
public sealed record French15CompositeResult(string Outcome, string BaselineManifestSha256, IReadOnlyList<Issue> Issues)
{
    /// <summary>The current composite does not yet establish complete AFNOR 1.5 coverage.</summary>
    public bool Full15CoverageEstablished => false;
    public string? CodeListDescriptorSha256 { get; init; }
    /// <summary>SHA-256 of the captured input bytes; this identifies but does not authenticate the document.</summary>
    public string? InputSha256 { get; init; }
}

/// <summary>
/// Runs a verified, explicitly versioned French package and the selected 1.5 checks together. Passing these
/// checks does not claim complete current-edition compliance; absent findings remain incomplete.
/// </summary>
public sealed class French15CompositeValidator
{
    private readonly LoadedRulePackage package;
    private readonly Validator validator;

    public French15CompositeValidator(LoadedRulePackage package, Validator? validator = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        if (package.Standard is not ("france-invoice" or "france-cdar") ||
            (package.Version != "1.4.0.04" && !(package.Standard == "france-invoice" && package.Version == "1.5-partial-facturx-1.10.0")))
            throw new ArgumentException("A supported verified French package is required.", nameof(package));
        this.package = package;
        this.validator = validator ?? new Validator(new SaxonSchematron());
    }

    /// <summary>Checks an invoice with explicitly supplied processing and directory context.</summary>
    public French15CompositeResult CheckInvoice(byte[] xml, bool processedAsB2CInternational, bool? sellerSirenListedInDirectory,
        French15CodeLists? codeLists = null, bool addressedToChorusPro = false, bool? buyerEndpointListedInDirectory = null,
        FrenchInvoiceContext15Evidence? context = null, bool? sellerInFranchise = null, FrenchBusinessContext15Evidence? businessContext = null,
        IReadOnlyDictionary<string, string>? groupGrossAmounts = null, IReadOnlyDictionary<int, FrenchNoteMeaning>? noteMeanings = null, bool? processedAsB2B = null,
        bool? expectsLifecycleStatuses = null, bool? sellerDirectoryActive = null, bool? buyerDirectoryActive = null,
        IReadOnlyDictionary<string, string>? deliverySirens = null, IReadOnlyDictionary<string, bool>? requiredNoteContent = null, string? chorusBuyerSiren = null)
    {
        if (package.Standard != "france-invoice") throw new InvalidOperationException("An invoice rule package is required.");
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > 40_000_000)
            return new("incomplete", package.ManifestSha256, [new Issue("france-1.5", "error", "Invoice exceeds the input byte limit.")]) { CodeListDescriptorSha256 = codeLists?.DescriptorSha256 };
        // All baseline and supplemental checks must assess the same captured bytes,
        // even if the caller changes its original buffer while validation runs.
        xml = (byte[])xml.Clone();
        var inputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(xml)).ToLowerInvariant();
        if (processedAsB2CInternational && processedAsB2B == true)
            throw new ArgumentException("B2B and international B2C processing contexts cannot both be asserted.");
        var baseline = package.Registry.Validate(xml, package.Version, validator);
        // This composite uses the current Factur-X 1.10 XSD; a schema rejection
        // from that explicitly selected package is a current-format rejection.
        if (baseline.RejectedDuringSchema && package.Version == "1.5-partial-facturx-1.10.0")
            return new("rejected", package.ManifestSha256, baseline.Issues) { CodeListDescriptorSha256 = codeLists?.DescriptorSha256, InputSha256 = inputSha256 };
        // An older schema or a technical baseline failure cannot establish the 1.5
        // outcome. Independent current-edition checks can still establish a rejection.
        var amount = FrenchInvoice15AmountSupplement.Check(xml);
        var business = FrenchInvoice15BusinessSupplement.Check(xml, sellerInFranchise, deliverySirens, requireFranchiseContext: true);
        var requiredNotes = FrenchInvoice15NotesSupplement.Check(xml);
        var textLimits = FrenchInvoice15TextLimits.Check(xml);
        var requiredNoteReview = requiredNoteContent is null ? null : FrenchInvoice15NotesSupplement.CheckRequiredContent(xml, requiredNoteContent);
        var identity = FrenchInvoice15IdentitySupplement.Check(xml);
        var parties = FrenchInvoice15PartyRequirements.Check(xml);
        var dates = FrenchInvoice15DateSupplement.Check(xml, includeIssueDate: false);
        var routing = FrenchInvoice15RoutingSupplement.Check(xml, processedAsB2B);
        var lifecycleAddresses = FrenchInvoice15RoutingSupplement.CheckLifecycleAddresses(xml, expectsLifecycleStatuses);
        var sellerDirectory = FrenchInvoice15DirectorySupplement.Check(xml, sellerDirectoryActive, buyerDirectoryActive, processedAsB2B, checkBuyer: false);
        var buyerDirectory = FrenchInvoice15DirectorySupplement.Check(xml, sellerDirectoryActive, buyerDirectoryActive, processedAsB2B, checkSeller: false);
        var multiSeller = FrenchMultiSeller15Supplement.Check(xml, groupGrossAmounts);
        var multiStructure = FrenchMultiSeller15Structure.Check(xml);
        var creditReference = FrenchInvoice15CreditReference.Check(xml);
        var vat = FrenchVatRate15Supplement.Check(xml, processedAsB2CInternational);
        var vatCategory = FrenchVatCategory15Supplement.Check(xml);
        var entity = FrenchSingleTaxableEntity15Supplement.Check(xml, sellerSirenListedInDirectory);
        var codes = codeLists is null ? null : French15CodeListChecks.Check(xml, codeLists);
        var chorus = addressedToChorusPro ? FrenchChorusPro15Supplement.Check(xml, buyerEndpointListedInDirectory, chorusBuyerSiren) : null;
        FrenchInvoiceContext15Result? contextResult = null;
        if (context is not null)
        {
            try
            {
                var actualDate = FrenchInvoiceContext15.ReadIssueDate(xml);
                if (context.InvoiceDate is not null && context.InvoiceDate != actualDate)
                    throw new ArgumentException("The supplied invoice date does not match the invoice.", nameof(context));
                contextResult = FrenchInvoiceContext15.Check(actualDate, context.ValidationDate, context.IsDuplicate);
            }
            catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException)
            {
                contextResult = new(false, [new Issue("france-invoice-context-1.5", "information", "The invoice date could not be read unambiguously.")]);
            }
        }
        FrenchBusinessContext15Result? businessContextResult = null;
        if (businessContext is not null)
        {
            try
            {
                var actualType = FrenchInvoiceContext15.ReadDocumentType(xml);
                var actualPaymentDueDate = FrenchInvoiceContext15.HasPaymentDueDate(xml);
                var actualDeliveryDateOrPeriod = FrenchInvoiceContext15.HasDeliveryDateOrPeriod(xml);
                if (businessContext.InvoiceType is not null && businessContext.InvoiceType != actualType)
                    throw new ArgumentException("The supplied document type does not match the invoice.", nameof(businessContext));
                if (actualPaymentDueDate is null || businessContext.HasPaymentDueDate != actualPaymentDueDate)
                    throw new ArgumentException("The supplied payment due date presence does not match the invoice.", nameof(businessContext));
                if (actualDeliveryDateOrPeriod is null || businessContext.HasDeliveryDateOrPeriod != actualDeliveryDateOrPeriod)
                    throw new ArgumentException("The supplied delivery date or period presence does not match the invoice.", nameof(businessContext));
                var boundContext = FrenchBusinessContext15.BindInvoice(xml, businessContext with { InvoiceType = actualType, HasPaymentDueDate = actualPaymentDueDate.Value, HasDeliveryDateOrPeriod = actualDeliveryDateOrPeriod.Value });
                businessContextResult = FrenchBusinessContext15.Check(boundContext);
            }
            catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException)
            {
                businessContextResult = new(false, [new Issue("france-business-context-1.5", "information", "The invoice document type could not be read unambiguously.")]);
            }
        }
        var noteResult = noteMeanings is null ? null : FrenchNoteMeaning15.CheckInvoiceXml(xml, noteMeanings);
        // These rules changed in 1.5. Their historical assertions are replaced by the
        // current supplemental implementations, including explicit directory context.
        var historical = baseline.Issues.Where(i => !IsReplacedInvoiceRule(i.Rule) &&
            !(addressedToChorusPro && MatchesRule(i.Rule, "BR-FR-CPRO-19")));
        return Combine(historical, [(amount.Issues, amount.Complete), (business.Issues, business.Complete), (requiredNotes.Issues, requiredNotes.Complete), (textLimits.Issues, textLimits.Complete), (requiredNoteReview?.Issues ?? [], requiredNoteReview?.Complete ?? false), (identity.Issues, identity.Complete), (parties.Issues, parties.Complete), (dates.Issues, dates.Complete), (routing.Issues, routing.Complete), (lifecycleAddresses.Issues, lifecycleAddresses.Complete), (sellerDirectory.Issues, sellerDirectory.Complete), (buyerDirectory.Issues, buyerDirectory.Complete),
            (multiSeller.Issues, multiSeller.Complete), (multiStructure.Issues, multiStructure.Complete), (creditReference.Issues, creditReference.Complete), (vat.Issues, vat.Complete), (vatCategory.Issues, vatCategory.Complete), (entity.Issues, entity.Complete),
            (codes?.Issues ?? [], codes?.Complete ?? false), (chorus?.Issues ?? [], chorus?.Complete ?? false),
            (contextResult?.Issues ?? [], contextResult?.Complete ?? false), (businessContextResult?.Issues ?? [], businessContextResult?.Complete ?? false),
            (noteResult?.Issues ?? [], noteResult?.Complete ?? false)]) with
        {
            CodeListDescriptorSha256 = codeLists?.DescriptorSha256,
            InputSha256 = inputSha256
        };
    }

    /// <summary>Checks CDAR with the recipient and, where needed, original transport context.</summary>
    public French15CompositeResult CheckCdar(byte[] xml, bool addressedToPublicPlatform, string? originalFileName = null, string? sbdhInstanceId = null,
        string? invoiceSellerId = null, French15CodeLists? codeLists = null, bool? rejectedAtEmission = null,
        IReadOnlyDictionary<string, DateOnly>? invoiceDates = null, IReadOnlyDictionary<string, string>? invoiceSellerIds = null,
        IReadOnlyDictionary<string, FrenchReportingPeriod15>? reportingPeriods = null)
    {
        if (package.Standard != "france-cdar") throw new InvalidOperationException("A CDAR rule package is required.");
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > 40_000_000)
            return new("incomplete", package.ManifestSha256, [new Issue("france-1.5", "error", "CDAR message exceeds the input byte limit.")]) { CodeListDescriptorSha256 = codeLists?.DescriptorSha256 };
        xml = (byte[])xml.Clone();
        var inputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(xml)).ToLowerInvariant();
        if (invoiceSellerId is not null && invoiceSellerIds is not null) throw new ArgumentException("Supply one seller context form.");
        var baseline = package.Registry.Validate(xml, package.Version, validator);
        // Keep historical diagnostics, but do not suppress independent 1.5 checks
        // when the older schema rejects or the baseline cannot complete.
        var additional = FrenchCdar15Supplement.Check(xml, addressedToPublicPlatform);
        var reference = FrenchCdar15Supplement.CheckIrreceivableReference(xml, originalFileName, sbdhInstanceId);
        var seller = invoiceSellerIds is not null ? FrenchCdar15Supplement.CheckSellerReferences(xml, invoiceSellerIds) :
            invoiceSellerId is null ? null : FrenchCdar15Supplement.CheckSellerReference(xml, invoiceSellerId);
        var dates = invoiceDates is null ? null : FrenchCdar15Supplement.CheckInvoiceDates(xml, invoiceDates);
        var periods = reportingPeriods is null ? null : FrenchCdar15Supplement.CheckReportingPeriods(xml, reportingPeriods);
        var codes = codeLists is null ? null : French15CodeListChecks.Check(xml, codeLists, rejectedAtEmission);
        var historical = baseline.Issues.Where(i => !MatchesRule(i.Rule, "BR-FR-CDV-02") && !MatchesRule(i.Rule, "BR-FR-CDV-10") && !MatchesRule(i.Rule, "BR-FR-CDV-14") &&
            !MatchesRule(i.Rule, "BR-FR-CDV-CL-01") && !MatchesRule(i.Rule, "BR-FR-CDV-CL-02") &&
            !MatchesRule(i.Rule, "BR-FR-CDV-CL-04") && !MatchesRule(i.Rule, "BR-FR-CDV-CL-05") &&
            !MatchesRule(i.Rule, "BR-FR-CDV-CL-06") && !MatchesRule(i.Rule, "BR-FR-CDV-CL-11") &&
            !(codes?.Complete == true && MatchesRule(i.Rule, "BR-FR-CDV-CL-09")));
        return Combine(historical, [(additional.Issues, additional.Complete), (reference.Issues, reference.Complete),
            (seller?.Issues ?? [], seller?.Complete ?? false), (codes?.Issues ?? [], codes?.Complete ?? false),
            (dates?.Issues ?? [], dates?.Complete ?? false), (periods?.Issues ?? [], periods?.Complete ?? false)]) with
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
        rule is "BR-01" or "BR-02" or "BR-03" or "BR-05" or "BR-06" or "BR-07" or "BR-09" or "BR-11" or "BR-FR-01" or "BR-FR-02" or "BR-FR-03" or "BR-FR-04" or "BR-FR-05" or "BR-FR-07" or "BR-FR-08" or "BR-FR-09" or "BR-FR-12" or "BR-FR-13" or "BR-FR-14" or "BR-FR-18" or "BR-FR-20" or
            "BR-FR-23" or "BR-FR-24" or "BR-FR-25" or "BR-FR-26" or "BR-FR-27" or "BR-FR-28" or "BR-FR-29" or "BR-FR-30" or "BR-FR-31" or "BR-FR-32" or
            "BR-FR-CO-01" or "BR-FR-CO-02" or "BR-FR-CO-06" or "BR-FR-CO-10" or "BR-FR-CO-11" or "BR-FR-CO-13" or "BR-FR-CO-14" or "BR-FR-CO-15" or "BR-FR-CO-16" or "BR-FR-CO-17" or "BR-FR-CO-18" or "BR-FR-BD-13" or
            "BR-FR-MV-01" or "BR-FR-MV-02" or "BR-FR-MV-03" or "BR-FR-MV-04" or "BR-FR-MV-05" or "BR-FR-MV-06" or
            "BR-FR-MV-07" or "BR-FR-MV-08" or "BR-FR-MV-09" or "BR-FR-MV-10" or "BR-FR-MV-11" or "BR-FR-MV-12" or
            "BR-FR-MV-13" or "BR-FR-MV-14" or "BR-FR-BD-02" or "BR-FR-BD-14" or
            "BR-FR-CPRO-19" or "BR-FR-CPRO-51" or "BR-FR-CPRO-52" or "BR-FR-CPRO-53" or "BR-FR-CPRO-54" or "BR-FR-CPRO-55" or "BR-FR-CPRO-56" or "BR-FR-CPRO-57" or
            "FR-PPF-G7-31" or "FR-PPF-G7-35" or "BR-FR-CDV-13" ||
        (rule is not null && rule.StartsWith("AFNOR-1.5-CODE-", StringComparison.Ordinal));

    private static bool IsReplacedInvoiceRule(string? id) =>
        MatchesRule(id, "BR-FR-16") || MatchesRule(id, "BR-FR-20") || MatchesRule(id, "BR-FR-24") ||
        MatchesRule(id, "BR-FR-CO-05") || MatchesRule(id, "BR-FR-CO-13") || MatchesRule(id, "BR-FR-CO-14") || MatchesRule(id, "BR-FR-CO-15") ||
        MatchesRule(id, "BR-FR-BD-13") || MatchesRule(id, "BR-FR-BD-14") || MatchesRule(id, "BR-FR-MV-03") ||
        MatchesRule(id, "BR-FR-MV-05") || MatchesRule(id, "BR-FR-MV-06") || MatchesRule(id, "BR-FR-MV-07") ||
        MatchesRule(id, "BR-FR-MV-08") || MatchesRule(id, "BR-FR-MV-09") || MatchesRule(id, "BR-FR-MV-10") ||
        MatchesRule(id, "BR-FR-MV-11") || MatchesRule(id, "BR-FR-MV-12") || MatchesRule(id, "BR-FR-MV-14");

    private static bool MatchesRule(string? id, string prefix) =>
        id == prefix || (id is not null && id.StartsWith(prefix + "_", StringComparison.Ordinal));
}
