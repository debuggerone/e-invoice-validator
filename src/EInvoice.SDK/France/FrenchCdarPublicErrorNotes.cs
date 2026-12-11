using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks G7.29 anomaly-note fields using independently established event facts.</summary>
public static class FrenchCdarPublicErrorNotes
{
    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private const string Rule = "FR-PPF-G7-29";

    public static FrenchCdar15SupplementResult Check(byte[] xml, FrenchStatusSubject subject, FrenchCdar15ReasonEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            var acknowledgements = root.Elements(Rsm + "AcknowledgementDocument").Take(2).ToArray();
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse" || acknowledgements.Length != 1 || !Enum.IsDefined(subject))
                return new(false, [new Issue("france-cdar-1.5", "information", "The anomaly note subject or acknowledgement is ambiguous.", Rule)]);
            var bound = FrenchCdar15ReasonContext.BindEvents(xml, root, evidence);
            var boundDetails = FrenchCdar15ReasonContext.BindDetails(xml, root, evidence);
            var boundReferences = FrenchCdar15ReasonContext.BindReferences(xml, root, evidence);
            var issues = new List<Issue>();
            var complete = true;
            var examined = 0;
            bool Relevant(string status) => (subject, status) switch
            {
                (FrenchStatusSubject.TransportFlow, "501") or (FrenchStatusSubject.MandatoryInvoiceData, "251") or
                (FrenchStatusSubject.EReportingIn or FrenchStatusSubject.EReportingRe, "301") or
                (FrenchStatusSubject.LifecycleMessage, "601") or (FrenchStatusSubject.DirectoryData, "401") or
                (FrenchStatusSubject.Invoice, "213") => true,
                _ => false
            };
            void Add(string message)
            {
                if (issues.Count >= 999) { complete = false; return; }
                issues.Add(new Issue("france-cdar-1.5", "error", message, Rule));
            }
            void RequireFact(bool? value, string message)
            {
                if (value is null) complete = false;
                else if (value == false) Add(message);
            }
            bool? Applies(FrenchCdar15ReasonEventEvidence facts, out FrenchCdarAnomalySource? source)
            {
                source = null;
                if (facts.AnomalyKind is null || !Enum.IsDefined(facts.AnomalyKind.Value)) return null;
                if (facts.AnomalyKind == FrenchCdarAnomalyKind.Application) return true;
                if (facts.AnomalySource is not null && !Enum.IsDefined(facts.AnomalySource.Value)) return null;
                source = subject switch
                {
                    FrenchStatusSubject.MandatoryInvoiceData => FrenchCdarAnomalySource.Flow1,
                    FrenchStatusSubject.LifecycleMessage when facts.LifecycleRefersToInvoice == true => FrenchCdarAnomalySource.InvoiceLifecycleFlow6,
                    FrenchStatusSubject.LifecycleMessage when facts.LifecycleRefersToInvoice == false => FrenchCdarAnomalySource.Other,
                    _ => facts.AnomalySource
                };
                if (source is null || (facts.AnomalySource is not null && facts.AnomalySource != source)) return null;
                if ((subject is FrenchStatusSubject.EReportingIn or FrenchStatusSubject.EReportingRe) &&
                    source is not (FrenchCdarAnomalySource.Flow10 or FrenchCdarAnomalySource.Other)) return null;
                if (subject == FrenchStatusSubject.DirectoryData &&
                    source is not (FrenchCdarAnomalySource.DirectoryFlow13 or FrenchCdarAnomalySource.Other)) return null;
                return source != FrenchCdarAnomalySource.Other;
            }
            var references = acknowledgements[0].Elements(Ram + "ReferenceReferencedDocument").ToArray();
            if (references.Length == 0) complete = false;
            foreach (var reference in references)
            {
                var types = reference.Elements(Ram + "TypeCode").Take(2).ToArray();
                if (types.Length != 1 || types[0].HasElements || string.IsNullOrWhiteSpace(types[0].Value)) { complete = false; continue; }
                var subjectMatches = subject switch
                {
                    FrenchStatusSubject.TransportFlow => types[0].Value == "303",
                    FrenchStatusSubject.MandatoryInvoiceData or FrenchStatusSubject.EReportingIn or FrenchStatusSubject.EReportingRe => types[0].Value == "304",
                    FrenchStatusSubject.LifecycleMessage => types[0].Value == "305",
                    FrenchStatusSubject.DirectoryData => types[0].Value == "306",
                    FrenchStatusSubject.Invoice => FrenchInvoice15IdentitySupplement.IsSupportedDocumentType(types[0].Value),
                    _ => false
                };
                if (!subjectMatches) { complete = false; continue; }
                var statuses = reference.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                if (statuses.Length != 1 || statuses[0].HasElements || string.IsNullOrWhiteSpace(statuses[0].Value)) { complete = false; continue; }
                var details = reference.Elements(Ram + "SpecifiedDocumentStatus").ToArray();
                var hasCurrentReason = false;
                if (details.Length > 0 && boundReferences.ContainsKey(reference)) complete = false;
                if (details.Length == 0 && boundReferences.TryGetValue(reference, out var referenceFacts))
                {
                    if (referenceFacts.IsCurrentStatus == false) complete = false;
                    else
                    {
                        var applies = Applies(referenceFacts, out _);
                        if (applies is null) complete = false;
                        else
                        {
                            hasCurrentReason = true;
                            if (applies == true) Add("The anomaly requires a status note.");
                        }
                    }
                }
                foreach (var detail in details)
                {
                    var detailStatuses = detail.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                    if (detailStatuses.Length > 1 || detailStatuses.Any(s => s.HasElements || string.IsNullOrWhiteSpace(s.Value))) { complete = false; continue; }
                    var status = detailStatuses.Length == 0 ? statuses[0].Value : detailStatuses[0].Value;
                    var reasons = detail.Elements(Ram + "ReasonCode").ToArray();
                    var candidates = new List<FrenchCdar15ReasonEventEvidence>();
                    boundDetails.TryGetValue(detail, out var detailFacts);
                    if (detailFacts is not null)
                    {
                        if (reasons.Any(reason => bound.TryGetValue(reason, out var reasonFacts) && reasonFacts.AnomalyKind is not null))
                        { complete = false; continue; }
                        candidates.Add(detailFacts);
                    }
                    else
                    {
                        if (reasons.Length == 0) { if (Relevant(status)) complete = false; continue; }
                        foreach (var reason in reasons)
                        {
                            if (reason.HasElements || !bound.TryGetValue(reason, out var facts)) { complete = false; continue; }
                            candidates.Add(facts);
                        }
                    }
                    foreach (var facts in candidates)
                    {
                        if (++examined > 10000 || issues.Count >= 999) { complete = false; break; }
                        if (detailStatuses.Length == 1 && facts.IsCurrentStatus == true && status != statuses[0].Value) { complete = false; continue; }
                        if (detailStatuses.Length == 0 && facts.IsCurrentStatus == false) { complete = false; continue; }
                        if (detailStatuses.Length == 0 || facts.IsCurrentStatus == true) hasCurrentReason = true;
                        if (detailStatuses.Length == 1 && status == statuses[0].Value && facts.IsCurrentStatus is null) complete = false;
                        var applies = Applies(facts, out var source);
                        if (applies is null) { complete = false; continue; }
                        if (applies == false) continue;
                        var functional = facts.AnomalyKind == FrenchCdarAnomalyKind.Functional;
                        var notes = detail.Elements(Ram + "IncludedNote").ToArray();
                        if (notes.Length == 0) { Add("The anomaly requires a status note."); continue; }
                        XElement? note;
                        if (notes.Length == 1) note = notes[0];
                        else if (!string.IsNullOrWhiteSpace(facts.NoteSubjectCode))
                        {
                            var matched = notes.Where(n => n.Elements(Ram + "SubjectCode").Count() == 1 &&
                                n.Elements(Ram + "SubjectCode").Any(s => !s.HasElements && s.Value == facts.NoteSubjectCode)).Take(2).ToArray();
                            note = matched.Length == 1 ? matched[0] : null;
                        }
                        else note = null;
                        if (note is null) { complete = false; continue; }
                        var subjectCodes = note.Elements(Ram + "SubjectCode").Take(2).ToArray();
                        if (facts.NoteSubjectCode is not null && subjectCodes.Length == 1 && !subjectCodes[0].HasElements && subjectCodes[0].Value != facts.NoteSubjectCode)
                        { complete = false; continue; }
                        bool RequireField(XElement[] values, string name, bool repeatable = false)
                        {
                            if ((!repeatable && values.Length > 1) || values.Any(v => v.HasElements)) { complete = false; return false; }
                            if (!values.Any(v => !string.IsNullOrWhiteSpace(v.Value))) { Add("The anomaly note requires " + name + "."); return false; }
                            return true;
                        }
                        var hasSubject = RequireField(subjectCodes, "the affected file, field or directory entry");
                        if (!functional)
                        {
                            if (hasSubject) RequireFact(facts.SubjectIdentifiesInvalidFiles, "The anomaly note does not identify the invalid files.");
                            continue;
                        }
                        var hasContent = RequireField(note.Elements(Ram + "Content").ToArray(), "the anomaly description", repeatable: true);
                        if (source == FrenchCdarAnomalySource.DirectoryFlow13)
                        {
                            if (hasSubject) RequireFact(facts.DirectorySubjectIdentifiesIteration, "The note subject does not identify the directory iteration.");
                            if (hasContent) RequireFact(facts.DirectoryContentIdentifiesFieldAndRule, "The note does not identify the invalid field and rule.");
                            RequireFact(facts.DirectoryMessageIncludedWhenAvailable, "The available directory error message is missing.");
                        }
                        else
                        {
                            RequireField(note.Elements(Ram + "ContentCode").Take(2).ToArray(), "the violated rule code");
                            if (hasSubject && hasContent) RequireFact(facts.ErrorMessageMatchesSubject, "The error message does not concern the referenced data.");
                        }
                    }
                    if (examined > 10000 || issues.Count >= 999) break;
                }
                if (Relevant(statuses[0].Value) && !hasCurrentReason) complete = false;
                if (examined > 10000 || issues.Count >= 999) break;
            }
            if (!complete) issues.Add(new Issue("france-cdar-1.5", "information", "An anomaly, note selection or its semantic context is missing or ambiguous.", Rule));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-cdar-1.5", "information", "The anomaly-note check could not be completed.", Rule)]);
        }
    }
}
