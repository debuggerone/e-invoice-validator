// Checks explicitly supplied transition policy against message-bound invoice history.
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated prior status and reference identity at a one-based CDAR reference position.</summary>
public sealed record FrenchCdarPriorStatus15(string InvoiceReference, string PreviousStatus);

/// <summary>Caller-authenticated history for the exact CDAR message and invoice status subject.</summary>
public sealed record FrenchCdarTransitionEvidence15(string InputSha256, FrenchStatusSubject Subject,
    IReadOnlyDictionary<int, FrenchCdarPriorStatus15> PriorByReference);

/// <summary>Caller-authenticated transition policy; each prior status maps to its complete allowed successors.</summary>
public sealed record FrenchCdarTransitionPolicy15(string PolicyId, string Version,
    IReadOnlyDictionary<string, IReadOnlySet<string>> AllowedSuccessors);

/// <summary>Compares CDAR invoice statuses to caller-supplied historical facts and policy.</summary>
public static class FrenchCdar15Transitions
{
    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly HashSet<string> OtherPublicProfiles = new(StringComparer.Ordinal)
    {
        "urn.cpro.gouv.fr:1p0:CDV:flux", "urn.cpro.gouv.fr:1p0:CDV:einvoicingF1",
        "urn.cpro.gouv.fr:1p0:CDV:ereportingF10", "urn.cpro.gouv.fr:1p0:CDV:annuaire", "urn.cpro.gouv.fr:1p0:CDV:messageCDV"
    };

    /// <summary>Applies an authenticated caller-supplied transition policy to an existing 1.4 result.</summary>
    public static FrenchCdar14Result Apply14(FrenchCdar14Result result, byte[] xml,
        FrenchCdarTransitionEvidence15? evidence, FrenchCdarTransitionPolicy15? policy, XmlInputLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(xml);
        using var limitScope = FrenchBoundedXml.UseLimits(limits ?? new XmlInputLimits());
        var matches = string.Equals(result.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase);
        var transition = Check(xml, matches ? evidence : null, policy);
        var error = transition.Issues.FirstOrDefault(issue => issue.Severity == "error");
        var combined = transition.Issues.Concat(result.Issues).Take(1001).ToArray();
        if (combined.Length > 1000)
        {
            var retained = combined.Take(999).ToList();
            var priorError = result.Issues.FirstOrDefault(issue => issue.Severity == "error");
            if (priorError is not null && !retained.Contains(priorError)) retained[^1] = priorError;
            if (error is not null && !retained.Contains(error)) retained[^2] = error;
            retained.Add(new Issue("france-cdar-transition", "information", "Combined diagnostics were truncated at 1000 entries."));
            combined = retained.ToArray();
        }
        var outcome = result.Outcome == "rejected" || error is not null ? "rejected" :
            transition.Complete ? result.Outcome : "incomplete";
        return result with { Outcome = outcome, Issues = Array.AsReadOnly(combined) };
    }

    /// <summary>Adds selected transition findings to an existing composite result.</summary>
    public static French15CompositeResult Apply(French15CompositeResult result, byte[] xml, FrenchStatusSubject? subject,
        FrenchCdarTransitionEvidence15? evidence, FrenchCdarTransitionPolicy15? policy, XmlInputLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        using var limitScope = FrenchBoundedXml.UseLimits(limits ?? new XmlInputLimits());
        var transition = Check(xml, subject is null or FrenchStatusSubject.Invoice ? evidence : null, policy);
        var error = transition.Issues.FirstOrDefault(i => i.Severity == "error");
        var combined = transition.Issues.Concat(result.Issues).Take(1001).ToArray();
        if (combined.Length > 1000)
        {
            var retained = combined.Take(999).ToList();
            var existingError = result.Outcome == "rejected" ? result.Issues.FirstOrDefault(i => i.Severity == "error") : null;
            if (existingError is not null && !retained.Contains(existingError)) retained[^1] = existingError;
            if (error is not null && !retained.Contains(error)) retained[^2] = error;
            retained.Add(new Issue("france-cdar-transition", "information", "Combined diagnostics were truncated at 1000 entries."));
            combined = retained.ToArray();
        }
        return result with { Outcome = error is not null ? "rejected" : result.Outcome, Issues = Array.AsReadOnly(combined) };
    }

