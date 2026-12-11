using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks current public-platform status codes against the v3.2 subject-specific catalog.</summary>
public static class FrenchCdarPublicStatuses
{
    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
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
            var issues = new List<Issue>();
            var complete = true;
            var senders = root.Elements(Rsm + "ExchangedDocument").SelectMany(e => e.Elements(Ram + "SenderTradeParty")).Take(2).ToArray();
            bool? senderFromXml = null;
            if (senders.Length == 1)
            {
                var roles = senders[0].Elements(Ram + "RoleCode").Take(2).ToArray();
                var ids = senders[0].Elements(Ram + "GlobalID").Where(id => (string?)id.Attribute("schemeID") == "0238").ToArray();
                if (roles.Length == 1 && !roles[0].HasElements && ids.Length > 0 && !ids.Any(id => id.HasElements))
                {
                    var hasPlatformId = ids.Any(id => id.Value == "0000");
                    if (roles[0].Value == "DFH" && hasPlatformId) senderFromXml = true;
                    else if (roles[0].Value != "DFH" && !hasPlatformId) senderFromXml = false;
                }
            }
            if (senderFromXml is not null && emittedByPublicPlatform is not null && senderFromXml != emittedByPublicPlatform)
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
                if (!FrenchLifecycleStatusCatalog.TryResolve(subject, statuses[0].Value, out _))
                {
                    if (issues.Count >= 999) { complete = false; break; }
                    issues.Add(new Issue("france-cdar-1.5", "error", "The status is not listed for the supplied public-platform subject.", "FR-PPF-G7-09"));
                }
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
                    foreach (var reason in reasons)
                    {
                        if (reason.HasElements || string.IsNullOrWhiteSpace(reason.Value) || detailList is null) { complete = false; continue; }
                        boundEvents.TryGetValue(reason, out var facts);
                        if (explicitStatus && facts?.IsCurrentStatus == true && detailStatus != status) { complete = false; continue; }
                        var current = !explicitStatus || facts?.IsCurrentStatus == true;
                        if (current) hasCurrentReason = true;
                        else if (explicitStatus && detailStatus == status && facts?.IsCurrentStatus is null) complete = false;
                        bool? CombineContext(bool? messageValue, bool? eventValue)
                        {
                            if (!current) return eventValue;
                            if (messageValue is not null && eventValue is not null && messageValue != eventValue)
                            { complete = false; return null; }
                            return eventValue ?? messageValue;
                        }
                        var emitter = CombineContext(emittedByPublicPlatform, facts?.EmittedByPublicPlatform);
                        var destination = CombineContext(addressedToPublicPlatform, facts?.AddressedToPublicPlatform);
                        var applicable = subject == FrenchStatusSubject.TransportFlow ? destination : emitter;
                        if (applicable != true) { complete = false; continue; }
                        if (detailList.Contains(reason.Value)) continue;
                        if (issues.Count >= 999) { complete = false; break; }
                        issues.Add(new Issue("france-cdar-1.5", "error", "The reason is not listed for this public-platform status and object.",
                            subject == FrenchStatusSubject.TransportFlow ? "FR-PPF-G7-18" : "FR-PPF-G7-19"));
                    }
                    if (issues.Count >= 999) break;
                }
                if (reasonList is not null && !hasCurrentReason) complete = false;
            }
            if (!complete) issues.Add(new Issue("france-cdar-1.5", "information", "An object, status, reason or platform-sender context is missing, ambiguous or not covered.", "FR-PPF-G7-09"));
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
