using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Independently established classification of an anomaly described by a lifecycle event.</summary>
public enum FrenchCdarAnomalyKind { Functional, Application }

/// <summary>The independently established flow to which a functional anomaly relates.</summary>
public enum FrenchCdarAnomalySource { Flow1, Flow10, InvoiceLifecycleFlow6, DirectoryFlow13, Other }

/// <summary>Caller-verified facts for one reason in one status detail.</summary>
public sealed record FrenchCdar15ReasonEventEvidence(string ReferenceId, string Sequence, string ReasonCode,
    bool? OrderProvidedBeforeInvoicing = null, bool? ReferenceIdentified = null,
    bool? ReferenceContractuallyRequiredAndAbsent = null, bool? ReferenceIncorrect = null,
    bool? RecipientListedWithoutActivePlatform = null, bool? TransmissionPrevented = null,
    bool? SenderIsB2gPlatform = null, bool? RejectedAtEmission = null, bool? InvoiceIsB2g = null)
{
    /// <summary>Whether this event was emitted by the public platform, independently established.</summary>
    public bool? EmittedByPublicPlatform { get; init; }
    /// <summary>Whether this event was addressed to the public platform, independently established.</summary>
    public bool? AddressedToPublicPlatform { get; init; }
    /// <summary>Whether an explicitly coded detail is the current event rather than a historical event.</summary>
    public bool? IsCurrentStatus { get; init; }
    public FrenchCdarAnomalyKind? AnomalyKind { get; init; }
    public FrenchCdarAnomalySource? AnomalySource { get; init; }
    public string? NoteSubjectCode { get; init; }
    public bool? LifecycleRefersToInvoice { get; init; }
    public bool? ErrorMessageMatchesSubject { get; init; }
    public bool? DirectorySubjectIdentifiesIteration { get; init; }
    public bool? DirectoryContentIdentifiesFieldAndRule { get; init; }
    public bool? DirectoryMessageIncludedWhenAvailable { get; init; }
    public bool? SubjectIdentifiesInvalidFiles { get; init; }
    /// <summary>Caller-authenticated billing framework of the referenced invoice for this event.</summary>
    public string? InvoiceBillingFramework { get; init; }
    /// <summary>Caller-authenticated identifier of the applicable non-platform sender reason policy.</summary>
    public string? SenderReasonPolicyId { get; init; }
    /// <summary>Complete caller-authenticated reason list for this subject and status.</summary>
    public IReadOnlyList<string>? SenderAllowedReasonCodes { get; init; }
    public bool? SenderReasonListComplete { get; init; }
}

/// <summary>Reason evidence bound to the SHA-256 of the CDAR bytes.</summary>
public sealed record FrenchCdar15ReasonEvidence(string InputSha256, IReadOnlyList<FrenchCdar15ReasonEventEvidence> Events);

/// <summary>Checks selected reason-specific facts supplied by the caller, without authenticating those facts.</summary>
public static class FrenchCdar15ReasonContext
{
    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly HashSet<string> BillingFrameworks = new(StringComparer.Ordinal)
        { "B1", "S1", "M1", "B2", "S2", "M2", "S3", "B4", "S4", "M4", "S5", "S6", "B7", "S7", "B8", "S8", "M8", "B9", "S9", "M9" };

