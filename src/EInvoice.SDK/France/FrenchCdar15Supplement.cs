// Applies selected AFNOR XP Z12-012:2026 lifecycle checks in addition to a separately verified rule bundle.

using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Outcome of the explicitly listed supplemental checks; this is not full CDAR validation.</summary>
public sealed record FrenchCdar15SupplementResult(bool Complete, IReadOnlyList<Issue> Issues);

/// <summary>Independently supplied reporting period for a referenced flow 10 transmission.</summary>
public sealed record FrenchReportingPeriod15(DateOnly Start, DateOnly End);

/// <summary>Authenticated transport facts for one referenced irreceivable document.</summary>
public sealed record FrenchCdarTransportEvidence15(bool? HasSbdhEnvelope, string? OriginalFileName, string? SbdhInstanceId);

/// <summary>Authenticated invoice issue date and legal seller identifier for one CDAR reference.</summary>
public sealed record FrenchCdarInvoiceEvidence15(DateOnly? IssueDate, string? SellerLegalIdentifier);

/// <summary>
/// Checks selected CDAR message, sender and process codes, the 1.5 additions CDV-17 through CDV-20, and amount representation DEC-01.
/// Apply these checks alongside, not in place of, a compatible schema and business rule package.
/// The caller must specify whether the message is addressed to the French public platform.
/// </summary>
public static class FrenchCdar15Supplement
{
    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
    private static readonly XNamespace Qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";
    private static readonly HashSet<string> BusinessProcesses = new(StringComparer.Ordinal) { "REGULATED", "NON_REGULATED", "B2C", "B2CINT", "B2BINT", "OUTOFSCOPE" };
    private static readonly HashSet<string> InvoiceTypes = new(StringComparer.Ordinal)
    {
        "380", "389", "393", "501", "386", "500", "384", "471", "472", "473", "261", "262", "381", "396", "502", "503"
    };
    private static readonly HashSet<string> SenderRoles = new(StringComparer.Ordinal) { "BY", "DL", "SE", "AB", "SR", "WK", "PE", "PR", "II", "IV" };
    private static readonly HashSet<string> IssuerProcessingRoles = new(StringComparer.Ordinal) { "BY", "DL", "SE", "AB", "SR", "PE", "PR", "II", "IV" };
    private static readonly HashSet<string> ReasonRequiredStatuses = new(StringComparer.Ordinal) { "213", "210", "207", "206", "208", "501" };
    private static readonly HashSet<string> PublicInvoiceStatuses = new(StringComparer.Ordinal) { "200", "210", "212", "213", "501" };
    private static readonly HashSet<string> InvoiceStatuses = new(StringComparer.Ordinal)
    {
        "200", "201", "202", "203", "204", "205", "206", "207", "208", "209", "210", "211", "212", "213", "214",
        "220", "221", "224", "225", "226", "227", "228", "501"
    };
    internal static bool IsKnownInvoiceStatus(string status) => InvoiceStatuses.Contains(status);
    private static readonly HashSet<string> TransmissionStandardStatuses = new(StringComparer.Ordinal) { "10", "51", "43", "8", "48" };
    private static readonly HashSet<string> ProcessingStandardStatuses = new(StringComparer.Ordinal) { "45", "39", "37", "50", "49", "47", "46", "1", "5" };
    private static readonly HashSet<string> RequestedActions = new(StringComparer.Ordinal) { "NOA", "PIN", "NIN", "CNF", "CNP", "CNA", "OTH" };
    private static readonly HashSet<string> KnownCharacteristicTypes = new(StringComparer.Ordinal)
    {
        "MEN", "MPA", "RAP", "ESC", "RAB", "REM", "MAP", "MAPTTC", "MNA", "MNATTC", "CBB", "DIV", "DVA", "MAJ"
    };
    private static readonly HashSet<string> PublicAmountTypes = new(StringComparer.Ordinal)
        { "RAP", "ESC", "RAB", "REM", "MPA", "MEN" };
    private static readonly IReadOnlyDictionary<(string Type, string Status), string> KnownStandardStatuses =
        new Dictionary<(string, string), string>
        {
            [("305", "200")] = "10", [("305", "201")] = "51", [("305", "202")] = "43", [("305", "203")] = "48", [("305", "213")] = "8",
            [("23", "204")] = "45", [("23", "205")] = "1", [("23", "206")] = "49", [("23", "207")] = "46",
            [("23", "208")] = "39", [("23", "209")] = "37", [("23", "210")] = "50",
            [("23", "211")] = "47", [("23", "212")] = "47"
        };

