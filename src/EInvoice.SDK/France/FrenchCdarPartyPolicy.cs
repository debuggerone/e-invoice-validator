// Applies caller-authenticated status-specific party combinations to a CDAR message.
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>One allowed invoice-status combination; a null recipient denotes an absent recipient.</summary>
public sealed record FrenchCdarPartyCombination(string Status, string SenderRole, string? RecipientRole);

/// <summary>A complete caller-authenticated policy bound to the exact CDAR message.</summary>
public sealed record FrenchCdarPartyPolicy(string InputSha256, string PolicyId, string Version,
    bool Complete, IReadOnlyList<FrenchCdarPartyCombination> AllowedCombinations);

/// <summary>Checks status-specific message sender and recipient roles against supplied business policy.</summary>
public static class FrenchCdarPartyPolicyChecks
{
    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly HashSet<string> InvoiceStatuses = new(StringComparer.Ordinal)
    { "200", "201", "202", "203", "204", "205", "206", "207", "208", "209", "210", "211", "212", "213", "214", "220", "221", "224", "225", "226", "227", "228" };

    public static FrenchCdar15SupplementResult Check(byte[] xml, FrenchCdarPartyPolicy? policy)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var findings = new List<Issue>();
        var complete = true;
        void Unknown() => complete = false;
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes || policy is null || !policy.Complete ||
                string.IsNullOrWhiteSpace(policy.PolicyId) || string.IsNullOrWhiteSpace(policy.Version) ||
                policy.AllowedCombinations is null || policy.AllowedCombinations.Count > 10000 ||
                !string.Equals(policy.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase) ||
                policy.AllowedCombinations.Any(rule => rule is null || string.IsNullOrWhiteSpace(rule.Status) || string.IsNullOrWhiteSpace(rule.SenderRole)))
                throw new InvalidDataException();
            var allowed = policy.AllowedCombinations.Select(rule => (rule.Status, rule.SenderRole, rule.RecipientRole)).ToHashSet();
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse") throw new InvalidDataException();
            var contexts = root.Elements(Rsm + "ExchangedDocumentContext").Take(2).ToArray();
            var profiles = contexts.Elements(Ram + "GuidelineSpecifiedDocumentContextParameter").Elements(Ram + "ID").Take(2).ToArray();
            if (contexts.Length != 1 || profiles.Length != 1 || profiles[0].HasElements ||
                profiles[0].Value is not ("urn.cpro.gouv.fr:1p0:CDV:invoice" or "urn.cpro.gouv.fr:1p0:CDV:einvoicingF2"))
                throw new InvalidDataException();
            var documents = root.Elements(Rsm + "ExchangedDocument").Take(2).ToArray();
            var acknowledgements = root.Elements(Rsm + "AcknowledgementDocument").Take(2).ToArray();
            if (documents.Length != 1 || acknowledgements.Length != 1) throw new InvalidDataException();
            var senders = documents[0].Elements(Ram + "SenderTradeParty").Take(2).ToArray();
            var recipients = documents[0].Elements(Ram + "RecipientTradeParty").Take(2).ToArray();
            if (senders.Length != 1 || recipients.Length > 1) throw new InvalidDataException();
            static string? Role(XElement party)
            {
                var roles = party.Elements(Ram + "RoleCode").Take(2).ToArray();
                return roles.Length == 1 && !roles[0].HasElements &&
                    !roles[0].Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) &&
                    !string.IsNullOrWhiteSpace(roles[0].Value) ? roles[0].Value : null;
            }
            var sender = Role(senders[0]);
            var recipient = recipients.Length == 0 ? null : Role(recipients[0]);
            if (sender is null || (recipients.Length == 1 && recipient is null)) throw new InvalidDataException();
            var references = acknowledgements[0].Elements(Ram + "ReferenceReferencedDocument").Take(10001).ToArray();
            if (references.Length is 0 or > 10000) throw new InvalidDataException();
            for (var index = 0; index < references.Length; index++)
            {
                var types = references[index].Elements(Ram + "TypeCode").Take(2).ToArray();
                var statuses = references[index].Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                if (types.Length != 1 || types[0].HasElements || !FrenchInvoice15IdentitySupplement.IsSupportedDocumentType(types[0].Value) ||
                    statuses.Length != 1 || statuses[0].HasElements || !InvoiceStatuses.Contains(statuses[0].Value))
                { Unknown(); continue; }
                if (!allowed.Contains((statuses[0].Value, sender, recipient)))
                {
                    if (findings.Count < 999) findings.Add(new Issue("france-cdar-party-policy", "error",
                        "The sender and recipient roles are not allowed for this status by the supplied policy.", "CDAR-STATUS-PARTIES")
                    { Location = $"/AcknowledgementDocument/ReferenceReferencedDocument[{index + 1}]" });
                    else Unknown();
                }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { Unknown(); }
        if (!complete) findings.Add(new Issue("france-cdar-party-policy", "information", "The policy or message context could not be established unambiguously.", "CDAR-STATUS-PARTIES"));
        return new(complete, findings.AsReadOnly());
    }

    /// <summary>Preserves the baseline result while adding policy findings.</summary>
    public static FrenchCdar14Result Apply14(FrenchCdar14Result result, byte[] xml, FrenchCdarPartyPolicy? policy)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(xml);
        var bound = string.Equals(result.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase);
        var check = Check(xml, bound ? policy : null);
        var combined = check.Issues.Concat(result.Issues).Take(1001).ToArray();
        if (combined.Length > 1000)
        {
            var retained = combined.Take(999).ToList();
            var previousError = result.Issues.FirstOrDefault(issue => issue.Severity == "error");
            if (previousError is not null && !retained.Contains(previousError)) retained[^1] = previousError;
            var policyError = check.Issues.FirstOrDefault(issue => issue.Severity == "error");
            if (policyError is not null && !retained.Contains(policyError)) retained[^2] = policyError;
            retained.Add(new Issue("france-cdar-party-policy", "information", "Combined diagnostics were truncated at 1000 entries."));
            combined = retained.ToArray();
        }
        var outcome = result.Outcome == "rejected" || check.Issues.Any(issue => issue.Severity == "error") ? "rejected" :
            check.Complete ? result.Outcome : "incomplete";
        return result with { Outcome = outcome, Issues = Array.AsReadOnly(combined) };
    }
}