    // Unmatched or stale records must not disappear merely because another check
    // can decide a reason from document data or separately supplied facts.
    internal static bool AllEvidenceBound(byte[] xml, XElement root, FrenchCdar15ReasonEvidence? evidence,
        Dictionary<XElement, FrenchCdar15ReasonEventEvidence> events,
        Dictionary<XElement, FrenchCdar15ReasonEventEvidence> details)
    {
        if (evidence is null) return true;
        if (evidence.Events is null || evidence.Events.Count > 10000 ||
            !string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase)) return false;
        return events.Count + details.Count + BindReferences(xml, root, evidence).Count == evidence.Events.Count;
    }

    // Discard only malformed or duplicated keys, leaving independent keys usable.
    private static Dictionary<(string, string, string), FrenchCdar15ReasonEventEvidence> UniqueEvents(FrenchCdar15ReasonEvidence evidence)
    {
        var result = new Dictionary<(string, string, string), FrenchCdar15ReasonEventEvidence>();
        var duplicates = new HashSet<(string, string, string)>();
        foreach (var item in evidence.Events)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.ReferenceId) || item.Sequence is null ||
                (item.Sequence.Length > 0 && string.IsNullOrWhiteSpace(item.Sequence)) ||
                item.ReasonCode is null || (item.ReasonCode.Length > 0 && string.IsNullOrWhiteSpace(item.ReasonCode)) ||
                (item.Sequence.Length == 0 && item.ReasonCode.Length > 0)) continue;
            var key = (item.ReferenceId, item.Sequence, item.ReasonCode);
            if (duplicates.Contains(key)) continue;
            if (!result.TryAdd(key, item)) { result.Remove(key); duplicates.Add(key); }
        }
        return result;
    }

    // Bind facts to a unique document, reference, detail sequence and reason.
    internal static Dictionary<XElement, FrenchCdar15ReasonEventEvidence> BindEvents(byte[] xml, XElement root, FrenchCdar15ReasonEvidence? evidence)
    {
        var result = new Dictionary<XElement, FrenchCdar15ReasonEventEvidence>();
        if (evidence?.InputSha256 is null || evidence.Events is null || evidence.Events.Count > 10000 ||
            !string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase)) return result;
        var events = UniqueEvents(evidence);
        var acknowledgements = root.Elements(Rsm + "AcknowledgementDocument").Take(2).ToArray();
        if (acknowledgements.Length != 1) return result;
        var references = acknowledgements[0].Elements(Ram + "ReferenceReferencedDocument").ToArray();
        string? Scalar(IEnumerable<XElement> elements)
        {
            var values = elements.Take(2).ToArray();
            return values.Length == 1 && !values[0].HasElements && !string.IsNullOrWhiteSpace(values[0].Value) ? values[0].Value : null;
        }
        var ids = references.Select(r => Scalar(r.Elements(Ram + "IssuerAssignedID"))).ToArray();
        var duplicateIds = ids.OfType<string>().GroupBy(id => id, StringComparer.Ordinal).Where(g => g.Count() > 1)
            .Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        var examinedReasons = 0;
        for (var i = 0; i < references.Length; i++)
        {
            var id = ids[i];
            if (id is null || duplicateIds.Contains(id)) continue;
            var details = references[i].Elements(Ram + "SpecifiedDocumentStatus").ToArray();
            var sequences = details.Select(d => Scalar(d.Elements(Ram + "SequenceNumeric"))).ToArray();
            var duplicateSequences = sequences.OfType<string>().GroupBy(s => s, StringComparer.Ordinal).Where(g => g.Count() > 1)
                .Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
            for (var j = 0; j < details.Length; j++)
            {
                var sequence = sequences[j];
                if (sequence is null || duplicateSequences.Contains(sequence)) continue;
                var reasons = details[j].Elements(Ram + "ReasonCode").Where(r => !r.HasElements).ToArray();
                examinedReasons += reasons.Length;
                if (examinedReasons > 10000) return new();
                foreach (var group in reasons.GroupBy(r => r.Value, StringComparer.Ordinal))
                    if (group.Key.Length > 0 && group.Count() == 1 && events.TryGetValue((id, sequence, group.Key), out var item))
                        result.Add(group.First(), item);
            }
        }
        return result;
    }

    // An empty reason code identifies the detail itself, including when no reason is present.
    internal static Dictionary<XElement, FrenchCdar15ReasonEventEvidence> BindDetails(byte[] xml, XElement root, FrenchCdar15ReasonEvidence? evidence)
    {
        var result = new Dictionary<XElement, FrenchCdar15ReasonEventEvidence>();
        if (evidence?.InputSha256 is null || evidence.Events is null || evidence.Events.Count > 10000 ||
            !string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase)) return result;
        var factsByDetail = new Dictionary<(string, string), FrenchCdar15ReasonEventEvidence>();
        foreach (var item in UniqueEvents(evidence).Values)
        {
            if (item.Sequence.Length > 0 && item.ReasonCode.Length == 0) factsByDetail.Add((item.ReferenceId, item.Sequence), item);
        }
        var acknowledgements = root.Elements(Rsm + "AcknowledgementDocument").Take(2).ToArray();
        if (acknowledgements.Length != 1) return result;
        static string? Scalar(IEnumerable<XElement> values)
        {
            var selected = values.Take(2).ToArray();
            return selected.Length == 1 && !selected[0].HasElements && !string.IsNullOrWhiteSpace(selected[0].Value) ? selected[0].Value : null;
        }
        var references = acknowledgements[0].Elements(Ram + "ReferenceReferencedDocument").ToArray();
        var ids = references.Select(r => Scalar(r.Elements(Ram + "IssuerAssignedID"))).ToArray();
        var duplicateIds = ids.OfType<string>().GroupBy(id => id, StringComparer.Ordinal).Where(g => g.Count() > 1)
            .Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        var examined = 0;
        for (var i = 0; i < references.Length; i++)
        {
            var id = ids[i];
            if (id is null || duplicateIds.Contains(id)) continue;
            var details = references[i].Elements(Ram + "SpecifiedDocumentStatus").ToArray();
            examined += details.Length;
            if (examined > 10000) return new();
            var sequences = details.Select(d => Scalar(d.Elements(Ram + "SequenceNumeric"))).ToArray();
            var duplicateSequences = sequences.OfType<string>().GroupBy(s => s, StringComparer.Ordinal).Where(g => g.Count() > 1)
                .Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
            for (var j = 0; j < details.Length; j++)
            {
                var sequence = sequences[j];
                if (sequence is not null && !duplicateSequences.Contains(sequence) && factsByDetail.TryGetValue((id, sequence), out var facts))
                    result.Add(details[j], facts);
            }
        }
        return result;
    }

    // An empty sequence and reason bind facts to the reference, not to a detail.
    internal static Dictionary<XElement, FrenchCdar15ReasonEventEvidence> BindReferences(byte[] xml, XElement root, FrenchCdar15ReasonEvidence? evidence)
    {
        var result = new Dictionary<XElement, FrenchCdar15ReasonEventEvidence>();
        if (evidence?.InputSha256 is null || evidence.Events is null || evidence.Events.Count > 10000 ||
            !string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase)) return result;
        var byId = new Dictionary<string, FrenchCdar15ReasonEventEvidence>(StringComparer.Ordinal);
        foreach (var item in UniqueEvents(evidence).Values)
        {
            if (item.Sequence.Length == 0) byId.Add(item.ReferenceId, item);
        }
        var acknowledgements = root.Elements(Rsm + "AcknowledgementDocument").Take(2).ToArray();
        if (acknowledgements.Length != 1) return result;
        var references = acknowledgements[0].Elements(Ram + "ReferenceReferencedDocument").Take(10001).ToArray();
        if (references.Length > 10000) return result;
        var ids = references.Select(r => r.Elements(Ram + "IssuerAssignedID").Take(2).ToArray()).ToArray();
        var scalar = ids.Select(a => a.Length == 1 && !a[0].HasElements && !string.IsNullOrWhiteSpace(a[0].Value) ? a[0].Value : null).ToArray();
        var duplicates = scalar.OfType<string>().GroupBy(id => id, StringComparer.Ordinal).Where(g => g.Count() > 1)
            .Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        for (var i = 0; i < references.Length; i++)
            if (scalar[i] is { } id && !duplicates.Contains(id) && byId.TryGetValue(id, out var facts)) result.Add(references[i], facts);
        return result;
    }

    public static FrenchCdar15SupplementResult Check(byte[] xml, FrenchCdar15ReasonEvidence? evidence) => Check(xml, evidence, false);

    public static FrenchCdar15SupplementResult Check(byte[] xml, FrenchCdar15ReasonEvidence? evidence, bool addressedToPublicPlatform)
    {
        ArgumentNullException.ThrowIfNull(xml);
        const string rule = "AFNOR-1.5-CDAR-REASON-CONTEXT";
        var issues = new List<Issue>();
        var complete = true;
        void Unknown() => complete = false;
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            var acknowledgements = root.Elements(Rsm + "AcknowledgementDocument").Take(2).ToArray();
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse" || acknowledgements.Length != 1)
                return new(false, [new Issue("france-cdar-1.5", "information", "The reason context cannot be associated with a unique CDAR acknowledgement.", rule)]);
            var references = acknowledgements[0].Elements(Ram + "ReferenceReferencedDocument").ToArray();
            var boundEvents = BindEvents(xml, root, evidence);
            if (!AllEvidenceBound(xml, root, evidence, boundEvents, BindDetails(xml, root, evidence))) Unknown();
            string? Scalar(XElement[] elements) => elements.Length == 1 && !elements[0].HasElements && !string.IsNullOrWhiteSpace(elements[0].Value) ? elements[0].Value : null;
            var examined = 0;
            for (var i = 0; i < references.Length; i++)
            {
                var reference = references[i];
                var refStatuses = reference.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                var details = reference.Elements(Ram + "SpecifiedDocumentStatus").ToArray();
                for (var j = 0; j < details.Length; j++)
                {
                    var detail = details[j];
                    var detailStatuses = detail.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                    var status = detailStatuses.Length == 0 ? Scalar(refStatuses) : Scalar(detailStatuses);
                    foreach (var reason in detail.Elements(Ram + "ReasonCode"))
                    {
                        if (++examined > 10000) { Unknown(); break; }
                        if (reason.HasElements) { Unknown(); continue; }
                        var code = reason.Value;
                        if (addressedToPublicPlatform && status is null) Unknown();
                        if (addressedToPublicPlatform && status == "210")
                        {
                            if (string.IsNullOrWhiteSpace(code) || !boundEvents.TryGetValue(reason, out var frameworkFacts) ||
                                frameworkFacts.InvoiceBillingFramework is null || !BillingFrameworks.Contains(frameworkFacts.InvoiceBillingFramework)) Unknown();
                            else if (frameworkFacts.InvoiceBillingFramework == "S6" &&
                                code is not ("DEST_ERR" or "ROUTAGE_ERR" or "CODE_ROUTAGE_ERR"))
                            {
                                if (issues.Count >= 999) { Unknown(); break; }
                                issues.Add(new Issue("france-cdar-1.5", "error", "This refusal reason is not permitted for an S6 invoice.", "FR-PPF-G7-39"));
                            }
                        }
                        if (code is not ("CMD_ERR" or "REF_CT_ABSENT" or "REF_ERR" or "NON_TRANSMISE")) continue;
                        if (code == "CMD_ERR" && status is not (null or "210")) continue;
                        if (code == "CMD_ERR" && status is null) { Unknown(); continue; }
                        if (!boundEvents.TryGetValue(reason, out var facts))
                        { Unknown(); continue; }
                        bool?[] checks = code switch
                        {
                            "CMD_ERR" => [facts.OrderProvidedBeforeInvoicing],
                            "REF_CT_ABSENT" => [facts.ReferenceIdentified, facts.ReferenceContractuallyRequiredAndAbsent],
                            "REF_ERR" => [facts.ReferenceIdentified, facts.ReferenceIncorrect],
                            _ => [facts.RecipientListedWithoutActivePlatform, facts.TransmissionPrevented]
                        };
                        if (checks.Any(v => v is null)) Unknown();
                        if (checks.Any(v => v == false))
                        {
                            if (issues.Count >= 999) { Unknown(); break; }
                            issues.Add(new Issue("france-cdar-1.5", "error", "The supplied facts contradict a requirement for this status reason.", rule));
                        }
                    }
                    if (examined > 10000 || issues.Count >= 999) break;
                }
                if (examined > 10000 || issues.Count >= 999) break;
            }
            if (!complete) issues.Add(new Issue("france-cdar-1.5", "information", "A reason-specific reference or business context requirement has not been assessed.", rule));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-cdar-1.5", "information", "The reason context could not be checked.", rule)]);
        }
    }
}
