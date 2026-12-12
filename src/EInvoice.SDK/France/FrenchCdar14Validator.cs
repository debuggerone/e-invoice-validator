using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Partial validation against the authenticated FNFE 1.4.0.04 CDAR package and selected 1.4 requirements.</summary>
public sealed record FrenchCdar14Result(string Outcome, string BaselineManifestSha256, string InputSha256, IReadOnlyList<Issue> Issues)
{
    /// <summary>Identity of the authenticated 1.4 code-list descriptor, when supplied.</summary>
    public string? CodeListDescriptorSha256 { get; init; }
    /// <summary>Identity of the authenticated 1.4 reason-list descriptor, when supplied.</summary>
    public string? ReasonListDescriptorSha256 { get; init; }
}

/// <summary>Caller-authenticated invoice facts for one one-based reference position.</summary>
public sealed record FrenchCdar14InvoiceFact(string? Identifier, DateOnly? IssueDate, string? SellerSiren)
{
    /// <summary>Whether the referenced invoice is B2G, independently authenticated by the caller.</summary>
    public bool? IsB2g { get; init; }
    /// <summary>Whether this exact invoice follows the B2B actor-table scenario.</summary>
    public bool? IsB2b { get; init; }
    /// <summary>The independently authenticated billing framework of the referenced invoice.</summary>
    public string? BillingFramework { get; init; }
    /// <summary>The seller legal identifier as recorded in invoice field BT-30.</summary>
    public string? SellerLegalId { get; init; }
    /// <summary>Whether the current rejection occurred at emission rather than reception.</summary>
    public bool? RejectedAtEmission { get; init; }
    /// <summary>Whether the recipient was listed without an active receiving platform for this event.</summary>
    public bool? RecipientListedWithoutActivePlatform { get; init; }
    /// <summary>Whether that condition prevented invoice transmission.</summary>
    public bool? TransmissionPrevented { get; init; }
    /// <summary>Complete caller-authenticated payment allocation by VAT rate for the current collection event.</summary>
    public bool? CollectedAllocationComplete { get; init; }
    public IReadOnlyDictionary<decimal, decimal>? CollectedAmountByVatRate { get; init; }
}

/// <summary>Invoice facts bound to the exact CDAR input bytes.</summary>
public sealed record FrenchCdar14InvoiceEvidence(string InputSha256, IReadOnlyDictionary<int, FrenchCdar14InvoiceFact> References);

/// <summary>Caller-authenticated file names for one unreadable reference.</summary>
public sealed record FrenchCdar14FlowFact(string? UnreadableFileName, string? FlowFileName)
{
    /// <summary>Caller-authenticated reporting-transmission classification and identifier for this reference.</summary>
    public bool? IsReportingTransmission { get; init; }
    public string? ReportingTransmissionId { get; init; }
    /// <summary>Authenticated reporting flow number when a reporting transmission is referenced.</summary>
    public int? ReportingFlowNumber { get; init; }
    /// <summary>Caller-authenticated transport subject and flow-name decomposition.</summary>
    public bool? IsTransportFlow { get; init; }
    public FrenchCdar14FlowNameFact? FlowName { get; init; }
    /// <summary>Caller-authenticated F1 or invoice-lifecycle subject and its reference identity.</summary>
    public bool? IsMandatoryInvoiceData { get; init; }
    public bool? IsInvoiceLifecycleMessage { get; init; }
    public string? SourceObjectIdentifier { get; init; }
    public string? ReferencedInvoiceSellerSiren { get; init; }
    /// <summary>Authenticated F1 invoice date or F10/CDAR creation timestamp for this object.</summary>
    public DateOnly? ReferencedInvoiceIssueDate { get; init; }
    public string? ReferencedObjectTimestamp { get; init; }
}

/// <summary>Caller-authenticated flow-name components and their transport context.</summary>
public sealed record FrenchCdar14FlowNameFact(string InterfaceCode, string PartnerApplicationCode, string SenderApplicationCode,
    string Sequence, string FirstSeparator, string SecondSeparator, bool? InterfaceMatchesFlow = null,
    bool? PartnerMatchesTransport = null, bool? SenderMatchesTransport = null, bool? SeparatorsMatchConvention = null);

/// <summary>Transport facts bound to the exact CDAR input bytes.</summary>
public sealed record FrenchCdar14FlowEvidence(string InputSha256, IReadOnlyDictionary<int, FrenchCdar14FlowFact> References);

/// <summary>Caller-authenticated anomaly classification at one-based reference and detail positions.</summary>
public sealed record FrenchCdar14AnomalyFact(int Reference, int Detail, bool? IsFunctionalInvoiceAnomaly, bool? IsApplicationAnomaly)
{
    /// <summary>Whether this event is a functional directory-data anomaly in flow 13.</summary>
    public bool? IsFunctionalDirectoryAnomaly { get; init; }
    /// <summary>Caller-authenticated blocking identity anomaly and exact explanatory note for the current PPF event.</summary>
    public bool? IsPublicPlatformBlockingIdentityAnomaly { get; init; }
    public string? BlockingIdentityExplanation { get; init; }
    public bool? BlockingIdentityExplanationMatchesOriginalValues { get; init; }
    /// <summary>Exact note values and caller-authenticated semantic facts for a flow-13 anomaly.</summary>
    public string? DirectoryNoteSubject { get; init; }
    public string? DirectoryNoteContent { get; init; }
    public bool? DirectorySubjectIdentifiesAffectedIteration { get; init; }
    public bool? DirectoryContentIdentifiesInvalidFieldAndRule { get; init; }
    /// <summary>Reason code to which the caller-authenticated facts apply.</summary>
    public string? ReasonCode { get; init; }
    /// <summary>Caller-authenticated source flow and status for this exact public-platform rejection event.</summary>
    public int? PublicPlatformFlow { get; init; }
    public string? PublicPlatformEventStatus { get; init; }
    /// <summary>Whether this particular invoice-status event was transmitted to the public platform.</summary>
    public bool? IsInvoiceStatusTransmittedToPublicPlatform { get; init; }
    /// <summary>Referenced object type authenticated for this rejection event, when known.</summary>
    public string? PublicPlatformObjectType { get; init; }
    public bool? IsPublicPlatformFunctionalRejection { get; init; }
    /// <summary>Whether this explicitly coded detail describes the current event rather than a historical event.</summary>
    public bool? IsCurrentPublicPlatformEvent { get; init; }
    /// <summary>Whether this particular historical event was emitted by the public platform.</summary>
    public bool? IsPublicPlatformEventEmitter { get; init; }
    /// <summary>Whether the public platform received this unreadable flow event.</summary>
    public bool? IsPublicPlatformFlowRecipient { get; init; }
    /// <summary>Status of the exact event to which the external reason policy applies.</summary>
    public string? PolicyEventStatus { get; init; }
    /// <summary>Caller-authenticated policy identity and event sender and recipient identities.</summary>
    public string? ReasonPolicyId { get; init; }
    public string? PolicySenderId { get; init; }
    public string? PolicyRecipientId { get; init; }
    /// <summary>Whether the caller has authenticated the list as complete for this exact event context.</summary>
    public bool? ReasonPolicyComplete { get; init; }
    public IReadOnlyList<string>? PolicyAllowedReasonCodes { get; init; }
    public bool? OrderProvidedBeforeInvoicing { get; init; }
    public bool? ReferenceIdentified { get; init; }
    public bool? ReferenceContractuallyRequiredAndAbsent { get; init; }
    public bool? ReferenceIncorrect { get; init; }
    public bool? RecipientListedWithoutActivePlatform { get; init; }
    public bool? TransmissionPrevented { get; init; }
    public bool? RejectedAtEmission { get; init; }
    public bool? RecipientKnownInDirectory { get; init; }
    public bool? RequiredAttachmentsMissing { get; init; }
    public bool? ElectronicAddressAbsentOrIncorrect { get; init; }
    public bool? RecipientSiretIncorrectOrRequiredAndMissing { get; init; }
    public bool? RoutingCodeIncorrectOrRequiredAndMissing { get; init; }
    public bool? InvoiceHistoryComplete { get; init; }
    public bool? DuplicateInvoiceExists { get; init; }
    public bool? SenderIsB2gPlatform { get; init; }
    public bool? RuleCodeMatchesFailure { get; init; }
    public bool? SubjectIdentifiesInvalidData { get; init; }
    public bool? ErrorMessageMatchesSubject { get; init; }
    public bool? SubjectIdentifiesInvalidFile { get; init; }
    /// <summary>Whether this status-501 reason concerns a file rather than the enclosing flow.</summary>
    public bool? IsFileLevelUnreceivable { get; init; }
    public bool? RecipientEntityIncorrect { get; init; }
    public bool? InvoiceDoesNotMatchDelivery { get; init; }
    public bool? IssuerUnknownToRecipient { get; init; }
    public bool? ContractEnded { get; init; }
    public bool? DeliveryAlreadyInvoiced { get; init; }
    public bool? TaxRateIncorrect { get; init; }
    public bool? InvoiceTotalIncorrect { get; init; }
    public bool? CalculationIncorrect { get; init; }
    public bool? UnitPriceIncorrect { get; init; }
    public bool? DiscountMissingOrIncorrect { get; init; }
    public bool? QuantityIncorrect { get; init; }
    public bool? ProductIncorrect { get; init; }
    public bool? PaymentTermsIncorrect { get; init; }
    public bool? DeliveredItemDefective { get; init; }
    public bool? DeliveryIncompleteOrNonconforming { get; init; }
    public bool? RoutingInformationObsolete { get; init; }
}

/// <summary>Anomaly facts bound to the exact CDAR input bytes.</summary>
public sealed record FrenchCdar14AnomalyEvidence(string InputSha256, IReadOnlyList<FrenchCdar14AnomalyFact> Events);

/// <summary>Checks selected 1.4 requirements whose historical stylesheet uses absent child elements as rule contexts.</summary>
public static class FrenchCdar14Validator
{
    /// <summary>Manifest identity produced by the pinned FNFE CDAR 1.4.0.04 preparer.</summary>
    public const string ManifestSha256 = "6cddca1367d1d5b276f41c3d3ff0d292f53d50a62644ccae565f2ba4c366be69";
    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
    private static readonly XNamespace Qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";
    private static readonly HashSet<string> ReasonRequiredStatuses = new(StringComparer.Ordinal) { "213", "210", "207", "206", "208", "501" };
    private static readonly HashSet<string> PublicBusinessRejectionStatuses = new(StringComparer.Ordinal) { "251", "301", "401", "601" };
    private static readonly HashSet<string> InvoiceTypes = new(StringComparer.Ordinal)
        { "380", "389", "393", "501", "386", "500", "384", "471", "472", "473", "261", "262", "381", "396", "502", "503" };
    private static readonly HashSet<string> BillingFrameworks = new(StringComparer.Ordinal)
        { "B1", "S1", "M1", "B2", "S2", "M2", "B4", "S4", "M4", "S5", "S6", "B7", "S7" };
    private static readonly HashSet<string> PublicEnvelopeReasons = new(StringComparer.Ordinal)
        { "IRR_TAILLE", "IRR_UNICITE", "IRR_VIDE", "IRR_FORM", "IRR_TYPE", "IRR_CODE_INTER", "IRR_EXTRAC", "IRR_CODE_APP" };
    // Antivirus is also a flow-level reason in G7.18, although the separate
    // file-oriented 501 table includes it as well.
    private static readonly HashSet<string> PublicFlowLevelReasons = new(PublicEnvelopeReasons, StringComparer.Ordinal) { "IRR_ANTIVIRUS" };
    private static readonly IReadOnlyDictionary<int, HashSet<string>> PublicRejectionReasons =
        new Dictionary<int, HashSet<string>>
        {
            [1] = new(StringComparer.Ordinal) { "REJ_SEMAN", "REJ_UNI", "REJ_COH" },
            [10] = new(StringComparer.Ordinal) { "REJ_PER", "REJ_SEMAN", "REJ_UNI", "REJ_COH" },
            [6] = new(StringComparer.Ordinal) { "REJ_INC", "REJ_INEX", "REJ_RG", "REJ_HAB", "REJ_ENCAISSEMENT" },
            [13] = new(StringComparer.Ordinal) { "REJ_RG", "REJ_HAB", "REJ_VAL_INC", "REJ_COH" }
        };
    private static readonly HashSet<string> PublicFlowReasons = new(PublicEnvelopeReasons, StringComparer.Ordinal)
        { "IRR_ANTIVIRUS", "IRR_VIDE_F", "IRR_TYPE_F", "IRR_SYNTAX", "IRR_TAILLE_PJ", "IRR_NOM_PJ", "IRR_VID_PJ", "IRR_EXT_DOC", "IRR_TAILLE_F", "IRR_NOM_F" };
    private static readonly HashSet<string> InvoiceStatuses = new(StringComparer.Ordinal)
        { "200", "201", "202", "203", "204", "205", "206", "207", "208", "209", "210", "211", "212", "213", "214", "220", "221", "224", "225", "226", "227", "228" };
    private static readonly HashSet<string> PeerB2bPlatformSenderStatuses = new(StringComparer.Ordinal)
        { "200", "201", "202", "203", "204", "205", "206", "207", "208", "209", "210", "211", "212", "213", "214", "220", "224", "225", "226", "227", "228" };
    private static readonly HashSet<string> PeerB2bPlatformIssuerStatuses = new(StringComparer.Ordinal)
        { "200", "201", "202", "203", "213" };
    private static readonly HashSet<string> PeerB2bInvoiceIssuerRecipientStatuses = new(StringComparer.Ordinal)
        { "200", "201", "202", "203", "204", "205", "206", "207", "208", "210", "211", "213", "214" };
    // The pinned stylesheet includes these additional object statuses. Keep
    // its full accepted set here; it does not establish an exhaustive invoice list.
    private static readonly HashSet<string> OtherPackageStatuses = new(StringComparer.Ordinal)
        { "250", "251", "300", "301", "400", "401", "500", "501", "601" };
    private static readonly HashSet<string> PublicAmountTypes = new(StringComparer.Ordinal) { "RAP", "ESC", "RAB", "REM", "MPA", "MEN" };
    private static readonly HashSet<string> ProcessingSenderRoles = new(StringComparer.Ordinal) { "BY", "DL", "SE", "AB", "SR", "WK", "PE", "PR", "II", "IV" };
    private static readonly HashSet<string> ProcessingIssuerRoles = new(StringComparer.Ordinal) { "BY", "DL", "SE", "AB", "SR", "PE", "PR", "II", "IV" };
    private static readonly HashSet<string> RequestedActions = new(StringComparer.Ordinal) { "NOA", "PIN", "NIN", "CNF", "CNP", "CNA", "OTH" };
    private static readonly HashSet<string> B2gOnlyRefusalReasons = new(StringComparer.Ordinal)
        { "RETRAIT_MAN_SERV", "ST_CT_NON_DECLAR", "SUPPR_COMP_AVOIR", "TRANSF_PMNT_REGIE", "CONTACT_ACHTR", "AUTRE", "COORD_BANC_ERR", "LIVR_INCOMP" };
    private static readonly HashSet<string> ReasonsRequiringNotes = new(StringComparer.Ordinal)
        { "RETRAIT_MAN_SERV", "ST_CT_NON_DECLAR", "SUPPR_COMP_AVOIR", "TRANSF_PMNT_REGIE", "CONTACT_ACHTR", "AUTRE" };
    private static readonly HashSet<string> TransmissionStatusCodes = new(StringComparer.Ordinal) { "10", "51", "43", "8", "48" };
    private static readonly HashSet<string> ProcessingStatusCodes = new(StringComparer.Ordinal) { "45", "39", "37", "50", "49", "47", "46", "1", "5" };
    private static readonly IReadOnlyDictionary<(string Type, string Status), string> KnownStandardStatuses =
        new Dictionary<(string, string), string>
        {
            [("305", "200")] = "10", [("305", "202")] = "43", [("305", "203")] = "48", [("305", "213")] = "8",
            [("23", "204")] = "45", [("23", "205")] = "1", [("23", "206")] = "49", [("23", "207")] = "46",
            [("23", "208")] = "39", [("23", "210")] = "50", [("23", "211")] = "47", [("23", "212")] = "47"
        };
    private static readonly HashSet<decimal> VatRates = [0m, 10m, 13m, 20m, 8.5m, 19.6m, 2.1m, 5.5m, 7m, 20.6m, 1.05m, 0.9m, 1.75m, 9.2m, 9.6m];