    /// <remarks>The caller authenticates the policy and history. No built-in transition table or full lifecycle conformance is asserted.</remarks>
    public static FrenchCdar15SupplementResult Check(byte[] xml, FrenchCdarTransitionEvidence15? evidence, FrenchCdarTransitionPolicy15? policy)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException();
            var snapshot = (byte[])xml.Clone();
            var root = FrenchBoundedXml.Load(snapshot);
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse") throw new InvalidDataException();
            var contexts = root.Elements(Rsm + "ExchangedDocumentContext").Take(2).ToArray();
            var profiles = contexts.SelectMany(c => c.Elements(Ram + "GuidelineSpecifiedDocumentContextParameter"))
                .SelectMany(c => c.Elements(Ram + "ID")).Take(2).ToArray();
            if (contexts.Length > 1 || profiles.Length > 1 || profiles.Any(p => p.HasElements || OtherPublicProfiles.Contains(p.Value)))
                throw new InvalidDataException();
            var acknowledgements = root.Elements(Rsm + "AcknowledgementDocument").Take(2).ToArray();
            if (acknowledgements.Length != 1) throw new InvalidDataException();
            var references = acknowledgements[0].Elements(Ram + "ReferenceReferencedDocument").Take(10001).ToArray();
            if (references.Length is 0 or > 10000 || evidence is null || evidence.Subject != FrenchStatusSubject.Invoice ||
                evidence.PriorByReference is null || evidence.PriorByReference.Count > 10000 ||
                !string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(snapshot)), StringComparison.OrdinalIgnoreCase) ||
                policy is null || string.IsNullOrWhiteSpace(policy.PolicyId) || string.IsNullOrWhiteSpace(policy.Version) ||
                policy.AllowedSuccessors is null || policy.AllowedSuccessors.Count > 10000)
                throw new InvalidDataException();
            var successors = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
            var successorCount = 0L;
            foreach (var pair in policy.AllowedSuccessors)
            {
                if (string.IsNullOrWhiteSpace(pair.Key) || pair.Value is null ||
                    (successorCount += pair.Value.Count) > 10000 || pair.Value.Any(string.IsNullOrWhiteSpace) ||
                    !successors.TryAdd(pair.Key, pair.Value))
                    throw new InvalidDataException();
            }
            if (evidence.PriorByReference.Keys.Any(i => i < 1 || i > references.Length)) complete = false;
            for (var index = 0; index < references.Length; index++)
            {
                var referenceProfiles = references[index].Elements(Ram + "ReferenceTypeCode").Take(2).ToArray();
                if (referenceProfiles.Length > 1 || referenceProfiles.Any(p => p.HasElements || OtherPublicProfiles.Contains(p.Value)))
                { complete = false; continue; }
                var types = references[index].Elements(Ram + "TypeCode").Take(2).ToArray();
                if (types.Length > 1 || types.Any(t => t.HasElements || !FrenchInvoice15IdentitySupplement.IsSupportedDocumentType(t.Value)))
                { complete = false; continue; }
                var ids = references[index].Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                var statuses = references[index].Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                if (ids.Length != 1 || statuses.Length != 1 || ids[0].HasElements || statuses[0].HasElements ||
                    ids[0].Attributes().Any(a => !a.IsNamespaceDeclaration) || statuses[0].Attributes().Any(a => !a.IsNamespaceDeclaration) ||
                    string.IsNullOrWhiteSpace(ids[0].Value) || string.IsNullOrWhiteSpace(statuses[0].Value) || statuses[0].Value == "501" ||
                    !evidence.PriorByReference.TryGetValue(index + 1, out var previous) || previous is null ||
                    previous.InvoiceReference != ids[0].Value || string.IsNullOrWhiteSpace(previous.PreviousStatus) || previous.PreviousStatus == "501")
                { complete = false; continue; }
                if (!successors.TryGetValue(previous.PreviousStatus, out var allowed))
                { complete = false; continue; }
                if (!allowed.Any(s => string.Equals(s, statuses[0].Value, StringComparison.Ordinal)))
                {
                    if (issues.Count < 999) issues.Add(new Issue("france-cdar-transition", "error", "The invoice status transition is not allowed by the supplied policy.", "FRANCE-CDAR-TRANSITION"));
                    else complete = false;
                }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-cdar-transition", "information", "Transition history, invoice reference, subject or policy could not be bound unambiguously.", "FRANCE-CDAR-TRANSITION"));
        return new(complete, issues.AsReadOnly());
    }
}
