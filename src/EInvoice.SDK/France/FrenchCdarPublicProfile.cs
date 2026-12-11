using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks the public-platform profile and referenced object-type combinations in the supplied AFNOR annex.</summary>
public static class FrenchCdarPublicProfile
{
    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private const string Prefix = "urn.cpro.gouv.fr:1p0:CDV:";
    private static readonly HashSet<string> Profiles = new(StringComparer.Ordinal)
        { Prefix + "flux", Prefix + "einvoicingF2", Prefix + "einvoicingF1", Prefix + "ereportingF10", Prefix + "annuaire", Prefix + "messageCDV" };

    /// <remarks>The subject is caller-supplied context; conflicting context is inconclusive. This is not a schema check.</remarks>
    public static FrenchCdar15SupplementResult Check(byte[] xml, FrenchStatusSubject? subject = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            var contexts = root.Elements(Rsm + "ExchangedDocumentContext").Take(2).ToArray();
            var acknowledgements = root.Elements(Rsm + "AcknowledgementDocument").Take(2).ToArray();
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse" || contexts.Length > 1 || acknowledgements.Length != 1 ||
                (subject is not null && !Enum.IsDefined(subject.Value)))
                return new(false, [new Issue("france-cdar-1.5", "information", "The public-platform profile, acknowledgement or supplied subject is ambiguous.", "FR-PPF-G7-14")]);
            var issues = new List<Issue>();
            var complete = true;
            var groups = contexts.SelectMany(c => c.Elements(Ram + "GuidelineSpecifiedDocumentContextParameter")).Take(2).ToArray();
            var ids = groups.SelectMany(g => g.Elements(Ram + "ID")).Take(2).ToArray();
            string? profile = null;
            if (groups.Length > 1 || ids.Length > 1 || ids.Any(id => id.HasElements)) complete = false;
            else if (ids.Length == 0 || string.IsNullOrWhiteSpace(ids[0].Value))
                issues.Add(new Issue("france-cdar-1.5", "error", "A public-platform lifecycle profile identifier is required.", "FR-PPF-G7-14"));
            else
            {
                profile = ids[0].Value;
                if (!Profiles.Contains(profile))
                    complete = false;
            }
            var expectedProfile = subject switch
            {
                FrenchStatusSubject.Invoice => Prefix + "einvoicingF2",
                FrenchStatusSubject.MandatoryInvoiceData => Prefix + "einvoicingF1",
                FrenchStatusSubject.EReportingIn or FrenchStatusSubject.EReportingRe => Prefix + "ereportingF10",
                FrenchStatusSubject.TransportFlow => Prefix + "flux",
                FrenchStatusSubject.DirectoryData => Prefix + "annuaire",
                FrenchStatusSubject.LifecycleMessage => Prefix + "messageCDV",
                _ => null
            };
            var subjectConflict = expectedProfile is not null && profile is not null && Profiles.Contains(profile) && profile != expectedProfile;
            if (subjectConflict) complete = false;
            var references = acknowledgements[0].Elements(Ram + "ReferenceReferencedDocument").ToArray();
            if (references.Length == 0) complete = false;
            foreach (var reference in references)
            {
                var referenceConflict = subjectConflict;
                // Annex A maps G7.14 to MDT-97 on each reference. MDT-3 is a
                // separate message profile and cannot stand in for that field.
                var referenceProfiles = reference.Elements(Ram + "ReferenceTypeCode").Take(2).ToArray();
                if (referenceProfiles.Length != 1 || referenceProfiles[0].HasElements ||
                    string.IsNullOrWhiteSpace(referenceProfiles[0].Value) || !Profiles.Contains(referenceProfiles[0].Value))
                    complete = false;
                else if ((expectedProfile is not null && referenceProfiles[0].Value != expectedProfile) ||
                    (profile is not null && Profiles.Contains(profile) && referenceProfiles[0].Value != profile))
                {
                    complete = false;
                    referenceConflict = true;
                }
                var types = reference.Elements(Ram + "TypeCode").Take(2).ToArray();
                if (types.Length > 1 || types.Any(t => t.HasElements)) { complete = false; continue; }
                if (types.Length == 0 || string.IsNullOrWhiteSpace(types[0].Value))
                {
                    // The invoice profile has a stated exception for an unreadable flow.
                    var statuses = reference.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                    if (profile != Prefix + "einvoicingF2" || statuses.Length != 1 || statuses[0].HasElements || statuses[0].Value != "501") complete = false;
                    continue;
                }
                if (profile is null || !Profiles.Contains(profile)) { complete = false; continue; }
                var type = types[0].Value;
                if (referenceConflict) { complete = false; continue; }
                // BR-FR-04 permits 262 while G1.01, referenced by G7.15, omits it.
                if (profile == Prefix + "einvoicingF2" && type == "262") { complete = false; continue; }
                var allowed = profile switch
                {
                    Prefix + "flux" => type == "303",
                    Prefix + "einvoicingF1" or Prefix + "ereportingF10" => type == "304",
                    Prefix + "messageCDV" => type == "305",
                    Prefix + "annuaire" => type == "306",
                    Prefix + "einvoicingF2" => FrenchInvoice15IdentitySupplement.IsSupportedDocumentType(type) && type != "262",
                    _ => false
                };
                if (!allowed)
                {
                    // Status 501 may describe an unreadable flow even when the
                    // invoice profile is used; the annex also waives its invoice type.
                    var statuses = reference.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                    if (profile == Prefix + "einvoicingF2" &&
                        (statuses.Length != 1 || statuses[0].HasElements || string.IsNullOrWhiteSpace(statuses[0].Value) || statuses[0].Value == "501"))
                    { complete = false; continue; }
                    if (issues.Count >= 999) { complete = false; break; }
                    issues.Add(new Issue("france-cdar-1.5", "error", "The referenced object type does not match the public-platform lifecycle profile.", "FR-PPF-G7-15"));
                }
            }
            if (!complete) issues.Add(new Issue("france-cdar-1.5", "information", "The profile, referenced object type or supplied subject is missing, ambiguous or conflicting.", "FR-PPF-G7-14"));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-cdar-1.5", "information", "The public-platform profile could not be checked.", "FR-PPF-G7-14")]);
        }
    }
}