    private static bool ValidPublicVatRate(string value)
    {
        var parts = value.Split('.');
        if (parts.Length is < 1 or > 2 || parts.Any(p => p.Length == 0 || !p.All(char.IsAsciiDigit)) ||
            parts[0].Length > 3 || parts.Sum(p => p.Length) > 5 || (parts.Length == 2 && parts[1].Length > 2)) return false;
        return decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rate) && VatRates.Contains(rate);
    }

    private static bool ExceedsPublicAmountPrecision(string value)
    {
        // Defer noncanonical lexical forms to the XSD rather than interpreting
        // whitespace or a leading plus as a rule violation.
        var start = value.StartsWith('-') ? 1 : 0;
        if (start == value.Length) return false;
        var point = -1;
        for (var i = start; i < value.Length; i++)
        {
            if (value[i] == '.' && point < 0) point = i;
            else if (!char.IsAsciiDigit(value[i])) return false;
        }
        if (point == start || point == value.Length - 1) return false;
        return value.Length - (point < 0 ? 0 : 1) > 19 || (point >= 0 && value.Length - point - 1 > 6);
    }

    private static bool ValidPublicPartyIdentifier(XElement identifier)
    {
        var length = 0;
        foreach (var _ in identifier.Value.EnumerateRunes()) length++;
        return (string?)identifier.Attribute("schemeID") switch
        {
            "0002" => length == 9 && identifier.Value.All(char.IsAsciiDigit),
            "0009" => length == 14 && identifier.Value.All(char.IsAsciiDigit),
            "0223" or "0227" => length is > 0 and <= 18,
            "0224" => length is > 0 and <= 100,
            "0226" => length is > 0 and <= 80,
            "0228" => length is 9 or 10,
            "0229" => length == 9,
            "0238" => length == 4,
            _ => false
        };
    }

    private static bool ValidInvoiceIdentifier(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value[0] == ' ' || value[^1] == ' ' || value.Contains("  ", StringComparison.Ordinal)) return false;
        var length = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            if (++length > 35 || !(Rune.IsLetterOrDigit(rune) || rune.Value is ' ' or '-' or '+' or '_' or '/')) return false;
        }
        return true;
    }

    private static bool ValidTransmissionIdentifierCharacters(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value[0] == ' ' || value[^1] == ' ' || value.Contains("  ", StringComparison.Ordinal)) return false;
        foreach (var rune in value.EnumerateRunes())
            if (!(Rune.IsLetterOrDigit(rune) || rune.Value is ' ' or '-' or '+' or '_' or '/')) return false;
        return true;
    }

    /// <remarks>The package must be independently authenticated. A result without a rejection remains incomplete.</remarks>
    public static FrenchCdar14Result Check(byte[] xml, LoadedRulePackage package, Validator validator) => Check(xml, package, validator, null);

    /// <summary>Also compares selected fields with caller-authenticated invoice evidence bound to this message.</summary>
    public static FrenchCdar14Result Check(byte[] xml, LoadedRulePackage package, Validator validator, FrenchCdar14InvoiceEvidence? invoiceEvidence) =>
        Check(xml, package, validator, invoiceEvidence, null);

    /// <summary>Also compares unreadable-flow names with separately authenticated transport evidence.</summary>
    public static FrenchCdar14Result Check(byte[] xml, LoadedRulePackage package, Validator validator, FrenchCdar14InvoiceEvidence? invoiceEvidence, FrenchCdar14FlowEvidence? flowEvidence) =>
        Check(xml, package, validator, invoiceEvidence, flowEvidence, null);

    /// <summary>Also checks selected anomaly notes with caller-authenticated event classification.</summary>
    public static FrenchCdar14Result Check(byte[] xml, LoadedRulePackage package, Validator validator, FrenchCdar14InvoiceEvidence? invoiceEvidence, FrenchCdar14FlowEvidence? flowEvidence, FrenchCdar14AnomalyEvidence? anomalyEvidence) =>
        Check(xml, package, validator, invoiceEvidence, flowEvidence, anomalyEvidence, null);

    /// <summary>Also checks selected codes against an independently authenticated 1.4 descriptor.</summary>
    public static FrenchCdar14Result Check(byte[] xml, LoadedRulePackage package, Validator validator, FrenchCdar14InvoiceEvidence? invoiceEvidence, FrenchCdar14FlowEvidence? flowEvidence, FrenchCdar14AnomalyEvidence? anomalyEvidence, FrenchReporting14CodeLists? codeLists) =>
        Check(xml, package, validator, invoiceEvidence, flowEvidence, anomalyEvidence, codeLists, null);

    /// <summary>Also checks selected reason codes against independently authenticated complete 1.4 lists.</summary>
    public static FrenchCdar14Result Check(byte[] xml, LoadedRulePackage package, Validator validator, FrenchCdar14InvoiceEvidence? invoiceEvidence, FrenchCdar14FlowEvidence? flowEvidence, FrenchCdar14AnomalyEvidence? anomalyEvidence, FrenchReporting14CodeLists? codeLists, FrenchCdar14ReasonLists? reasonLists)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(validator);
        // A caller-authenticated arbitrary manifest is not proof of the pinned
        // schema, stylesheet, profile registrations or their execution order.
        if (package.Standard != "france-cdar" || package.Version != "1.4.0.04" || !package.IsAuthenticatedSnapshot ||
            !string.Equals(package.ManifestSha256, ManifestSha256, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The authenticated pinned FNFE 1.4.0.04 CDAR package is required.", nameof(package));
        if (xml.Length > validator.InputLimits.MaxBytes)
            return new("incomplete", package.ManifestSha256, Convert.ToHexString(SHA256.HashData(xml)).ToLowerInvariant(),
                [new Issue("france-cdar-1.4", "information", "The CDAR input exceeds the byte limit.")]) { CodeListDescriptorSha256 = codeLists?.DescriptorSha256, ReasonListDescriptorSha256 = reasonLists?.DescriptorSha256 };
        var snapshot = (byte[])xml.Clone();
        var hash = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
        var boundFacts = invoiceEvidence is not null && string.Equals(invoiceEvidence.InputSha256, hash, StringComparison.OrdinalIgnoreCase) &&
            invoiceEvidence.References is not null && invoiceEvidence.References.Count <= 10000 &&
            invoiceEvidence.References.All(p => p.Key > 0 && p.Value is not null)
            ? invoiceEvidence.References.ToDictionary(p => p.Key, p => p.Value) : null;
        var boundFlows = flowEvidence is not null && string.Equals(flowEvidence.InputSha256, hash, StringComparison.OrdinalIgnoreCase) &&
            flowEvidence.References is not null && flowEvidence.References.Count <= 10000 &&
            flowEvidence.References.All(p => p.Key > 0 && p.Value is not null)
            ? flowEvidence.References.ToDictionary(p => p.Key, p => p.Value) : null;
        var boundAnomalies = anomalyEvidence is not null && string.Equals(anomalyEvidence.InputSha256, hash, StringComparison.OrdinalIgnoreCase) &&
            anomalyEvidence.Events is not null && anomalyEvidence.Events.Count <= 10000 &&
            anomalyEvidence.Events.All(e => e is not null && e.Reference > 0 && e.Detail > 0 &&
                !(e.IsFunctionalInvoiceAnomaly == true && e.IsApplicationAnomaly == true)) &&
            anomalyEvidence.Events.Select(e => (e.Reference, e.Detail)).Distinct().Count() == anomalyEvidence.Events.Count
            ? anomalyEvidence.Events.ToDictionary(e => (e.Reference, e.Detail)) : null;
        var baseline = package.Registry.Validate(snapshot, package.Version, validator);
        var issues = new List<Issue>();
        var unavailableLists = new HashSet<string>(StringComparer.Ordinal);
        if (invoiceEvidence is not null && boundFacts is null)
            issues.Add(new Issue("france-cdar-1.4", "information", "The invoice evidence is invalid or does not match the CDAR input.", "FR-PPF-G7-23"));
        if (flowEvidence is not null && boundFlows is null)
            issues.Add(new Issue("france-cdar-1.4", "information", "The transport evidence is invalid or does not match the CDAR input.", "FR-PPF-G7-22"));
        if (anomalyEvidence is not null && boundAnomalies is null)
            issues.Add(new Issue("france-cdar-1.4", "information", "The anomaly evidence is invalid or does not match the CDAR input.", "FR-PPF-G7-29"));
        var optionalPeerProcessAbsent = false;
        var ambiguousContactRefusal = false;
        var ambiguousS6Routing = false;
        var ambiguousHistoricalB2gSender = false;
        var ambiguousPublicFlowReason = false;
        var ambiguousPublicRejectionReason = false;
        bool? contactInvoiceIsB2g = null;
        var recognizedInvoiceProfile = false;
        using var limitScope = FrenchBoundedXml.UseLimits(validator.InputLimits);
        try
        {
            var root = FrenchBoundedXml.Load(snapshot);
            if (root.Name == Rsm + "CrossDomainAcknowledgementAndResponse")
            {
                void Required(XElement parent, XName name, string rule, string message)
                {
                    if (!parent.Elements(name).Any() && issues.Count < 999)
                        issues.Add(new Issue("france-cdar-1.4", "error", message, rule));
                }
                void RequiredValue(IEnumerable<XElement> elements, string rule, string message)
                {
                    // Mixed content cannot prove absence; the schema check
                    // assesses its structure independently.
                    if (!elements.Any(e => e.HasElements || !string.IsNullOrWhiteSpace(e.Value)) && issues.Count < 999)
                        issues.Add(new Issue("france-cdar-1.4", "error", message, rule));
                }
                void Timestamp(IEnumerable<XElement> source, string rule)
                {
                    var groups = source.Take(2).ToArray();
                    if (groups.Length != 1) return;
                    var values = groups[0].Elements(Udt + "DateTimeString").Take(2).ToArray();
                    if (values.Length > 1 || values.Any(v => v.HasElements)) return;
                    if ((values.Length == 0 || (string?)values[0].Attribute("format") != "204" ||
                        !DateTime.TryParseExact(values[0].Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) && issues.Count < 999)
                        issues.Add(new Issue("france-cdar-1.4", "error", "The mapped timestamp requires a valid yyyyMMddHHmmss value and format 204.", rule));
                }
                void PartyIdentifiers(IEnumerable<XElement> parties)
                {
                    foreach (var identifier in parties.Elements(Ram + "GlobalID"))
                        if (!identifier.HasElements && !ValidPublicPartyIdentifier(identifier) && issues.Count < 999)
                            issues.Add(new Issue("france-cdar-1.4", "error", "A public-platform party identifier or its scheme is not permitted.", "FR-PPF-G1-73"));
                }
                void IdentifierSchemes(IEnumerable<XElement> identifiers, string field)
                {
                    foreach (var identifier in identifiers)
                        if (!identifier.HasElements && string.IsNullOrWhiteSpace((string?)identifier.Attribute("schemeID")) && issues.Count < 999)
                            issues.Add(new Issue("france-cdar-1.4", "error", "The mapped identifier requires a scheme qualifier.", "AFNOR-1.4-CARDINALITY-" + field));
                }
                void CodeValue(string? value, string listName, string rule)
                {
                    if (value is null)
                    {
                        if (unavailableLists.Add(listName + ":field") && issues.Count < 999)
                            issues.Add(new Issue("france-cdar-1.4", "information", "A mapped code value is missing or ambiguous: " + listName + ".", rule));
                    }
                    else if (string.IsNullOrWhiteSpace(value))
                    {
                        if (issues.Count < 999) issues.Add(new Issue("france-cdar-1.4", "error", "A supplied code is empty: " + listName + ".", rule));
                    }
                    else if (codeLists?.HasList(listName) != true)
                    {
                        if (unavailableLists.Add(listName) && issues.Count < 999)
                            issues.Add(new Issue("france-cdar-1.4", "information", "A complete authenticated 1.4 code list is unavailable: " + listName + ".", rule));
                    }
                    else if (!codeLists.Contains(listName, value) && issues.Count < 999)
                        issues.Add(new Issue("france-cdar-1.4", "error", "The supplied code is not in the authenticated 1.4 list: " + listName + ".", rule));
                }
                void ReasonValue(string? listName, string reason)
                {
                    if (string.IsNullOrWhiteSpace(reason))
                    {
                        if (issues.Count < 999) issues.Add(new Issue("france-cdar-1.4", "error", "A supplied lifecycle reason is empty.", "BR-FR-CDV-CL-09"));
                    }
                    else if (listName is null || reasonLists?.HasList(listName) != true)
                    {
                        if (unavailableLists.Add("reason:" + (listName ?? "context")) && issues.Count < 999)
                            issues.Add(new Issue("france-cdar-1.4", "information", "A complete authenticated reason list or its event context is unavailable.", "BR-FR-CDV-CL-09"));
                    }
                    else if (!reasonLists.Contains(listName, reason) && issues.Count < 999)
                        issues.Add(new Issue("france-cdar-1.4", "error", "The lifecycle reason is not in the authenticated 1.4 event list.", "BR-FR-CDV-CL-09"));
                }
                foreach (var context in root.Elements(Rsm + "ExchangedDocumentContext"))
                {
                    Required(context, Ram + "GuidelineSpecifiedDocumentContextParameter", "BR-FR-CDV-01", "A lifecycle guideline group is required.");
                    foreach (var guideline in context.Elements(Ram + "GuidelineSpecifiedDocumentContextParameter"))
                        RequiredValue(guideline.Elements(Ram + "ID"), "BR-FR-CDV-01", "A lifecycle guideline identifier is required.");
                }
                var acknowledgements = root.Elements(Rsm + "AcknowledgementDocument").Take(2).ToArray();
                var profiles = root.Elements(Rsm + "ExchangedDocumentContext")
                    .Elements(Ram + "GuidelineSpecifiedDocumentContextParameter").Elements(Ram + "ID").Take(2).ToArray();
                var invoiceProfile = profiles.Length == 1 && !profiles[0].HasElements &&
                    profiles[0].Value is "urn.cpro.gouv.fr:1p0:CDV:invoice" or "urn.cpro.gouv.fr:1p0:CDV:einvoicingF2";
                recognizedInvoiceProfile = invoiceProfile;
                var publicProfile = invoiceProfile && profiles[0].Value == "urn.cpro.gouv.fr:1p0:CDV:einvoicingF2";
                var contexts = root.Elements(Rsm + "ExchangedDocumentContext").Take(2).ToArray();
                // In 1.4 MDG-2 is optional for peer messages; the pinned
                // stylesheet incorrectly requires its ID unconditionally.
                optionalPeerProcessAbsent = invoiceProfile && !publicProfile && contexts.Length == 1 &&
                    !contexts[0].Elements(Ram + "BusinessProcessSpecifiedDocumentContextParameter").Any();
                var types = acknowledgements.SelectMany(a => a.Elements(Ram + "TypeCode")).Take(2).ToArray();
                var messageType = acknowledgements.Length == 1 && types.Length == 1 && !types[0].HasElements ? types[0].Value : null;
                if (invoiceProfile && acknowledgements.Length == 1)
                {
                    var senders = root.Elements(Rsm + "ExchangedDocument").Elements(Ram + "SenderTradeParty").Take(2).ToArray();
                    var senderIds = senders.Elements(Ram + "GlobalID").Where(id => (string?)id.Attribute("schemeID") == "0238").Take(2).ToArray();
                    var references = acknowledgements[0].Elements(Ram + "ReferenceReferencedDocument").Take(2).ToArray();
                    var refTypes = references.Elements(Ram + "TypeCode").Take(2).ToArray();
                    var refStatuses = references.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                    var details = references.Elements(Ram + "SpecifiedDocumentStatus").Take(2).ToArray();
                    var detailStatuses = details.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                    var reasons = details.Elements(Ram + "ReasonCode").Take(2).ToArray();
                    // The annex marks CONTACT_ACHTR for B2G refusal, but the
                    // pinned status-specific stylesheet list omits it. The ID
                    // alone does not authenticate the invoice's B2G context.
                    ambiguousContactRefusal = senders.Length == 1 && senderIds.Length == 1 && !senderIds[0].HasElements && senderIds[0].Value == "9999" &&
                        references.Length == 1 && refTypes.Length == 1 && !refTypes[0].HasElements && InvoiceTypes.Contains(refTypes[0].Value) &&
                        refStatuses.Length == 1 && !refStatuses[0].HasElements && refStatuses[0].Value == "210" && details.Length == 1 &&
                        (detailStatuses.Length == 0 || (detailStatuses.Length == 1 && !detailStatuses[0].HasElements && detailStatuses[0].Value == "210")) &&
                        reasons.Length == 1 && !reasons[0].HasElements && reasons[0].Value == "CONTACT_ACHTR";
                    // The pinned XSLT uses the current sender for every detail.
                    // An explicit 210 detail may instead be an earlier event.
                    ambiguousHistoricalB2gSender = senders.Length == 1 && senderIds.Length == 1 && !senderIds[0].HasElements &&
                        senderIds[0].Value.Length == 4 && senderIds[0].Value.All(char.IsAsciiDigit) && senderIds[0].Value != "9999" &&
                        references.Length == 1 && refTypes.Length == 1 && !refTypes[0].HasElements && InvoiceTypes.Contains(refTypes[0].Value) &&
                        refStatuses.Length == 1 && !refStatuses[0].HasElements && InvoiceStatuses.Contains(refStatuses[0].Value) &&
                        details.Length == 1 && detailStatuses.Length == 1 && !detailStatuses[0].HasElements && detailStatuses[0].Value == "210" &&
                        reasons.Length == 1 && !reasons[0].HasElements && B2gOnlyRefusalReasons.Contains(reasons[0].Value);
                    // The 1.4 platform flow list includes envelope reasons that
                    // the file-oriented stylesheet list does not contain.
                    ambiguousPublicFlowReason = publicProfile && references.Length == 1 && refTypes.Length == 1 && !refTypes[0].HasElements &&
                        InvoiceTypes.Contains(refTypes[0].Value) && refStatuses.Length == 1 && !refStatuses[0].HasElements && refStatuses[0].Value == "501" &&
                        details.Length == 1 && (detailStatuses.Length == 0 || (detailStatuses.Length == 1 && !detailStatuses[0].HasElements && detailStatuses[0].Value == "501")) &&
                        reasons.Length == 1 && !reasons[0].HasElements && PublicEnvelopeReasons.Contains(reasons[0].Value);
                    if (ambiguousContactRefusal && boundFacts is not null && boundFacts.Keys.All(k => k == 1) &&
                        boundFacts.TryGetValue(1, out var contactFact))
                    {
                        var ids = references[0].Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                        if (ids.Length == 1 && !ids[0].HasElements && !string.IsNullOrWhiteSpace(ids[0].Value) &&
                            !string.IsNullOrWhiteSpace(contactFact.Identifier) && ids[0].Value == contactFact.Identifier)
                            contactInvoiceIsB2g = contactFact.IsB2g;
                    }
                }
                foreach (var document in root.Elements(Rsm + "ExchangedDocument"))
                {
                    if (invoiceProfile)
                    {
                        var senderParties = document.Elements(Ram + "SenderTradeParty");
                        var issuerParties = document.Elements(Ram + "IssuerTradeParty");
                        var recipientParties = document.Elements(Ram + "RecipientTradeParty");
                        IdentifierSchemes(senderParties.Elements(Ram + "GlobalID"), "MDT-18");
                        if (!publicProfile)
                        {
                            IdentifierSchemes(issuerParties.Elements(Ram + "GlobalID"), "MDT-37");
                            IdentifierSchemes(recipientParties.Elements(Ram + "GlobalID"), "MDT-56");
                        }
                        IdentifierSchemes(senderParties.Elements(Ram + "URIUniversalCommunication").Elements(Ram + "URIID"), "MDT-35-1");
                        IdentifierSchemes(issuerParties.Elements(Ram + "URIUniversalCommunication").Elements(Ram + "URIID"), "MDT-54-1");
                        IdentifierSchemes(recipientParties.Elements(Ram + "URIUniversalCommunication").Elements(Ram + "URIID"), "MDT-73-1");
                    }
                    RequiredValue(document.Elements(Ram + "ID"), "BR-FR-CDV-03", "A lifecycle message identifier is required.");
                    if (publicProfile)
                    {
                        RequiredValue(document.Elements(Ram + "Name"), "AFNOR-1.4-CARDINALITY-MDT-5", "A public-platform lifecycle message name is required.");
                    }
                    if (invoiceProfile) Timestamp(document.Elements(Ram + "IssueDateTime"), publicProfile ? "FR-PPF-G7-06" : "AFNOR-1.4-TIMESTAMP-MDT-8");
                    Required(document, Ram + "IssueDateTime", "BR-FR-CDV-04", "A lifecycle issue timestamp group is required.");
                    Required(document, Ram + "SenderTradeParty", "BR-FR-CDV-05", "A lifecycle sender is required.");
                    if (invoiceProfile)
                        Required(document, Ram + "IssuerTradeParty", "AFNOR-1.4-CARDINALITY-MDG-16", "A lifecycle issuer group is required by the 1.4 mapping.");
                    foreach (var sender in document.Elements(Ram + "SenderTradeParty"))
                    {
                        RequiredValue(sender.Elements(Ram + "RoleCode"), "BR-FR-CDV-06", "A lifecycle sender role is required.");
                        var senderRoleValues = sender.Elements(Ram + "RoleCode").Take(2).ToArray();
                        // G7.47 permits DFH while the pinned CDAR type-specific
                        // sender lists omit it. Do not silently choose a source.
                        var isConflictingPlatformSender = publicProfile && acknowledgements.Length == 1 &&
                            root.Elements(Rsm + "ExchangedDocument").Take(2).Count() == 1 &&
                            document.Elements(Ram + "SenderTradeParty").Take(2).Count() == 1 &&
                            senderRoleValues.Length == 1 && !senderRoleValues[0].HasElements && senderRoleValues[0].Value == "DFH" &&
                            messageType is "23" or "305";
                        if (isConflictingPlatformSender && issues.Count < 999)
                            issues.Add(new Issue("france-cdar-1.4", "information", "G7.47 permits DFH while the pinned type-specific sender list omits it; the source conflict remains unresolved.", "FR-PPF-G7-47"));
                        if (senderRoleValues.Length == 1 && !senderRoleValues[0].HasElements && !string.IsNullOrWhiteSpace(senderRoleValues[0].Value) &&
                            ((messageType == "305" && senderRoleValues[0].Value != "WK") ||
                             (messageType == "23" && !ProcessingSenderRoles.Contains(senderRoleValues[0].Value))) && issues.Count < 999)
                            issues.Add(new Issue("france-cdar-1.4", "error", "The lifecycle sender role is not permitted by the type-specific list.", "BR-FR-CDV-CL-02"));
                        if (publicProfile)
                        {
                            var senderRoles = sender.Elements(Ram + "RoleCode").Take(2).ToArray();
                            if (senderRoles.Length == 1 && !senderRoles[0].HasElements && !string.IsNullOrWhiteSpace(senderRoles[0].Value) && senderRoles[0].Value is not ("WK" or "DFH") && issues.Count < 999)
                                issues.Add(new Issue("france-cdar-1.4", "error", "The public-platform lifecycle sender role must be WK or DFH.", "FR-PPF-G7-47"));
                            RequiredValue(sender.Elements(Ram + "GlobalID"), "AFNOR-1.4-CARDINALITY-MDT-19", "A public-platform lifecycle sender identifier is required.");
                            var platformIds = sender.Elements(Ram + "GlobalID").Where(id => (string?)id.Attribute("schemeID") == "0238").ToArray();
                            if ((!platformIds.Any(id => id.HasElements || (id.Value.Length == 4 && id.Value.All(char.IsAsciiDigit))) ||
                                platformIds.Any(id => !id.HasElements && (id.Value.Length != 4 || !id.Value.All(char.IsAsciiDigit)))) && issues.Count < 999)
                                issues.Add(new Issue("france-cdar-1.4", "error", "The public-platform sender identifier must use scheme 0238 and four digits.", "FR-PPF-G7-54"));
                        }
                    }
                    var issuers = document.Elements(Ram + "IssuerTradeParty").ToArray();
                    if ((messageType is "23" or "305") && issuers.Length <= 1)
                    {
                        var issuerRoles = issuers.SelectMany(i => i.Elements(Ram + "RoleCode")).Take(2).ToArray();
                        if (issuerRoles.Length <= 1 && !issuerRoles.Any(r => r.HasElements) &&
                            (issuerRoles.Length == 0 || string.IsNullOrWhiteSpace(issuerRoles[0].Value) ||
                             (messageType == "305" ? issuerRoles[0].Value != "WK" : !ProcessingIssuerRoles.Contains(issuerRoles[0].Value))) && issues.Count < 999)
                            issues.Add(new Issue("france-cdar-1.4", "error", "The lifecycle issuer role is not permitted for this message type.", "BR-FR-CDV-CL-03"));
                    }
                    if (publicProfile)
                        PartyIdentifiers(document.Elements().Where(p => p.Name == Ram + "IssuerTradeParty" || p.Name == Ram + "RecipientTradeParty"));
                    if (messageType == "23")
                        RequiredValue(issuers.SelectMany(i => i.Elements(Ram + "GlobalID")), "BR-FR-CDV-07", "A processing lifecycle message requires an issuer identifier.");
                    var recipients = document.Elements(Ram + "RecipientTradeParty").ToArray();
                    if (publicProfile && recipients.Length == 1)
                    {
                        var platformRoles = recipients[0].Elements(Ram + "RoleCode").Take(2).ToArray();
                        var platformIds = recipients[0].Elements(Ram + "GlobalID").Take(2).ToArray();
                        // Only decide for a single, structurally unambiguous party;
                        // duplicates and mixed content remain with the schema.
                        if (platformRoles.Length <= 1 && platformIds.Length <= 1 && !platformRoles.Any(r => r.HasElements) && !platformIds.Any(id => id.HasElements) &&
                            (platformRoles.Length != 1 || platformRoles[0].Value != "DFH" || platformIds.Length != 1 ||
                             (string?)platformIds[0].Attribute("schemeID") != "0238" || platformIds[0].Value != "0000") && issues.Count < 999)
                            issues.Add(new Issue("france-cdar-1.4", "error", "The public-platform profile requires a DFH recipient identified as 0238:0000.", "BR-FR-CDV-02"));
                    }
                    if (publicProfile)
                        foreach (var party in document.Elements().Where(p => p.Name == Ram + "SenderTradeParty" || p.Name == Ram + "IssuerTradeParty" || p.Name == Ram + "RecipientTradeParty"))
                        {
                            var partyRoles = party.Elements(Ram + "RoleCode").Take(2).ToArray();
                            if (partyRoles.Length == 1 && !partyRoles[0].HasElements && !string.IsNullOrWhiteSpace(partyRoles[0].Value) && partyRoles[0].Value is not ("WK" or "DFH"))
                                RequiredValue(party.Elements(Ram + "Name"), "FR-PPF-G7-46", "A non-platform party requires a name in a public-platform message.");
                        }
                    foreach (var recipient in recipients)
                    {
                        var roles = recipient.Elements(Ram + "RoleCode").Take(2).ToArray();
                        if (invoiceProfile && roles.Length == 1 && !roles[0].HasElements && !string.IsNullOrWhiteSpace(roles[0].Value) &&
                            roles[0].Value != "DFH" && !ProcessingSenderRoles.Contains(roles[0].Value) && issues.Count < 999)
                            issues.Add(new Issue("france-cdar-1.4", "error", "The lifecycle recipient role is not in the 1.4 role list.", "BR-FR-CDV-CL-04"));
                        if (roles.Length == 1 && !roles[0].HasElements && !string.IsNullOrWhiteSpace(roles[0].Value) && roles[0].Value is not ("WK" or "DFH"))
                            RequiredValue(recipient.Elements(Ram + "URIUniversalCommunication").Elements(Ram + "URIID"), "BR-FR-CDV-08", "A non-platform lifecycle recipient requires an electronic address.");
                    }
                    // The exclusion applies only when every recipient role is
                    // known and none identifies the public platform.
                    if (messageType == "305" && recipients.Length > 0 && recipients.All(r =>
                        {
                            var roles = r.Elements(Ram + "RoleCode").Take(2).ToArray();
                            return roles.Length == 1 && !roles[0].HasElements && !string.IsNullOrWhiteSpace(roles[0].Value) && roles[0].Value != "DFH";
                        }) && issuers.SelectMany(i => i.Elements(Ram + "GlobalID")).Any() && issues.Count < 999)
                        issues.Add(new Issue("france-cdar-1.4", "error", "A transmission lifecycle message without a public-platform recipient excludes issuer identifiers.", "BR-FR-CDV-07"));
                }
                foreach (var acknowledgement in root.Elements(Rsm + "AcknowledgementDocument"))
                {
                    if (invoiceProfile)
                    {
                        Required(acknowledgement, Ram + "MultipleReferencesIndicator", "AFNOR-1.4-CARDINALITY-MDG-30", "A multiple-reference indicator group is required by the 1.4 mapping.");
                        Required(acknowledgement, Ram + "IssueDateTime", "AFNOR-1.4-CARDINALITY-MDG-31", "A status timestamp group is required by the 1.4 mapping.");
                    }
                    var messageTypes = acknowledgement.Elements(Ram + "TypeCode").Take(2).ToArray();
                    if (messageTypes.Length <= 1 && !messageTypes.Any(t => t.HasElements) &&
                        (messageTypes.Length == 0 || messageTypes[0].Value is not ("23" or "305")) && issues.Count < 999)
                        issues.Add(new Issue("france-cdar-1.4", "error", "A lifecycle message type must be 23 or 305.", "BR-FR-CDV-09"));
                    if (invoiceProfile) Timestamp(acknowledgement.Elements(Ram + "IssueDateTime"), publicProfile ? "FR-PPF-G7-06" : "AFNOR-1.4-TIMESTAMP-MDT-78");
                    if (publicProfile && acknowledgement.Descendants(Ram + "AttachmentBinaryObject").Any() && issues.Count < 999)
                        issues.Add(new Issue("france-cdar-1.4", "error", "The public platform does not accept lifecycle attachments.", "FR-PPF-G7-49"));
                    if (publicProfile && acknowledgement.Elements(Ram + "ReferenceReferencedDocument").Take(2).Count() > 1 && issues.Count < 999)
                        issues.Add(new Issue("france-cdar-1.4", "error", "A public-platform lifecycle message permits one reference.", "AFNOR-1.4-CARDINALITY-MDG-32"));
                    var references = acknowledgement.Elements(Ram + "ReferenceReferencedDocument").ToArray();
                    var anomalyPositionsBound = boundAnomalies is not null && acknowledgements.Length == 1 && boundAnomalies.Keys.All(k =>
                        k.Reference <= references.Length && k.Detail <= references[k.Reference - 1].Elements(Ram + "SpecifiedDocumentStatus").Count());
                    if (boundAnomalies is not null && !anomalyPositionsBound && issues.Count < 999)
                        issues.Add(new Issue("france-cdar-1.4", "information", "An anomaly evidence position does not match a CDAR detail.", "FR-PPF-G7-29"));
                    if (boundFacts is not null && boundFacts.Keys.Any(k => k > references.Length) && issues.Count < 999)
                        issues.Add(new Issue("france-cdar-1.4", "information", "An invoice evidence position does not match a CDAR reference.", "FR-PPF-G7-23"));
                    if (boundFlows is not null && boundFlows.Keys.Any(k => k > references.Length) && issues.Count < 999)
                        issues.Add(new Issue("france-cdar-1.4", "information", "A transport evidence position does not match a CDAR reference.", "FR-PPF-G7-22"));
                    for (var referenceIndex = 0; referenceIndex < references.Length; referenceIndex++)
                    {
                        var reference = references[referenceIndex];
                        if (acknowledgements.Length == 1 && boundFlows is not null && boundFlows.Keys.All(k => k <= references.Length) &&
                            boundFlows.TryGetValue(referenceIndex + 1, out var dateFact) &&
                            (dateFact.IsMandatoryInvoiceData == true || dateFact.IsReportingTransmission == true || dateFact.IsInvoiceLifecycleMessage == true))
                        {
                            var objectIds = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                            var statusCodes = reference.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                            var contextCount = (dateFact.IsMandatoryInvoiceData == true ? 1 : 0) + (dateFact.IsReportingTransmission == true ? 1 : 0) +
                                (dateFact.IsInvoiceLifecycleMessage == true ? 1 : 0);
                            var expectedId = dateFact.IsReportingTransmission == true ? dateFact.ReportingTransmissionId : dateFact.SourceObjectIdentifier;
                            if (invoiceProfile || dateFact.IsTransportFlow == true || contextCount != 1 || objectIds.Length != 1 || objectIds[0].HasElements ||
                                string.IsNullOrWhiteSpace(objectIds[0].Value) || string.IsNullOrWhiteSpace(expectedId) || objectIds[0].Value != expectedId ||
                                statusCodes.Length != 1 || statusCodes[0].HasElements || string.IsNullOrWhiteSpace(statusCodes[0].Value) || statusCodes[0].Value == "501")
                            {
                                if (unavailableLists.Add("business-object-date-context") && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "information", "The referenced business-object date context is unavailable or conflicting.", "FR-PPF-G7-31"));
                            }
                            else
                            {
                                var dateGroups = reference.Elements(Ram + "FormattedIssueDateTime").Take(2).ToArray();
                                var dateValues = dateGroups.Elements(Qdt + "DateTimeString").Take(2).ToArray();
                                if (dateGroups.Length > 1 || dateValues.Length > 1 || dateValues.Any(v => v.HasElements))
                                {
                                    if (unavailableLists.Add("business-object-date-ambiguous") && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "information", "The referenced business-object date is ambiguous.", "FR-PPF-G7-31"));
                                }
                                else
                                {
                                    var isInvoiceDate = dateFact.IsMandatoryInvoiceData == true;
                                    var value = dateValues.Length == 1 ? dateValues[0].Value : null;
                                    var format = dateValues.Length == 1 ? (string?)dateValues[0].Attribute("format") : null;
                                    var parsedDate = default(DateOnly);
                                    var valid = format == "102" && isInvoiceDate && DateOnly.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsedDate);
                                    if (format == "204" && DateTime.TryParseExact(value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedTimestamp))
                                    { parsedDate = DateOnly.FromDateTime(parsedTimestamp); valid = true; }
                                    if (!valid && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "error", "The referenced business object requires a valid issue date or creation timestamp.", "FR-PPF-G7-31"));
                                    else if (valid && isInvoiceDate && dateFact.ReferencedInvoiceIssueDate is DateOnly expectedDate && parsedDate != expectedDate && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "error", "The referenced issue date differs from the authenticated invoice.", "FR-PPF-G7-31"));
                                    else if (valid && !isInvoiceDate && dateFact.ReferencedObjectTimestamp is string expectedTimestamp &&
                                        DateTime.TryParseExact(expectedTimestamp, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) &&
                                        value != expectedTimestamp && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "error", "The referenced timestamp differs from the authenticated object.", "FR-PPF-G7-31"));
                                    else if (valid && ((isInvoiceDate && dateFact.ReferencedInvoiceIssueDate is null) ||
                                        (!isInvoiceDate && (dateFact.ReferencedObjectTimestamp is null ||
                                            !DateTime.TryParseExact(dateFact.ReferencedObjectTimestamp, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)))) &&
                                        unavailableLists.Add("business-object-date-evidence") && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "information", "The referenced business-object date evidence is unavailable.", "FR-PPF-G7-31"));
                                }
                            }
                        }
                        if (acknowledgements.Length == 1 && boundFlows is not null && boundFlows.Keys.All(k => k <= references.Length) &&
                            boundFlows.TryGetValue(referenceIndex + 1, out var namingFact) && namingFact.IsTransportFlow == true)
                        {
                            var ids = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                            var status = reference.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                            var parts = namingFact.FlowName;
                            // Unreadable-flow names and ordinary flow identifiers
                            // have different meanings; do not infer one from the other.
                            if (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value) ||
                                status.Length != 1 || status[0].HasElements || string.IsNullOrWhiteSpace(status[0].Value) || status[0].Value == "501" ||
                                parts is null || parts.InterfaceCode is null || parts.PartnerApplicationCode is null || parts.SenderApplicationCode is null ||
                                parts.Sequence is null || parts.FirstSeparator is null || parts.SecondSeparator is null ||
                                ids[0].Value != parts.InterfaceCode + parts.FirstSeparator + parts.PartnerApplicationCode + parts.SecondSeparator + parts.SenderApplicationCode + parts.Sequence)
                            {
                                if (unavailableLists.Add("flow-name-binding") && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "information", "Authenticated flow-name components do not bind to an ordinary flow reference.", "FR-PPF-G7-33"));
                            }
                            else
                            {
                                if ((parts.InterfaceCode.EnumerateRunes().Count() != 8 || parts.PartnerApplicationCode.EnumerateRunes().Count() != 6 ||
                                    parts.SenderApplicationCode.EnumerateRunes().Count() != 6 || parts.Sequence.Length != 19 ||
                                    parts.Sequence.Any(c => c is not (>= '0' and <= '9') and not (>= 'A' and <= 'Z'))) && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "Flow-name components do not meet the 1.4 length or sequence requirements.", "FR-PPF-G7-33"));
                                bool?[] checks = [parts.InterfaceMatchesFlow, parts.PartnerMatchesTransport, parts.SenderMatchesTransport];
                                if (checks.Any(c => c == false) && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The authenticated flow-name components conflict with the transport context.", "FR-PPF-G7-33"));
                                // The 1.4 text does not define the separator syntax.
                                if ((checks.Any(c => c is null) || parts.SeparatorsMatchConvention != true) && unavailableLists.Add("flow-name-context") && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "information", "The flow-name convention or transport context is incomplete.", "FR-PPF-G7-33"));
                            }
                        }
                        if (acknowledgements.Length == 1 && boundFlows is not null && boundFlows.Keys.All(k => k <= references.Length) &&
                            boundFlows.TryGetValue(referenceIndex + 1, out var sellerFact) &&
                            (sellerFact.IsMandatoryInvoiceData == true || sellerFact.IsInvoiceLifecycleMessage == true))
                        {
                            var objectIds = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                            var sellerIds = reference.Elements(Ram + "IssuerTradeParty").Elements(Ram + "GlobalID").ToArray();
                            // F1 and invoice-lifecycle subjects require an issuer
                            // SIREN, but the 1.4 text does not assign their scheme.
                            if (invoiceProfile || sellerFact.IsReportingTransmission == true || sellerFact.IsTransportFlow == true ||
                                (sellerFact.IsMandatoryInvoiceData == true && sellerFact.IsInvoiceLifecycleMessage == true) ||
                                objectIds.Length != 1 || objectIds[0].HasElements || string.IsNullOrWhiteSpace(objectIds[0].Value) ||
                                string.IsNullOrWhiteSpace(sellerFact.SourceObjectIdentifier) || objectIds[0].Value != sellerFact.SourceObjectIdentifier ||
                                (sellerFact.ReferencedInvoiceSellerSiren is not null && (sellerFact.ReferencedInvoiceSellerSiren.Length != 9 ||
                                    !sellerFact.ReferencedInvoiceSellerSiren.All(char.IsAsciiDigit))))
                            {
                                if (unavailableLists.Add("f1-lifecycle-seller-context") && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "information", "The F1 or invoice-lifecycle seller context is unavailable or conflicting.", "FR-PPF-G7-17"));
                            }
                            else if (!sellerIds.Any(id => id.HasElements) && !sellerIds.Any(id => id.Value.Length == 9 && id.Value.All(char.IsAsciiDigit) &&
                                (sellerFact.ReferencedInvoiceSellerSiren is null || id.Value == sellerFact.ReferencedInvoiceSellerSiren)) && issues.Count < 999)
                                issues.Add(new Issue("france-cdar-1.4", "error", "The F1 or invoice-lifecycle reference requires the invoice seller's SIREN.", "FR-PPF-G7-17"));
                        }
                        if (acknowledgements.Length == 1 && boundFlows is not null && boundFlows.Keys.All(k => k <= references.Length) &&
                            boundFlows.TryGetValue(referenceIndex + 1, out var reportingFact) && reportingFact.IsReportingTransmission == true)
                        {
                            var reportingIds = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                            // The reporting classification must identify this exact reference.
                            if (reportingIds.Length != 1 || reportingIds[0].HasElements || reportingFact.ReportingTransmissionId is null ||
                                reportingIds[0].Value != reportingFact.ReportingTransmissionId)
                            {
                                if (unavailableLists.Add("reporting-transmission-identity") && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "information", "The reporting transmission identity is missing or does not match the reference.", "FR-PPF-G7-34"));
                            }
                            else
                            {
                                // G1.104 constrains the identifier's characters;
                                // the separate G7.34 rule limits its length.
                                if (reportingFact.ReportingFlowNumber == 10 && !ValidTransmissionIdentifierCharacters(reportingIds[0].Value) && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The reporting transmission identifier contains invalid characters or spacing.", "FR-PPF-G1-104"));
                                else if (reportingFact.ReportingFlowNumber != 10 && unavailableLists.Add("reporting-identifier-flow-context") && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "information", "The flow-10 reporting identifier context is unavailable.", "FR-PPF-G1-104"));
                                if (reportingIds[0].Value.EnumerateRunes().Count() > 50 && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The reporting transmission identifier exceeds 50 characters.", "FR-PPF-G7-34"));
                            }
                        }
                        if (acknowledgements.Length == 1 && boundFlows is not null && boundFlows.Keys.All(k => k <= references.Length) &&
                            boundFlows.TryGetValue(referenceIndex + 1, out var f1Fact) && f1Fact.IsMandatoryInvoiceData == true)
                        {
                            var f1Ids = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                            var f1Profiles = reference.Elements(Ram + "ReferenceTypeCode").Take(2).ToArray();
                            var f1Types = reference.Elements(Ram + "TypeCode").Take(2).ToArray();
                            var f1Statuses = reference.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                            // Type 304 also covers reporting; bind the F1 subject
                            // and exact referenced invoice identifier independently.
                            if (invoiceProfile || f1Fact.IsTransportFlow == true || f1Fact.IsReportingTransmission == true ||
                                f1Fact.IsInvoiceLifecycleMessage == true || f1Ids.Length != 1 || f1Ids[0].HasElements ||
                                f1Fact.SourceObjectIdentifier is null || f1Ids[0].Value != f1Fact.SourceObjectIdentifier ||
                                f1Profiles.Length != 1 || f1Profiles[0].HasElements || f1Profiles[0].Value != "urn.cpro.gouv.fr:1p0:CDV:einvoicingF1" ||
                                f1Types.Length != 1 || f1Types[0].HasElements || f1Types[0].Value != "304" ||
                                f1Statuses.Length != 1 || f1Statuses[0].HasElements || string.IsNullOrWhiteSpace(f1Statuses[0].Value) || f1Statuses[0].Value == "501")
                            {
                                if (unavailableLists.Add("f1-invoice-identifier-context") && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "information", "The F1 invoice identifier context is unavailable or conflicting.", "FR-PPF-G1-05"));
                            }
                            else if (!ValidInvoiceIdentifier(f1Ids[0].Value) && issues.Count < 999)
                                issues.Add(new Issue("france-cdar-1.4", "error", "The referenced F1 invoice identifier has invalid length, characters or spacing.", "FR-PPF-G1-05"));
                        }
                        if (invoiceProfile)
                        {
                            var issuers = reference.Elements(Ram + "IssuerTradeParty");
                            var recipients = reference.Elements(Ram + "RecipientTradeParty");
                            if (!publicProfile)
                            {
                                IdentifierSchemes(issuers.Elements(Ram + "GlobalID"), "MDT-130");
                                IdentifierSchemes(recipients.Elements(Ram + "GlobalID"), "MDT-156");
                            }
                            IdentifierSchemes(issuers.Elements(Ram + "URIUniversalCommunication").Elements(Ram + "URIID"), "MDT-152-1");
                            IdentifierSchemes(recipients.Elements(Ram + "URIUniversalCommunication").Elements(Ram + "URIID"), "MDT-178-1");
                        }
                        RequiredValue(reference.Elements(Ram + "IssuerAssignedID"), "BR-FR-CDV-10", "A referenced invoice or unreadable-file identifier is required.");
                        // MDT-91 is required in the 1.4 invoice mapping. The
                        // historical BR-FR-04 assertion only runs if it exists.
                        if (invoiceProfile)
                        {
                            RequiredValue(reference.Elements(Ram + "TypeCode"), "AFNOR-1.4-CARDINALITY-MDT-91", "A referenced document type is required by the 1.4 invoice mapping.");
                            var objectTypes = reference.Elements(Ram + "TypeCode").Take(2).ToArray();
                            if (objectTypes.Length == 1 && !objectTypes[0].HasElements && !string.IsNullOrWhiteSpace(objectTypes[0].Value) &&
                                !InvoiceTypes.Contains(objectTypes[0].Value) && issues.Count < 999)
                                issues.Add(new Issue("france-cdar-1.4", "error", "The referenced invoice type is not permitted by the 1.4 rule.", "BR-FR-04"));
                        }
                        if (publicProfile)
                        {
                            PartyIdentifiers(reference.Elements().Where(p => p.Name == Ram + "IssuerTradeParty" || p.Name == Ram + "RecipientTradeParty"));
                            Required(reference, Ram + "ReceiptDateTime", "AFNOR-1.4-CARDINALITY-MDG-34", "A public-platform reference receipt timestamp is required.");
                            RequiredValue(reference.Elements(Ram + "ReferenceTypeCode"), "AFNOR-1.4-CARDINALITY-MDT-97", "A public-platform reference profile is required.");
                            var publicStatuses = reference.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                            var collectedStatus = publicStatuses.Length == 1 && !publicStatuses[0].HasElements && publicStatuses[0].Value == "212";
                            foreach (var detail in reference.Elements(Ram + "SpecifiedDocumentStatus"))
                            {
                                var hasNegativeCollection = false;
                                foreach (var characteristic in detail.Elements(Ram + "SpecifiedDocumentCharacteristic"))
                                {
                                    var amounts = characteristic.Elements(Ram + "ValueAmount").Take(2).ToArray();
                                    foreach (var amount in amounts.Where(a => !a.HasElements && a.Attribute("currencyID") is not null))
                                        CodeValue((string?)amount.Attribute("currencyID"), "currency", "FR-PPF-G1-10");
                                    foreach (var measure in characteristic.Elements(Ram + "ValueMeasure").Where(m => !m.HasElements))
                                        CodeValue((string?)measure.Attribute("unitCode"), "unit", "FR-PPF-G7-30");
                                    if (amounts.Length == 1 && !amounts[0].HasElements && ExceedsPublicAmountPrecision(amounts[0].Value) && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "error", "The public-platform amount exceeds the 1.4 format limits.", "FR-PPF-G7-07"));
                                    var rates = characteristic.Elements(Ram + "ValuePercent").Take(2).ToArray();
                                    if (rates.Length == 1 && !rates[0].HasElements && !ValidPublicVatRate(rates[0].Value) && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "error", "The public-platform VAT rate is not permitted.", "FR-PPF-G1-24"));
                                    var amountTypes = characteristic.Elements(Ram + "TypeCode").Take(2).ToArray();
                                    // MDT-207 also identifies non-amount data, so
                                    // G7.12 is applied only to populated amounts.
                                    if (amounts.Length == 1 && !amounts[0].HasElements && !string.IsNullOrWhiteSpace(amounts[0].Value) &&
                                        amountTypes.Length == 1 && !amountTypes[0].HasElements && !string.IsNullOrWhiteSpace(amountTypes[0].Value) &&
                                        !PublicAmountTypes.Contains(amountTypes[0].Value) && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "error", "The public-platform amount code is not permitted.", "FR-PPF-G7-12"));
                                    if (collectedStatus && amountTypes.Length == 1 && !amountTypes[0].HasElements && amountTypes[0].Value == "MEN" &&
                                        amounts.Length == 1 && !amounts[0].HasElements && decimal.TryParse(amounts[0].Value,
                                            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var paid) && paid < 0)
                                        hasNegativeCollection = true;
                                    if (collectedStatus && amountTypes.Length == 1 && !amountTypes[0].HasElements && amountTypes[0].Value == "MEN" &&
                                        amounts.Length == 1 && !amounts[0].HasElements && !string.IsNullOrWhiteSpace(amounts[0].Value) &&
                                        string.IsNullOrWhiteSpace((string?)amounts[0].Attribute("currencyID")) && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "error", "A collected payment amount requires a currency identifier.", "FR-PPF-P1-15"));
                                    if (amounts.Length == 1 && !amounts[0].HasElements && !string.IsNullOrWhiteSpace(amounts[0].Value) &&
                                        rates.Length <= 1 && !rates.Any(r => r.HasElements) &&
                                        (rates.Length == 0 || string.IsNullOrWhiteSpace(rates[0].Value)) && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "error", "A public-platform amount requires an applicable VAT rate.", "FR-PPF-P1-18"));
                                }
                                if (hasNegativeCollection)
                                    RequiredValue(detail.Elements(Ram + "IncludedNote").Elements(Ram + "Content"), "FR-PPF-P1-17", "A negative collected amount requires a cancellation comment.");
                            }
                        }
                        if (invoiceProfile)
                        {
                            Timestamp(reference.Elements(Ram + "ReceiptDateTime"), publicProfile ? "FR-PPF-G7-06" : "AFNOR-1.4-TIMESTAMP-MDT-95");
                            foreach (var detail in reference.Elements(Ram + "SpecifiedDocumentStatus"))
                                Timestamp(detail.Elements(Ram + "ReferenceDateTime"), publicProfile ? "FR-PPF-G7-06" : "AFNOR-1.4-TIMESTAMP-MDT-110");
                        }
                        var statuses = reference.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                        if (invoiceProfile && statuses.Length == 1 && !statuses[0].HasElements && statuses[0].Value == "501" &&
                            acknowledgements.Length == 1 && boundFlows is not null && boundFlows.Keys.All(k => k <= references.Length) &&
                            boundFlows.TryGetValue(referenceIndex + 1, out var flow))
                        {
                            var ids = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                            if (!string.IsNullOrWhiteSpace(flow.UnreadableFileName) && ids.Length == 1 && !ids[0].HasElements &&
                                !string.IsNullOrWhiteSpace(ids[0].Value) && ids[0].Value != flow.UnreadableFileName && issues.Count < 999)
                                issues.Add(new Issue("france-cdar-1.4", "error", "The reference identifier differs from the authenticated unreadable file name.", "BR-FR-CDV-10"));
                            var names = acknowledgement.Elements(Ram + "Name").Take(2).ToArray();
                            if (publicProfile && !string.IsNullOrWhiteSpace(flow.FlowFileName) && names.Length == 1 && !names[0].HasElements &&
                                !string.IsNullOrWhiteSpace(names[0].Value) && names[0].Value != flow.FlowFileName && issues.Count < 999)
                                issues.Add(new Issue("france-cdar-1.4", "error", "The acknowledgement name differs from the authenticated flow file name.", "FR-PPF-G7-22"));
                        }
                        if (invoiceProfile && (messageType is "23" or "305"))
                        {
                            var standardCodes = reference.Elements(Ram + "StatusCode").Take(2).ToArray();
                            if (standardCodes.Length == 1 && !standardCodes[0].HasElements)
                            {
                                var allowed = messageType == "305" ? TransmissionStatusCodes : ProcessingStatusCodes;
                                if (!allowed.Contains(standardCodes[0].Value) && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The standard status code is not permitted for this message type.", "BR-FR-CDV-CL-05"));
                                else if (statuses.Length == 1 && !statuses[0].HasElements &&
                                    KnownStandardStatuses.TryGetValue((messageType, statuses[0].Value), out var expectedStatus) &&
                                    standardCodes[0].Value != expectedStatus && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The standard status code does not match the lifecycle status.", "BR-FR-CDV-CL-05"));
                            }
                        }
                        RequiredValue(statuses, "BR-FR-CDV-12", "A lifecycle reference status is required.");
                        // The supplied actors table specifies WK for these B2B
                        // peer statuses. Never infer B2B or a historical sender.
                        if (invoiceProfile && !publicProfile && statuses.Length == 1 && !statuses[0].HasElements &&
                            PeerB2bPlatformSenderStatuses.Contains(statuses[0].Value))
                        {
                            var objectTypes = reference.Elements(Ram + "TypeCode").Take(2).ToArray();
                            var objectIds = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                            var messages = root.Elements(Rsm + "ExchangedDocument").Take(2).ToArray();
                            var senders = messages.Elements(Ram + "SenderTradeParty").Take(2).ToArray();
                            var senderRoles = senders.Elements(Ram + "RoleCode").Take(2).ToArray();
                            if (objectTypes.Length == 1 && !objectTypes[0].HasElements && InvoiceTypes.Contains(objectTypes[0].Value) &&
                                objectIds.Length == 1 && !objectIds[0].HasElements && boundFacts is not null &&
                                boundFacts.TryGetValue(referenceIndex + 1, out var actorFact) && actorFact.IsB2b == true &&
                                actorFact.Identifier == objectIds[0].Value &&
                                messages.Length == 1 && senders.Length == 1 && senderRoles.Length == 1 && !senderRoles[0].HasElements &&
                                !string.IsNullOrWhiteSpace(senderRoles[0].Value) && senderRoles[0].Value != "WK" && issues.Count < 999)
                                issues.Add(new Issue("france-cdar-1.4", "error", "This B2B peer invoice status requires a platform sender role WK.", "AFNOR-1.4-CDAR-ACTORS"));
                            var issuers = messages.Elements(Ram + "IssuerTradeParty").Take(2).ToArray();
                            var issuerRoles = issuers.Elements(Ram + "RoleCode").Take(2).ToArray();
                            if (PeerB2bPlatformIssuerStatuses.Contains(statuses[0].Value) &&
                                objectTypes.Length == 1 && !objectTypes[0].HasElements && InvoiceTypes.Contains(objectTypes[0].Value) &&
                                objectIds.Length == 1 && !objectIds[0].HasElements && boundFacts is not null &&
                                boundFacts.TryGetValue(referenceIndex + 1, out var issuerFact) && issuerFact.IsB2b == true &&
                                issuerFact.Identifier == objectIds[0].Value && messages.Length == 1 && issuers.Length == 1 &&
                                issuerRoles.Length == 1 && !issuerRoles[0].HasElements &&
                                !string.IsNullOrWhiteSpace(issuerRoles[0].Value) && issuerRoles[0].Value != "WK" && issues.Count < 999)
                                issues.Add(new Issue("france-cdar-1.4", "error", "This B2B peer invoice status requires a platform issuer role WK.", "AFNOR-1.4-CDAR-ACTORS"));
                            // These rows in the 1.4 B2B actor table include the
                            // invoice issuer (C1) as a recipient. Compare
                            // only identifiers that use the same explicit scheme.
                            if (PeerB2bInvoiceIssuerRecipientStatuses.Contains(statuses[0].Value) &&
                                objectTypes.Length == 1 && !objectTypes[0].HasElements && InvoiceTypes.Contains(objectTypes[0].Value) &&
                                objectIds.Length == 1 && !objectIds[0].HasElements && boundFacts is not null &&
                                boundFacts.TryGetValue(referenceIndex + 1, out var recipientFact) && recipientFact.IsB2b == true &&
                                recipientFact.Identifier == objectIds[0].Value && messages.Length == 1)
                            {
                                var invoiceIssuers = reference.Elements(Ram + "IssuerTradeParty").Elements(Ram + "GlobalID").Take(2).ToArray();
                                var messageRecipients = messages.Elements(Ram + "RecipientTradeParty").Elements(Ram + "GlobalID").ToArray();
                                if (invoiceIssuers.Length == 1 && !invoiceIssuers[0].HasElements &&
                                    (string?)invoiceIssuers[0].Attribute("schemeID") is { Length: > 0 } scheme &&
                                    !string.IsNullOrWhiteSpace(invoiceIssuers[0].Value) && !messageRecipients.Any(id => id.HasElements))
                                {
                                    var comparable = messageRecipients.Where(id => (string?)id.Attribute("schemeID") == scheme &&
                                        !string.IsNullOrWhiteSpace(id.Value)).ToArray();
                                    if (comparable.Length > 0 && !comparable.Any(id => id.Value == invoiceIssuers[0].Value) && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "error", "This B2B peer invoice status must be addressed to the referenced invoice issuer.", "AFNOR-1.4-CDAR-ACTORS"));
                                }
                            }
                        }
                        if (publicProfile && statuses.Length == 1 && !statuses[0].HasElements && statuses[0].Value == "501")
                            RequiredValue(acknowledgement.Elements(Ram + "Name"), "FR-PPF-G7-22", "An unreadable flow requires its file name in the acknowledgement.");
                        var details = reference.Elements(Ram + "SpecifiedDocumentStatus").ToArray();
                        if (anomalyPositionsBound)
                            for (var directoryDetailIndex = 0; directoryDetailIndex < details.Length; directoryDetailIndex++)
                            {
                                if (!boundAnomalies!.TryGetValue((referenceIndex + 1, directoryDetailIndex + 1), out var directoryFact) ||
                                    directoryFact.IsFunctionalDirectoryAnomaly != true) continue;
                                // The 1.4 directory rule is distinct from invoice
                                // and application anomaly note requirements.
                                if (directoryFact.PublicPlatformFlow != 13 || directoryFact.IsFunctionalInvoiceAnomaly == true ||
                                    directoryFact.IsApplicationAnomaly == true)
                                {
                                    if (unavailableLists.Add("directory-anomaly-context") && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "information", "The directory anomaly context is unavailable or conflicting.", "FR-PPF-G7-29"));
                                    continue;
                                }
                                var directoryNotes = details[directoryDetailIndex].Elements(Ram + "IncludedNote").ToArray();
                                RequiredValue(directoryNotes.Elements(Ram + "SubjectCode"), "FR-PPF-G7-29", "A directory anomaly requires the affected directory line or routing-code iteration.");
                                RequiredValue(directoryNotes.Elements(Ram + "Content"), "FR-PPF-G7-29", "A directory anomaly requires the invalid field and rule in the note content.");
                                if (directoryFact.DirectorySubjectIdentifiesAffectedIteration is not null ||
                                    directoryFact.DirectoryContentIdentifiesInvalidFieldAndRule is not null)
                                {
                                    var subjects = directoryNotes.Elements(Ram + "SubjectCode").Take(2).ToArray();
                                    var contents = directoryNotes.Elements(Ram + "Content").Take(2).ToArray();
                                    // Semantic evidence describes exact values of one note,
                                    // not another historical note in the same detail.
                                    if (directoryNotes.Length != 1 || subjects.Length != 1 || contents.Length != 1 ||
                                        subjects[0].HasElements || contents[0].HasElements ||
                                        string.IsNullOrWhiteSpace(directoryFact.DirectoryNoteSubject) || string.IsNullOrWhiteSpace(directoryFact.DirectoryNoteContent) ||
                                        subjects[0].Value != directoryFact.DirectoryNoteSubject || contents[0].Value != directoryFact.DirectoryNoteContent)
                                    {
                                        if (unavailableLists.Add("directory-anomaly-note-binding") && issues.Count < 999)
                                            issues.Add(new Issue("france-cdar-1.4", "information", "Directory anomaly semantic evidence does not bind to one exact note.", "FR-PPF-G7-29"));
                                    }
                                    else if ((directoryFact.DirectorySubjectIdentifiesAffectedIteration == false ||
                                        directoryFact.DirectoryContentIdentifiesInvalidFieldAndRule == false) && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "error", "The authenticated directory anomaly facts contradict the note subject or content.", "FR-PPF-G7-29"));
                                }
                            }
                        bool ConflictingPublicObjectType(FrenchCdar14AnomalyFact evidence)
                        {
                            if (evidence.PublicPlatformObjectType is null) return false;
                            var objectTypes = reference.Elements(Ram + "TypeCode").Take(2).ToArray();
                            return string.IsNullOrWhiteSpace(evidence.PublicPlatformObjectType) || objectTypes.Length != 1 ||
                                objectTypes[0].HasElements || objectTypes[0].Value != evidence.PublicPlatformObjectType;
                        }
                        // G7.19 applies to reasons emitted by the platform. An
                        // explicitly dated detail can describe an older sender.
                        var platformSenders = root.Elements(Rsm + "ExchangedDocument").Elements(Ram + "SenderTradeParty").Take(2).ToArray();
                        var platformRoles = platformSenders.Elements(Ram + "RoleCode").Take(2).ToArray();
                        var platformIds = platformSenders.Elements(Ram + "GlobalID").Where(id => (string?)id.Attribute("schemeID") == "0238").Take(2).ToArray();
                        if (platformSenders.Length == 1 && platformRoles.Length == 1 && !platformRoles[0].HasElements && platformRoles[0].Value == "DFH" &&
                            platformIds.Length == 1 && !platformIds[0].HasElements && platformIds[0].Value == "0000" &&
                            statuses.Length == 1 && !statuses[0].HasElements)
                        {
                            for (var eventIndex = 0; eventIndex < details.Length; eventIndex++)
                            {
                                var eventReasons = details[eventIndex].Elements(Ram + "ReasonCode").Take(2).ToArray();
                                var eventStatuses = details[eventIndex].Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                                if (eventStatuses.Length > 1 || eventStatuses.Any(s => s.HasElements) || eventReasons.Length != 1 ||
                                    eventReasons[0].HasElements || string.IsNullOrWhiteSpace(eventReasons[0].Value)) continue;
                                // An explicit detail status may describe history even when it
                                // equals the current status; require event-specific evidence.
                                if (eventStatuses.Length == 1 && eventStatuses[0].Value != statuses[0].Value) continue;
                                if (eventStatuses.Length == 1 && (!anomalyPositionsBound ||
                                    !boundAnomalies!.TryGetValue((referenceIndex + 1, eventIndex + 1), out var currentEvent) ||
                                    currentEvent.ReasonCode != eventReasons[0].Value || currentEvent.PublicPlatformEventStatus != eventStatuses[0].Value ||
                                    currentEvent.IsCurrentPublicPlatformEvent != true))
                                {
                                    if (unavailableLists.Add("public-rejection-current-event") && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "information", "The explicitly coded public-platform event is not authenticated as current.", "FR-PPF-G7-19"));
                                    continue;
                                }
                                if (!anomalyPositionsBound || !boundAnomalies!.TryGetValue((referenceIndex + 1, eventIndex + 1), out var publicEvent) ||
                                    publicEvent.ReasonCode != eventReasons[0].Value || publicEvent.PublicPlatformEventStatus != statuses[0].Value ||
                                    // Event evidence must not contradict the current sender or event binding.
                                    publicEvent.IsPublicPlatformEventEmitter == false || publicEvent.IsCurrentPublicPlatformEvent == false ||
                                    ConflictingPublicObjectType(publicEvent) ||
                                    publicEvent.IsPublicPlatformFunctionalRejection != true || publicEvent.PublicPlatformFlow is not int currentFlow ||
                                    !PublicRejectionReasons.TryGetValue(currentFlow, out var selection))
                                {
                                    if (unavailableLists.Add("public-rejection-context") && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "information", "Authenticated public-platform rejection flow context is unavailable.", "FR-PPF-G7-19"));
                                }
                                else if (!selection.Contains(eventReasons[0].Value) && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The public platform does not list this rejection reason for the authenticated flow.", "FR-PPF-G7-19"));
                                else if (selection.Contains(eventReasons[0].Value) && acknowledgements.Length == 1 && references.Length == 1 && details.Length == 1)
                                    ambiguousPublicRejectionReason = true;
                            }
                        }
                        // A historical detail has its own emitter; do not infer
                        // it from the sender of the current lifecycle message.
                        if (statuses.Length == 1 && !statuses[0].HasElements && !string.IsNullOrWhiteSpace(statuses[0].Value))
                            for (var eventIndex = 0; eventIndex < details.Length; eventIndex++)
                            {
                                var eventStatuses = details[eventIndex].Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                                var eventReasons = details[eventIndex].Elements(Ram + "ReasonCode").Take(2).ToArray();
                                if (eventStatuses.Length != 1 || eventStatuses[0].HasElements || string.IsNullOrWhiteSpace(eventStatuses[0].Value) ||
                                    eventReasons.Length != 1 || eventReasons[0].HasElements ||
                                    string.IsNullOrWhiteSpace(eventReasons[0].Value)) continue;
                                // An equal status may be a repeated earlier event;
                                // the caller must distinguish it from the current one.
                                if (eventStatuses[0].Value == statuses[0].Value && anomalyPositionsBound &&
                                    boundAnomalies!.TryGetValue((referenceIndex + 1, eventIndex + 1), out var currentFact) &&
                                    currentFact.ReasonCode == eventReasons[0].Value && currentFact.PublicPlatformEventStatus == eventStatuses[0].Value &&
                                    currentFact.IsCurrentPublicPlatformEvent == true) continue;
                                if (!anomalyPositionsBound || !boundAnomalies!.TryGetValue((referenceIndex + 1, eventIndex + 1), out var publicEvent) ||
                                    publicEvent.ReasonCode != eventReasons[0].Value || publicEvent.PublicPlatformEventStatus != eventStatuses[0].Value ||
                                    publicEvent.IsPublicPlatformEventEmitter != true || publicEvent.IsPublicPlatformFunctionalRejection != true ||
                                    ConflictingPublicObjectType(publicEvent) ||
                                    (eventStatuses[0].Value == statuses[0].Value && publicEvent.IsCurrentPublicPlatformEvent != false) ||
                                    (eventStatuses[0].Value != statuses[0].Value && publicEvent.IsCurrentPublicPlatformEvent == true) ||
                                    publicEvent.PublicPlatformFlow is not int historicalFlow || !PublicRejectionReasons.TryGetValue(historicalFlow, out var selection))
                                {
                                    if (unavailableLists.Add("historical-public-rejection-context") && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "information", "Authenticated historical public-platform rejection context is unavailable.", "FR-PPF-G7-19"));
                                }
                                else if (!selection.Contains(eventReasons[0].Value) && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The public platform does not list this historical rejection reason for the authenticated flow.", "FR-PPF-G7-19"));
                                else if (selection.Contains(eventReasons[0].Value) && acknowledgements.Length == 1 && references.Length == 1 && details.Length == 1)
                                    ambiguousPublicRejectionReason = true;
                            }
                        // External policies are specific to an authenticated event;
                        // a message sender cannot stand in for a historical sender.
                        for (var policyDetailIndex = 0; policyDetailIndex < details.Length; policyDetailIndex++)
                        {
                            var policyDetail = details[policyDetailIndex];
                            var policyReasons = policyDetail.Elements(Ram + "ReasonCode").Take(2).ToArray();
                            if (policyReasons.Length != 1 || policyReasons[0].HasElements || string.IsNullOrWhiteSpace(policyReasons[0].Value)) continue;
                            var policyStatuses = policyDetail.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                            var policyStatus = policyStatuses.Length == 1 && !policyStatuses[0].HasElements ? policyStatuses[0].Value :
                                policyStatuses.Length == 0 && statuses.Length == 1 && !statuses[0].HasElements ? statuses[0].Value : null;
                            FrenchCdar14AnomalyFact? policy = null;
                            if (anomalyPositionsBound) boundAnomalies!.TryGetValue((referenceIndex + 1, policyDetailIndex + 1), out policy);
                            var allowed = policy?.PolicyAllowedReasonCodes is { Count: <= 10000 } codes ? codes.ToArray() : null;
                            if (string.IsNullOrWhiteSpace(policyStatus) || policy is null || policy.PolicyEventStatus != policyStatus || policy.ReasonCode != policyReasons[0].Value ||
                                policy.ReasonPolicyComplete != true || string.IsNullOrWhiteSpace(policy.ReasonPolicyId) || policy.ReasonPolicyId.Length > 256 ||
                                string.IsNullOrWhiteSpace(policy.PolicySenderId) || policy.PolicySenderId.Length > 256 ||
                                string.IsNullOrWhiteSpace(policy.PolicyRecipientId) || policy.PolicyRecipientId.Length > 256 ||
                                allowed is null || allowed.Length > 10000 || allowed.Any(c => string.IsNullOrWhiteSpace(c) || c.Length > 128) ||
                                allowed.Distinct(StringComparer.Ordinal).Count() != allowed.Length)
                            {
                                if (unavailableLists.Add("external-reason-policy") && issues.Count < 999)
                                    issues.Add(new Issue("cdar-sender-policy", "information", "A complete authenticated event-specific reason policy is unavailable.", "CDAR-SENDER-REASON-POLICY"));
                            }
                            else if (!allowed.Contains(policyReasons[0].Value, StringComparer.Ordinal) && issues.Count < 999)
                                issues.Add(new Issue("cdar-sender-policy", "error", "The reason is excluded by the caller-authenticated event policy: " + policy.ReasonPolicyId, "CDAR-SENDER-REASON-POLICY"));
                        }
                        if (invoiceProfile && statuses.Length == 1 && !statuses[0].HasElements && statuses[0].Value == "501")
                        {
                            var objectTypes = reference.Elements(Ram + "TypeCode").Take(2).ToArray();
                            if (objectTypes.Length == 1 && !objectTypes[0].HasElements && InvoiceTypes.Contains(objectTypes[0].Value))
                                for (var detailIndex = 0; detailIndex < details.Length; detailIndex++)
                                {
                                    var eventStatuses = details[detailIndex].Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                                    var reasons = details[detailIndex].Elements(Ram + "ReasonCode").Take(2).ToArray();
                                    if (reasons.Length != 1 || reasons[0].HasElements || eventStatuses.Length > 1 ||
                                        eventStatuses.Any(s => s.HasElements) || (eventStatuses.Length == 1 && eventStatuses[0].Value != "501")) continue;
                                    var reason = reasons[0].Value;
                                    FrenchCdar14AnomalyFact? flowFact = null;
                                    if (anomalyPositionsBound && boundAnomalies!.TryGetValue((referenceIndex + 1, detailIndex + 1), out var suppliedFlowFact) &&
                                        suppliedFlowFact.ReasonCode == reason) flowFact = suppliedFlowFact;
                                    // An explicit historical event or a different authenticated
                                    // recipient cannot inherit the current platform context.
                                    var conflictingPlatformContext = publicProfile && (flowFact?.IsPublicPlatformFlowRecipient == false ||
                                        flowFact?.IsCurrentPublicPlatformEvent == false);
                                    // An explicit 501 detail can be an earlier event even
                                    // when the reference currently also has status 501.
                                    var uncertainPlatformContext = publicProfile && eventStatuses.Length == 1 &&
                                        flowFact?.IsCurrentPublicPlatformEvent != true && flowFact?.IsPublicPlatformFlowRecipient != true;
                                    if (conflictingPlatformContext && unavailableLists.Add("public-flow-context-conflict") && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "information", "The unreadable-flow recipient or current-event context is conflicting.", "FR-PPF-G7-18"));
                                    if (uncertainPlatformContext && unavailableLists.Add("public-flow-context-unknown") && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "information", "The explicit unreadable-flow event recipient is not established.", "FR-PPF-G7-18"));
                                    if (publicProfile && !conflictingPlatformContext && !uncertainPlatformContext && !string.IsNullOrWhiteSpace(reason) && !PublicFlowReasons.Contains(reason) && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "error", "The public platform does not list this unreadable-flow reason.", "FR-PPF-G7-18"));
                                    if (flowFact?.IsFileLevelUnreceivable is bool isFileLevel)
                                    {
                                        if (isFileLevel) ReasonValue("status501", reason);
                                        else if (publicProfile && !conflictingPlatformContext && !uncertainPlatformContext && !string.IsNullOrWhiteSpace(reason) && !PublicFlowLevelReasons.Contains(reason) && issues.Count < 999)
                                            issues.Add(new Issue("france-cdar-1.4", "error", "This reason is not listed for a public-platform flow-level rejection.", "FR-PPF-G7-18"));
                                    }
                                    else if (reasonLists is not null && unavailableLists.Add("reason:501") && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "information", "Status 501 file-reason selection requires authenticated file-level context.", "BR-FR-CDV-CL-09"));
                                }
                        }
                        if (invoiceProfile && statuses.Length == 1 && !statuses[0].HasElements)
                        {
                            var objectTypes = reference.Elements(Ram + "TypeCode").Take(2).ToArray();
                            if (objectTypes.Length == 1 && !objectTypes[0].HasElements && InvoiceTypes.Contains(objectTypes[0].Value))
                                for (var detailIndex = 0; detailIndex < details.Length; detailIndex++)
                                {
                                    var eventStatuses = details[detailIndex].Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                                    var reasons = details[detailIndex].Elements(Ram + "ReasonCode").Take(2).ToArray();
                                    if (eventStatuses.Length != 1 || eventStatuses[0].HasElements || eventStatuses[0].Value != "501" ||
                                        reasons.Length != 1 || reasons[0].HasElements || string.IsNullOrWhiteSpace(reasons[0].Value)) continue;
                                    // An equal status can also be a repeated earlier event,
                                    // but only independently authenticated history establishes it.
                                    if (statuses[0].Value == "501" && (!anomalyPositionsBound ||
                                        !boundAnomalies!.TryGetValue((referenceIndex + 1, detailIndex + 1), out var repeatedFlow) ||
                                        repeatedFlow.ReasonCode != reasons[0].Value || repeatedFlow.IsCurrentPublicPlatformEvent != false)) continue;
                                    // The current message recipient does not establish a historical flow recipient.
                                    if (!anomalyPositionsBound || !boundAnomalies!.TryGetValue((referenceIndex + 1, detailIndex + 1), out var flowFact) ||
                                        flowFact.ReasonCode != reasons[0].Value || flowFact.IsPublicPlatformFlowRecipient != true ||
                                        // A detail with another status cannot be the current event.
                                        flowFact.IsCurrentPublicPlatformEvent == true)
                                    {
                                        if (unavailableLists.Add("historical-flow-recipient") && issues.Count < 999)
                                            issues.Add(new Issue("france-cdar-1.4", "information", "The historical unreadable flow context is unavailable or conflicting.", "FR-PPF-G7-18"));
                                        continue;
                                    }
                                    var reason = reasons[0].Value;
                                    if (!PublicFlowReasons.Contains(reason) && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "error", "The public platform does not list this historical unreadable-flow reason.", "FR-PPF-G7-18"));
                                    if (flowFact.IsFileLevelUnreceivable == true && statuses[0].Value != "501") ReasonValue("status501", reason);
                                    else if (flowFact.IsFileLevelUnreceivable == false && !PublicFlowLevelReasons.Contains(reason) && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "error", "This reason is not listed for a historical public-platform flow-level rejection.", "FR-PPF-G7-18"));
                                    else if (flowFact.IsFileLevelUnreceivable is null && unavailableLists.Add("historical-flow-level") && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "information", "The historical unreadable flow or file level is not authenticated.", "FR-PPF-G7-18"));
                                    if (PublicEnvelopeReasons.Contains(reason) && acknowledgements.Length == 1 && references.Length == 1 && details.Length == 1)
                                        ambiguousPublicFlowReason = true;
                                }
                        }
                        if (invoiceProfile && details.SelectMany(d => d.Elements(Ram + "ReasonCode"))
                            .Any(r => !r.HasElements && ReasonsRequiringNotes.Contains(r.Value)))
                        {
                            // A note on another detail may explain the same event;
                            // only establish absence across the entire reference.
                            RequiredValue(details.SelectMany(d => d.Elements(Ram + "IncludedNote")).Elements(Ram + "Content"),
                                "BR-FR-CDV-CL-09", "This lifecycle reason requires an explanatory note.");
                        }
                        if (invoiceProfile)
                        {
                            void CheckStatus(IEnumerable<XElement> candidates)
                            {
                                var values = candidates.Take(2).ToArray();
                                if (values.Length == 1 && !values[0].HasElements &&
                                    !InvoiceStatuses.Contains(values[0].Value) && !OtherPackageStatuses.Contains(values[0].Value) && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The lifecycle status is not in the pinned 1.4 package list.", "BR-FR-CDV-CL-06"));
                            }
                            CheckStatus(statuses);
                            foreach (var detail in details) CheckStatus(detail.Elements(Ram + "ProcessConditionCode"));
                        }
                        foreach (var detail in details)
                        {
                            RequiredValue(detail.Elements(Ram + "SequenceNumeric"), "BR-FR-CDV-16", "Each status detail requires a sequence number.");
                            var detailStatus = detail.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                            var applicableStatus = detailStatus.Length == 0 && statuses.Length == 1 && !statuses[0].HasElements ? statuses[0].Value :
                                detailStatus.Length == 1 && !detailStatus[0].HasElements ? detailStatus[0].Value : null;
                            if (invoiceProfile && applicableStatus is not null && applicableStatus != "200" &&
                                (InvoiceStatuses.Contains(applicableStatus) || OtherPackageStatuses.Contains(applicableStatus)) &&
                                detail.Elements(Ram + "ReasonCode").Any(r => !r.HasElements && r.Value == "NON_TRANSMISE") && issues.Count < 999)
                                issues.Add(new Issue("france-cdar-1.4", "error", "NON_TRANSMISE is permitted only with deposited status 200.", "BR-FR-CDV-CL-09"));
                            var actions = detail.Elements(Ram + "RequestedActionCode").Take(2).ToArray();
                            if (invoiceProfile && actions.Length == 1 && !actions[0].HasElements &&
                                !RequestedActions.Contains(actions[0].Value) && issues.Count < 999)
                                issues.Add(new Issue("france-cdar-1.4", "error", "The lifecycle requested action is not in the 1.4 list.", "BR-FR-CDV-CL-10"));
                        }
                        if (statuses.Length == 1 && !statuses[0].HasElements && statuses[0].Value == "212")
                        {
                            var characteristics = details.SelectMany(d => d.Elements(Ram + "SpecifiedDocumentCharacteristic")).ToArray();
                            var typesByCharacteristic = characteristics.Select(c => c.Elements(Ram + "TypeCode").Take(2).ToArray()).ToArray();
                            var ambiguousType = typesByCharacteristic.Any(t => t.Length > 1 || t.Any(v => v.HasElements));
                            var men = characteristics.Where((_, i) => typesByCharacteristic[i].Length == 1 &&
                                !typesByCharacteristic[i][0].HasElements && typesByCharacteristic[i][0].Value == "MEN").ToArray();
                            if (men.Length == 0 && !ambiguousType && issues.Count < 999)
                                issues.Add(new Issue("france-cdar-1.4", "error", "A collected-payment status requires a MEN characteristic.", "BR-FR-CDV-14"));
                            foreach (var item in men)
                            {
                                RequiredValue(item.Elements(Ram + "ValueAmount"), "BR-FR-CDV-14", "A MEN characteristic requires an amount.");
                                RequiredValue(item.Elements(Ram + "ValuePercent"), "BR-FR-CDV-14", "A MEN characteristic requires a VAT rate.");
                            }
                        }
                        var referenceRequiresReason = statuses.Length == 1 && !statuses[0].HasElements && ReasonRequiredStatuses.Contains(statuses[0].Value);
                        var detailRequiresReason = details.Any(d =>
                        {
                            var detailStatuses = d.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                            return detailStatuses.Length == 1 && !detailStatuses[0].HasElements && ReasonRequiredStatuses.Contains(detailStatuses[0].Value);
                        });
                        // G7.08 extends the invoice-focused CDV-15 list to
                        // rejection of other business-object types by the PPF.
                        var messageDocuments = root.Elements(Rsm + "ExchangedDocument").Take(2).ToArray();
                        bool IsIdentifiedPublicPlatform(XElement party)
                        {
                            var roles = party.Elements(Ram + "RoleCode").Take(2).ToArray();
                            var ids = party.Elements(Ram + "GlobalID").Take(2).ToArray();
                            return roles.Length == 1 && !roles[0].HasElements && roles[0].Value == "DFH" &&
                                ids.Length == 1 && !ids[0].HasElements && (string?)ids[0].Attribute("schemeID") == "0238" && ids[0].Value == "0000";
                        }
                        var messageParties = messageDocuments.Elements().Where(p => p.Name == Ram + "SenderTradeParty" || p.Name == Ram + "RecipientTradeParty").ToArray();
                        var publicContext = messageDocuments.Length == 1 && messageParties.Any(IsIdentifiedPublicPlatform);
                        var businessProfiles = reference.Elements(Ram + "ReferenceTypeCode").Take(2).ToArray();
                        var businessTypes = reference.Elements(Ram + "TypeCode").Take(2).ToArray();
                        if (publicContext && !invoiceProfile && businessTypes.Length <= 1 && !businessTypes.Any(t => t.HasElements))
                        {
                            // G7.15 includes four non-invoice object types and
                            // the invoice types from G1.01. BR-FR-04 additionally
                            // includes 262, so retain that source conflict.
                            if ((businessTypes.Length == 0 || string.IsNullOrWhiteSpace(businessTypes[0].Value)) && issues.Count < 999)
                                issues.Add(new Issue("france-cdar-1.4", "error", "A public-platform reference requires an object type.", "AFNOR-1.4-CARDINALITY-MDT-91"));
                            else if (businessTypes.Length == 1 && businessTypes[0].Value == "262" && unavailableLists.Add("public-invoice-type-262-conflict") && issues.Count < 999)
                                issues.Add(new Issue("france-cdar-1.4", "information", "G1.01 omits invoice type 262 while BR-FR-04 includes it.", "FR-PPF-G7-15"));
                            else if (businessTypes.Length == 1 && !InvoiceTypes.Contains(businessTypes[0].Value) &&
                                businessTypes[0].Value is not ("303" or "304" or "305" or "306") && issues.Count < 999)
                                issues.Add(new Issue("france-cdar-1.4", "error", "The public-platform reference object type is not listed by G7.15 or the invoice rule.", "FR-PPF-G7-15"));
                        }
                        var messageSenders = messageDocuments.Elements(Ram + "SenderTradeParty").Take(2).ToArray();
                        if (messageDocuments.Length == 1 && acknowledgements.Length == 1 && references.Length == 1 &&
                            messageSenders.Length == 1 && IsIdentifiedPublicPlatform(messageSenders[0]) &&
                            businessProfiles.Length == 1 && !businessProfiles[0].HasElements && businessProfiles[0].Value == "urn.cpro.gouv.fr:1p0:CDV:flux" &&
                            businessTypes.Length == 1 && !businessTypes[0].HasElements && businessTypes[0].Value == "303" &&
                            statuses.Length == 1 && !statuses[0].HasElements && !string.IsNullOrWhiteSpace(statuses[0].Value))
                        {
                            // For a flow status issued by the PPF, G7.32 says
                            // the message recipient's identifier and role are not populated.
                            foreach (var recipient in messageDocuments[0].Elements(Ram + "RecipientTradeParty"))
                            {
                                var recipientRoles = recipient.Elements(Ram + "RoleCode").Take(2).ToArray();
                                var recipientIds = recipient.Elements(Ram + "GlobalID").ToArray();
                                if (recipientRoles.Length > 1 || recipientRoles.Any(role => role.HasElements) || recipientIds.Any(id => id.HasElements)) continue;
                                if ((recipientRoles.Any(role => !string.IsNullOrWhiteSpace(role.Value)) || recipientIds.Any(id =>
                                    !string.IsNullOrWhiteSpace(id.Value) || !string.IsNullOrWhiteSpace((string?)id.Attribute("schemeID")))) && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The public platform does not populate recipient identifiers or roles on flow statuses.", "FR-PPF-G7-32"));
                            }
                        }
                        if (publicContext && businessTypes.Length == 1 && !businessTypes[0].HasElements &&
                            statuses.Length == 1 && !statuses[0].HasElements && !string.IsNullOrWhiteSpace(statuses[0].Value))
                        {
                            // 304 covers F1 as well as reporting flows 8/9/10;
                            // the object type alone cannot distinguish their profiles.
                            string? expectedProfile = businessTypes[0].Value switch
                            {
                                "303" => "urn.cpro.gouv.fr:1p0:CDV:flux",
                                "305" when statuses[0].Value != "501" => "urn.cpro.gouv.fr:1p0:CDV:messageCDV",
                                "306" when statuses[0].Value != "501" => "urn.cpro.gouv.fr:1p0:CDV:annuaire",
                                _ => null
                            };
                            if (businessTypes[0].Value == "304" && statuses[0].Value != "501" && acknowledgements.Length == 1 &&
                                boundFlows is not null && boundFlows.Keys.All(k => k <= references.Length) &&
                                boundFlows.TryGetValue(referenceIndex + 1, out var profileFact))
                            {
                                var profileIds = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                                var expectedId = profileFact.IsMandatoryInvoiceData == true ? profileFact.SourceObjectIdentifier : profileFact.ReportingTransmissionId;
                                if (profileIds.Length == 1 && !profileIds[0].HasElements && !string.IsNullOrWhiteSpace(profileIds[0].Value) &&
                                    !string.IsNullOrWhiteSpace(expectedId) && profileIds[0].Value == expectedId && profileFact.IsTransportFlow != true &&
                                    profileFact.IsInvoiceLifecycleMessage != true &&
                                    !(profileFact.IsMandatoryInvoiceData == true && profileFact.IsReportingTransmission == true))
                                {
                                    if (profileFact.IsMandatoryInvoiceData == true && profileFact.ReportingFlowNumber is null)
                                        expectedProfile = "urn.cpro.gouv.fr:1p0:CDV:einvoicingF1";
                                    else if (profileFact.IsReportingTransmission == true && profileFact.ReportingFlowNumber == 10)
                                        expectedProfile = "urn.cpro.gouv.fr:1p0:CDV:ereportingF10";
                                }
                            }
                            if (expectedProfile is not null && businessProfiles.Length <= 1 && !businessProfiles.Any(p => p.HasElements) &&
                                (businessProfiles.Length == 0 || businessProfiles[0].Value != expectedProfile) && issues.Count < 999)
                                issues.Add(new Issue("france-cdar-1.4", "error", "The public-platform reference profile does not match the identified object.", "FR-PPF-G7-14"));
                            else if (expectedProfile is null && unavailableLists.Add("public-reference-profile-context") && issues.Count < 999)
                                issues.Add(new Issue("france-cdar-1.4", "information", "The public-platform reference profile cannot be determined from the object context.", "FR-PPF-G7-14"));
                        }
                        var businessSubject = businessProfiles.Length == 1 && !businessProfiles[0].HasElements &&
                            businessTypes.Length == 1 && !businessTypes[0].HasElements && ((businessProfiles[0].Value, businessTypes[0].Value) switch
                            {
                                ("urn.cpro.gouv.fr:1p0:CDV:einvoicingF1", "304") => true,
                                ("urn.cpro.gouv.fr:1p0:CDV:ereportingF10", "304") => true,
                                ("urn.cpro.gouv.fr:1p0:CDV:messageCDV", "305") => true,
                                ("urn.cpro.gouv.fr:1p0:CDV:annuaire", "306") => true,
                                _ => false
                            });
                        if (!invoiceProfile && publicContext && businessSubject && acknowledgements.Length == 1 &&
                            boundFlows is not null && boundFlows.Keys.All(k => k <= references.Length) &&
                            boundFlows.TryGetValue(referenceIndex + 1, out var objectFact))
                        {
                            var objectIds = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                            var subjectCount = (objectFact.IsMandatoryInvoiceData == true ? 1 : 0) + (objectFact.IsReportingTransmission == true ? 1 : 0) +
                                (objectFact.IsInvoiceLifecycleMessage == true ? 1 : 0);
                            var expectedObjectId = objectFact.IsReportingTransmission == true ? objectFact.ReportingTransmissionId : objectFact.SourceObjectIdentifier;
                            var matchesSubject = (objectFact.IsMandatoryInvoiceData == true && businessProfiles[0].Value == "urn.cpro.gouv.fr:1p0:CDV:einvoicingF1") ||
                                (objectFact.IsReportingTransmission == true && objectFact.ReportingFlowNumber == 10 && businessProfiles[0].Value == "urn.cpro.gouv.fr:1p0:CDV:ereportingF10") ||
                                (objectFact.IsInvoiceLifecycleMessage == true && businessProfiles[0].Value == "urn.cpro.gouv.fr:1p0:CDV:messageCDV");
                            var possibleDefault = objectIds.Length == 1 && !objectIds[0].HasElements && objectIds[0].Value == "XXXXXXXXXXXXXXXXXXXX" &&
                                messageSenders.Length == 1 && IsIdentifiedPublicPlatform(messageSenders[0]);
                            bool? blockingAnomaly = null;
                            var defaultStatuses = details.Length == 1 ? details[0].Elements(Ram + "ProcessConditionCode").Take(2).ToArray() : Array.Empty<XElement>();
                            if (possibleDefault && anomalyPositionsBound && details.Length == 1 && statuses.Length == 1 && !statuses[0].HasElements &&
                                (defaultStatuses.Length == 0 || (defaultStatuses.Length == 1 && !defaultStatuses[0].HasElements && defaultStatuses[0].Value == statuses[0].Value)) &&
                                boundAnomalies!.TryGetValue((referenceIndex + 1, 1), out var defaultFact) && defaultFact.IsCurrentPublicPlatformEvent == true &&
                                defaultFact.PublicPlatformEventStatus == statuses[0].Value)
                                blockingAnomaly = defaultFact.IsPublicPlatformBlockingIdentityAnomaly;
                            // G7.23 compares the referenced object's identifier;
                            // sender or transport identifiers are not substitutes.
                            if (subjectCount != 1 || objectFact.IsTransportFlow == true || !matchesSubject ||
                                string.IsNullOrWhiteSpace(expectedObjectId) || statuses.Length != 1 || statuses[0].HasElements ||
                                string.IsNullOrWhiteSpace(statuses[0].Value) || statuses[0].Value == "501" ||
                                objectIds.Length > 1 || objectIds.Any(id => id.HasElements))
                            {
                                if (unavailableLists.Add("business-object-identity-context") && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "information", "The authenticated business-object identity context is unavailable or ambiguous.", "FR-PPF-G7-23"));
                            }
                            else if (possibleDefault && blockingAnomaly != false && unavailableLists.Add("business-object-default-identity") && issues.Count < 999)
                                issues.Add(new Issue("france-cdar-1.4", "information", "The PPF default identifier may apply under the blocking-anomaly rule.", "FR-PPF-G7-23"));
                            else if ((!possibleDefault || blockingAnomaly == false) && (objectIds.Length == 0 || objectIds[0].Value != expectedObjectId) && issues.Count < 999)
                                issues.Add(new Issue("france-cdar-1.4", "error", "The referenced identifier differs from the authenticated business object.", "FR-PPF-G7-23"));
                        }
                        var flowSubject = businessProfiles.Length == 1 && !businessProfiles[0].HasElements &&
                            businessProfiles[0].Value == "urn.cpro.gouv.fr:1p0:CDV:flux" && businessTypes.Length == 1 &&
                            !businessTypes[0].HasElements && businessTypes[0].Value == "303";
                        if (!invoiceProfile && publicContext && flowSubject && acknowledgements.Length == 1 && references.Length == 1 &&
                            statuses.Length == 1 && !statuses[0].HasElements && statuses[0].Value == "501")
                        {
                            var names = acknowledgement.Elements(Ram + "Name").Take(2).ToArray();
                            RequiredValue(names, "FR-PPF-G7-22", "An unreadable flow requires its flow file name in the acknowledgement.");
                            // The flow file name is distinct from an individual
                            // unreadable member and must be authenticated separately.
                            if (boundFlows is null || !boundFlows.TryGetValue(referenceIndex + 1, out var unreadableFlow) ||
                                boundFlows.Keys.Any(k => k > references.Length) || unreadableFlow.IsTransportFlow == false ||
                                unreadableFlow.IsReportingTransmission == true || unreadableFlow.IsMandatoryInvoiceData == true ||
                                unreadableFlow.IsInvoiceLifecycleMessage == true || string.IsNullOrWhiteSpace(unreadableFlow.FlowFileName) ||
                                names.Length > 1 || names.Any(n => n.HasElements))
                            {
                                if (unavailableLists.Add("unreadable-flow-file-name") && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "information", "The unreadable flow file-name context is unavailable or ambiguous.", "FR-PPF-G7-22"));
                            }
                            else if (names.Length == 1 && !string.IsNullOrWhiteSpace(names[0].Value) && names[0].Value != unreadableFlow.FlowFileName && issues.Count < 999)
                                issues.Add(new Issue("france-cdar-1.4", "error", "The acknowledgement name differs from the authenticated flow file name.", "FR-PPF-G7-22"));
                        }
                        if (!invoiceProfile && publicContext && flowSubject && acknowledgements.Length == 1 && references.Length == 1 &&
                            messageDocuments[0].Elements(Ram + "RecipientTradeParty").Any(IsIdentifiedPublicPlatform) &&
                            statuses.Length == 1 && !statuses[0].HasElements && statuses[0].Value == "501")
                        {
                            for (var flowDetailIndex = 0; flowDetailIndex < details.Length; flowDetailIndex++)
                            {
                                var flowDetail = details[flowDetailIndex];
                                var eventStatuses = flowDetail.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                                var reasonCodes = flowDetail.Elements(Ram + "ReasonCode").Take(2).ToArray();
                                if (eventStatuses.Length > 1 || eventStatuses.Any(s => s.HasElements) ||
                                    (eventStatuses.Length == 1 && eventStatuses[0].Value != "501") || reasonCodes.Length != 1 ||
                                    reasonCodes[0].HasElements || string.IsNullOrWhiteSpace(reasonCodes[0].Value)) continue;
                                FrenchCdar14AnomalyFact? eventFact = null;
                                if (anomalyPositionsBound && boundAnomalies!.TryGetValue((referenceIndex + 1, flowDetailIndex + 1), out var candidateFlow) &&
                                    candidateFlow.ReasonCode == reasonCodes[0].Value) eventFact = candidateFlow;
                                // An explicit detail may be historical even when
                                // its status equals the current reference status.
                                if (eventFact?.IsPublicPlatformFlowRecipient == false ||
                                    (eventFact is { PublicPlatformEventStatus: not null } && eventFact.PublicPlatformEventStatus != "501") ||
                                    (eventStatuses.Length == 0 && eventFact?.IsCurrentPublicPlatformEvent == false) ||
                                    (eventStatuses.Length == 1 && eventFact?.IsCurrentPublicPlatformEvent != true && eventFact?.IsPublicPlatformFlowRecipient != true))
                                {
                                    if (unavailableLists.Add("transport-flow-reason-context") && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "information", "The unreadable-flow reason recipient or event context is unavailable.", "FR-PPF-G7-18"));
                                    continue;
                                }
                                var reason = reasonCodes[0].Value;
                                if (!PublicFlowReasons.Contains(reason) && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The public platform does not list this unreadable-flow reason.", "FR-PPF-G7-18"));
                                if (eventFact?.IsFileLevelUnreceivable == true) ReasonValue("status501", reason);
                                else if (eventFact?.IsFileLevelUnreceivable == false && !PublicFlowLevelReasons.Contains(reason) && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The reason is not listed for a public-platform flow-level rejection.", "FR-PPF-G7-18"));
                                else if (eventFact?.IsFileLevelUnreceivable is null && unavailableLists.Add("transport-flow-reason-level") && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "information", "The unreadable flow or file level is not authenticated.", "FR-PPF-G7-18"));
                                if (PublicEnvelopeReasons.Contains(reason) && unavailableLists.Add("transport-flow-reason-source-conflict") && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "information", "G7.18 lists this flow reason while the pinned file-oriented lists omit it; official findings remain in force.", "FR-PPF-G7-18"));
                            }
                        }
                        var blockingStatuses = details.Length == 1 ? details[0].Elements(Ram + "ProcessConditionCode").Take(2).ToArray() : Array.Empty<XElement>();
                        if (acknowledgements.Length == 1 && references.Length == 1 && details.Length == 1 && messageSenders.Length == 1 &&
                            IsIdentifiedPublicPlatform(messageSenders[0]) && statuses.Length == 1 && !statuses[0].HasElements &&
                            !string.IsNullOrWhiteSpace(statuses[0].Value) && statuses[0].Value != "501" &&
                            (blockingStatuses.Length == 0 || (blockingStatuses.Length == 1 && !blockingStatuses[0].HasElements && blockingStatuses[0].Value == statuses[0].Value)) && anomalyPositionsBound &&
                            boundAnomalies!.TryGetValue((referenceIndex + 1, 1), out var blockingFact) &&
                            blockingFact.IsPublicPlatformBlockingIdentityAnomaly == true && blockingFact.IsCurrentPublicPlatformEvent == true &&
                            blockingFact.PublicPlatformEventStatus == statuses[0].Value)
                        {
                            // G1.114 applies only when the PPF has identified a
                            // blocking anomaly in the referenced object's identity.
                            var objectIds = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                            var dateGroups = reference.Elements(Ram + "FormattedIssueDateTime").Take(2).ToArray();
                            var dateValues = dateGroups.Elements(Qdt + "DateTimeString").Take(2).ToArray();
                            var sellerIds = reference.Elements(Ram + "IssuerTradeParty").Elements(Ram + "GlobalID")
                                .Where(id => (string?)id.Attribute("schemeID") == "0002").Take(2).ToArray();
                            if (objectIds.Length > 1 || objectIds.Any(id => id.HasElements) || dateGroups.Length > 1 || dateValues.Length > 1 ||
                                dateValues.Any(date => date.HasElements) || sellerIds.Length > 1 || sellerIds.Any(id => id.HasElements))
                            {
                                if (unavailableLists.Add("blocking-identity-defaults") && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "information", "Blocking-anomaly default values are ambiguous.", "FR-PPF-G1-114"));
                            }
                            else
                            {
                                if ((objectIds.Length != 1 || objectIds[0].Value != "XXXXXXXXXXXXXXXXXXXX") && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The blocking-anomaly object identifier must use the 1.4 default.", "FR-PPF-G1-114"));
                                if ((dateGroups.Length != 1 || dateValues.Length != 1 || dateValues[0].Value != "19000101000000" ||
                                    (string?)dateValues[0].Attribute("format") != "204") && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The blocking-anomaly object timestamp must use the 1.4 default.", "FR-PPF-G1-114"));
                                if ((sellerIds.Length != 1 || sellerIds[0].Value != "000000000") && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The blocking-anomaly seller SIREN must use the 1.4 default.", "FR-PPF-G1-114"));
                            }
                            var explanation = details[0].Elements(Ram + "IncludedNote").Elements(Ram + "Content").Take(2).ToArray();
                            RequiredValue(explanation, "FR-PPF-G1-114", "A blocking identity anomaly requires an explanatory note.");
                            if (blockingFact.BlockingIdentityExplanationMatchesOriginalValues is not null)
                            {
                                if (explanation.Length != 1 || explanation[0].HasElements || string.IsNullOrWhiteSpace(blockingFact.BlockingIdentityExplanation) ||
                                    explanation[0].Value != blockingFact.BlockingIdentityExplanation)
                                {
                                    if (unavailableLists.Add("blocking-identity-note") && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "information", "Blocking-anomaly explanation evidence does not bind to one exact note.", "FR-PPF-G1-114"));
                                }
                                else if (blockingFact.BlockingIdentityExplanationMatchesOriginalValues == false && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The authenticated anomaly explanation does not identify the original invalid values.", "FR-PPF-G1-114"));
                            }
                        }
                        if (!invoiceProfile && publicContext && acknowledgements.Length == 1 && references.Length == 1 &&
                            statuses.Length == 1 && !statuses[0].HasElements && !string.IsNullOrWhiteSpace(statuses[0].Value) &&
                            (flowSubject || (businessSubject && statuses[0].Value != "501")))
                        {
                            // G7.49 prohibits CDAR attachments for the PPF,
                            // including on non-invoice business and flow subjects.
                            if (messageDocuments[0].Elements(Ram + "RecipientTradeParty").Any(IsIdentifiedPublicPlatform) &&
                                acknowledgement.Descendants(Ram + "AttachmentBinaryObject").Any() && issues.Count < 999)
                                issues.Add(new Issue("france-cdar-1.4", "error", "The public platform does not accept lifecycle attachments.", "FR-PPF-G7-49"));
                            // G7.06 concerns timestamps of the CDAR message;
                            // the referenced F10 transmission has its own date rules.
                            Timestamp(messageDocuments[0].Elements(Ram + "IssueDateTime"), "FR-PPF-G7-06");
                            Timestamp(acknowledgement.Elements(Ram + "IssueDateTime"), "FR-PPF-G7-06");
                            Timestamp(reference.Elements(Ram + "ReceiptDateTime"), "FR-PPF-G7-06");
                            foreach (var detail in details)
                                Timestamp(detail.Elements(Ram + "ReferenceDateTime"), "FR-PPF-G7-06");
                            void CheckMappedNameLength(IEnumerable<XElement> names, string field)
                            {
                                foreach (var name in names)
                                    if (!name.HasElements && name.Value.EnumerateRunes().Count() > 150 && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "error", "The mapped name exceeds 150 characters.", "AFNOR-1.4-MAXLEN-" + field));
                            }
                            // The 1.4 mapping specifies the same maximum for
                            // these message, acknowledgement and party names.
                            CheckMappedNameLength(messageDocuments[0].Elements(Ram + "Name"), "MDT-5");
                            CheckMappedNameLength(messageDocuments[0].Elements(Ram + "SenderTradeParty").Elements(Ram + "Name"), "MDT-20");
                            CheckMappedNameLength(messageDocuments[0].Elements(Ram + "IssuerTradeParty").Elements(Ram + "Name"), "MDT-39");
                            CheckMappedNameLength(messageDocuments[0].Elements(Ram + "RecipientTradeParty").Elements(Ram + "Name"), "MDT-58");
                            CheckMappedNameLength(acknowledgement.Elements(Ram + "Name"), "MDT-76");
                            CheckMappedNameLength(reference.Elements(Ram + "Name"), "MDT-94");
                            void CheckMappedTextLength(IEnumerable<XElement> values, string field, int maximum)
                            {
                                foreach (var value in values)
                                    if (!value.HasElements && value.Value.EnumerateRunes().Count() > maximum && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "error", "The mapped field exceeds its 1.4 character limit.", "AFNOR-1.4-MAXLEN-" + field));
                            }
                            // MDT-125 is marked ignored for the PPF; these
                            // mapped identifiers and note fields are not.
                            CheckMappedTextLength(messageDocuments[0].Elements(Ram + "ID"), "MDT-4", 50);
                            CheckMappedTextLength(acknowledgement.Elements(Ram + "ID"), "MDT-75", 50);
                            CheckMappedTextLength(reference.Elements(Ram + "IssuerAssignedID"), "MDT-87", 100);
                            CheckMappedTextLength(details.SelectMany(d => d.Elements(Ram + "IncludedNote")).Elements(Ram + "Content"), "MDT-126", 2000);
                            CheckMappedTextLength(details.SelectMany(d => d.Elements(Ram + "IncludedNote")).Elements(Ram + "SubjectCode"), "MDT-127", 200);
                            var mappedRoleParties = messageDocuments[0].Elements().Where(p => p.Name == Ram + "SenderTradeParty" ||
                                p.Name == Ram + "IssuerTradeParty" || p.Name == Ram + "RecipientTradeParty")
                                .Concat(reference.Elements().Where(p => p.Name == Ram + "IssuerTradeParty" || p.Name == Ram + "RecipientTradeParty"));
                            foreach (var roleParty in mappedRoleParties)
                            {
                                var mappedRoles = roleParty.Elements(Ram + "RoleCode").Take(2).ToArray();
                                if (mappedRoles.Length != 1 || mappedRoles[0].HasElements || string.IsNullOrWhiteSpace(mappedRoles[0].Value)) continue;
                                var role = mappedRoles[0].Value;
                                if (role == "BE")
                                {
                                    // Several 1.4 field descriptions list BE,
                                    // but the G7.01 list uses PE for payee.
                                    if (unavailableLists.Add("public-role-be-conflict") && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "information", "The 1.4 role field descriptions and G7.01 list differ for BE.", "FR-PPF-G7-01"));
                                }
                                else if (role != "DFH" && !ProcessingSenderRoles.Contains(role) && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The public-platform party role is not in the G7.01 list.", "FR-PPF-G7-01"));
                            }
                            if (messageSenders.Length == 1)
                            {
                                var sender = messageSenders[0];
                                var senderRoles = sender.Elements(Ram + "RoleCode").Take(2).ToArray();
                                if (senderRoles.Length <= 1 && !senderRoles.Any(role => role.HasElements) &&
                                    (senderRoles.Length == 0 || senderRoles[0].Value is not ("WK" or "DFH")) && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The public-platform lifecycle sender role must be WK or DFH.", "FR-PPF-G7-47"));
                                var senderPlatformIds = sender.Elements(Ram + "GlobalID").Where(id => (string?)id.Attribute("schemeID") == "0238").ToArray();
                                // A mixed identifier is left to schema validation;
                                // it cannot prove the required matricule absent.
                                if ((!senderPlatformIds.Any(id => id.HasElements || (id.Value.Length == 4 && id.Value.All(char.IsAsciiDigit))) ||
                                    senderPlatformIds.Any(id => !id.HasElements && (id.Value.Length != 4 || !id.Value.All(char.IsAsciiDigit)))) && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The public-platform sender identifier must use scheme 0238 and four digits.", "FR-PPF-G7-54"));
                            }
                            foreach (var party in messageDocuments[0].Elements().Where(p => p.Name == Ram + "SenderTradeParty" ||
                                p.Name == Ram + "IssuerTradeParty" || p.Name == Ram + "RecipientTradeParty"))
                            {
                                var partyRoles = party.Elements(Ram + "RoleCode").Take(2).ToArray();
                                // WK and DFH are expressly exempt. A missing or
                                // ambiguous role cannot establish the exception.
                                if (partyRoles.Length == 1 && !partyRoles[0].HasElements && !string.IsNullOrWhiteSpace(partyRoles[0].Value) &&
                                    partyRoles[0].Value is not ("WK" or "DFH"))
                                    RequiredValue(party.Elements(Ram + "Name"), "FR-PPF-G7-46", "A non-platform party requires a name in a public-platform message.");
                            }
                        }
                        if (publicContext && businessSubject && statuses.Length == 1 && !statuses[0].HasElements &&
                            !string.IsNullOrWhiteSpace(statuses[0].Value) && statuses[0].Value != "501")
                        {
                            bool HasBusinessStatus(string code) => statuses[0].Value == code || details.Any(d =>
                            {
                                var eventStatuses = d.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                                return eventStatuses.Length == 1 && !eventStatuses[0].HasElements && eventStatuses[0].Value == code;
                            });
                            if (!invoiceProfile && (HasBusinessStatus("210") || HasBusinessStatus("208")))
                            {
                                // Another detail may contain the relevant comment;
                                // only reject when no possible comment is present.
                                var comments = details.SelectMany(d => d.Elements(Ram + "IncludedNote")).Elements(Ram + "Content").ToArray();
                                if (HasBusinessStatus("210"))
                                    RequiredValue(comments, "FR-PPF-G7-25", "Business-object status 210 requires an explanatory comment.");
                                else if (!comments.Any(c => c.HasElements || !string.IsNullOrWhiteSpace(c.Value)) &&
                                    unavailableLists.Add("business-status-208-comment-conflict") && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "information", "G7.25 calls status 208 suspended, while the status list calls it partially approved.", "FR-PPF-G7-25"));
                            }
                            if (!invoiceProfile && acknowledgements.Length == 1 && references.Length == 1)
                            {
                                // G1.73 also applies to message and referenced
                                // parties on these non-invoice business objects.
                                PartyIdentifiers(messageDocuments[0].Elements().Where(p => p.Name == Ram + "IssuerTradeParty" || p.Name == Ram + "RecipientTradeParty"));
                                PartyIdentifiers(reference.Elements().Where(p => p.Name == Ram + "IssuerTradeParty" || p.Name == Ram + "RecipientTradeParty"));
                            }
                            // G7.30 covers the mapped measurement unit on
                            // non-invoice business-object status details too.
                            foreach (var measure in details.SelectMany(d => d.Elements(Ram + "SpecifiedDocumentCharacteristic"))
                                .SelectMany(c => c.Elements(Ram + "ValueMeasure")).Where(m => !m.HasElements))
                                CodeValue((string?)measure.Attribute("unitCode"), "unit", "FR-PPF-G7-30");
                            // G7.32 concerns the message recipient, not the
                            // recipient party of the referenced business object.
                            var recipients = messageDocuments[0].Elements(Ram + "RecipientTradeParty").ToArray();
                            if (recipients.Length == 0 && issues.Count < 999)
                                issues.Add(new Issue("france-cdar-1.4", "error", "A public-platform business-object message requires a recipient.", "FR-PPF-G7-32"));
                            foreach (var recipient in recipients)
                            {
                                RequiredValue(recipient.Elements(Ram + "RoleCode"), "FR-PPF-G7-32", "Each public-platform business-object recipient requires a role.");
                                var recipientIds = recipient.Elements(Ram + "GlobalID");
                                if (!recipientIds.Any(id => id.HasElements || (!string.IsNullOrWhiteSpace(id.Value) &&
                                    !string.IsNullOrWhiteSpace((string?)id.Attribute("schemeID")))) && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "Each public-platform business-object recipient requires a qualified identifier.", "FR-PPF-G7-32"));
                            }
                            foreach (var characteristic in details.SelectMany(d => d.Elements(Ram + "SpecifiedDocumentCharacteristic")))
                            {
                                var amounts = characteristic.Elements(Ram + "ValueAmount").Take(2).ToArray();
                                var rates = characteristic.Elements(Ram + "ValuePercent").Take(2).ToArray();
                                var amountCodes = characteristic.Elements(Ram + "TypeCode").Take(2).ToArray();
                                if (rates.Length == 1 && !rates[0].HasElements && !ValidPublicVatRate(rates[0].Value) && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The public-platform VAT rate is not permitted.", "FR-PPF-G1-24"));
                                if (amounts.Length == 1 && !amounts[0].HasElements && !string.IsNullOrWhiteSpace(amounts[0].Value))
                                {
                                    if (rates.Length <= 1 && !rates.Any(r => r.HasElements) &&
                                        (rates.Length == 0 || string.IsNullOrWhiteSpace(rates[0].Value)) && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "error", "A public-platform amount requires an applicable VAT rate.", "FR-PPF-P1-18"));
                                    // MDT-207 also represents non-amount data;
                                    // only apply G7.12 to a populated amount.
                                    if (amountCodes.Length == 1 && !amountCodes[0].HasElements && !string.IsNullOrWhiteSpace(amountCodes[0].Value) &&
                                        !PublicAmountTypes.Contains(amountCodes[0].Value) && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "error", "The public-platform amount code is not permitted.", "FR-PPF-G7-12"));
                                }
                            }
                        }
                        var publicRejection = statuses.Length == 1 && !statuses[0].HasElements && PublicBusinessRejectionStatuses.Contains(statuses[0].Value) ||
                            details.Any(d =>
                            {
                                var eventStatuses = d.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                                return eventStatuses.Length == 1 && !eventStatuses[0].HasElements && PublicBusinessRejectionStatuses.Contains(eventStatuses[0].Value);
                            });
                        if (publicContext && publicRejection)
                            RequiredValue(details.SelectMany(d => d.Elements(Ram + "ReasonCode")), "FR-PPF-G7-08", "A public-platform business-object rejection requires a reason code.");
                        // A reason in another detail may describe the same event;
                        // only report absence when no detail has a possible value.
                        if (referenceRequiresReason || detailRequiresReason)
                            RequiredValue(details.SelectMany(d => d.Elements(Ram + "ReasonCode")), "BR-FR-CDV-15", "This lifecycle status requires a reason code.");
                        if (invoiceProfile && referenceRequiresReason && details.SelectMany(d => d.Elements(Ram + "ReasonCode")).Any() &&
                            details.All(d =>
                            {
                                var reasons = d.Elements(Ram + "ReasonCode").ToArray();
                                if (reasons.Length == 0) return true;
                                var detailStatuses = d.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                                // Only exclude reasons unambiguously assigned to a different status.
                                return reasons.All(r => !r.HasElements) && detailStatuses.Length == 1 && !detailStatuses[0].HasElements &&
                                    !string.IsNullOrWhiteSpace(detailStatuses[0].Value) && detailStatuses[0].Value != statuses[0].Value;
                            }) && issues.Count < 999)
                            issues.Add(new Issue("france-cdar-1.4", "error", "This lifecycle status requires a reason for the current status; the supplied reasons belong to other statuses.", "BR-FR-CDV-15"));
                        if (statuses.Length != 1 || statuses[0].HasElements || string.IsNullOrWhiteSpace(statuses[0].Value) || statuses[0].Value == "501") continue;
                        var referencedTypes = reference.Elements(Ram + "TypeCode").Take(2).ToArray();
                        if (invoiceProfile && referencedTypes.Length == 1 && !referencedTypes[0].HasElements && InvoiceTypes.Contains(referencedTypes[0].Value))
                        {
                            FrenchCdar14InvoiceFact? listFact = null;
                            var ids = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                            if (acknowledgements.Length == 1 && boundFacts is not null && boundFacts.Keys.All(k => k <= references.Length) &&
                                boundFacts.TryGetValue(referenceIndex + 1, out var candidate) && ids.Length == 1 && !ids[0].HasElements &&
                                !string.IsNullOrWhiteSpace(ids[0].Value) && !string.IsNullOrWhiteSpace(candidate.Identifier) && ids[0].Value == candidate.Identifier)
                                listFact = candidate;
                            for (var detailIndex = 0; detailIndex < details.Length; detailIndex++)
                            {
                                var detail = details[detailIndex];
                                var codes = detail.Elements(Ram + "ReasonCode").Take(2).ToArray();
                                var explicitStatuses = detail.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                                if (codes.Length != 1 || codes[0].HasElements || explicitStatuses.Length > 1 || explicitStatuses.Any(s => s.HasElements)) continue;
                                var eventStatus = explicitStatuses.Length == 0 ? statuses[0].Value : explicitStatuses[0].Value;
                                var reason = codes[0].Value;
                                string? list = eventStatus switch
                                {
                                    "200" => "status200", "206" => "status206", "207" => "status207",
                                    "208" => "status208", "221" => "status221", _ => null
                                };
                                if (eventStatus == "210" && listFact is { IsB2g: bool isB2g })
                                {
                                    // G7.39 conflicts with the table for these two codes;
                                    // do not reject while S6 applicability is unresolved.
                                    var routingReason = reason is "ROUTAGE_ERR" or "CODE_ROUTAGE_ERR";
                                    if (!publicProfile || !routingReason || (listFact.BillingFramework is { } framework && BillingFrameworks.Contains(framework) && framework != "S6"))
                                        list = isB2g ? "status210B2g" : "status210B2b";
                                }
                                else if (eventStatus == "213")
                                {
                                    bool? eventDirection = null;
                                    if (anomalyPositionsBound && boundAnomalies!.TryGetValue((referenceIndex + 1, detailIndex + 1), out var eventFact) && eventFact.ReasonCode == reason)
                                        eventDirection = eventFact.RejectedAtEmission;
                                    var currentDirection = explicitStatuses.Length == 0 ? listFact?.RejectedAtEmission : null;
                                    if (eventDirection is not null && currentDirection is not null && eventDirection != currentDirection)
                                        eventDirection = null;
                                    else eventDirection ??= currentDirection;
                                    list = eventDirection is true ? "status213Emission" : eventDirection is false ? "status213Reception" : null;
                                }
                                ReasonValue(list, reason);
                            }
                        }
                        if (invoiceProfile && anomalyPositionsBound && referencedTypes.Length == 1 && !referencedTypes[0].HasElements &&
                            InvoiceTypes.Contains(referencedTypes[0].Value))
                        {
                            for (var detailIndex = 0; detailIndex < details.Length; detailIndex++)
                            {
                                if (!boundAnomalies!.TryGetValue((referenceIndex + 1, detailIndex + 1), out var reasonFact) || string.IsNullOrWhiteSpace(reasonFact.ReasonCode)) continue;
                                var detail = details[detailIndex];
                                var reasons = detail.Elements(Ram + "ReasonCode").Take(2).ToArray();
                                var eventStatuses = detail.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                                if (reasons.Length != 1 || reasons[0].HasElements || reasons[0].Value != reasonFact.ReasonCode ||
                                    eventStatuses.Length > 1 || eventStatuses.Any(s => s.HasElements))
                                {
                                    if (issues.Count < 999) issues.Add(new Issue("france-cdar-1.4", "information", "The event facts do not bind to one reason and status.", "BR-FR-CDV-CL-09"));
                                    continue;
                                }
                                var eventStatus = eventStatuses.Length == 0 ? statuses[0].Value : eventStatuses[0].Value;
                                if (!InvoiceStatuses.Contains(eventStatus) && !OtherPackageStatuses.Contains(eventStatus))
                                {
                                    if (issues.Count < 999) issues.Add(new Issue("france-cdar-1.4", "information", "The event status is not established for the reason facts.", "BR-FR-CDV-CL-09"));
                                    continue;
                                }
                                var contradicted = reasons[0].Value switch
                                {
                                    "CMD_ERR" when eventStatus == "210" => reasonFact.OrderProvidedBeforeInvoicing == false,
                                    "REF_CT_ABSENT" => reasonFact.ReferenceIdentified == false || reasonFact.ReferenceContractuallyRequiredAndAbsent == false,
                                    "REF_ERR" => reasonFact.ReferenceIdentified == false || reasonFact.ReferenceIncorrect == false,
                                    "NON_TRANSMISE" when eventStatus == "200" && eventStatuses.Length == 1 => reasonFact.RecipientListedWithoutActivePlatform == false || reasonFact.TransmissionPrevented == false,
                                    "DEST_INC" when eventStatus == "213" => (eventStatuses.Length == 1 && reasonFact.RejectedAtEmission == false) || reasonFact.RecipientKnownInDirectory == true,
                                    "JUSTIF_ABS" when eventStatus == "208" => reasonFact.RequiredAttachmentsMissing == false,
                                    "ADR_ERR" => reasonFact.ElectronicAddressAbsentOrIncorrect == false,
                                    "SIRET_ERR" => reasonFact.RecipientSiretIncorrectOrRequiredAndMissing == false,
                                    "CODE_ROUTAGE_ERR" => reasonFact.RoutingCodeIncorrectOrRequiredAndMissing == false,
                                    "DOUBLON" => reasonFact.InvoiceHistoryComplete == true && reasonFact.DuplicateInvoiceExists == false,
                                    "DEST_ERR" => reasonFact.RecipientEntityIncorrect == false,
                                    "TRANSAC_INC" => reasonFact.InvoiceDoesNotMatchDelivery == false,
                                    "EMMET_INC" => reasonFact.IssuerUnknownToRecipient == false,
                                    "CONTRAT_TERM" => reasonFact.ContractEnded == false,
                                    "DOUBLE_FACT" => reasonFact.InvoiceHistoryComplete == true && reasonFact.DeliveryAlreadyInvoiced == false,
                                    "TX_TVA_ERR" => reasonFact.TaxRateIncorrect == false,
                                    "MONTANTTOTAL_ERR" => reasonFact.InvoiceTotalIncorrect == false,
                                    "CALCUL_ERR" => reasonFact.CalculationIncorrect == false,
                                    "PU_ERR" => reasonFact.UnitPriceIncorrect == false,
                                    "REM_ERR" => reasonFact.DiscountMissingOrIncorrect == false,
                                    "QTE_ERR" => reasonFact.QuantityIncorrect == false,
                                    "ART_ERR" => reasonFact.ProductIncorrect == false,
                                    "MODPAI_ERR" => reasonFact.PaymentTermsIncorrect == false,
                                    "QUALITE_ERR" => reasonFact.DeliveredItemDefective == false,
                                    "LIVR_INCOMP" => reasonFact.DeliveryIncompleteOrNonconforming == false ||
                                        (eventStatus == "210" && eventStatuses.Length == 1 && reasonFact.SenderIsB2gPlatform == false),
                                    "ROUTAGE_ERR" => reasonFact.RoutingInformationObsolete == false,
                                    var code when eventStatus == "210" && eventStatuses.Length == 1 && B2gOnlyRefusalReasons.Contains(code) =>
                                        reasonFact.SenderIsB2gPlatform == false,
                                    _ => false
                                };
                                if (contradicted && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The authenticated event facts contradict the lifecycle reason.", "BR-FR-CDV-CL-09"));
                            }
                        }
                        if (invoiceProfile && statuses[0].Value == "200" && acknowledgements.Length == 1 &&
                            referencedTypes.Length == 1 && !referencedTypes[0].HasElements && InvoiceTypes.Contains(referencedTypes[0].Value) &&
                            boundFacts is not null && boundFacts.Keys.All(k => k <= references.Length) &&
                            boundFacts.TryGetValue(referenceIndex + 1, out var transmissionFact))
                        {
                            var ids = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                            if (ids.Length == 1 && !ids[0].HasElements && !string.IsNullOrWhiteSpace(ids[0].Value) &&
                                !string.IsNullOrWhiteSpace(transmissionFact.Identifier) && ids[0].Value == transmissionFact.Identifier)
                                foreach (var detail in details)
                                {
                                    // An explicit detail status can describe an earlier event.
                                    if (detail.Elements(Ram + "ProcessConditionCode").Any()) continue;
                                    if (detail.Elements(Ram + "ReasonCode").Any(r => !r.HasElements && r.Value == "NON_TRANSMISE") &&
                                        (transmissionFact.RecipientListedWithoutActivePlatform == false || transmissionFact.TransmissionPrevented == false) && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "error", "The authenticated facts contradict the NON_TRANSMISE reason.", "BR-FR-CDV-CL-09"));
                                }
                        }
                        if (invoiceProfile && acknowledgements.Length == 1 && referencedTypes.Length == 1 && !referencedTypes[0].HasElements &&
                            InvoiceTypes.Contains(referencedTypes[0].Value) && boundFacts is not null &&
                            boundFacts.Keys.All(k => k <= references.Length) && boundFacts.TryGetValue(referenceIndex + 1, out var invoiceFact))
                        {
                            var ids = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                            if (ids.Length == 1 && !ids[0].HasElements && !string.IsNullOrWhiteSpace(ids[0].Value) &&
                                !string.IsNullOrWhiteSpace(invoiceFact.Identifier) && ids[0].Value == invoiceFact.Identifier)
                            {
                                if (statuses[0].Value != "210" && invoiceFact.IsB2g == false)
                                    foreach (var detail in details)
                                    {
                                        var historicalStatuses = detail.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                                        if (historicalStatuses.Length != 1 || historicalStatuses[0].HasElements || historicalStatuses[0].Value != "210") continue;
                                        foreach (var reason in detail.Elements(Ram + "ReasonCode"))
                                            if (!reason.HasElements && B2gOnlyRefusalReasons.Contains(reason.Value) && issues.Count < 999)
                                                issues.Add(new Issue("france-cdar-1.4", "error", "This refusal reason requires a B2G invoice.", "BR-FR-CDV-CL-09"));
                                    }
                                var sellerIds = reference.Elements(Ram + "IssuerTradeParty").Elements(Ram + "GlobalID").ToArray();
                                if (!string.IsNullOrWhiteSpace(invoiceFact.SellerLegalId) && sellerIds.Length > 0 && !sellerIds.Any(i => i.HasElements) &&
                                    !sellerIds.Any(i => i.Value == invoiceFact.SellerLegalId) && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "No referenced seller identifier matches the authenticated invoice legal identifier.", "BR-FR-CDV-13"));
                                if (!publicProfile && invoiceFact.IssueDate is DateOnly expectedDate)
                                {
                                    var dateGroups = reference.Elements(Ram + "FormattedIssueDateTime").Take(2).ToArray();
                                    var dates = dateGroups.Elements(Qdt + "DateTimeString").Take(2).ToArray();
                                    if (dateGroups.Length == 1 && dates.Length == 1 && !dates[0].HasElements)
                                    {
                                        DateOnly actualDate = default;
                                        var format = (string?)dates[0].Attribute("format");
                                        var valid = format == "102" && DateOnly.TryParseExact(dates[0].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out actualDate);
                                        if (format == "204" && DateTime.TryParseExact(dates[0].Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var timestamp))
                                        { actualDate = DateOnly.FromDateTime(timestamp); valid = true; }
                                        if (valid && actualDate != expectedDate && issues.Count < 999)
                                            issues.Add(new Issue("france-cdar-1.4", "error", "The reference date differs from the authenticated invoice.", "BR-FR-CDV-11"));
                                    }
                                }
                            }
                        }
                        if (invoiceProfile && statuses[0].Value == "213" && acknowledgements.Length == 1 &&
                            referencedTypes.Length == 1 && !referencedTypes[0].HasElements && InvoiceTypes.Contains(referencedTypes[0].Value) &&
                            boundFacts is not null && boundFacts.Keys.All(k => k <= references.Length) &&
                            boundFacts.TryGetValue(referenceIndex + 1, out var rejectionFact) && rejectionFact.RejectedAtEmission == false)
                        {
                            var ids = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                            if (ids.Length == 1 && !ids[0].HasElements && !string.IsNullOrWhiteSpace(ids[0].Value) &&
                                !string.IsNullOrWhiteSpace(rejectionFact.Identifier) && ids[0].Value == rejectionFact.Identifier)
                                for (var detailIndex = 0; detailIndex < details.Length; detailIndex++)
                                {
                                    var detail = details[detailIndex];
                                    // An explicit detail status may describe an earlier rejection.
                                    if (detail.Elements(Ram + "ProcessConditionCode").Any()) continue;
                                    foreach (var reason in detail.Elements(Ram + "ReasonCode"))
                                        if (!reason.HasElements && reason.Value == "DEST_INC" && issues.Count < 999)
                                        {
                                            if (anomalyPositionsBound && boundAnomalies!.TryGetValue((referenceIndex + 1, detailIndex + 1), out var eventFact) &&
                                                eventFact.ReasonCode == reason.Value && eventFact.RejectedAtEmission == true)
                                                issues.Add(new Issue("france-cdar-1.4", "information", "Authenticated rejection-direction facts conflict.", "BR-FR-CDV-CL-09"));
                                            else
                                                issues.Add(new Issue("france-cdar-1.4", "error", "This rejection reason is listed for emission, not reception.", "BR-FR-CDV-CL-09"));
                                        }
                                }
                        }
                        if (invoiceProfile && !publicProfile && statuses[0].Value == "210" && acknowledgements.Length == 1 &&
                            referencedTypes.Length == 1 && !referencedTypes[0].HasElements && InvoiceTypes.Contains(referencedTypes[0].Value) &&
                            boundFacts is not null && boundFacts.Keys.All(k => k <= references.Length) &&
                            boundFacts.TryGetValue(referenceIndex + 1, out var peerFact) && peerFact.IsB2g == false)
                        {
                            var ids = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                            if (ids.Length == 1 && !ids[0].HasElements && !string.IsNullOrWhiteSpace(ids[0].Value) &&
                                !string.IsNullOrWhiteSpace(peerFact.Identifier) && ids[0].Value == peerFact.Identifier)
                                foreach (var detail in details)
                                {
                                    var detailStatuses = detail.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                                    if (detailStatuses.Length != 0 && (detailStatuses.Length != 1 || detailStatuses[0].HasElements || detailStatuses[0].Value != "210")) continue;
                                    foreach (var reason in detail.Elements(Ram + "ReasonCode"))
                                        if (!reason.HasElements && B2gOnlyRefusalReasons.Contains(reason.Value) && issues.Count < 999)
                                            issues.Add(new Issue("france-cdar-1.4", "error", "This refusal reason requires a B2G invoice.", "BR-FR-CDV-CL-09"));
                                }
                        }
                        if (invoiceProfile && referencedTypes.Length == 1 && !referencedTypes[0].HasElements && InvoiceTypes.Contains(referencedTypes[0].Value))
                        {
                            foreach (var issuer in reference.Elements(Ram + "IssuerTradeParty"))
                            {
                                var roles = issuer.Elements(Ram + "RoleCode").Take(2).ToArray();
                                if (roles.Length == 1 && !roles[0].HasElements && !string.IsNullOrWhiteSpace(roles[0].Value) && roles[0].Value != "SE" && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The referenced invoice issuer role must be SE.", "BR-FR-CDV-CL-07"));
                            }
                            foreach (var recipient in reference.Elements(Ram + "RecipientTradeParty"))
                            {
                                var roles = recipient.Elements(Ram + "RoleCode").Take(2).ToArray();
                                if (roles.Length == 1 && !roles[0].HasElements && !string.IsNullOrWhiteSpace(roles[0].Value) &&
                                    roles[0].Value != "DFH" && !ProcessingSenderRoles.Contains(roles[0].Value) && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The referenced invoice recipient role is not in the 1.4 role list.", "BR-FR-CDV-CL-08"));
                            }
                        }
                        if (publicProfile)
                        {
                            var objectTypes = reference.Elements(Ram + "TypeCode").Take(2).ToArray();
                            if (objectTypes.Length == 1 && !objectTypes[0].HasElements && InvoiceTypes.Contains(objectTypes[0].Value))
                            {
                                if (anomalyPositionsBound)
                                    for (var detailIndex = 0; detailIndex < details.Length; detailIndex++)
                                        if (boundAnomalies!.TryGetValue((referenceIndex + 1, detailIndex + 1), out var anomaly))
                                        {
                                            var notes = details[detailIndex].Elements(Ram + "IncludedNote").ToArray();
                                            if (anomaly.IsFunctionalInvoiceAnomaly == true)
                                            {
                                                RequiredValue(notes.Elements(Ram + "ContentCode"), "FR-PPF-G7-29", "A functional invoice anomaly requires a rule code.");
                                                RequiredValue(notes.Elements(Ram + "SubjectCode"), "FR-PPF-G7-29", "A functional invoice anomaly requires the invalid data name.");
                                                RequiredValue(notes.Elements(Ram + "Content"), "FR-PPF-G7-29", "A functional invoice anomaly requires an error message.");
                                            }
                                            else if (anomaly.IsApplicationAnomaly == true)
                                                RequiredValue(notes.Elements(Ram + "SubjectCode"), "FR-PPF-G7-29", "An application anomaly requires the invalid file name.");
                                            // Bind semantic facts only when there is one
                                            // unambiguous note and one value for each field.
                                            if (notes.Length == 1)
                                            {
                                                bool Scalar(XName name)
                                                {
                                                    var values = notes[0].Elements(name).Take(2).ToArray();
                                                    return values.Length == 1 && !values[0].HasElements &&
                                                        !values[0].Attributes().Any(a => !a.IsNamespaceDeclaration) && !string.IsNullOrWhiteSpace(values[0].Value);
                                                }
                                                var hasSubject = Scalar(Ram + "SubjectCode");
                                                if (anomaly.IsFunctionalInvoiceAnomaly == true &&
                                                    ((anomaly.RuleCodeMatchesFailure == false && Scalar(Ram + "ContentCode")) ||
                                                     (anomaly.SubjectIdentifiesInvalidData == false && hasSubject) ||
                                                     (anomaly.ErrorMessageMatchesSubject == false && hasSubject && Scalar(Ram + "Content"))) && issues.Count < 999)
                                                    issues.Add(new Issue("france-cdar-1.4", "error", "The authenticated anomaly facts contradict the functional note.", "FR-PPF-G7-29"));
                                                else if (anomaly.IsApplicationAnomaly == true && anomaly.SubjectIdentifiesInvalidFile == false && hasSubject && issues.Count < 999)
                                                    issues.Add(new Issue("france-cdar-1.4", "error", "The authenticated anomaly facts contradict the application note.", "FR-PPF-G7-29"));
                                            }
                                        }
                                FrenchCdar14InvoiceFact? fact = null;
                                if (boundFacts is not null && acknowledgements.Length == 1 && boundFacts.Keys.All(k => k <= references.Length))
                                    boundFacts.TryGetValue(referenceIndex + 1, out fact);
                                var invoiceIds = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                                if (invoiceIds.Length == 1 && !invoiceIds[0].HasElements && !ValidInvoiceIdentifier(invoiceIds[0].Value) && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The public-platform invoice identifier has an invalid length or characters.", "FR-PPF-G1-05"));
                                var identifiable = !string.IsNullOrWhiteSpace(fact?.Identifier) && invoiceIds.Length == 1 && !invoiceIds[0].HasElements &&
                                    !string.IsNullOrWhiteSpace(invoiceIds[0].Value);
                                if (identifiable && invoiceIds[0].Value != fact!.Identifier && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The reference identifier differs from the authenticated invoice.", "FR-PPF-G7-23"));
                                // Other invoice facts are usable only when the
                                // evidence identifies this exact reference.
                                if (!identifiable || invoiceIds[0].Value != fact!.Identifier) fact = null;
                                if (statuses[0].Value == "212" && fact is not null)
                                {
                                    // Historical detail groups must not be assigned
                                    // to the current payment without event evidence.
                                    var currentDetails = details.Length == 1 ? details[0].Elements(Ram + "ProcessConditionCode").Take(2).ToArray() : Array.Empty<XElement>();
                                    var contradictoryEvent = anomalyPositionsBound && boundAnomalies!.TryGetValue((referenceIndex + 1, 1), out var collectionContext) &&
                                        (collectionContext.IsCurrentPublicPlatformEvent == false ||
                                         (collectionContext.PublicPlatformEventStatus is not null && collectionContext.PublicPlatformEventStatus != "212"));
                                    var currentEvent = details.Length == 1 && !contradictoryEvent && (currentDetails.Length == 0 ||
                                        (currentDetails.Length == 1 && !currentDetails[0].HasElements && currentDetails[0].Value == "212" &&
                                         anomalyPositionsBound && boundAnomalies!.TryGetValue((referenceIndex + 1, 1), out var currentCollection) &&
                                         currentCollection.PublicPlatformEventStatus == "212" && currentCollection.IsCurrentPublicPlatformEvent == true));
                                    var expected = fact.CollectedAllocationComplete == true && fact.CollectedAmountByVatRate is { Count: > 0 and <= 1000 }
                                        ? fact.CollectedAmountByVatRate.ToArray() : null;
                                    var characteristics = details.Length == 1 ? details[0].Elements(Ram + "SpecifiedDocumentCharacteristic").ToArray() : Array.Empty<XElement>();
                                    var typeGroups = characteristics.Select(c => c.Elements(Ram + "TypeCode").Take(2).ToArray()).ToArray();
                                    var unambiguous = currentEvent && expected is not null && expected.All(e => VatRates.Contains(e.Key)) &&
                                        typeGroups.All(t => t.Length == 1 && !t[0].HasElements && !string.IsNullOrWhiteSpace(t[0].Value));
                                    var actual = new Dictionary<decimal, decimal>();
                                    if (unambiguous)
                                    {
                                        try
                                        {
                                            for (var index = 0; index < characteristics.Length; index++)
                                            {
                                                if (typeGroups[index][0].Value != "MEN") continue;
                                                var amounts = characteristics[index].Elements(Ram + "ValueAmount").Take(2).ToArray();
                                                var rates = characteristics[index].Elements(Ram + "ValuePercent").Take(2).ToArray();
                                                if (amounts.Length != 1 || rates.Length != 1 || amounts[0].HasElements || rates[0].HasElements ||
                                                    !decimal.TryParse(amounts[0].Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) ||
                                                    !ValidPublicVatRate(rates[0].Value) || !decimal.TryParse(rates[0].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rate))
                                                { unambiguous = false; break; }
                                                actual.TryGetValue(rate, out var previousAmount);
                                                actual[rate] = checked(previousAmount + amount);
                                            }
                                        }
                                        catch (OverflowException) { unambiguous = false; }
                                    }
                                    if (!unambiguous || actual.Count == 0)
                                    {
                                        if (unavailableLists.Add("collection-allocation-context") && issues.Count < 999)
                                            issues.Add(new Issue("france-cdar-1.4", "information", "The current collection allocation or its authenticated context is unavailable or ambiguous.", "FR-PPF-G7-45"));
                                    }
                                    else if ((actual.Count != expected!.Length || expected.Any(e => !actual.TryGetValue(e.Key, out var amount) || amount != e.Value)) && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "error", "The collected amounts by VAT rate differ from the authenticated payment allocation.", "FR-PPF-G7-45"));
                                }
                                if (statuses[0].Value == "210")
                                {
                                    var senders = root.Elements(Rsm + "ExchangedDocument").Elements(Ram + "SenderTradeParty").Take(2).ToArray();
                                    var senderIds = senders.Elements(Ram + "GlobalID").Where(id => (string?)id.Attribute("schemeID") == "0238").Take(2).ToArray();
                                    var knownSender = senders.Length == 1 && senderIds.Length == 1 && !senderIds[0].HasElements &&
                                        senderIds[0].Value.Length == 4 && senderIds[0].Value.All(char.IsAsciiDigit);
                                    // G7.39 permits two routing reasons omitted by
                                    // the historical status-specific reason lists.
                                    if ((fact?.BillingFramework is not { } framework || !BillingFrameworks.Contains(framework) || framework == "S6") &&
                                        references.Length == 1 && details.Length == 1 && knownSender)
                                    {
                                        var detailStatuses = details[0].Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                                        var reasons = details[0].Elements(Ram + "ReasonCode").Take(2).ToArray();
                                        ambiguousS6Routing = (detailStatuses.Length == 0 || (detailStatuses.Length == 1 && !detailStatuses[0].HasElements && detailStatuses[0].Value == "210")) &&
                                            reasons.Length == 1 && !reasons[0].HasElements && (reasons[0].Value is "ROUTAGE_ERR" or "CODE_ROUTAGE_ERR");
                                    }
                                    foreach (var detail in details)
                                    {
                                        var detailStatuses = detail.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                                        var refusalDetail = detailStatuses.Length == 0 || (detailStatuses.Length == 1 && !detailStatuses[0].HasElements && detailStatuses[0].Value == "210");
                                        if (fact?.BillingFramework == "S6" && refusalDetail)
                                            foreach (var reason in detail.Elements(Ram + "ReasonCode"))
                                                if (!reason.HasElements && !string.IsNullOrWhiteSpace(reason.Value) &&
                                                    reason.Value is not ("DEST_ERR" or "ROUTAGE_ERR" or "CODE_ROUTAGE_ERR") && issues.Count < 999)
                                                    issues.Add(new Issue("france-cdar-1.4", "error", "This refusal reason is not permitted for an S6 invoice.", "FR-PPF-G7-39"));
                                        // An explicit detail status may describe an earlier event;
                                        // current sender facts cannot be assigned to that event.
                                        if (detailStatuses.Length != 0)
                                        {
                                            // The authenticated invoice classification still applies
                                            // to a refusal detail even if that event is historical.
                                            if (refusalDetail && fact?.IsB2g == false)
                                                foreach (var reason in detail.Elements(Ram + "ReasonCode"))
                                                    if (!reason.HasElements && B2gOnlyRefusalReasons.Contains(reason.Value) && issues.Count < 999)
                                                        issues.Add(new Issue("france-cdar-1.4", "error", "This refusal reason requires a B2G invoice.", "BR-FR-CDV-CL-09"));
                                            continue;
                                        }
                                        foreach (var reason in detail.Elements(Ram + "ReasonCode"))
                                        {
                                            if (reason.HasElements || !B2gOnlyRefusalReasons.Contains(reason.Value)) continue;
                                            if (fact?.IsB2g == false && issues.Count < 999)
                                                issues.Add(new Issue("france-cdar-1.4", "error", "This refusal reason requires a B2G invoice.", "BR-FR-CDV-CL-09"));
                                            if (knownSender && senderIds[0].Value != "9999" && issues.Count < 999)
                                                issues.Add(new Issue("france-cdar-1.4", "error", "This B2G refusal reason requires sender matricule 9999.", "BR-FR-CDV-CL-09"));
                                        }
                                    }
                                }
                                var recipientDocuments = root.Elements(Rsm + "ExchangedDocument").Take(2).ToArray();
                                if (recipientDocuments.Length == 1)
                                    foreach (var recipient in recipientDocuments[0].Elements(Ram + "RecipientTradeParty"))
                                    {
                                        RequiredValue(recipient.Elements(Ram + "RoleCode"), "FR-PPF-G7-32", "Each public-platform business-object recipient requires a role.");
                                        var ids = recipient.Elements(Ram + "GlobalID");
                                        // A mixed identifier is left to the XSD;
                                        // do not infer whether it can identify a party.
                                        if (!ids.Any(id => id.HasElements || (!string.IsNullOrWhiteSpace(id.Value) &&
                                            !string.IsNullOrWhiteSpace((string?)id.Attribute("schemeID")))) && issues.Count < 999)
                                            issues.Add(new Issue("france-cdar-1.4", "error", "Each public-platform business-object recipient requires a qualified identifier.", "FR-PPF-G7-32"));
                                    }
                                var sirens = reference.Elements(Ram + "IssuerTradeParty").Elements(Ram + "GlobalID")
                                    .Where(id => (string?)id.Attribute("schemeID") == "0002").Take(2).ToArray();
                                if ((sirens.Length != 1 || (!sirens[0].HasElements &&
                                    (sirens[0].Value.Length != 9 || !sirens[0].Value.All(char.IsAsciiDigit)))) && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "A public-platform invoice reference requires one nine-digit seller SIREN under scheme 0002.", "FR-PPF-G7-17"));
                                if (fact?.SellerSiren is { Length: 9 } expectedSiren && expectedSiren.All(char.IsAsciiDigit) && sirens.Length == 1 && !sirens[0].HasElements &&
                                    !string.IsNullOrWhiteSpace(sirens[0].Value) && sirens[0].Value != fact.SellerSiren && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The referenced seller SIREN differs from the authenticated invoice.", "BR-FR-CDV-13"));
                                // The 1.4 annex excludes MDT-2 from the four
                                // mandatory statuses sent to the public platform;
                                // the historical stylesheet merely limits length.
                                if (statuses[0].Value is "200" or "210" or "212" or "213")
                                {
                                    var processes = root.Elements(Rsm + "ExchangedDocumentContext")
                                        .Elements(Ram + "BusinessProcessSpecifiedDocumentContextParameter").Elements(Ram + "ID");
                                    if (processes.Any(p => !p.HasElements && !string.IsNullOrWhiteSpace(p.Value)) && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "error", "Business process identifiers are not transmitted for mandatory public-platform invoice statuses.", "BR-FR-CDV-CL-01"));
                                }
                                var dateGroups = reference.Elements(Ram + "FormattedIssueDateTime").Take(2).ToArray();
                                if (dateGroups.Length == 1)
                                {
                                    var dates = dateGroups[0].Elements(Qdt + "DateTimeString").Take(2).ToArray();
                                    if (dates.Length <= 1 && !dates.Any(d => d.HasElements))
                                    {
                                        var valid = dates.Length == 1 && ((string?)dates[0].Attribute("format") switch
                                        {
                                            "102" => DateOnly.TryParseExact(dates[0].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
                                            "204" => DateTime.TryParseExact(dates[0].Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
                                            _ => false
                                        });
                                        if (!valid && issues.Count < 999)
                                            issues.Add(new Issue("france-cdar-1.4", "error", "The invoice reference date requires a valid value and matching 102 or 204 format.", "FR-PPF-G7-31"));
                                        else if (valid && fact?.IssueDate is DateOnly expectedDate)
                                        {
                                            var actualDate = (string?)dates[0].Attribute("format") == "102"
                                                ? DateOnly.ParseExact(dates[0].Value, "yyyyMMdd", CultureInfo.InvariantCulture)
                                                : DateOnly.FromDateTime(DateTime.ParseExact(dates[0].Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture));
                                            if (actualDate != expectedDate && issues.Count < 999)
                                                issues.Add(new Issue("france-cdar-1.4", "error", "The reference date differs from the authenticated invoice.", "FR-PPF-G7-31"));
                                        }
                                    }
                                }
                                if (statuses[0].Value is "210" or "208")
                                    RequiredValue(details.SelectMany(d => d.Elements(Ram + "IncludedNote")).Elements(Ram + "Content"),
                                        "FR-PPF-G7-25", "A refused or suspended invoice requires an explanatory comment.");
                                if (InvoiceStatuses.Contains(statuses[0].Value) && statuses[0].Value is not ("200" or "210" or "212" or "213") && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The invoice status is not transmitted to the public platform.", "FR-PPF-G7-44"));
                                for (var transmittedIndex = 0; transmittedIndex < details.Length; transmittedIndex++)
                                {
                                    var transmittedStatuses = details[transmittedIndex].Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                                    if (transmittedStatuses.Length != 1 || transmittedStatuses[0].HasElements ||
                                        transmittedStatuses[0].Value == statuses[0].Value || !InvoiceStatuses.Contains(transmittedStatuses[0].Value) ||
                                        transmittedStatuses[0].Value is "200" or "210" or "212" or "213") continue;
                                    // A detail may describe history; apply G7.44 only
                                    // when this exact event's transmission is authenticated.
                                    if (!anomalyPositionsBound || !boundAnomalies!.TryGetValue((referenceIndex + 1, transmittedIndex + 1), out var transmittedFact) ||
                                        transmittedFact.PublicPlatformEventStatus != transmittedStatuses[0].Value ||
                                        transmittedFact.IsCurrentPublicPlatformEvent == true || transmittedFact.IsInvoiceStatusTransmittedToPublicPlatform is null)
                                    {
                                        if (unavailableLists.Add("historical-invoice-status-transmission") && issues.Count < 999)
                                            issues.Add(new Issue("france-cdar-1.4", "information", "The historical invoice-status transmission context is unavailable.", "FR-PPF-G7-44"));
                                    }
                                    else if (transmittedFact.IsInvoiceStatusTransmittedToPublicPlatform == true && issues.Count < 999)
                                        issues.Add(new Issue("france-cdar-1.4", "error", "The authenticated invoice-status event is not among those transmitted to the public platform.", "FR-PPF-G7-44"));
                                }
                                var referenceProfiles = reference.Elements(Ram + "ReferenceTypeCode").Take(2).ToArray();
                                if (referenceProfiles.Length == 1 && !referenceProfiles[0].HasElements &&
                                    !string.IsNullOrWhiteSpace(referenceProfiles[0].Value) && referenceProfiles[0].Value != profiles[0].Value && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "The reference profile does not identify an invoice lifecycle message.", "FR-PPF-G7-14"));
                                var indicators = acknowledgement.Elements(Ram + "MultipleReferencesIndicator").Elements(Udt + "Indicator").Take(2).ToArray();
                                if (indicators.Length == 1 && !indicators[0].HasElements && (indicators[0].Value is "true" or "1") && issues.Count < 999)
                                    issues.Add(new Issue("france-cdar-1.4", "error", "A public-platform invoice lifecycle message must have a false multiple-reference indicator.", "FR-PPF-P1-14"));
                            }
                        }
                        // The historical stylesheet tests status 501 across all
                        // references; the 1.4 exception belongs to this reference.
                        Required(reference, Ram + "FormattedIssueDateTime", "BR-FR-CDV-11", "The referenced invoice date group is required.");
                        var identifiers = reference.Elements(Ram + "IssuerTradeParty").Elements(Ram + "GlobalID").ToArray();
                        if (!identifiers.Any(i => i.HasElements || !string.IsNullOrWhiteSpace(i.Value)) && issues.Count < 999)
                            issues.Add(new Issue("france-cdar-1.4", "error", "The referenced invoice seller identifier is required.", "BR-FR-CDV-13"));
                    }
                }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { }
        // Invoice classification belongs to the referenced invoice even when
        // an explicitly coded detail may describe an earlier refusal event.
        if (ambiguousContactRefusal && contactInvoiceIsB2g == false &&
            !issues.Any(i => i.Rule == "BR-FR-CDV-CL-09" && i.Severity == "error") && issues.Count < 999)
            issues.Add(new Issue("france-cdar-1.4", "error", "This refusal reason requires a B2G invoice.", "BR-FR-CDV-CL-09"));
        var historical = baseline.Issues.Select(i =>
            optionalPeerProcessAbsent && i.Rule == "BR-FR-CDV-CL-01_MDT-2"
                ? i with { Severity = "information", Message = "The 1.4 mapping permits the absent business-process group; the historical stylesheet requires it." }
            : ambiguousContactRefusal && i.Rule == "BR-FR-CDV-CL-09_MDT-113_210B2G"
                ? i with { Severity = "information", Message = contactInvoiceIsB2g is null
                    ? "The 1.4 reason table and stylesheet differ for CONTACT_ACHTR; B2G context requires independent confirmation."
                    : "The 1.4 reason table and stylesheet differ for CONTACT_ACHTR; invoice classification is assessed separately." }
            : ambiguousS6Routing && (i.Rule is "BR-FR-CDV-CL-09_MDT-113_210" or "BR-FR-CDV-CL-09_MDT-113_210B2G")
                ? i with { Severity = "information", Message = "The 1.4 S6 rule and historical status-specific reason lists differ for this routing reason." }
            : ambiguousHistoricalB2gSender && i.Rule == "BR-FR-CDV-CL-09_MDT-113_210"
                ? i with { Severity = "information", Message = "The historical refusal sender cannot be inferred from the current message sender." }
            : ambiguousPublicFlowReason && (i.Rule is "BR-FR-CDV-CL-09_MDT-113" or "BR-FR-CDV-CL-09_MDT-113_501")
                ? i with { Severity = "information", Message = "The 1.4 public-platform flow reasons include this envelope reason, which the pinned file-oriented lists omit." }
            : ambiguousPublicRejectionReason && i.Rule == "BR-FR-CDV-CL-09_MDT-113"
                ? i with { Severity = "information", Message = "The 1.4 public-platform flow list and the pinned invoice-oriented reason list differ for this event." }
            : recognizedInvoiceProfile && i.Rule == "BR-FR-CDV-CL-11_MDT-207"
                ? i with { Severity = "information", Message = "The 1.4 characteristic-code list is marked as incomplete; this unlisted value needs further assessment." }
            : i).ToArray();
        var decisive = issues.Any(i => i.Severity is not ("warning" or "information")) || baseline.RejectedDuringSchema ||
            (baseline.Complete && historical.Any(i => i.Severity is not ("warning" or "information")));
        var combined = issues.Concat(historical).Take(1000).ToArray();
        return new(decisive ? "rejected" : "incomplete", package.ManifestSha256, hash, Array.AsReadOnly(combined)) { CodeListDescriptorSha256 = codeLists?.DescriptorSha256, ReasonListDescriptorSha256 = reasonLists?.DescriptorSha256 };
    }
}
