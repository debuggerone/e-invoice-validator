using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated accreditation evidence bound to the message and its sender matricule.</summary>
public sealed record FrenchCdarPlatformEvidence15(string InputSha256, string SenderPlatformId, bool IsAccredited);

/// <summary>Checks selected public-platform CDAR parties with explicit subject and directory evidence.</summary>
public static class FrenchCdar15PublicPartyContext
{
    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly HashSet<string> PublicRoles = new(StringComparer.Ordinal)
        { "BY", "DL", "SE", "AB", "SR", "PE", "PR", "WK", "DFH", "II", "IV" };

    /// <remarks>The caller authenticates the evidence and its origin. This does not query a directory or accredit a platform.</remarks>
    public static FrenchCdar15SupplementResult Check(byte[] xml, FrenchStatusSubject subject, bool addressedToPublicPlatform,
        bool? emittedByPublicPlatform, FrenchCdarPlatformEvidence15? platformEvidence, FrenchCdarReferenceEvidence15? referenceEvidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes)
            return new(false, [new Issue("france-cdar-1.5", "information", "The CDAR input exceeds the byte limit.")]);
        xml = (byte[])xml.Clone();
        try
        {
            var profile = FrenchCdarPublicProfile.Check(xml, subject);
            if (!profile.Complete || profile.Issues.Any(i => i.Severity == "error"))
                return new(false, [new Issue("france-cdar-1.5", "information", "The public-platform subject and profile are missing or inconsistent.")]);
            var root = FrenchBoundedXml.Load(xml);
            var exchanged = root.Elements(Rsm + "ExchangedDocument").Take(2).ToArray();
            if (exchanged.Length != 1) return new(false, [new Issue("france-cdar-1.5", "information", "The message party group is missing or ambiguous.")]);
            var issues = new List<Issue>();
            var complete = true;
            var digest = Convert.ToHexString(SHA256.HashData(xml));
            var references = root.Elements(Rsm + "AcknowledgementDocument").Single().Elements(Ram + "ReferenceReferencedDocument").ToArray();
            var referenceStatuses = references.Select(r => r.Elements(Ram + "ProcessConditionCode").Take(2).ToArray()).ToArray();
            var ambiguousInvoiceStatus = subject == FrenchStatusSubject.Invoice && referenceStatuses.Any(s => s.Length != 1 || s[0].HasElements || string.IsNullOrWhiteSpace(s[0].Value));
            if (ambiguousInvoiceStatus) complete = false;
            var isFlow = subject == FrenchStatusSubject.TransportFlow ||
                (subject == FrenchStatusSubject.Invoice && !ambiguousInvoiceStatus && referenceStatuses.Length > 0 && referenceStatuses.All(s => s[0].Value == "501"));
            var referenceBound = referenceEvidence is not null && referenceEvidence.Subject == subject && referenceEvidence.References is not null &&
                referenceEvidence.References.Count <= 10_000 && referenceEvidence.References.Keys.All(k => k > 0 && k <= references.Length) &&
                string.Equals(referenceEvidence.InputSha256, digest, StringComparison.OrdinalIgnoreCase);
            void Add(string rule, string message)
            {
                if (issues.Count < 999) issues.Add(new Issue("france-cdar-1.5", "error", message, rule));
                else complete = false;
            }
            void CheckPublicIdentifier(XElement id)
            {
                if (id.HasElements) { complete = false; return; }
                var scheme = (string?)id.Attribute("schemeID");
                if (string.IsNullOrWhiteSpace(scheme)) { complete = false; return; }
                var length = 0;
                foreach (var _ in id.Value.EnumerateRunes()) length++;
                var valid = scheme switch
                {
                    "0002" => length == 9 && id.Value.All(char.IsAsciiDigit),
                    "0009" => length == 14 && id.Value.All(char.IsAsciiDigit),
                    "0223" or "0227" => length is > 0 and <= 18,
                    "0224" => length is > 0 and <= 100,
                    "0226" => length is > 0 and <= 80,
                    "0228" => length is 9 or 10,
                    "0229" => length == 9,
                    "0238" => length == 4,
                    _ => false
                };
                if (!valid) Add("FR-PPF-G1-73", "The public-platform party identifier or scheme is not permitted.");
            }
            foreach (var party in exchanged[0].Elements().Where(p => p.Name == Ram + "IssuerTradeParty" || p.Name == Ram + "RecipientTradeParty"))
                foreach (var id in party.Elements(Ram + "GlobalID")) CheckPublicIdentifier(id);
            foreach (var reference in references)
                foreach (var party in reference.Elements().Where(p => p.Name == Ram + "IssuerTradeParty" || p.Name == Ram + "RecipientTradeParty"))
                    foreach (var id in party.Elements(Ram + "GlobalID")) CheckPublicIdentifier(id);
            var effectiveEmitter = emittedByPublicPlatform;
            var senders = exchanged[0].Elements(Ram + "SenderTradeParty").Take(2).ToArray();
            if (senders.Length != 1) { complete = false; effectiveEmitter = null; }
            else
            {
                var roles = senders[0].Elements(Ram + "RoleCode").Take(2).ToArray();
                var ids = senders[0].Elements(Ram + "GlobalID").Where(id => (string?)id.Attribute("schemeID") == "0238").ToArray();
                var ambiguousRole = roles.Length > 1 || roles.Any(r => r.HasElements);
                var ambiguousIds = ids.Any(id => id.HasElements);
                if (ambiguousRole || ambiguousIds) { complete = false; effectiveEmitter = null; }
                var role = ambiguousRole ? null : roles.SingleOrDefault()?.Value;
                if (!ambiguousRole && !ambiguousIds)
                {
                    var platformSender = role == "DFH" && ids.Any(id => id.Value == "0000");
                    if (emittedByPublicPlatform is not null && emittedByPublicPlatform.Value != platformSender) { complete = false; effectiveEmitter = null; }
                }
                if (addressedToPublicPlatform)
                {
                    if (!ambiguousRole && (roles.Length != 1 || role != "WK"))
                        Add("FR-PPF-G7-51", "The public-platform message sender must have role WK.");
                    var scalarIds = ids.Where(id => !id.HasElements).ToArray();
                    var valid = scalarIds.Where(id => id.Value.Length == 4 && id.Value.All(char.IsAsciiDigit)).Select(id => id.Value).Distinct(StringComparer.Ordinal).ToArray();
                    if (scalarIds.Any(id => id.Value.Length != 4 || !id.Value.All(char.IsAsciiDigit)) || (valid.Length == 0 && !ambiguousIds))
                    {
                        Add("FR-PPF-G7-54", "Each sender platform matricule under scheme 0238 must have four digits.");
                        complete = false;
                    }
                    else if (ambiguousIds || valid.Length != 1 || platformEvidence is null ||
                        !string.Equals(platformEvidence.InputSha256, digest, StringComparison.OrdinalIgnoreCase) ||
                        platformEvidence.SenderPlatformId != valid[0]) complete = false;
                    else if (!platformEvidence.IsAccredited) Add("FR-PPF-G7-51", "The authenticated directory evidence says the sender platform is not accredited.");
                }
            }
            if (addressedToPublicPlatform || effectiveEmitter == true)
            {
                var parties = exchanged[0].Elements().Where(p => p.Name == Ram + "SenderTradeParty" || p.Name == Ram + "IssuerTradeParty" || p.Name == Ram + "RecipientTradeParty")
                    .Concat(references.SelectMany(r => r.Elements().Where(p => p.Name == Ram + "IssuerTradeParty" || p.Name == Ram + "RecipientTradeParty")))
                    .Take(10001).ToArray();
                if (parties.Length > 10000) complete = false;
                foreach (var party in parties.Take(10000))
                {
                    var roles = party.Elements(Ram + "RoleCode").Take(2).ToArray();
                    if (roles.Length > 1 || roles.Any(r => r.HasElements)) { complete = false; continue; }
                    if (roles.Length == 1 && !string.IsNullOrWhiteSpace(roles[0].Value) && !PublicRoles.Contains(roles[0].Value))
                        Add("FR-PPF-G7-01", "A party role is not accepted by the public platform.");
                }
            }
            var recipients = exchanged[0].Elements(Ram + "RecipientTradeParty").ToArray();
            if (!isFlow && !ambiguousInvoiceStatus && recipients.Length == 0)
                Add("FR-PPF-G7-32", "A lifecycle message on a business object requires an identified recipient.");
            foreach (var party in exchanged[0].Elements().Where(p => p.Name == Ram + "SenderTradeParty" || p.Name == Ram + "IssuerTradeParty" || p.Name == Ram + "RecipientTradeParty"))
            {
                var roles = party.Elements(Ram + "RoleCode").Take(2).ToArray();
                var ids = party.Elements(Ram + "GlobalID").ToArray();
                if (roles.Length > 1 || roles.Any(r => r.HasElements) || ids.Any(id => id.HasElements)) { complete = false; continue; }
                var role = roles.SingleOrDefault()?.Value;
                var isRecipient = party.Name == Ram + "RecipientTradeParty";
                if (!isFlow && !ambiguousInvoiceStatus && isRecipient &&
                    (string.IsNullOrWhiteSpace(role) || !ids.Any(id => !string.IsNullOrWhiteSpace(id.Value) && !string.IsNullOrWhiteSpace((string?)id.Attribute("schemeID")))))
                    Add("FR-PPF-G7-32", "Each business-object recipient requires a role and a qualified identifier.");
                if (isFlow && isRecipient)
                {
                    if (effectiveEmitter is null) complete = false;
                    else if (effectiveEmitter.Value && (!string.IsNullOrWhiteSpace(role) || ids.Any(id => !string.IsNullOrWhiteSpace(id.Value) || !string.IsNullOrWhiteSpace((string?)id.Attribute("schemeID")))))
                        Add("FR-PPF-G7-32", "The public platform does not populate recipient identifiers or roles on flow statuses.");
                }
                if (!isFlow && !ambiguousInvoiceStatus && (party.Name == Ram + "SenderTradeParty" || isRecipient))
                {
                    var platformId = ids.Any(id => (string?)id.Attribute("schemeID") == "0238" && id.Value == "0000");
                    if ((role == "DFH") != platformId) Add("FR-PPF-G7-55", "The public-platform role and identifier must agree.");
                }
                if (!string.IsNullOrWhiteSpace(role) && role is not ("WK" or "DFH"))
                {
                    var names = party.Elements(Ram + "Name").ToArray();
                    if (!names.Any(n => !n.HasElements && !string.IsNullOrWhiteSpace(n.Value)))
                    {
                        if (names.Any(n => n.HasElements)) complete = false;
                        else Add("FR-PPF-G7-46", "A non-platform party requires a name.");
                    }
                }
            }
            if (!isFlow && !ambiguousInvoiceStatus && addressedToPublicPlatform)
            {
                var ambiguousRecipients = recipients.Any(p => p.Elements(Ram + "RoleCode").Take(2).Count() > 1 ||
                    p.Elements(Ram + "RoleCode").Any(r => r.HasElements) || p.Elements(Ram + "GlobalID").Any(id => id.HasElements));
                if (ambiguousRecipients) complete = false;
                else if (!recipients.Any(p => (string?)p.Element(Ram + "RoleCode") == "DFH" && p.Elements(Ram + "GlobalID").Any(id =>
                    (string?)id.Attribute("schemeID") == "0238" && id.Value == "0000")))
                    Add("FR-PPF-G7-55", "The public-platform recipient requires role DFH and identifier 0238:0000.");
            }
            for (var i = 0; i < references.Length; i++)
            {
                var applies = subject == FrenchStatusSubject.MandatoryInvoiceData || (subject == FrenchStatusSubject.Invoice && !isFlow && !ambiguousInvoiceStatus);
                FrenchCdarReferenceFacts15? facts = null;
                if (referenceBound) referenceEvidence!.References!.TryGetValue(i + 1, out facts);
                if (facts is not null)
                {
                    var referenceIds = references[i].Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                    if (referenceIds.Length != 1 || referenceIds[0].HasElements || string.IsNullOrWhiteSpace(facts.Identifier) ||
                        referenceIds[0].Value != facts.Identifier)
                    { complete = false; facts = null; }
                }
                if (subject == FrenchStatusSubject.LifecycleMessage)
                {
                    var lifecycleIsInvoice = facts?.LifecycleRefersToInvoice;
                    if (lifecycleIsInvoice is null) { complete = false; continue; }
                    applies = lifecycleIsInvoice.Value;
                }
                if (!applies) continue;
                var sellers = references[i].Elements(Ram + "IssuerTradeParty").Take(2).ToArray();
                if (sellers.Length > 1) { complete = false; continue; }
                var ids = sellers.SelectMany(s => s.Elements(Ram + "GlobalID")).Where(id => (string?)id.Attribute("schemeID") == "0002").ToArray();
                if (ids.Any(id => id.HasElements)) { complete = false; continue; }
                var siren = facts?.SupplierSiren;
                if ((subject == FrenchStatusSubject.Invoice && ids.Length != 1) || !ids.Any(id => id.Value.Length == 9 && id.Value.All(char.IsAsciiDigit)))
                    Add("FR-PPF-G7-17", "The reference requires the supplier's SIREN under scheme 0002.");
                else if (siren is not { Length: 9 } || !siren.All(char.IsAsciiDigit)) complete = false;
                else if (!ids.Any(id => id.Value == siren))
                    Add("FR-PPF-G7-17", "The referenced SIREN does not match the authenticated supplier.");
            }
            if (!complete) issues.Add(new Issue("france-cdar-1.5", "information", "Party, platform accreditation or referenced-lifecycle context is unavailable or ambiguous."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-cdar-1.5", "information", "The public-platform party context could not be checked.")]);
        }
    }
}
