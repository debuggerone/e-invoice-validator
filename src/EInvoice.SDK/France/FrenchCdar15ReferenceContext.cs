using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Authenticated facts for a single, one-based CDAR reference position.</summary>
public sealed record FrenchCdarReferenceFacts15(string? Identifier, DateOnly? ReferencedDate = null,
    FrenchReportingPeriod15? ReportingPeriod = null, FrenchCdarFlowNameFacts15? FlowName = null, bool? LifecycleRefersToInvoice = null,
    string? SupplierSiren = null, string? ReferencedTimestamp = null);

/// <summary>Authenticated decomposition of a flow name. Separators must come from the applicable exchange convention.</summary>
public sealed record FrenchCdarFlowNameFacts15(string InterfaceCode, string PartnerApplicationCode,
    string SenderApplicationCode, string Sequence, string FirstSeparator, string SecondSeparator,
    bool? InterfaceMatchesFlow = null, bool? PartnerApplicationMatchesTransport = null,
    bool? SenderApplicationMatchesTransport = null, bool? SeparatorsMatchConvention = null);

/// <summary>Evidence bound to a subject and the SHA-256 of the exact CDAR input.</summary>
public sealed record FrenchCdarReferenceEvidence15(string InputSha256, FrenchStatusSubject Subject,
    IReadOnlyDictionary<int, FrenchCdarReferenceFacts15> References);

/// <summary>Checks subject-specific public-platform reference identifiers, dates and reporting periods.</summary>
public static class FrenchCdar15ReferenceContext
{
    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";
    private static readonly XNamespace Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";

