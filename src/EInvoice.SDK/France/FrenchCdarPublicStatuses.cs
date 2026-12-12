using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks selected public-platform reason lists with subject and event context.</summary>
public static class FrenchCdarPublicStatuses
{
    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly HashSet<string> PublicAmountTypes = new(StringComparer.Ordinal) { "RAP", "ESC", "RAB", "REM", "MPA", "MEN" };

    /// <summary>Checks selected amount codes in a CDAR addressed to the public platform.</summary>
    public static FrenchCdar15SupplementResult CheckAmountCodes(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            var acknowledgements = root.Elements(Rsm + "AcknowledgementDocument").Take(2).ToArray();
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse" || acknowledgements.Length != 1)
                return new(false, [new Issue("france-cdar-1.5", "information", "The CDAR acknowledgement is missing or ambiguous.", "FR-PPF-G7-12")]);
            var characteristics = acknowledgements[0].Elements(Ram + "ReferenceReferencedDocument")
                .Elements(Ram + "SpecifiedDocumentStatus").Elements(Ram + "SpecifiedDocumentCharacteristic").Take(10001).ToArray();
            var issues = new List<Issue>();
            var complete = characteristics.Length <= 10000;
            foreach (var characteristic in characteristics.Take(10000))
            {
                var rates = characteristic.Elements(Ram + "ValuePercent").Take(2).ToArray();
                if (rates.Length > 1 || rates.Any(r => r.HasElements)) complete = false;
                else if (rates.Length == 1 &&
                    (!FrenchCdar15Supplement.ValidAmount(rates[0].Value, maximumFractionDigits: 2, allowNegative: false, maximumPositions: 5) ||
                     !decimal.TryParse(rates[0].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rate) ||
                     !FrenchReporting15Mapping.IsAllowedReportingVatRate(rate)))
                {
                    if (issues.Count >= 999) { complete = false; break; }
                    issues.Add(new Issue("france-cdar-1.5", "error", "The reported VAT rate is not accepted by the public platform.", "FR-PPF-G1-24"));
                }
                var amounts = characteristic.Elements(Ram + "ValueAmount").Take(2).ToArray();
                if (amounts.Length == 0) continue;
                var codes = characteristic.Elements(Ram + "TypeCode").Take(2).ToArray();
                if (amounts.Length > 1 || amounts.Any(a => a.HasElements))
                { complete = false; continue; }
                // G7.07 permits six fractional digits, while the MDT-215
                // mapping states 19.2. Do not resolve that disagreement here.
                if (!FrenchCdar15Supplement.ValidAmount(amounts[0].Value, maximumFractionDigits: 6))
                {
                    if (issues.Count >= 999) { complete = false; break; }
                    issues.Add(new Issue("france-cdar-1.5", "error", "The public-platform amount exceeds the G7.07 format limits.", "FR-PPF-G7-07"));
                }
                else if (!FrenchCdar15Supplement.ValidAmount(amounts[0].Value)) complete = false;
                if (rates.Length > 1 || rates.Any(r => r.HasElements)) complete = false;
                else if (!string.IsNullOrWhiteSpace(amounts[0].Value) &&
                    (rates.Length == 0 || string.IsNullOrWhiteSpace(rates[0].Value)))
                {
                    if (issues.Count >= 999) { complete = false; break; }
                    issues.Add(new Issue("france-cdar-1.5", "error", "A reported amount requires an applicable VAT rate for the public platform.", "FR-PPF-P1-18"));
                }
                if (codes.Length > 1 || codes.Any(c => c.HasElements)) { complete = false; continue; }
                if (codes.Length == 0 || string.IsNullOrWhiteSpace(amounts[0].Value) || string.IsNullOrWhiteSpace(codes[0].Value)) continue;
                if (!PublicAmountTypes.Contains(codes[0].Value))
                {
                    if (issues.Count >= 999) { complete = false; break; }
                    issues.Add(new Issue("france-cdar-1.5", "error", "The public-platform amount code is not permitted.", "FR-PPF-G7-12"));
                }
            }
            if (!complete) issues.Add(new Issue("france-cdar-1.5", "information", "A CDAR amount or amount code is ambiguous.", "FR-PPF-G7-12"));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-cdar-1.5", "information", "The CDAR amount codes could not be checked.", "FR-PPF-G7-12")]);
        }
    }

    /// <summary>Checks the public-platform restriction on CDAR attachments independently of the object profile.</summary>
    public static FrenchCdar15SupplementResult CheckAttachments(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            var acknowledgements = root.Elements(Rsm + "AcknowledgementDocument").Take(2).ToArray();
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse" || acknowledgements.Length != 1)
                return new(false, [new Issue("france-cdar-1.5", "information", "The CDAR acknowledgement is missing or ambiguous.", "FR-PPF-G7-49")]);
            return acknowledgements[0].Descendants(Ram + "AttachmentBinaryObject").Any()
                ? new(true, [new Issue("france-cdar-1.5", "error", "The public platform does not accept attachments in a lifecycle message.", "FR-PPF-G7-49")])
                : new(true, []);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-cdar-1.5", "information", "The CDAR attachments could not be checked.", "FR-PPF-G7-49")]);
        }
    }
    private static readonly HashSet<string> UnacceptableFlowReasons = new(StringComparer.Ordinal)
    {
        "IRR_TAILLE", "IRR_UNICITE", "IRR_VIDE", "IRR_FORM", "IRR_TYPE", "IRR_ANTIVIRUS", "IRR_CODE_INTER", "IRR_EXTRAC", "IRR_CODE_APP",
        "IRR_VIDE_F", "IRR_TYPE_F", "IRR_SYNTAX", "IRR_TAILLE_PJ", "IRR_NOM_PJ", "IRR_VID_PJ", "IRR_EXT_DOC", "IRR_TAILLE_F", "IRR_NOM_F"
    };
    private static readonly HashSet<string> MandatoryDataReasons = new(StringComparer.Ordinal) { "REJ_SEMAN", "REJ_UNI", "REJ_COH" };
    private static readonly HashSet<string> ReportingReasons = new(StringComparer.Ordinal) { "REJ_PER", "REJ_SEMAN", "REJ_UNI", "REJ_COH" };
    private static readonly HashSet<string> LifecycleReasons = new(StringComparer.Ordinal) { "REJ_INC", "REJ_INEX", "REJ_RG", "REJ_HAB", "REJ_ENCAISSEMENT" };
    private static readonly HashSet<string> DirectoryReasons = new(StringComparer.Ordinal) { "REJ_RG", "REJ_HAB", "REJ_VAL_INC", "REJ_COH" };

    /// <remarks>The caller must establish the subject and sender independently. This covers selected reasons, not profiles, transitions or the complete message.</remarks>
    public static FrenchCdar15SupplementResult Check(byte[] xml, FrenchStatusSubject subject, bool? emittedByPublicPlatform = null) =>
        CheckWithEvidence(xml, subject, emittedByPublicPlatform, null, null);

    /// <summary>Checks selected reason lists using independently established recipient and per-event evidence.</summary>
    public static FrenchCdar15SupplementResult CheckWithEvidence(byte[] xml, FrenchStatusSubject subject,
        bool? emittedByPublicPlatform, bool? addressedToPublicPlatform, FrenchCdar15ReasonEvidence? eventEvidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            var acknowledgements = root.Elements(Rsm + "AcknowledgementDocument").Take(2).ToArray();
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse" || acknowledgements.Length != 1 || !Enum.IsDefined(subject))
                return new(false, [new Issue("france-cdar-1.5", "information", "The public-platform status subject or acknowledgement is missing or ambiguous.", "FR-PPF-G7-09")]);
            var references = acknowledgements[0].Elements(Ram + "ReferenceReferencedDocument").ToArray();
            if (references.Length == 0) return new(false, [new Issue("france-cdar-1.5", "information", "No referenced object is available for the status check.", "FR-PPF-G7-09")]);
            var boundEvents = FrenchCdar15ReasonContext.BindEvents(xml, root, eventEvidence);
            var boundDetails = FrenchCdar15ReasonContext.BindDetails(xml, root, eventEvidence);
            var issues = new List<Issue>();
            // G7.09 refers to a status table that is absent from the supplied
            // annex. The separate v3.2 lookup is not an exhaustive AFNOR list.
            var complete = false;
            var senders = root.Elements(Rsm + "ExchangedDocument").SelectMany(e => e.Elements(Ram + "SenderTradeParty")).Take(2).ToArray();
            bool? senderFromXml = null;
            if (senders.Length == 1)
            {
                var roles = senders[0].Elements(Ram + "RoleCode").Take(2).ToArray();
                var ids = senders[0].Elements(Ram + "GlobalID").Where(id => (string?)id.Attribute("schemeID") == "0238").ToArray();
                if (roles.Length == 1 && !roles[0].HasElements && ids.Length > 0 && !ids.Any(id => id.HasElements))
                {
                    var distinctIds = ids.Select(id => id.Value).Distinct(StringComparer.Ordinal).Take(2).ToArray();
                    if (distinctIds.Length == 1 && distinctIds[0].Length == 4 && distinctIds[0].All(char.IsAsciiDigit))
                    {
                        if (roles[0].Value == "DFH" && distinctIds[0] == "0000") senderFromXml = true;
                        else if (roles[0].Value == "WK" && distinctIds[0] != "0000") senderFromXml = false;
                    }
                }
            }
            var senderConflict = senderFromXml is not null && emittedByPublicPlatform is not null && senderFromXml != emittedByPublicPlatform;
            if (senderConflict)
            {
                complete = false;
                emittedByPublicPlatform = null;
            }
            foreach (var reference in references)
            {
                var types = reference.Elements(Ram + "TypeCode").Take(2).ToArray();
                var statuses = reference.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                if (types.Length != 1 || types[0].HasElements || statuses.Length != 1 || statuses[0].HasElements || string.IsNullOrWhiteSpace(statuses[0].Value))
                { complete = false; continue; }
                var expected = subject switch
                {
                    FrenchStatusSubject.TransportFlow => "303",
                    FrenchStatusSubject.EReportingIn or FrenchStatusSubject.EReportingRe or FrenchStatusSubject.MandatoryInvoiceData => "304",
                    FrenchStatusSubject.LifecycleMessage => "305",
                    FrenchStatusSubject.DirectoryData => "306",
                    _ => null
                };
                if ((expected is not null && types[0].Value != expected) ||
                    (subject == FrenchStatusSubject.Invoice && !FrenchInvoice15IdentitySupplement.IsSupportedDocumentType(types[0].Value)))
                { complete = false; continue; }
                var status = statuses[0].Value;
                HashSet<string>? ReasonList(string? eventStatus) => (subject, eventStatus) switch
                {
                    (FrenchStatusSubject.TransportFlow, "501") => UnacceptableFlowReasons,
                    (FrenchStatusSubject.MandatoryInvoiceData, "251") => MandatoryDataReasons,
                    (FrenchStatusSubject.EReportingIn or FrenchStatusSubject.EReportingRe, "301") => ReportingReasons,
                    (FrenchStatusSubject.LifecycleMessage, "601") => LifecycleReasons,
                    (FrenchStatusSubject.DirectoryData, "401") => DirectoryReasons,
                    _ => null
                };
                var reasonList = ReasonList(status);
                var hasCurrentReason = false;
                foreach (var detail in reference.Elements(Ram + "SpecifiedDocumentStatus"))
                {
                    var detailStatuses = detail.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                    if (detailStatuses.Length > 1 || detailStatuses.Any(s => s.HasElements || string.IsNullOrWhiteSpace(s.Value)))
                    { complete = false; continue; }
                    var explicitStatus = detailStatuses.Length == 1;
                    var detailStatus = explicitStatus ? detailStatuses[0].Value : status;
                    var detailList = ReasonList(detailStatus);
                    var reasons = detail.Elements(Ram + "ReasonCode").ToArray();
                    boundDetails.TryGetValue(detail, out var detailFacts);
                    if (explicitStatus && (detailStatus != status ||
                        (detailFacts?.IsCurrentStatus != true && !reasons.Any(r => boundEvents.TryGetValue(r, out var eventFacts) && eventFacts.IsCurrentStatus == true))))
                        complete = false; // The annex does not specify the non-invoice history status list.
                    foreach (var reason in reasons)
                    {
                        if (reason.HasElements || string.IsNullOrWhiteSpace(reason.Value)) { complete = false; continue; }
                        boundEvents.TryGetValue(reason, out var facts);
                        if (facts?.IsCurrentStatus is not null && detailFacts?.IsCurrentStatus is not null && facts.IsCurrentStatus != detailFacts.IsCurrentStatus)
                        { complete = false; continue; }
                        var currentFact = facts?.IsCurrentStatus ?? detailFacts?.IsCurrentStatus;
                        if (explicitStatus && currentFact == true && detailStatus != status) { complete = false; continue; }
                        if (!explicitStatus && currentFact == false) { complete = false; continue; }
                        var current = !explicitStatus || currentFact == true;
                        if (current) hasCurrentReason = true;
                        else if (explicitStatus && detailStatus == status && currentFact is null) complete = false;
                        bool? CombineContext(bool? messageValue, bool? eventValue)
                        {
                            if (!current) return eventValue;
                            if (messageValue is not null && eventValue is not null && messageValue != eventValue)
                            { complete = false; return null; }
                            return eventValue ?? messageValue;
                        }
                        if (facts?.EmittedByPublicPlatform is not null && detailFacts?.EmittedByPublicPlatform is not null && facts.EmittedByPublicPlatform != detailFacts.EmittedByPublicPlatform)
                        { complete = false; continue; }
                        if (facts?.AddressedToPublicPlatform is not null && detailFacts?.AddressedToPublicPlatform is not null && facts.AddressedToPublicPlatform != detailFacts.AddressedToPublicPlatform)
                        { complete = false; continue; }
                        var emitter = CombineContext(emittedByPublicPlatform, facts?.EmittedByPublicPlatform ?? detailFacts?.EmittedByPublicPlatform);
                        var destination = CombineContext(addressedToPublicPlatform, facts?.AddressedToPublicPlatform ?? detailFacts?.AddressedToPublicPlatform);
                        if (current && senderFromXml is not null && emitter is not null && senderFromXml != emitter)
                        { complete = false; emitter = null; }
                        // G7.19 lists only public-platform emissions. A separately
                        // authenticated sender policy may cover other emissions, but
                        // it must never be reported as an AFNOR list violation.
                        if (emitter == false && (subject != FrenchStatusSubject.TransportFlow || destination != true))
                        {
                            complete = false;
                            var eventPolicy = facts?.SenderAllowedReasonCodes is not null || facts?.SenderReasonPolicyId is not null || facts?.SenderReasonListComplete is not null;
                            var detailPolicy = detailFacts?.SenderAllowedReasonCodes is not null || detailFacts?.SenderReasonPolicyId is not null || detailFacts?.SenderReasonListComplete is not null;
                            if (eventPolicy && detailPolicy) continue;
                            var policy = eventPolicy ? facts : detailFacts;
                            if (policy is null || policy.SenderReasonListComplete != true || string.IsNullOrWhiteSpace(policy.SenderReasonPolicyId) ||
                                policy.SenderReasonPolicyId.Length > 256 || policy.SenderAllowedReasonCodes is null || policy.SenderAllowedReasonCodes.Count > 10000) continue;
                            var allowed = policy.SenderAllowedReasonCodes.ToArray();
                            if (allowed.Any(code => string.IsNullOrWhiteSpace(code) || code.Length > 128) ||
                                allowed.Distinct(StringComparer.Ordinal).Count() != allowed.Length) continue;
                            if (!allowed.Contains(reason.Value, StringComparer.Ordinal))
                            {
                                if (issues.Count >= 999) break;
                                issues.Add(new Issue("cdar-sender-policy", "error", "The reason is not allowed by the caller-authenticated sender policy: " + policy.SenderReasonPolicyId, "CDAR-SENDER-REASON-POLICY"));
                            }
                            continue;
                        }
                        if (detailList is null) { complete = false; continue; }
                        var applicable = subject == FrenchStatusSubject.TransportFlow ? destination : emitter;
                        if (applicable != true) { complete = false; continue; }
                        if (detailList.Contains(reason.Value)) continue;
                        if (issues.Count >= 999) { complete = false; break; }
                        issues.Add(new Issue("france-cdar-1.5", "error", "The reason is not listed for this public-platform status and object.",
                            subject == FrenchStatusSubject.TransportFlow ? "FR-PPF-G7-18" : "FR-PPF-G7-19"));
                    }
                    if (issues.Count >= 999) break;
                }
                if (reasonList is not null && !hasCurrentReason)
                {
                    // A historical detail can contain a reason while the current
                    // event's reason is unknown. Only establish absence when no
                    // detail contains any possible reason at all.
                    var reasons = reference.Elements(Ram + "SpecifiedDocumentStatus")
                        .SelectMany(d => d.Elements(Ram + "ReasonCode")).Take(10001).ToArray();
                    var applicable = subject == FrenchStatusSubject.TransportFlow
                        ? addressedToPublicPlatform == true
                        : !senderConflict && (emittedByPublicPlatform ?? senderFromXml) == true;
                    if (applicable && reasons.Length <= 10000 &&
                        reasons.All(r => !r.HasElements && string.IsNullOrWhiteSpace(r.Value)))
                    {
                        if (issues.Count < 999)
                            issues.Add(new Issue("france-cdar-1.5", "error", "This public-platform status requires a reason code.", "FR-PPF-G7-08"));
                    }
                    complete = false;
                }
            }
            if (!complete) issues.Add(new Issue("france-cdar-1.5", "information", "The AFNOR status table is unavailable; an object, reason or platform context may also be missing or ambiguous.", "FR-PPF-G7-09"));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-cdar-1.5", "information", "The public-platform status check could not be completed.", "FR-PPF-G7-09")]);
        }
    }

    internal static bool HasNonInvoiceObject(byte[] xml)
    {
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            return root.Elements(Rsm + "AcknowledgementDocument").SelectMany(a => a.Elements(Ram + "ReferenceReferencedDocument"))
                .SelectMany(r => r.Elements(Ram + "TypeCode")).Any(t => !t.HasElements && t.Value is ("303" or "304" or "305" or "306"));
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return false; }
    }
}