    /// <summary>Checks the status timestamp's time basis against independently supplied evidence.</summary>
    /// <param name="timestampIsCet">Whether the status timestamp is expressed in CET, or null if unknown.</param>
    /// <remarks>The offset is not encoded in the mapped timestamp. The caller must authenticate the evidence and associate it with this message.</remarks>
    public static FrenchCdar15SupplementResult CheckStatusTimestampContext(byte[] xml, bool? timestampIsCet)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse") return Incomplete("The document is not a CDAR message.");
            var acknowledgements = root.Elements(Rsm + "AcknowledgementDocument").Take(2).ToArray();
            var groups = acknowledgements.Length == 1 ? acknowledgements[0].Elements(Ram + "IssueDateTime").Take(2).ToArray() : [];
            var values = groups.Length == 1 ? groups[0].Elements(Udt + "DateTimeString").Take(2).ToArray() : [];
            if (values.Length != 1 || values[0].HasElements || (string?)values[0].Attribute("format") != "204" || !ValidDate(values[0].Value, "yyyyMMddHHmmss"))
                return new(false, [new Issue("france-cdar-1.5", "information", "The status timestamp is missing, invalid or ambiguous.", "BR-FR-CDV-18")]);
            if (timestampIsCet is null)
                return new(false, [new Issue("france-cdar-1.5", "information", "Independent evidence of the status timestamp's CET time basis is required.", "BR-FR-CDV-18")]);
            return timestampIsCet.Value ? new(true, []) :
                new(true, [new Issue("france-cdar-1.5", "error", "The supplied context states that the status timestamp is not expressed in CET.", "BR-FR-CDV-18")]);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return Incomplete("The status timestamp context could not be checked.");
        }
    }

    /// <summary>Compares CDAR invoice issue dates with caller-supplied invoice dates keyed by invoice ID.</summary>
    /// <remarks>The caller must authenticate the invoice data; status 501 refers to an unreadable flow rather than an invoice.</remarks>
    public static FrenchCdar15SupplementResult CheckInvoiceDates(byte[] xml, IReadOnlyDictionary<string, DateOnly> invoiceDates)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(invoiceDates);
        try
        {
            if (invoiceDates.Count > 10_000) return Incomplete("Too many invoice dates.");
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse") return Incomplete("The document is not a CDAR message.");
            if (root.Elements(Rsm + "AcknowledgementDocument").Take(2).Count() != 1) return Incomplete("The CDAR acknowledgement is missing or ambiguous.");
            var references = root.Element(Rsm + "AcknowledgementDocument")?.Elements(Ram + "ReferenceReferencedDocument").ToArray() ?? [];
            if (references.Length == 0) return Incomplete("The CDAR message has no referenced invoice.");
            var issues = new List<Issue>();
            var idCounts = ReferenceIdCounts(references);
            var complete = true;
            foreach (var reference in references)
            {
                var statuses = reference.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                if (statuses.Length != 1 || statuses[0].HasElements || string.IsNullOrWhiteSpace(statuses[0].Value))
                { complete = false; continue; }
                if (statuses[0].Value == "501") continue;
                var ids = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                if (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value) || idCounts[ids[0].Value] != 1)
                { complete = false; continue; }
                if (!invoiceDates.TryGetValue(ids[0].Value, out var expected)) { complete = false; continue; }
                var dateGroups = reference.Elements(Ram + "FormattedIssueDateTime").Take(2).ToArray();
                if (dateGroups.Length > 1) { complete = false; continue; }
                var dateValues = dateGroups.SelectMany(g => g.Elements(Qdt + "DateTimeString")).Take(2).ToArray();
                if (dateValues.Length > 1 || dateValues.Any(x => x.HasElements)) { complete = false; continue; }
                var date = dateValues.SingleOrDefault();
                var format = (string?)date?.Attribute("format");
                DateOnly parsed;
                var valid = date is not null && ((format == "102" && DateOnly.TryParseExact(date.Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed) && parsed == expected) ||
                    (format == "204" && DateTime.TryParseExact(date.Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var timestamp) && DateOnly.FromDateTime(timestamp) == expected));
                if (!valid)
                {
                    if (issues.Count >= 1000) return Truncated(issues, "The invoice date diagnostic limit was exceeded.");
                    issues.Add(new Issue("france-cdar-1.5", "error", "The CDAR issue date does not match the supplied invoice date.", "FR-PPF-G7-31"));
                }
            }
            if (!complete)
            {
                if (issues.Count >= 1000) return Truncated(issues, "The invoice date diagnostic limit was exceeded.");
                issues.Add(new Issue("france-cdar-1.5", "information", "A referenced invoice date or its context is missing or ambiguous.", "FR-PPF-G7-31"));
            }
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return Incomplete("The referenced invoice dates could not be checked.");
        }
    }

    /// <summary>Compares each referenced invoice seller with caller-supplied legal identifiers keyed by invoice ID.</summary>
    public static FrenchCdar15SupplementResult CheckSellerReferences(byte[] xml, IReadOnlyDictionary<string, string> invoiceSellerIds)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(invoiceSellerIds);
        try
        {
            if (invoiceSellerIds.Count > 10_000) return Incomplete("Too many invoice seller identifiers.");
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse") return Incomplete("The document is not a CDAR message.");
            if (root.Elements(Rsm + "AcknowledgementDocument").Take(2).Count() != 1) return Incomplete("The CDAR acknowledgement is missing or ambiguous.");
            var references = root.Element(Rsm + "AcknowledgementDocument")?.Elements(Ram + "ReferenceReferencedDocument").ToArray() ?? [];
            if (references.Length == 0) return Incomplete("The CDAR message has no referenced invoice.");
            var issues = new List<Issue>();
            var idCounts = ReferenceIdCounts(references);
            var complete = true;
            foreach (var reference in references)
            {
                var statuses = reference.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                if (statuses.Length != 1 || statuses[0].HasElements || string.IsNullOrWhiteSpace(statuses[0].Value))
                { complete = false; continue; }
                var sellerGroups = reference.Elements(Ram + "IssuerTradeParty").Take(2).ToArray();
                if (sellerGroups.Length > 1) { complete = false; continue; }
                if (statuses[0].Value == "501" && !(sellerGroups.SingleOrDefault()?.Elements(Ram + "GlobalID") ?? []).Any()) continue;
                var ids = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                if (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value) || idCounts[ids[0].Value] != 1)
                { complete = false; continue; }
                if (!invoiceSellerIds.TryGetValue(ids[0].Value, out var expected) || string.IsNullOrWhiteSpace(expected) || expected.Length > 256)
                {
                    complete = false;
                    continue;
                }
                var sellers = (sellerGroups.SingleOrDefault()?.Elements(Ram + "GlobalID") ?? []).ToArray();
                if (!sellers.Any(id => !id.HasElements && string.Equals(id.Value, expected, StringComparison.Ordinal)))
                {
                    if (sellers.Any(id => id.HasElements)) { complete = false; continue; }
                    if (issues.Count >= 1000) return Truncated(issues, "The seller diagnostic limit was exceeded.");
                    issues.Add(new Issue("france-cdar-1.5", "error", "The referenced seller does not match the supplied invoice seller.", "BR-FR-CDV-13"));
                }
            }
            if (!complete)
            {
                if (issues.Count >= 1000) return Truncated(issues, "The seller diagnostic limit was exceeded.");
                issues.Add(new Issue("france-cdar-1.5", "information", "A referenced invoice seller or its context is missing or ambiguous.", "BR-FR-CDV-13"));
            }
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return Incomplete("The referenced invoice sellers could not be checked.");
        }
    }

    /// <summary>Checks invoice facts per one-based reference position in the captured acknowledgement.</summary>
    /// <remarks>The caller must authenticate each invoice and bind it to the exact message and reference position.</remarks>
    public static FrenchCdar15SupplementResult CheckInvoiceReferences(byte[] xml, IReadOnlyDictionary<int, FrenchCdarInvoiceEvidence15> evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(evidence);
        try
        {
            if (evidence.Count > 10_000 || evidence.Keys.Any(k => k <= 0)) return Incomplete("Invalid invoice evidence positions.");
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse") return Incomplete("The document is not a CDAR message.");
            var acknowledgements = root.Elements(Rsm + "AcknowledgementDocument").Take(2).ToArray();
            if (acknowledgements.Length != 1) return Incomplete("The CDAR acknowledgement is missing or ambiguous.");
            var references = acknowledgements[0].Elements(Ram + "ReferenceReferencedDocument").ToArray();
            if (references.Length == 0) return Incomplete("The CDAR message has no referenced invoice.");
            var issues = new List<Issue>();
            var complete = !evidence.Keys.Any(k => k > references.Length);
            for (var i = 0; i < references.Length; i++)
            {
                var reference = references[i];
                var statuses = reference.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                if (statuses.Length != 1 || statuses[0].HasElements || string.IsNullOrWhiteSpace(statuses[0].Value)) { complete = false; continue; }
                var sellerGroups = reference.Elements(Ram + "IssuerTradeParty").Take(2).ToArray();
                var sellerAmbiguous = sellerGroups.Length > 1;
                if (sellerAmbiguous) complete = false;
                XElement[] sellerIds = sellerAmbiguous ? [] : sellerGroups.SelectMany(g => g.Elements(Ram + "GlobalID")).ToArray();
                var needDate = statuses[0].Value != "501";
                var needSeller = needDate || sellerIds.Length > 0;
                if (!needDate && !needSeller) continue;
                if (!evidence.TryGetValue(i + 1, out var facts) || facts is null) { complete = false; continue; }
                if (needDate)
                {
                    var groups = reference.Elements(Ram + "FormattedIssueDateTime").Take(2).ToArray();
                    var dates = groups.SelectMany(g => g.Elements(Qdt + "DateTimeString")).Take(2).ToArray();
                    if (groups.Length > 1 || dates.Length > 1 || dates.Any(d => d.HasElements)) complete = false;
                    else if (facts.IssueDate is null) complete = false;
                    else
                    {
                        var value = dates.SingleOrDefault();
                        var format = (string?)value?.Attribute("format");
                        var matches = value is not null &&
                            ((format == "102" && DateOnly.TryParseExact(value.Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) && date == facts.IssueDate) ||
                             (format == "204" && DateTime.TryParseExact(value.Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) && DateOnly.FromDateTime(time) == facts.IssueDate));
                        if (!matches)
                        {
                            if (issues.Count >= 999) return Truncated(issues, "The invoice evidence diagnostic limit was exceeded.");
                            issues.Add(new Issue("france-cdar-1.5", "error", "The referenced date does not match its invoice evidence.", "FR-PPF-G7-31"));
                        }
                    }
                }
                if (!needSeller || sellerAmbiguous) continue;
                if (string.IsNullOrWhiteSpace(facts.SellerLegalIdentifier) || facts.SellerLegalIdentifier.Length > 256) { complete = false; continue; }
                if (sellerIds.Any(id => !id.HasElements && id.Value == facts.SellerLegalIdentifier)) continue;
                if (sellerIds.Any(id => id.HasElements)) { complete = false; continue; }
                if (issues.Count >= 999) return Truncated(issues, "The invoice evidence diagnostic limit was exceeded.");
                issues.Add(new Issue("france-cdar-1.5", "error", "The referenced seller does not match its invoice evidence.", "BR-FR-CDV-13"));
            }
            if (!complete) issues.Add(new Issue("france-cdar-1.5", "information", "Invoice evidence or reference context is missing or ambiguous."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return Incomplete("The referenced invoice evidence could not be checked.");
        }
    }

    /// <summary>Checks G7.35 against caller-supplied flow 10 periods keyed by referenced transmission ID.</summary>
    /// <remarks>The caller must authenticate the periods and use this only for reporting-transmission CDAR messages.</remarks>
    public static FrenchCdar15SupplementResult CheckReportingPeriods(byte[] xml, IReadOnlyDictionary<string, FrenchReportingPeriod15> periods)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(periods);
        try
        {
            if (periods.Count > 10_000) return Incomplete("Too many reporting periods.");
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse") return Incomplete("The document is not a CDAR message.");
            if (root.Elements(Rsm + "AcknowledgementDocument").Take(2).Count() != 1) return Incomplete("The CDAR acknowledgement is missing or ambiguous.");
            var references = root.Element(Rsm + "AcknowledgementDocument")?.Elements(Ram + "ReferenceReferencedDocument").ToArray() ?? [];
            if (references.Length == 0) return Incomplete("The CDAR message has no referenced transmission.");
            var issues = new List<Issue>();
            var complete = true;
            var idCounts = ReferenceIdCounts(references);
            foreach (var reference in references)
            {
                var ids = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                if (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value))
                { complete = false; continue; }
                var identifierCharacters = 0;
                foreach (var _ in ids[0].Value.EnumerateRunes()) identifierCharacters++;
                if (identifierCharacters > 50)
                {
                    if (issues.Count >= 1000) return Truncated(issues, "The reporting period diagnostic limit was exceeded.");
                    issues.Add(new Issue("france-cdar-1.5", "error", "A reporting transmission identifier cannot exceed 50 characters.", "FR-PPF-G7-34"));
                }
                var groups = reference.Elements(Ram + "ValiditySpecifiedPeriod").Take(2).ToArray();
                if (groups.Length > 1) { complete = false; continue; }
                var group = groups.SingleOrDefault();
                var starts = group?.Elements(Ram + "StartDateTime").SelectMany(e => e.Elements(Udt + "DateTimeString")).Take(2).ToArray() ?? [];
                var ends = group?.Elements(Ram + "EndDateTime").SelectMany(e => e.Elements(Udt + "DateTimeString")).Take(2).ToArray() ?? [];
                if (starts.Length > 1 || ends.Length > 1 || starts.Any(x => x.HasElements) || ends.Any(x => x.HasElements))
                { complete = false; continue; }
                DateOnly start = default, end = default;
                var invalidDates = starts.Length != 1 || ends.Length != 1 ||
                    !DateOnly.TryParseExact(starts[0].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out start) ||
                    !DateOnly.TryParseExact(ends[0].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out end) ||
                    starts[0].Attribute("format") is { Value: not "102" } || ends[0].Attribute("format") is { Value: not "102" } || end < start;
                if (invalidDates)
                {
                    if (issues.Count >= 1000) return Truncated(issues, "The reporting period diagnostic limit was exceeded.");
                    issues.Add(new Issue("france-cdar-1.5", "error", "The CDAR reporting period must contain valid ordered dates in the required format.", "FR-PPF-G7-35"));
                }
                if (idCounts[ids[0].Value] != 1) { complete = false; continue; }
                if (!periods.TryGetValue(ids[0].Value, out var expected) || expected is null || expected.End < expected.Start)
                { complete = false; continue; }
                if (!invalidDates && (start != expected.Start || end != expected.End))
                {
                    if (issues.Count >= 1000) return Truncated(issues, "The reporting period diagnostic limit was exceeded.");
                    issues.Add(new Issue("france-cdar-1.5", "error", "The CDAR reporting period does not match the supplied transmission period.", "FR-PPF-G7-35"));
                }
            }
            if (!complete)
            {
                if (issues.Count >= 1000) return Truncated(issues, "The reporting period diagnostic limit was exceeded.");
                issues.Add(new Issue("france-cdar-1.5", "information", "A referenced reporting period or its context is missing or ambiguous.", "FR-PPF-G7-35"));
            }
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return Incomplete("The reporting periods could not be checked.");
        }
    }

    /// <summary>
    /// Checks the required reference identifier. Legacy filename and SBDH arguments do not
    /// establish whether an envelope was used; use CheckIrreceivableReferences for that check.
    /// </summary>
    public static FrenchCdar15SupplementResult CheckIrreceivableReference(byte[] xml, string? fileName, string? sbdhInstanceId)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse") return Incomplete("The document is not a CDAR message.");
            if (root.Elements(Rsm + "AcknowledgementDocument").Take(2).Count() != 1) return Incomplete("The CDAR acknowledgement is missing or ambiguous.");
            var references = root.Element(Rsm + "AcknowledgementDocument")?.Elements(Ram + "ReferenceReferencedDocument").ToArray() ?? [];
            if (references.Length == 0) return Incomplete("The CDAR message has no referenced document.");
            var issues = new List<Issue>();
            var complete = true;
            foreach (var reference in references)
            {
                var identifiers = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                if (identifiers.Length > 1 || identifiers.Any(id => id.HasElements)) { complete = false; continue; }
                var identifier = identifiers.SingleOrDefault()?.Value;
                var referenceStatusValues = reference.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                var statusAmbiguous = referenceStatusValues.Length != 1 || referenceStatusValues.Any(s => s.HasElements || string.IsNullOrWhiteSpace(s.Value));
                if (statusAmbiguous) complete = false;
                var status = statusAmbiguous ? null : referenceStatusValues.SingleOrDefault()?.Value;
                var valid = !string.IsNullOrWhiteSpace(identifier);
                if (valid && statusAmbiguous) continue;
                if (valid && status == "501")
                {
                    // The legacy arguments do not prove whether this particular reference
                    // came in an SBDH envelope. The explicit per-reference API does.
                    complete = false;
                    continue;
                }
                if (!valid)
                {
                    if (issues.Count >= 1000) return Truncated(issues, "The CDAR diagnostic limit was exceeded.");
                    issues.Add(new Issue("france-cdar-1.5", "error", "The referenced document identifier does not match the transport context.", "BR-FR-CDV-10"));
                }
            }
            if (!complete)
            {
                if (issues.Count >= 1000) return Truncated(issues, "The CDAR diagnostic limit was exceeded.");
                issues.Add(new Issue("france-cdar-1.5", "information", "A reference identifier, status or transport context is missing or ambiguous.", "BR-FR-CDV-10"));
            }
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return Incomplete("The CDAR reference check could not be completed.");
        }
    }

    /// <summary>Checks transport facts per reference, using one-based positions in the captured acknowledgement.</summary>
    /// <remarks>The caller must authenticate each entry and bind it to the exact input and reference position.</remarks>
    public static FrenchCdar15SupplementResult CheckIrreceivableReferences(byte[] xml, IReadOnlyDictionary<int, FrenchCdarTransportEvidence15> evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(evidence);
        try
        {
            if (evidence.Count > 10_000 || evidence.Keys.Any(k => k <= 0)) return Incomplete("Invalid transport evidence positions.");
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse") return Incomplete("The document is not a CDAR message.");
            var acknowledgements = root.Elements(Rsm + "AcknowledgementDocument").Take(2).ToArray();
            if (acknowledgements.Length != 1) return Incomplete("The CDAR acknowledgement is missing or ambiguous.");
            var references = acknowledgements[0].Elements(Ram + "ReferenceReferencedDocument").ToArray();
            if (references.Length == 0) return Incomplete("The CDAR message has no referenced document.");
            var issues = new List<Issue>();
            var complete = true;
            if (evidence.Keys.Any(k => k > references.Length)) complete = false;
            for (var i = 0; i < references.Length; i++)
            {
                var reference = references[i];
                var ids = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                if (ids.Length > 1 || ids.Any(id => id.HasElements)) { complete = false; continue; }
                if (ids.Length == 0 || string.IsNullOrWhiteSpace(ids[0].Value))
                {
                    if (issues.Count >= 999) return Truncated(issues, "The CDAR transport diagnostic limit was exceeded.");
                    issues.Add(new Issue("france-cdar-1.5", "error", "A referenced document identifier is required.", "BR-FR-CDV-10"));
                    continue;
                }
                var statuses = reference.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                if (statuses.Length != 1 || statuses[0].HasElements || string.IsNullOrWhiteSpace(statuses[0].Value)) { complete = false; continue; }
                if (statuses[0].Value != "501") continue;
                if (!evidence.TryGetValue(i + 1, out var facts) || facts is null || facts.HasSbdhEnvelope is null)
                { complete = false; continue; }
                var expected = facts.HasSbdhEnvelope.Value
                    ? string.IsNullOrWhiteSpace(facts.SbdhInstanceId) ? null : "SBDHDI_" + facts.SbdhInstanceId
                    : facts.OriginalFileName;
                if (string.IsNullOrWhiteSpace(expected) || expected.Length > 10_000) { complete = false; continue; }
                if (!string.Equals(ids[0].Value, expected, StringComparison.Ordinal))
                {
                    if (issues.Count >= 999) return Truncated(issues, "The CDAR transport diagnostic limit was exceeded.");
                    issues.Add(new Issue("france-cdar-1.5", "error", "The referenced document identifier does not match its transport evidence.", "BR-FR-CDV-10"));
                }
            }
            if (!complete) issues.Add(new Issue("france-cdar-1.5", "information", "Transport evidence or reference context is missing or ambiguous.", "BR-FR-CDV-10"));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return Incomplete("The CDAR transport evidence could not be checked.");
        }
    }

    /// <summary>Compares CDAR seller identifiers with an independently obtained identifier from the referenced invoice.</summary>
    public static FrenchCdar15SupplementResult CheckSellerReference(byte[] xml, string? invoiceSellerId)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse") return Incomplete("The document is not a CDAR message.");
            if (root.Elements(Rsm + "AcknowledgementDocument").Take(2).Count() != 1) return Incomplete("The CDAR acknowledgement is missing or ambiguous.");
            var references = root.Element(Rsm + "AcknowledgementDocument")?.Elements(Ram + "ReferenceReferencedDocument").ToArray() ?? [];
            if (references.Length == 0) return Incomplete("The CDAR message has no referenced document.");
            if (references.Length != 1) return Incomplete("A single seller identifier cannot be bound to multiple referenced documents; supply seller identifiers keyed by invoice ID.");
            var applicable = new List<XElement>();
            var ambiguous = false;
            foreach (var reference in references)
            {
                var statuses = reference.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                if (statuses.Length != 1 || statuses[0].HasElements || string.IsNullOrWhiteSpace(statuses[0].Value))
                { ambiguous = true; continue; }
                if (reference.Elements(Ram + "IssuerTradeParty").Take(2).Count() > 1) { ambiguous = true; continue; }
                if (statuses[0].Value != "501" || (reference.Element(Ram + "IssuerTradeParty")?.Elements(Ram + "GlobalID") ?? []).Any())
                    applicable.Add(reference);
            }
            if (applicable.Count == 0) return ambiguous ? Incomplete("The reference status is missing or ambiguous.") : new(true, []);
            if (string.IsNullOrWhiteSpace(invoiceSellerId) || invoiceSellerId.Length > 256)
                return Incomplete("An independently obtained invoice seller identifier is required.");
            var issues = new List<Issue>();
            foreach (var reference in applicable)
            {
                var sellers = (reference.Element(Ram + "IssuerTradeParty")?.Elements(Ram + "GlobalID") ?? []).ToArray();
                if (sellers.Any(id => !id.HasElements && id.Value == invoiceSellerId)) continue;
                if (sellers.Any(id => id.HasElements)) { ambiguous = true; continue; }
                if (issues.Count >= 1000) return Truncated(issues, "The CDAR diagnostic limit was exceeded.");
                issues.Add(new Issue("france-cdar-1.5", "error", "The referenced seller identifiers do not match the supplied invoice seller identifier.", "BR-FR-CDV-13"));
            }
            if (ambiguous)
            {
                if (issues.Count >= 1000) return Truncated(issues, "The CDAR diagnostic limit was exceeded.");
                issues.Add(new Issue("france-cdar-1.5", "information", "A reference status or seller identifier is missing or ambiguous.", "BR-FR-CDV-13"));
            }
            return new(!ambiguous, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete("The CDAR seller comparison could not be completed."); }
    }

    public static FrenchCdar15SupplementResult Check(byte[] xml, bool addressedToPublicPlatform) => Check(xml, addressedToPublicPlatform, null);

    /// <summary>Checks the supplement with independently established, message-bound reason evidence.</summary>
    public static FrenchCdar15SupplementResult Check(byte[] xml, bool addressedToPublicPlatform, FrenchCdar15ReasonEvidence? reasonEvidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes)
            return Incomplete("The document exceeds the input limit.");
        if (FrenchCdarPublicStatuses.HasNonInvoiceObject(xml))
            return Incomplete("Invoice lifecycle checks do not assess non-invoice objects.");
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse")
                return Incomplete("The document is not a CDAR message.");
            var statusEvents = FrenchCdar15ReasonContext.BindEvents(xml, root, reasonEvidence);
            var statusDetails = FrenchCdar15ReasonContext.BindDetails(xml, root, reasonEvidence);
            if (root.Elements(Rsm + "AcknowledgementDocument").Take(2).Count() > 1 ||
                root.Elements(Rsm + "ExchangedDocument").Take(2).Count() > 1 ||
                root.Elements(Rsm + "ExchangedDocumentContext").Take(2).Count() > 1 ||
                root.Elements(Rsm + "ExchangedDocument").SelectMany(e => e.Elements(Ram + "SenderTradeParty")).Take(2).Count() > 1 ||
                root.Elements(Rsm + "ExchangedDocument").SelectMany(e => e.Elements(Ram + "IssuerTradeParty")).Take(2).Count() > 1)
                return Incomplete("A singleton CDAR message group is ambiguous.");
            var findings = new List<Issue>();
            var complete = true;
            var truncated = false;
            void Emit(Issue issue)
            {
                if (findings.Count < 999) findings.Add(issue);
                else
                {
                    complete = false;
                    if (issue.Severity == "error" && !findings.Any(i => i.Severity == "error")) findings[998] = issue;
                    if (!truncated)
                    {
                        truncated = true;
                        findings.Add(new Issue("france-cdar-1.5", "information", "CDAR diagnostics were truncated."));
                    }
                }
            }
            void Add(string rule, string message, XObject location)
            {
                var line = location as IXmlLineInfo;
                Emit(new Issue("france-cdar-1.5", "error", message, rule)
                {
                    Line = line is not null && line.HasLineInfo() ? line.LineNumber : null,
                    Column = line is not null && line.HasLineInfo() ? line.LinePosition : null
                });
            }
            void CheckIdentifierLengths(IEnumerable<XElement> elements, int maximum, string field)
            {
                // Annex A states these lengths for public-platform exchange.
                if (!addressedToPublicPlatform) return;
                foreach (var element in elements)
                {
                    if (element.HasElements) { complete = false; continue; }
                    var characters = 0;
                    foreach (var _ in element.Value.EnumerateRunes()) characters++;
                    if (characters > maximum)
                        Add("AFNOR-1.5-LENGTH-" + field, $"{field} exceeds {maximum} characters.", element);
                }
            }
            void CheckPublicCollection(XElement[] collected, XObject location)
            {
                if (!addressedToPublicPlatform) return;
                if (collected.Length == 0 || collected.Any(c =>
                    !(c.Elements(Ram + "ValueDateTime").Elements(Udt + "DateTimeString")).Any(d => !d.HasElements && !string.IsNullOrWhiteSpace(d.Value))))
                    Add("FR-PPF-G7-36", "A collected payment requires MEN details with a collection date.", location);
                if (collected.Length == 0 || collected.Any(c =>
                    !c.Elements(Ram + "ValuePercent").Any(p => !p.HasElements && !string.IsNullOrWhiteSpace(p.Value))))
                    Add("FR-PPF-G7-45", "A collected payment must be allocated by VAT rate.", location);
            }
            var acknowledgement = root.Element(Rsm + "AcknowledgementDocument");
            if (addressedToPublicPlatform && (acknowledgement?.Descendants(Ram + "AttachmentBinaryObject").Any() ?? false))
                Add("FR-PPF-G7-49", "The public platform does not accept attachments in a lifecycle message.", acknowledgement ?? root);
            var context = root.Element(Rsm + "ExchangedDocumentContext");
            var profileId = (string?)context?.Element(Ram + "GuidelineSpecifiedDocumentContextParameter")?.Element(Ram + "ID");
            var exchanged = root.Element(Rsm + "ExchangedDocument");
            CheckIdentifierLengths(exchanged?.Elements(Ram + "ID") ?? [], 50, "MDT-4");
            CheckIdentifierLengths(exchanged?.Elements(Ram + "Name") ?? [], 150, "MDT-5");
            CheckIdentifierLengths(acknowledgement?.Elements(Ram + "ID") ?? [], 50, "MDT-75");
            CheckIdentifierLengths(acknowledgement?.Elements(Ram + "Name") ?? [], 150, "MDT-76");
            foreach (var party in (exchanged?.Elements() ?? []).Where(p => p.Name == Ram + "SenderTradeParty" || p.Name == Ram + "IssuerTradeParty" || p.Name == Ram + "RecipientTradeParty"))
            {
                var field = party.Name == Ram + "SenderTradeParty" ? "MDT-19" : party.Name == Ram + "IssuerTradeParty" ? "MDT-38" : "MDT-57";
                CheckIdentifierLengths(party.Elements(Ram + "GlobalID"), 100, field);
                field = party.Name == Ram + "SenderTradeParty" ? "MDT-17" : party.Name == Ram + "IssuerTradeParty" ? "MDT-36" : "MDT-55";
                CheckIdentifierLengths(party.Elements(Ram + "ID"), 100, field);
                field = party.Name == Ram + "SenderTradeParty" ? "MDT-35" : party.Name == Ram + "IssuerTradeParty" ? "MDT-54" : "MDT-73";
                CheckIdentifierLengths(party.Elements(Ram + "URIUniversalCommunication").SelectMany(c => c.Elements(Ram + "URIID")), 100, field);
                field = party.Name == Ram + "SenderTradeParty" ? "MDT-20" : party.Name == Ram + "IssuerTradeParty" ? "MDT-39" : "MDT-58";
                CheckIdentifierLengths(party.Elements(Ram + "Name"), 150, field);
                var contacts = party.Elements(Ram + "DefinedTradeContact");
                if (party.Name == Ram + "SenderTradeParty")
                {
                    CheckIdentifierLengths(contacts.Elements(Ram + "PersonName"), 99, "MDT-22");
                    CheckIdentifierLengths(contacts.Elements(Ram + "DepartmentName"), 99, "MDT-23");
                    CheckIdentifierLengths(contacts.Elements(Ram + "TelephoneUniversalCommunication").Elements(Ram + "CompleteNumber"), 15, "MDT-25");
                    CheckIdentifierLengths(contacts.Elements(Ram + "EmailURIUniversalCommunication").Elements(Ram + "URIID"), 50, "MDT-27");
                }
                else if (party.Name == Ram + "IssuerTradeParty")
                    CheckIdentifierLengths(contacts.Elements(Ram + "EmailURIUniversalCommunication").Elements(Ram + "URIID"), 50, "MDT-46");
            }
            void CheckPlatformTimestamp(IEnumerable<XElement> groups)
            {
                if (!addressedToPublicPlatform) return;
                var selected = groups.Take(2).ToArray();
                if (selected.Length > 1) { complete = false; return; }
                if (selected.Length == 0) return;
                var group = selected[0];
                var values = group.Elements(Udt + "DateTimeString").Take(2).ToArray();
                if (values.Length > 1 || values.Any(value => value.HasElements)) { complete = false; return; }
                if (values.Length != 1 || (string?)values[0].Attribute("format") != "204" || !ValidDate(values[0].Value, "yyyyMMddHHmmss"))
                    Add("FR-PPF-G7-06", "A public-platform timestamp requires a valid yyyyMMddHHmmss value and format 204.", group);
            }
            void CheckMappedTimestamp(IEnumerable<XElement> groups, string field, bool formatRequired)
            {
                var selected = groups.Take(2).ToArray();
                if (selected.Length > 1) { complete = false; return; }
                if (selected.Length == 0) return;
                var values = selected[0].Elements(Udt + "DateTimeString").Take(2).ToArray();
                if (values.Length > 1 || values.Any(v => v.HasElements)) { complete = false; return; }
                if (values.Length == 0 || !ValidDate(values[0].Value, "yyyyMMddHHmmss") ||
                    (formatRequired ? (string?)values[0].Attribute("format") != "204" : values[0].Attribute("format") is { Value: not "204" }))
                    Add("AFNOR-1.5-TIMESTAMP-" + field, "The timestamp must have a valid yyyyMMddHHmmss value and the mapped format code 204.", selected[0]);
            }
            CheckMappedTimestamp(exchanged?.Elements(Ram + "IssueDateTime") ?? [], "MDT-8", true);
            CheckMappedTimestamp(acknowledgement?.Elements(Ram + "IssueDateTime") ?? [], "MDT-78", true);
            CheckPlatformTimestamp(exchanged?.Elements(Ram + "IssueDateTime") ?? []);
            CheckPlatformTimestamp(acknowledgement?.Elements(Ram + "IssueDateTime") ?? []);
            if (string.IsNullOrWhiteSpace(profileId))
                Add("BR-FR-CDV-01", "A lifecycle profile identifier is required.", context ?? root);
            else if (profileId != (addressedToPublicPlatform ? "urn.cpro.gouv.fr:1p0:CDV:einvoicingF2" : "urn.cpro.gouv.fr:1p0:CDV:invoice"))
                Add("BR-FR-CDV-02", "The lifecycle profile identifier does not match the recipient context.", context ?? root);
            if (string.IsNullOrWhiteSpace((string?)exchanged?.Element(Ram + "ID")))
                Add("BR-FR-CDV-03", "A lifecycle message identifier is required.", exchanged ?? root);
            if (exchanged?.Element(Ram + "IssueDateTime") is null)
                Add("BR-FR-CDV-04", "A lifecycle message issue timestamp group is required.", exchanged ?? root);
            if (exchanged?.Element(Ram + "SenderTradeParty") is null)
                Add("BR-FR-CDV-05", "A lifecycle message sender is required.", exchanged ?? root);
            var messageType = FrenchCdar15Ambiguity.SingleValue(acknowledgement?.Elements(Ram + "TypeCode") ?? [], out var typeAmbiguous);
            if (typeAmbiguous) complete = false;
            var sender = exchanged?.Element(Ram + "SenderTradeParty");
            string? PartyRole(XElement? party, out bool ambiguous)
            {
                var roles = party?.Elements(Ram + "RoleCode").Take(2).ToArray() ?? [];
                ambiguous = roles.Length > 1 || roles.Any(r => r.HasElements);
                if (ambiguous) complete = false;
                return ambiguous ? null : roles.SingleOrDefault()?.Value;
            }
            var senderRole = PartyRole(sender, out var senderRoleAmbiguous);
            if (addressedToPublicPlatform && !senderRoleAmbiguous && senderRole != "WK")
                Add("FR-PPF-G7-51", "A message sent to the public platform requires a platform sender role.", sender ?? root);
            var senderIdentifiers = (sender?.Elements(Ram + "GlobalID") ?? []).Where(id => (string?)id.Attribute("schemeID") == "0238").ToArray();
            if (addressedToPublicPlatform && !senderIdentifiers.Any(id =>
                !id.HasElements && id.Value.Length == 4 && id.Value.All(c => c is >= '0' and <= '9')))
            {
                if (senderIdentifiers.Any(id => id.HasElements)) complete = false;
                else Add("FR-PPF-G7-54", "A message sent to the public platform requires a four-digit platform sender identifier under scheme 0238.", sender ?? root);
            }
            var senderPlatformId = FrenchCdar15Ambiguity.HasPlatformIdentifier(sender?.Elements(Ram + "GlobalID") ?? []);
            // A wrong or absent identifier does not establish the actual party's
            // identity. G7.55 separately checks the inconsistent identifier.
            var platformSender = senderRole == "DFH";
            if (platformSender)
            {
                complete = false;
                Emit(new Issue("france-cdar-1.5", "information", senderPlatformId == true
                    ? "The sender role list excludes DFH while the platform identification rule requires it."
                    : "The sender role and platform identity require clarification.", "BR-FR-CDV-CL-02"));
            }
            if (!senderRoleAmbiguous && string.IsNullOrWhiteSpace(senderRole))
                Add("BR-FR-CDV-06", "The lifecycle message requires a sender role.", root);
            if (!typeAmbiguous && messageType is not ("23" or "305"))
                Add("BR-FR-CDV-09", "The lifecycle message type must be 23 or 305.", acknowledgement ?? root);
            else if (!typeAmbiguous && messageType is ("23" or "305") && !string.IsNullOrWhiteSpace(senderRole) && !platformSender && (messageType == "305" ? senderRole != "WK" : !SenderRoles.Contains(senderRole)))
                Add("BR-FR-CDV-CL-02", "The sender role is not permitted for this lifecycle message type.", root);
            else if (typeAmbiguous && !string.IsNullOrWhiteSpace(senderRole) && !platformSender && !SenderRoles.Contains(senderRole))
            {
                var possibleTypes = acknowledgement?.Elements(Ram + "TypeCode").Take(10001).ToArray() ?? [];
                if (possibleTypes.Length is > 0 and <= 10000 && possibleTypes.All(t => !t.HasElements && t.Value is "23" or "305"))
                    Add("BR-FR-CDV-CL-02", "The sender role is not permitted for any of the supplied lifecycle message types.", root);
            }
            if (senderRoleAmbiguous)
            {
                var possibleRoles = sender?.Elements(Ram + "RoleCode").Take(10001).ToArray() ?? [];
                var possibleTypes = acknowledgement?.Elements(Ram + "TypeCode").Take(10001).ToArray() ?? [];
                if (possibleRoles.Length is > 0 and <= 10000 && possibleTypes.Length is > 0 and <= 10000 &&
                    possibleTypes.All(t => !t.HasElements && t.Value is "23" or "305") &&
                    possibleRoles.All(r => !r.HasElements && !string.IsNullOrWhiteSpace(r.Value) && r.Value != "DFH" &&
                        possibleTypes.All(t => t.Value == "305" ? r.Value != "WK" : !SenderRoles.Contains(r.Value))))
                    Add("BR-FR-CDV-CL-02", "None of the supplied sender roles is permitted for the supplied lifecycle message types.", sender ?? root);
            }
            var issuer = exchanged?.Element(Ram + "IssuerTradeParty");
            var issuerRole = PartyRole(issuer, out var issuerRoleAmbiguous);
            var issuerIds = issuer?.Elements(Ram + "GlobalID").ToArray() ?? [];
            var recipients = exchanged?.Elements(Ram + "RecipientTradeParty").ToArray() ?? [];
            var recipient = recipients.FirstOrDefault();
            var recipientRoles = recipients.Select(p => (Party: p, Role: PartyRole(p, out var ambiguous), Ambiguous: ambiguous)).ToArray();
            var recipientRoleAmbiguous = recipientRoles.Any(p => p.Ambiguous);
            if (addressedToPublicPlatform)
            {
                foreach (var party in (exchanged?.Elements() ?? []).Where(p => p.Name == Ram + "SenderTradeParty" || p.Name == Ram + "IssuerTradeParty" || p.Name == Ram + "RecipientTradeParty"))
                {
                    var role = PartyRole(party, out var roleAmbiguous);
                    if (roleAmbiguous) continue;
                    if (string.IsNullOrWhiteSpace(role) || role is "WK" or "DFH") continue;
                    var names = party.Elements(Ram + "Name").Take(2).ToArray();
                    if (names.Length > 1 || names.Any(name => name.HasElements))
                    {
                        complete = false;
                        continue;
                    }
                    if (names.Length == 0 || string.IsNullOrWhiteSpace(names[0].Value))
                        Add("FR-PPF-G7-46", "A non-platform party requires a name in a public-platform message.", party);
                }
            }
            if (!issuerRoleAmbiguous && ((messageType == "305" && issuerRole != "WK") ||
                (messageType == "23" && (issuerRole is null || !IssuerProcessingRoles.Contains(issuerRole)))))
                Add("BR-FR-CDV-CL-03", "The issuer role is not permitted for this lifecycle message type.", issuer ?? exchanged ?? root);
            // DFH is explicitly required for the public platform by G7.55 even though
            // the CL-04 list omits it; report the other listed recipient roles normally.
            foreach (var item in recipientRoles)
            {
                if (item.Ambiguous)
                {
                    var possibleRoles = item.Party.Elements(Ram + "RoleCode").Take(10001).ToArray();
                    if (possibleRoles.Length is > 0 and <= 10000 && possibleRoles.All(r =>
                        !r.HasElements && !string.IsNullOrWhiteSpace(r.Value) && r.Value != "DFH" && !SenderRoles.Contains(r.Value)))
                        Add("BR-FR-CDV-CL-04", "None of the supplied recipient roles is permitted.", item.Party);
                }
                if (!item.Ambiguous && item.Role == "DFH")
                {
                    complete = false;
                    Emit(new Issue("france-cdar-1.5", "information", "The recipient role list excludes DFH while the platform identification rule requires it; the party identity and rule conflict require clarification.", "BR-FR-CDV-CL-04"));
                }
                if (!item.Ambiguous && item.Role is not null && item.Role != "DFH" && !SenderRoles.Contains(item.Role))
                    Add("BR-FR-CDV-CL-04", "The lifecycle recipient role is not permitted.", item.Party);
                var endpointRoles = item.Party.Elements(Ram + "RoleCode").Take(10001).ToArray();
                var endpointRequired = endpointRoles.Length is > 0 and <= 10000 && endpointRoles.All(role =>
                    !role.HasElements && !string.IsNullOrWhiteSpace(role.Value) && role.Value is not ("WK" or "DFH"));
                if (endpointRequired)
                {
                    var endpointIds = item.Party.Elements(Ram + "URIUniversalCommunication")
                        .SelectMany(c => c.Elements(Ram + "URIID")).ToArray();
                    if (endpointIds.Any(id => id.HasElements)) complete = false;
                    if (!endpointIds.Any(id => !id.HasElements && !string.IsNullOrWhiteSpace(id.Value)) &&
                        !endpointIds.Any(id => id.HasElements))
                        Add("BR-FR-CDV-08", "This recipient role requires an electronic endpoint identifier.", item.Party);
                }
            }
            foreach (var party in (exchanged?.Elements() ?? []).Where(p => p.Name == Ram + "SenderTradeParty" || p.Name == Ram + "RecipientTradeParty"))
            {
                var role = PartyRole(party, out var roleAmbiguous);
                if (roleAmbiguous) continue;
                var isPlatformId = FrenchCdar15Ambiguity.HasPlatformIdentifier(party.Elements(Ram + "GlobalID"));
                if (isPlatformId is null) { complete = false; continue; }
                if ((role == "DFH") != isPlatformId.Value)
                    Add("FR-PPF-G7-55", "The public platform must use role DFH and identifier 0000 under scheme 0238.", party);
            }
            if (issuerIds.Any(id => id.HasElements)) complete = false;
            if ((messageType == "23" && !issuerIds.Any(id => !id.HasElements && !string.IsNullOrWhiteSpace(id.Value)) && !issuerIds.Any(id => id.HasElements)) ||
                (messageType == "305" && !recipientRoleAmbiguous && !recipientRoles.Any(p => p.Role == "DFH") && issuerIds.Length > 0))
                Add("BR-FR-CDV-07", "The issuer identifiers do not match the message type and recipient context.", exchanged ?? root);
            var processIds = context?.Elements(Ram + "BusinessProcessSpecifiedDocumentContextParameter")
                .SelectMany(p => p.Elements(Ram + "ID")) ?? [];
            foreach (var process in processIds)
                if (process.HasElements) complete = false;
                else if (addressedToPublicPlatform)
                    Add("BR-FR-CDV-CL-01", "The business process code is not transmitted to the public platform.", process);
                else if (!BusinessProcesses.Contains(process.Value))
                    Add("BR-FR-CDV-CL-01", "The lifecycle business process code is not in the AFNOR 1.5 list.", process);
            var timestampGroups = acknowledgement?.Elements(Ram + "IssueDateTime").Take(2).ToArray() ?? [];
            var timestampValues = timestampGroups.SelectMany(g => g.Elements(Udt + "DateTimeString")).Take(2).ToArray();
            if (timestampGroups.Length > 1 || timestampValues.Length > 1 || timestampValues.Any(v => v.HasElements))
                complete = false;
            else if (timestampValues.Length != 1 || !ValidDate(timestampValues[0].Value, "yyyyMMddHHmmss"))
                Add("BR-FR-CDV-18", "A valid status timestamp in yyyyMMddHHmmss form is required.", acknowledgement ?? root);
            var references = acknowledgement?.Elements(Ram + "ReferenceReferencedDocument").ToArray() ?? [];
            if (addressedToPublicPlatform && references.Any(r =>
            {
                var statuses = r.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                return statuses.Length == 1 && !statuses[0].HasElements && !string.IsNullOrWhiteSpace(statuses[0].Value) && statuses[0].Value != "501";
            }))
            {
                if (recipients.Length == 0)
                    Add("FR-PPF-G7-32", "An invoice lifecycle message requires an identified recipient and role.", recipient ?? root);
                foreach (var item in recipientRoles)
                {
                    var ids = item.Party.Elements(Ram + "GlobalID").Where(id => !string.IsNullOrWhiteSpace((string?)id.Attribute("schemeID"))).ToArray();
                    if (!item.Ambiguous && string.IsNullOrWhiteSpace(item.Role))
                        Add("FR-PPF-G7-32", "Each public-platform invoice recipient requires an identifier, scheme and role.", item.Party);
                    else if (!ids.Any(id => !id.HasElements && !string.IsNullOrWhiteSpace(id.Value)))
                    {
                        if (ids.Any(id => id.HasElements)) complete = false;
                        else Add("FR-PPF-G7-32", "Each public-platform invoice recipient requires an identifier, scheme and role.", item.Party);
                    }
                }
                if (!recipientRoleAmbiguous && !recipientRoles.Any(p => p.Role == "DFH" &&
                    FrenchCdar15Ambiguity.HasPlatformIdentifier(p.Party.Elements(Ram + "GlobalID")) == true))
                {
                    if (recipientRoles.Any(p => p.Role == "DFH" &&
                        FrenchCdar15Ambiguity.HasPlatformIdentifier(p.Party.Elements(Ram + "GlobalID")) is null)) complete = false;
                    else Add("FR-PPF-G7-55", "The public-platform recipient requires role DFH and identifier 0000 under scheme 0238.", recipient ?? root);
                }
            }
            if (references.Length == 0)
            {
                complete = false;
                Emit(new Issue("france-cdar-1.5", "information", "A referenced document is required to evaluate the lifecycle status checks."));
            }
            foreach (var reference in references)
            {
                CheckPlatformTimestamp(reference.Elements(Ram + "ReceiptDateTime"));
                CheckMappedTimestamp(reference.Elements(Ram + "ReceiptDateTime"), "MDT-95", false);
                CheckIdentifierLengths(reference.Elements(Ram + "IssuerAssignedID"), 100, "MDT-87");
                CheckIdentifierLengths(reference.Elements(Ram + "Name"), 150, "MDT-94");
                CheckIdentifierLengths(reference.Elements(Ram + "IssuerTradeParty").SelectMany(p => p.Elements(Ram + "GlobalID")), 100, "MDT-129");
                CheckIdentifierLengths(reference.Elements(Ram + "IssuerTradeParty").Elements(Ram + "Name"), 150, "MDT-131");
                CheckIdentifierLengths(reference.Elements(Ram + "IssuerTradeParty").Elements(Ram + "URIUniversalCommunication").Elements(Ram + "URIID"), 100, "MDT-152");
                CheckIdentifierLengths(reference.Elements(Ram + "RecipientTradeParty").Elements(Ram + "GlobalID"), 100, "MDT-155");
                CheckIdentifierLengths(reference.Elements(Ram + "RecipientTradeParty").Elements(Ram + "URIUniversalCommunication").Elements(Ram + "URIID"), 100, "MDT-178");
                CheckIdentifierLengths(reference.Elements(Ram + "RecipientTradeParty").Elements(Ram + "Name"), 150, "MDT-157");
                var sellerGroupsAmbiguous = reference.Elements(Ram + "IssuerTradeParty").Take(2).Count() > 1;
                if (sellerGroupsAmbiguous) complete = false;
                var referenceStatusValues = reference.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                var statusAmbiguous = referenceStatusValues.Length > 1 || referenceStatusValues.Any(s => s.HasElements);
                if (statusAmbiguous) complete = false;
                var rawStatus = statusAmbiguous ? null : referenceStatusValues.SingleOrDefault()?.Value;
                var status = string.IsNullOrWhiteSpace(rawStatus) ? null : rawStatus;
                var referenceIssuerRole = PartyRole(reference.Element(Ram + "IssuerTradeParty"), out var referenceIssuerRoleAmbiguous);
                if (!sellerGroupsAmbiguous && !referenceIssuerRoleAmbiguous && referenceIssuerRole is not null && referenceIssuerRole != "SE")
                    Add("BR-FR-CDV-CL-07", "The referenced invoice issuer role must identify the seller.", reference);
                foreach (var referencedRecipient in reference.Elements(Ram + "RecipientTradeParty"))
                {
                    var referenceRecipientRole = PartyRole(referencedRecipient, out var referenceRecipientRoleAmbiguous);
                    if (!referenceRecipientRoleAmbiguous && referenceRecipientRole is not null && referenceRecipientRole != "DFH" && !SenderRoles.Contains(referenceRecipientRole))
                        Add("BR-FR-CDV-CL-08", "The referenced invoice recipient role is not permitted.", referencedRecipient);
                }
                var standardStatuses = reference.Elements(Ram + "StatusCode").ToArray();
                if (standardStatuses.Length > 1 || standardStatuses.Any(s => s.HasElements)) complete = false;
                string? expectedStatus = null;
                if (messageType is not null && status is not null && InvoiceStatuses.Contains(status))
                {
                    if (KnownStandardStatuses.TryGetValue((messageType, status), out var mappedStatus)) expectedStatus = mappedStatus;
                    else if (messageType == "23") expectedStatus = "5";
                }
                foreach (var standardStatus in standardStatuses.Where(s => !s.HasElements))
                    if ((messageType == "305" && !TransmissionStandardStatuses.Contains(standardStatus.Value)) ||
                        (messageType == "23" && !ProcessingStandardStatuses.Contains(standardStatus.Value)) ||
                        (expectedStatus is not null && standardStatus.Value != expectedStatus))
                        Add("BR-FR-CDV-CL-05", "The standard status code is not permitted for this lifecycle phase.", standardStatus);
                if (!statusAmbiguous && string.IsNullOrWhiteSpace(status))
                    Add("BR-FR-CDV-12", "A referenced document requires a lifecycle status code.", reference);
                else if (status is not null && !InvoiceStatuses.Contains(status))
                    Add("BR-FR-CDV-CL-06", "The lifecycle status is not in the AFNOR 1.5 invoice status list.", reference);
                else if (status is not null && addressedToPublicPlatform && !PublicInvoiceStatuses.Contains(status))
                    Add("FR-PPF-G7-44", "The lifecycle status is not accepted for an invoice message sent to the public platform.", reference);
                if (status is not null && status != "501" && reference.Element(Ram + "FormattedIssueDateTime") is null)
                    Add("BR-FR-CDV-11", "The referenced invoice requires its issue-date group.", reference);
                var issueDateGroups = reference.Elements(Ram + "FormattedIssueDateTime").Take(2).ToArray();
                var issueDates = issueDateGroups.SelectMany(g => g.Elements(Qdt + "DateTimeString")).Take(2).ToArray();
                if (issueDateGroups.Length > 1 || issueDates.Length > 1 || issueDates.Any(d => d.HasElements)) complete = false;
                else if (issueDateGroups.Length == 1)
                {
                    var issueDate = issueDates.SingleOrDefault();
                    var format = (string?)issueDate?.Attribute("format");
                    if (issueDate is null || !((format == "102" && ValidDate(issueDate.Value, "yyyyMMdd")) ||
                        (format == "204" && ValidDate(issueDate.Value, "yyyyMMddHHmmss"))))
                        Add("AFNOR-1.5-DATETIME-MDT-100", "A referenced issue date requires a valid value and matching format 102 or 204.", issueDateGroups[0]);
                }
                if (!sellerGroupsAmbiguous && status is not null && status != "501")
                {
                    var sellerIds = (reference.Element(Ram + "IssuerTradeParty")?.Elements(Ram + "GlobalID") ?? []).ToArray();
                    if (!sellerIds.Any(id => !id.HasElements && !string.IsNullOrWhiteSpace(id.Value)))
                    {
                        if (sellerIds.Any(id => id.HasElements)) complete = false;
                        else Add("BR-FR-CDV-13", "The referenced invoice requires a seller identifier.", reference);
                    }
                }
                if (addressedToPublicPlatform && status is not null && status != "501" && string.IsNullOrWhiteSpace((string?)reference.Element(Ram + "TypeCode")))
                    Add("BR-FR-CDV-17", "The referenced invoice type is required for this public-platform message.", reference);
                foreach (var invoiceType in reference.Elements(Ram + "TypeCode"))
                {
                    if (invoiceType.HasElements) { complete = false; continue; }
                    if (status is not null && status != "501" && (profileId is "urn.cpro.gouv.fr:1p0:CDV:invoice" or "urn.cpro.gouv.fr:1p0:CDV:einvoicingF2") && !InvoiceTypes.Contains(invoiceType.Value))
                        Add("BR-FR-04", "The referenced invoice type is not permitted by the French invoice rules.", invoiceType);
                }
                var details = reference.Elements(Ram + "SpecifiedDocumentStatus").ToArray();
                bool AmbiguousCharacteristicType(XElement characteristic)
                {
                    var values = characteristic.Elements(Ram + "TypeCode").Take(2).ToArray();
                    return values.Length > 1 || values.Any(v => v.HasElements);
                }
                bool IsMen(XElement characteristic) => !AmbiguousCharacteristicType(characteristic) &&
                    (string?)characteristic.Element(Ram + "TypeCode") == "MEN";
                bool? CurrentDetail(XElement detail)
                {
                    var values = detail.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                    if (values.Length > 1 || values.Any(v => v.HasElements || string.IsNullOrWhiteSpace(v.Value))) return null;
                    statusDetails.TryGetValue(detail, out var detailFacts);
                    var declarations = detail.Elements(Ram + "ReasonCode")
                        .Select(r => statusEvents.TryGetValue(r, out var facts) ? facts.IsCurrentStatus : null)
                        .Append(detailFacts?.IsCurrentStatus).Where(v => v is not null).Distinct().ToArray();
                    if (declarations.Length > 1) return null;
                    var declared = declarations.SingleOrDefault();
                    if (values.Length == 0) return declared == false ? null : true;
                    if (status is null || statusAmbiguous) return null;
                    if (values[0].Value != status) return declared == true ? null : false;
                    return declared;
                }
                var currentness = details.ToDictionary(d => d, CurrentDetail);
                var currentDetails = details.Where(d => currentness[d] == true).ToArray();
                var ambiguousDetails = details.Any(d => currentness[d] is null);
                var ambiguousReason = currentDetails.SelectMany(d => d.Elements(Ram + "ReasonCode")).Any(r => r.HasElements);
                var ambiguousComment = currentDetails.SelectMany(d => d.Elements(Ram + "IncludedNote"))
                    .SelectMany(n => n.Elements(Ram + "Content")).Any(n => n.HasElements);
                if (ambiguousDetails || ambiguousReason || ambiguousComment) complete = false;
                if (status is not null && ReasonRequiredStatuses.Contains(status) &&
                    !ambiguousDetails && !ambiguousReason && !currentDetails.Any(d => d.Elements(Ram + "ReasonCode").Any(code => !code.HasElements && !string.IsNullOrWhiteSpace(code.Value))))
                    Add("BR-FR-CDV-15", "This lifecycle status requires a reason code.", reference);
                if (addressedToPublicPlatform && status is ("210" or "208") &&
                    !ambiguousDetails && !ambiguousComment && !currentDetails.SelectMany(d => d.Elements(Ram + "IncludedNote")).SelectMany(n => n.Elements(Ram + "Content")).Any(n => !n.HasElements && !string.IsNullOrWhiteSpace(n.Value)))
                    Add("FR-PPF-G7-25", "This public-platform status requires a reason comment.", reference);
                foreach (var detail in details)
                {
                    CheckPlatformTimestamp(detail.Elements(Ram + "ReferenceDateTime"));
                    CheckMappedTimestamp(detail.Elements(Ram + "ReferenceDateTime"), "MDT-110", false);
                    // Annex A's reason table requires a note for AUTRE, including
                    // when the detail describes an earlier event.
                    if (detail.Elements(Ram + "ReasonCode").Any(r => !r.HasElements && r.Value == "AUTRE"))
                    {
                        var notes = detail.Elements(Ram + "IncludedNote").SelectMany(n => n.Elements(Ram + "Content")).ToArray();
                        if (!notes.Any(n => !n.HasElements && !string.IsNullOrWhiteSpace(n.Value)))
                        {
                            if (notes.Any(n => n.HasElements)) complete = false;
                            else Add("AFNOR-1.5-CDAR-REASON-NOTE", "The AUTRE reason requires an explanatory status note.", detail);
                        }
                    }
                    var detailStatusValues = detail.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                    if (detailStatusValues.Length > 1 || detailStatusValues.Any(s => s.HasElements))
                        complete = false;
                    foreach (var detailStatus in detail.Elements(Ram + "ProcessConditionCode"))
                        if (!detailStatus.HasElements && !InvoiceStatuses.Contains(detailStatus.Value))
                            Add("BR-FR-CDV-CL-06", "The lifecycle detail status is not in the AFNOR 1.5 invoice status list.", detailStatus);
                    if (string.IsNullOrWhiteSpace((string?)detail.Element(Ram + "SequenceNumeric")))
                        Add("BR-FR-CDV-16", "Each lifecycle status detail requires a sequence number.", detail);
                    foreach (var action in detail.Elements(Ram + "RequestedActionCode"))
                        if (!RequestedActions.Contains(action.Value))
                            Add("BR-FR-CDV-CL-10", "The lifecycle requested action code is not in the AFNOR 1.5 list.", action);
                    var effectiveDetailStatus = currentness[detail] == true ? status : null;
                    if (addressedToPublicPlatform && effectiveDetailStatus == "212" &&
                        detail.Elements(Ram + "SpecifiedDocumentCharacteristic").Any(c =>
                            IsMen(c) &&
                            decimal.TryParse((string?)c.Element(Ram + "ValueAmount"), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                                CultureInfo.InvariantCulture, out var value) && value < 0) &&
                        !detail.Elements(Ram + "IncludedNote").SelectMany(n => n.Elements(Ram + "Content")).Any(n => !string.IsNullOrWhiteSpace(n.Value)))
                        Add("FR-PPF-P1-17", "A negative collected amount requires a cancellation reason in the status detail.", detail);
                }
                var characteristics = details
                    .SelectMany(s => s.Elements(Ram + "SpecifiedDocumentCharacteristic")).ToArray();
                var ambiguousCharacteristicTypes = characteristics.Any(AmbiguousCharacteristicType);
                if (ambiguousCharacteristicTypes) complete = false;
                var collected = currentDetails.SelectMany(s => s.Elements(Ram + "SpecifiedDocumentCharacteristic"))
                    .Where(IsMen).ToArray();
                var allCollected = characteristics.Where(IsMen).ToArray();
                if (addressedToPublicPlatform && status == "212" && allCollected.Length > collected.Length)
                {
                    complete = false;
                    Emit(new Issue("france-cdar-1.5", "information", "The public-platform collection checks cannot bind historical or unbound MEN groups to the current status.", "FR-PPF-G7-36"));
                }
                if (status == "212" && (!ambiguousDetails || collected.Length > 0) && (collected.Length > 0 || (allCollected.Length == 0 && !ambiguousCharacteristicTypes))) CheckPublicCollection(collected, reference);
                bool? MissingAmountOrRate(XElement characteristic)
                {
                    bool? Missing(XName name)
                    {
                        var values = characteristic.Elements(name).Take(2).ToArray();
                        if (values.Length > 1 || values.Any(v => v.HasElements)) return null;
                        return values.Length == 0 || string.IsNullOrWhiteSpace(values[0].Value);
                    }
                    var amount = Missing(Ram + "ValueAmount");
                    var rate = Missing(Ram + "ValuePercent");
                    if (amount == true || rate == true) return true;
                    return amount is null || rate is null ? null : false;
                }
                if (status == "212" && allCollected.Any(c => MissingAmountOrRate(c) is null))
                {
                    complete = false;
                    Emit(new Issue("france-cdar-1.5", "information", "A MEN amount or rate has ambiguous content or cardinality.", "BR-FR-CDV-14"));
                }
                if (status == "212" && ((allCollected.Length == 0 && !ambiguousCharacteristicTypes) || allCollected.Any(c => MissingAmountOrRate(c) == true)))
                    Add("BR-FR-CDV-14", "A collected-payment status requires MEN details with amount and VAT rate.", reference);
                if (status == "212" && allCollected.Length == 0 && !ambiguousCharacteristicTypes)
                    Add("BR-FR-CDV-19", "A collected-payment status requires a MEN detail.", reference);
                foreach (var characteristic in characteristics)
                {
                    CheckIdentifierLengths(characteristic.Elements(Ram + "ID"), 20, "MDT-206");
                    var characteristicType = characteristic.Element(Ram + "TypeCode");
                    if (characteristicType is not null && !AmbiguousCharacteristicType(characteristic) && !KnownCharacteristicTypes.Contains(characteristicType.Value))
                    {
                        complete = false;
                        Emit(new Issue("france-cdar-1.5", "information", "The lifecycle characteristic code is not in the currently listed values; the list is explicitly extensible.", "BR-FR-CDV-CL-11"));
                    }
                    var amount = characteristic.Element(Ram + "ValueAmount");
                    // MDT-207 also qualifies non-amount characteristics, so G7.12
                    // applies here only when an amount is actually supplied.
                    var amounts = characteristic.Elements(Ram + "ValueAmount").Take(2).ToArray();
                    if (addressedToPublicPlatform && amounts.Length != 0)
                    {
                        if (amounts.Length > 1 || amounts.Any(a => a.HasElements) || AmbiguousCharacteristicType(characteristic))
                            complete = false;
                        else if (!string.IsNullOrWhiteSpace(amounts[0].Value) && characteristicType is not null &&
                            !string.IsNullOrWhiteSpace(characteristicType.Value) && !PublicAmountTypes.Contains(characteristicType.Value))
                            Add("FR-PPF-G7-12", "The public-platform amount code is not permitted.", characteristicType);
                    }
                    if (amount is not null && !ValidAmount(amount.Value))
                        Add("BR-FR-DEC-01", "The amount exceeds the permitted length or decimal precision.", amount);
                    var percent = (string?)characteristic.Element(Ram + "ValuePercent");
                    if (addressedToPublicPlatform && amount is not null && !string.IsNullOrWhiteSpace(amount.Value) && string.IsNullOrWhiteSpace(percent))
                        Add("FR-PPF-P1-18", "A reported amount requires an applicable VAT rate for the public platform.", characteristic);
                    if (addressedToPublicPlatform && percent is not null &&
                        (!ValidAmount(percent, maximumFractionDigits: 2, allowNegative: false, maximumPositions: 5) ||
                         !decimal.TryParse(percent, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rate) ||
                         !FrenchReporting15Mapping.IsAllowedReportingVatRate(rate)))
                        Add("FR-PPF-G1-24", "The reported VAT rate is not accepted by the public platform.", characteristic);
                    if (!IsMen(characteristic)) continue;
                    var dateElement = characteristic.Element(Ram + "ValueDateTime")?.Element(Udt + "DateTimeString");
                    var date = dateElement?.Value;
                    if (!ValidDate(date, "yyyyMMdd") || dateElement?.Attribute("format") is { Value: not "102" } || amount is null || string.IsNullOrWhiteSpace(amount.Value) ||
                        string.IsNullOrWhiteSpace((string?)amount.Attribute("currencyID")) || string.IsNullOrWhiteSpace(percent))
                        Add("BR-FR-CDV-20", "MEN details require a valid collection date, amount, currency and VAT rate.", characteristic);
                }
            }
            var reasonContext = FrenchCdar15ReasonContext.Check(xml, reasonEvidence, addressedToPublicPlatform);
            if (findings.Count + reasonContext.Issues.Count > 1000) return Truncated(findings, "The CDAR diagnostic limit was exceeded.");
            findings.AddRange(reasonContext.Issues);
            return new(complete && reasonContext.Complete, findings.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return Incomplete("The CDAR checks could not be completed.");
        }
    }

    private static FrenchCdar15SupplementResult Truncated(List<Issue> issues, string message) =>
        new(false, issues.Take(999).Append(new Issue("france-cdar-1.5", "information", message)).ToArray());

    private static FrenchCdar15SupplementResult Incomplete(string message) =>
        new(false, [new Issue("france-cdar-1.5", "error", message)]);

    private static Dictionary<string, int> ReferenceIdCounts(IEnumerable<XElement> references)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var reference in references)
        {
            // Even a malformed repeated ID can collide with a context key.
            foreach (var id in reference.Elements(Ram + "IssuerAssignedID").Where(id => !id.HasElements && !string.IsNullOrWhiteSpace(id.Value)))
                counts[id.Value] = counts.GetValueOrDefault(id.Value) + 1;
        }
        return counts;
    }

    private static bool ValidDate(string? value, string format) =>
        value is not null && value.Length == format.Length &&
        DateTime.TryParseExact(value, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    internal static bool ValidAmount(string value, int maximumFractionDigits = 2, bool allowNegative = true, int maximumPositions = 19)
    {
        var span = value.AsSpan();
        var start = span.StartsWith("-") ? 1 : 0;
        if (start == 1 && !allowNegative) return false;
        if (start == span.Length) return false;
        var dot = -1;
        for (var i = start; i < span.Length; i++)
        {
            if (span[i] == '.' && dot < 0) dot = i;
            else if (span[i] is < '0' or > '9') return false;
        }
        if (dot == start || dot == span.Length - 1 || (dot >= 0 && span.Length - dot - 1 > maximumFractionDigits)) return false;
        return span.Length - (dot >= 0 ? 1 : 0) <= maximumPositions;
    }
}