    /// <remarks>The caller authenticates the referenced-object facts and their positions. This does not authenticate the evidence source.</remarks>
    public static FrenchCdar15SupplementResult Check(byte[] xml, FrenchStatusSubject subject, FrenchCdarReferenceEvidence15? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes)
            return new(false, [new Issue("france-cdar-1.5", "information", "The CDAR input exceeds the byte limit.")]);
        xml = (byte[])xml.Clone();
        try
        {
            var profile = FrenchCdarPublicProfile.Check(xml, subject);
            if (!profile.Complete || profile.Issues.Any(i => i.Severity == "error"))
                return new(false, [new Issue("france-cdar-1.5", "information", "The reference subject and profile are missing, ambiguous or inconsistent.", "FR-PPF-G7-23")]);
            var root = FrenchBoundedXml.Load(xml);
            var ack = root.Elements(Rsm + "AcknowledgementDocument").Single();
            var references = ack.Elements(Ram + "ReferenceReferencedDocument").ToArray();
            var bound = evidence is not null && evidence.Subject == subject && evidence.InputSha256 is not null && evidence.References is not null &&
                evidence.References.Count <= 10_000 && evidence.References.Keys.All(i => i > 0 && i <= references.Length) &&
                string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase);
            var issues = new List<Issue>();
            var complete = bound;
            void Add(string rule, string message)
            {
                if (issues.Count < 999) issues.Add(new Issue("france-cdar-1.5", "error", message, rule));
                else complete = false;
            }
            static int CharacterCount(string value)
            {
                var count = 0;
                foreach (var _ in value.EnumerateRunes()) count++;
                return count;
            }
            for (var i = 0; i < references.Length; i++)
            {
                var reference = references[i];
                FrenchCdarReferenceFacts15? facts = null;
                if (bound) evidence!.References!.TryGetValue(i + 1, out facts);
                var ids = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                var statuses = reference.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                var idValid = ids.Length == 1 && !ids[0].HasElements && !string.IsNullOrWhiteSpace(ids[0].Value);
                var statusKnown = statuses.Length == 1 && !statuses[0].HasElements && !string.IsNullOrWhiteSpace(statuses[0].Value);
                var unreadableFlow = statusKnown && (subject is FrenchStatusSubject.TransportFlow or FrenchStatusSubject.Invoice) && statuses[0].Value == "501";
                if (ids.Length > 1 || ids.Any(id => id.HasElements)) complete = false;
                else if (!idValid) Add(unreadableFlow ? "FR-PPF-G7-22" : "FR-PPF-G7-23", "A referenced object identifier is required.");
                var reporting = subject is FrenchStatusSubject.EReportingIn or FrenchStatusSubject.EReportingRe;
                // The transmission-ID limit is independent of the status and of
                // caller-supplied reference facts.
                if (reporting && idValid && CharacterCount(ids[0].Value) > 50)
                    Add("FR-PPF-G7-34", "The reporting transmission identifier exceeds 50 characters.");
                if (!idValid) facts = null;
                if (!statusKnown)
                {
                    complete = false;
                    // Invoice and transport references may be unreadable flows,
                    // whose date and naming rules have a separate exception.
                    // Reporting, F1 and lifecycle subjects have no such exception.
                    if (subject is FrenchStatusSubject.Invoice or FrenchStatusSubject.TransportFlow) continue;
                }
                if (idValid && (facts is null || string.IsNullOrWhiteSpace(facts.Identifier))) { complete = false; facts = null; }
                else if (idValid && facts is not null && !string.Equals(ids[0].Value, facts.Identifier, StringComparison.Ordinal))
                {
                    Add(unreadableFlow ? "FR-PPF-G7-22" : "FR-PPF-G7-23", "The referenced identifier does not match the authenticated object.");
                    facts = null;
                    complete = false;
                }

                if (!unreadableFlow && subject is (FrenchStatusSubject.Invoice or FrenchStatusSubject.MandatoryInvoiceData or FrenchStatusSubject.EReportingIn or FrenchStatusSubject.EReportingRe or FrenchStatusSubject.LifecycleMessage))
                {
                    var groups = reference.Elements(Ram + "FormattedIssueDateTime").Take(2).ToArray();
                    var dates = groups.SelectMany(g => g.Elements(Qdt + "DateTimeString")).Take(2).ToArray();
                    if (groups.Length > 1 || dates.Length > 1 || dates.Any(d => d.HasElements)) complete = false;
                    else if (dates.Length == 0) Add("FR-PPF-G7-31", "The referenced object date is required.");
                    else
                    {
                        var date = dates[0];
                        var format = (string?)date.Attribute("format");
                        DateOnly parsed = default;
                        var valid = format == "102" && DateOnly.TryParseExact(date.Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed);
                        if (format == "204" && DateTime.TryParseExact(date.Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var timestamp))
                        { valid = true; parsed = DateOnly.FromDateTime(timestamp); }
                        var expectedDate = facts?.ReferencedDate;
                        var expectedTimestamp = facts?.ReferencedTimestamp;
                        var timeBased = subject is FrenchStatusSubject.EReportingIn or FrenchStatusSubject.EReportingRe or FrenchStatusSubject.LifecycleMessage;
                        DateTime expectedTime = default;
                        var expectedTimeValid = expectedTimestamp is not null && expectedTimestamp.Length == 14 &&
                            DateTime.TryParseExact(expectedTimestamp, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out expectedTime);
                        if (timeBased && expectedTimestamp is not null && !expectedTimeValid) { complete = false; expectedDate = null; }
                        if (timeBased && expectedTimeValid)
                        {
                            var timestampDate = DateOnly.FromDateTime(expectedTime);
                            if (expectedDate is not null && expectedDate.Value != timestampDate) { complete = false; expectedDate = null; expectedTimeValid = false; }
                            else expectedDate = timestampDate;
                        }
                        if (!valid) Add("FR-PPF-G7-31", "The referenced object date has an invalid value or format.");
                        else if (expectedDate is null) complete = false;
                        else if (parsed != expectedDate.Value) Add("FR-PPF-G7-31", "The referenced date differs from the authenticated object date.");
                        else if (timeBased && format == "204")
                        {
                            if (!expectedTimeValid) complete = false;
                            else if (!string.Equals(date.Value, expectedTimestamp, StringComparison.Ordinal))
                                Add("FR-PPF-G7-31", "The referenced timestamp differs from the authenticated object timestamp.");
                        }
                    }
                }
                if (reporting)
                {
                    var groups = reference.Elements(Ram + "ValiditySpecifiedPeriod").Take(2).ToArray();
                    if (groups.Length > 1) { complete = false; continue; }
                    var startGroups = groups.SelectMany(g => g.Elements(Ram + "StartDateTime")).Take(2).ToArray();
                    var endGroups = groups.SelectMany(g => g.Elements(Ram + "EndDateTime")).Take(2).ToArray();
                    var starts = startGroups.SelectMany(g => g.Elements(Udt + "DateTimeString")).Take(2).ToArray();
                    var ends = endGroups.SelectMany(g => g.Elements(Udt + "DateTimeString")).Take(2).ToArray();
                    if (startGroups.Length > 1 || endGroups.Length > 1 || starts.Length > 1 || ends.Length > 1 || starts.Any(d => d.HasElements) || ends.Any(d => d.HasElements))
                    { complete = false; continue; }
                    DateOnly start = default, end = default;
                    var valid = starts.Length == 1 && ends.Length == 1 &&
                        DateOnly.TryParseExact(starts[0].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out start) &&
                        DateOnly.TryParseExact(ends[0].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out end) &&
                        starts[0].Attribute("format") is not { Value: not "102" } && ends[0].Attribute("format") is not { Value: not "102" } && start <= end;
                    if (!valid) Add("FR-PPF-G7-35", "A reporting reference requires a valid ordered period.");
                    var expectedPeriod = facts?.ReportingPeriod;
                    if (expectedPeriod is null || expectedPeriod.End < expectedPeriod.Start) complete = false;
                    else if (valid && (start != expectedPeriod.Start || end != expectedPeriod.End))
                        Add("FR-PPF-G7-35", "The period differs from the authenticated reporting transmission.");
                }
                if (subject == FrenchStatusSubject.TransportFlow && idValid)
                {
                    var parts = facts?.FlowName;
                    if (unreadableFlow || parts is null || parts.InterfaceCode is null || parts.PartnerApplicationCode is null ||
                        parts.SenderApplicationCode is null || parts.Sequence is null || parts.FirstSeparator is null || parts.SecondSeparator is null)
                        complete = false;
                    else if (ids[0].Value != parts.InterfaceCode + parts.FirstSeparator + parts.PartnerApplicationCode + parts.SecondSeparator + parts.SenderApplicationCode + parts.Sequence)
                        complete = false;
                    else
                    {
                        if (CharacterCount(parts.InterfaceCode) != 8 || CharacterCount(parts.PartnerApplicationCode) != 6 || CharacterCount(parts.SenderApplicationCode) != 6 ||
                            parts.Sequence.Length != 19 || parts.Sequence.Any(c => c is not (>= '0' and <= '9') and not (>= 'A' and <= 'Z')))
                            Add("FR-PPF-G7-33", "The flow-name components do not have the required lengths or sequence characters.");
                        bool?[] checks = [parts.InterfaceMatchesFlow, parts.PartnerApplicationMatchesTransport, parts.SenderApplicationMatchesTransport, parts.SeparatorsMatchConvention];
                        if (checks.Any(value => value is null)) complete = false;
                        if (checks.Any(value => value == false))
                            Add("FR-PPF-G7-33", "The authenticated naming evidence does not match the flow or transport context.");
                    }
                }
            }
            if (!complete) issues.Add(new Issue("france-cdar-1.5", "information", "Subject-bound reference evidence, flow naming or reference data is missing or ambiguous.", "FR-PPF-G7-23"));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-cdar-1.5", "information", "The public-platform reference context could not be checked.", "FR-PPF-G7-23")]);
        }
    }
}
