using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks the five reasons listed exclusively for B2G refusal in annex A 1.5.</summary>
/// <remarks>
/// This is a partial reason-code check, not a complete CDAR validator. The caller must establish
/// independently whether the referenced invoice is B2G. Other reason codes are left unassessed.
/// Run schema and other business-rule validation separately.
/// </remarks>
public static class FrenchCdarB2gRefusalReasons
{
    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly HashSet<string> B2gOnly = new(StringComparer.Ordinal)
    {
        "RETRAIT_MAN_SERV", "ST_CT_NON_DECLAR", "SUPPR_COMP_AVOIR", "TRANSF_PMNT_REGIE", "CONTACT_ACHTR"
    };

    /// <param name="xml">The CDAR XML snapshot.</param>
    /// <param name="isB2g">Whether the referenced invoice is B2G, or null if unknown. All references must share this context.</param>
    public static FrenchCdar15SupplementResult Check(byte[] xml, bool? isB2g) => Check(xml, isB2g, null);

    /// <summary>Also checks shared refusal codes against an independently trusted B2G reason list.</summary>
    public static FrenchCdar15SupplementResult Check(byte[] xml, bool? isB2g, French15CodeLists? codeLists) => Check(xml, isB2g, codeLists, null);

    /// <summary>Also accepts evidence for individual historical status events.</summary>
    public static FrenchCdar15SupplementResult Check(byte[] xml, bool? isB2g, French15CodeLists? codeLists, FrenchCdar15ReasonEvidence? reasonEvidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        var complete = true;
        void Incomplete()
        {
            complete = false;
        }
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse") throw new InvalidDataException();
            if (FrenchCdarPublicStatuses.HasNonInvoiceObject(xml)) throw new InvalidDataException();
            var boundEvents = FrenchCdar15ReasonContext.BindEvents(xml, root, reasonEvidence);
            var boundDetails = FrenchCdar15ReasonContext.BindDetails(xml, root, reasonEvidence);
            if (!FrenchCdar15ReasonContext.AllEvidenceBound(xml, root, reasonEvidence, boundEvents, boundDetails)) Incomplete();
            var acknowledgements = root.Elements(Rsm + "AcknowledgementDocument").Take(2).ToArray();
            if (acknowledgements.Length != 1) throw new InvalidDataException();
            var references = acknowledgements[0].Elements(Ram + "ReferenceReferencedDocument").Take(10001).ToArray();
            if (references.Length is 0 or > 10000) throw new InvalidDataException();
            var exchanged = root.Elements(Rsm + "ExchangedDocument").Take(2).ToArray();
            var sender = exchanged.Length == 1 ? exchanged[0].Elements(Ram + "SenderTradeParty").Take(2).ToArray() : [];
            var examinedReasons = 0;
            foreach (var reference in references)
            {
                var referenceStatuses = reference.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                foreach (var reason in reference.Elements(Ram + "SpecifiedDocumentStatus").SelectMany(d => d.Elements(Ram + "ReasonCode")))
                {
                    if (++examinedReasons > 10000) { Incomplete(); break; }
                    if (reason.HasElements || string.IsNullOrWhiteSpace(reason.Value))
                    {
                        Incomplete();
                        continue;
                    }
                    var reasonRequiresNote = B2gOnly.Contains(reason.Value);
                    if (reasonRequiresNote)
                    {
                        var notes = reason.Parent!.Elements(Ram + "IncludedNote").SelectMany(n => n.Elements(Ram + "Content")).ToArray();
                        if (!notes.Any(n => !n.HasElements && !string.IsNullOrWhiteSpace(n.Value)))
                        {
                            if (notes.Any(n => n.HasElements)) Incomplete();
                            else issues.Add(new Issue("france-cdar-1.5", "error", "This refusal reason requires an explanatory status note.", "BR-FR-CDV-CL-09"));
                        }
                        if (issues.Count >= 999) { Incomplete(); break; }
                    }
                    var detailStatuses = reason.Parent!.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                    if (detailStatuses.Length > 1 || detailStatuses.Any(s => s.HasElements) ||
                        (detailStatuses.Length == 0 && (referenceStatuses.Length > 1 || referenceStatuses.Any(s => s.HasElements))))
                    {
                        Incomplete();
                        continue;
                    }
                    var statuses = detailStatuses.Length == 1 ? detailStatuses : referenceStatuses;
                    // A trusted table can also establish that a refusal reason
                    // occurs only in the B2G column. Restrict that inference to
                    // refusal: the same code may occur under another status.
                    var exclusiveReason = reasonRequiresNote ||
                        (statuses.Length == 1 && !statuses[0].HasElements && statuses[0].Value == "210" &&
                         codeLists is not null && codeLists.HasList("cdarReason210B2G") && codeLists.HasList("cdarReason210B2B") &&
                         codeLists.Contains("cdarReason210B2G", reason.Value) && !codeLists.Contains("cdarReason210B2B", reason.Value));
                    boundEvents.TryGetValue(reason, out var eventEvidence);
                    boundDetails.TryGetValue(reason.Parent!, out var detailEvidence);
                    if (eventEvidence?.IsCurrentStatus is not null && detailEvidence?.IsCurrentStatus is not null && eventEvidence.IsCurrentStatus != detailEvidence.IsCurrentStatus)
                    { Incomplete(); continue; }
                    var isCurrent = eventEvidence?.IsCurrentStatus ?? detailEvidence?.IsCurrentStatus;
                    if (detailStatuses.Length == 0)
                    {
                        if (isCurrent == false) { Incomplete(); continue; }
                        isCurrent = true;
                    }
                    else if (referenceStatuses.Length == 1 && !referenceStatuses[0].HasElements && !string.IsNullOrWhiteSpace(referenceStatuses[0].Value))
                    {
                        if (referenceStatuses[0].Value != detailStatuses[0].Value)
                        {
                            if (isCurrent == true) { Incomplete(); continue; }
                            isCurrent = false;
                        }
                    }
                    else if (isCurrent == true) { Incomplete(); continue; }
                    var b2gConflict = eventEvidence?.InvoiceIsB2g is not null && detailEvidence?.InvoiceIsB2g is not null && eventEvidence.InvoiceIsB2g != detailEvidence.InvoiceIsB2g;
                    if (b2gConflict) Incomplete();
                    var evidenceB2g = b2gConflict ? null : eventEvidence?.InvoiceIsB2g ?? detailEvidence?.InvoiceIsB2g;
                    bool? eventB2g = b2gConflict ? null : evidenceB2g ?? isB2g;
                    if (evidenceB2g is not null && isB2g is not null && evidenceB2g != isB2g)
                    {
                        Incomplete();
                        eventB2g = null;
                    }
                    var senderConflict = eventEvidence?.SenderIsB2gPlatform is not null && detailEvidence?.SenderIsB2gPlatform is not null && eventEvidence.SenderIsB2gPlatform != detailEvidence.SenderIsB2gPlatform;
                    if (senderConflict) Incomplete();
                    var senderFact = senderConflict ? null : eventEvidence?.SenderIsB2gPlatform ?? detailEvidence?.SenderIsB2gPlatform;
                    bool? b2gSender = null;
                    if (isCurrent != true) b2gSender = senderFact;
                    else if (sender.Length == 1)
                    {
                        var ids = sender[0].Elements(Ram + "GlobalID").Where(id => (string?)id.Attribute("schemeID") == "0238").ToArray();
                        if (ids.Any(id => !id.HasElements && id.Value == "9999")) b2gSender = true;
                        else if (!ids.Any(id => id.HasElements) && ids.Any(id => !string.IsNullOrWhiteSpace(id.Value))) b2gSender = false;
                        else if (ids.Length == 0) b2gSender = false;
                    }
                    if (isCurrent == true && senderFact is not null && b2gSender is not null && senderFact != b2gSender)
                    { Incomplete(); b2gSender = null; }
                    if (senderConflict) b2gSender = null;
                    if (!exclusiveReason)
                    {
                        if (statuses.Length != 1 || statuses[0].HasElements || string.IsNullOrWhiteSpace(statuses[0].Value))
                        { Incomplete(); continue; }
                        if (statuses[0].Value != "210") continue;
                        if (b2gSender == false) continue;
                        if (codeLists is null || !codeLists.HasList("cdarReason210B2G")) Incomplete();
                        else if (!codeLists.Contains("cdarReason210B2G", reason.Value)) { /* Membership is checked separately. */ }
                        else if (b2gSender == true)
                        {
                            if (eventB2g is null) Incomplete();
                            else if (eventB2g == false)
                                issues.Add(new Issue("france-cdar-1.5", "error", "This B2G refusal requires a B2G invoice.", "BR-FR-CDV-CL-09"));
                        }
                        else Incomplete();
                        if (issues.Count >= 999) { Incomplete(); break; }
                        continue;
                    }
                    if (statuses.Length != 1 || statuses[0].HasElements || string.IsNullOrWhiteSpace(statuses[0].Value))
                        Incomplete();
                    else if (statuses[0].Value != "210")
                        issues.Add(new Issue("france-cdar-1.5", "error", "This reason is listed only for B2G refusal.", "BR-FR-CDV-CL-09"));
                    else
                    {
                        if (eventB2g is null) Incomplete();
                        else if (!eventB2g.Value)
                            issues.Add(new Issue("france-cdar-1.5", "error", "This refusal reason requires a B2G invoice.", "BR-FR-CDV-CL-09"));
                        if (b2gSender is null) Incomplete();
                        else if (b2gSender == false)
                            issues.Add(new Issue("france-cdar-1.5", "error", "This refusal reason requires the specified sender identifier.", "BR-FR-CDV-CL-09"));
                    }
                    if (issues.Count >= 999) { Incomplete(); break; }
                }
                if (issues.Count >= 999 || examinedReasons > 10000) break;
            }
            if (!complete) issues.Add(new Issue("france-cdar-1.5", "information", "Some reason checks could not be completed with the supplied data and supported codes.", "BR-FR-CDV-CL-09"));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-cdar-1.5", "information", "The CDAR reason checks could not be completed.", "BR-FR-CDV-CL-09")]);
        }
    }
}
