using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks selected AFNOR CDAR identifier, party, reference and timestamp cardinalities.</summary>
public static class FrenchCdar15Cardinality
{
    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
    private static readonly XNamespace Qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";

    /// <summary>Checks the public-platform single-business-object requirement with a confirmed subject.</summary>
    public static FrenchCdar15SupplementResult CheckSingleObject(byte[] xml, FrenchStatusSubject subject)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var profile = FrenchCdarPublicProfile.Check(xml, subject);
            if (!profile.Complete || profile.Issues.Any(i => i.Severity == "error"))
                return new(false, [new Issue("france-cdar-1.5", "information", "The lifecycle subject or profile is ambiguous.", "FR-PPF-P1-14")]);
            if (subject == FrenchStatusSubject.TransportFlow) return new(true, []);
            var root = FrenchBoundedXml.Load(xml);
            var acknowledgement = root.Elements(Rsm + "AcknowledgementDocument").Single();
            var references = acknowledgement.Elements(Ram + "ReferenceReferencedDocument").Take(2).ToArray();
            if (subject == FrenchStatusSubject.Invoice)
            {
                var statuses = references.SelectMany(r => r.Elements(Ram + "ProcessConditionCode")).Take(2).ToArray();
                if (references.Length != 1 || statuses.Length != 1 || statuses[0].HasElements || string.IsNullOrWhiteSpace(statuses[0].Value))
                    return new(false, [new Issue("france-cdar-1.5", "information", "The invoice status does not establish whether the object is an unreadable flow.", "FR-PPF-P1-14")]);
                if (statuses[0].Value == "501") return new(true, []);
            }
            var groups = acknowledgement.Elements(Ram + "MultipleReferencesIndicator").Take(2).ToArray();
            var indicators = groups.SelectMany(g => g.Elements(Udt + "Indicator")).Take(2).ToArray();
            if (indicators.Any(i => i.HasElements))
                return new(false, [new Issue("france-cdar-1.5", "information", "The multiple-reference indicator is ambiguous.", "FR-PPF-P1-14")]);
            if (references.Length != 1 || groups.Length != 1 || indicators.Length != 1 || indicators[0].Value is not ("false" or "0"))
                return new(true, [new Issue("france-cdar-1.5", "error", "A public-platform business-object lifecycle message requires one reference and a false multiple-reference indicator.", "FR-PPF-P1-14")]);
            return new(true, []);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-cdar-1.5", "information", "The single-object requirement could not be checked.", "FR-PPF-P1-14")]);
        }
    }

    public static FrenchCdar15SupplementResult Check(byte[] xml, bool addressedToPublicPlatform)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse")
                return new(false, [new Issue("france-cdar-1.5", "information", "The document is not a CDAR message.")]);
            var issues = new List<Issue>();
            var complete = true;
            XElement[] Groups(XElement parent, XName name, string field, int min, int? max)
            {
                var groups = parent.Elements(name).ToArray();
                if (groups.Length < min || (max is not null && groups.Length > max.Value))
                {
                    if (issues.Count < 999)
                        issues.Add(new Issue("france-cdar-1.5", "error", "The mapped CDAR field has an invalid number of occurrences: " + field + ".", "AFNOR-1.5-CARDINALITY-" + field));
                    else complete = false;
                }
                return groups;
            }
            void Timestamp(XElement parent, XName groupName, string groupField, string valueField, bool required, XNamespace valueNamespace)
            {
                foreach (var group in Groups(parent, groupName, groupField, required ? 1 : 0, 1))
                    Groups(group, valueNamespace + "DateTimeString", valueField, 1, 1);
            }
            void Party(XElement parent, XName partyName, string partyField, int min, int? max, string roleField, string communicationField, string endpointField)
            {
                foreach (var party in Groups(parent, partyName, partyField, min, max))
                {
                    Groups(party, Ram + "RoleCode", roleField, 0, 1);
                    var nameField = partyField switch { "MDG-9" => "MDT-20", "MDG-16" => "MDT-39", "MDG-23" => "MDT-58", "MDG-41" => "MDT-157", _ => "MDT-131" };
                    Groups(party, Ram + "Name", nameField, 0, 1);
                    foreach (var communication in Groups(party, Ram + "URIUniversalCommunication", communicationField, 0, 1))
                        Groups(communication, Ram + "URIID", endpointField, 0, 1);
                    if (partyField == "MDG-23")
                        foreach (var address in Groups(party, Ram + "PostalTradeAddress", "MDG-28", 0, 1))
                            Groups(address, Ram + "CountryID", "MDT-72", 0, 1);
                    if (partyField == "MDG-9")
                        foreach (var contact in party.Elements(Ram + "DefinedTradeContact"))
                        {
                            Groups(contact, Ram + "PersonName", "MDT-22", 0, 1);
                            Groups(contact, Ram + "DepartmentName", "MDT-23", 0, 1);
                            foreach (var telephone in contact.Elements(Ram + "TelephoneUniversalCommunication"))
                                Groups(telephone, Ram + "CompleteNumber", "MDT-25", 0, 1);
                            foreach (var email in Groups(contact, Ram + "EmailURIUniversalCommunication", "MDG-13", 0, 1))
                                Groups(email, Ram + "URIID", "MDT-27", 0, 1);
                        }
                }
            }
            var contexts = Groups(root, Rsm + "ExchangedDocumentContext", "MDB-1", 1, 1);
            var documents = Groups(root, Rsm + "ExchangedDocument", "MDB-2", 1, 1);
            var acknowledgements = Groups(root, Rsm + "AcknowledgementDocument", "MDB-3", 1, 1);
            foreach (var context in contexts)
                foreach (var guideline in Groups(context, Ram + "GuidelineSpecifiedDocumentContextParameter", "MDG-3", 1, 1))
                    Groups(guideline, Ram + "ID", "MDT-3", 1, 1);
            foreach (var document in documents)
            {
                Groups(document, Ram + "ID", "MDT-4", 1, 1);
                Groups(document, Ram + "Name", "MDT-5", addressedToPublicPlatform ? 1 : 0, 1);
                Timestamp(document, Ram + "IssueDateTime", "MDG-4", "MDT-8", true, Udt);
                Party(document, Ram + "SenderTradeParty", "MDG-9", 1, 1, "MDT-21", "MDG-15", "MDT-35");
                Party(document, Ram + "IssuerTradeParty", "MDG-16", 1, 1, "MDT-40", "MDG-22", "MDT-54");
                Party(document, Ram + "RecipientTradeParty", "MDG-23", 1, null, "MDT-59", "MDG-29", "MDT-73");
            }
            foreach (var acknowledgement in acknowledgements)
            {
                Timestamp(acknowledgement, Ram + "IssueDateTime", "MDG-31", "MDT-78", true, Udt);
                foreach (var reference in Groups(acknowledgement, Ram + "ReferenceReferencedDocument", "MDG-32", 1, addressedToPublicPlatform ? 1 : null))
                {
                    Groups(reference, Ram + "IssuerAssignedID", "MDT-87", 1, 1);
                    Groups(reference, Ram + "ProcessConditionCode", "MDT-105", addressedToPublicPlatform ? 1 : 0, 1);
                    Timestamp(reference, Ram + "ReceiptDateTime", "MDG-34", "MDT-95", addressedToPublicPlatform, Udt);
                    Timestamp(reference, Ram + "FormattedIssueDateTime", "MDG-35", "MDT-100", false, Qdt);
                    Party(reference, Ram + "IssuerTradeParty", "MDG-40", 0, 1, "MDT-132", "MDT-151", "MDT-152");
                    Party(reference, Ram + "RecipientTradeParty", "MDG-41", 0, null, "MDT-158", "MDT-177", "MDT-178");
                    foreach (var detail in reference.Elements(Ram + "SpecifiedDocumentStatus"))
                    {
                        var sequences = Groups(detail, Ram + "SequenceNumeric", "MDT-124-2", addressedToPublicPlatform ? 1 : 0, 1);
                        if (addressedToPublicPlatform && sequences.Length == 1)
                        {
                            if (sequences[0].HasElements) complete = false;
                            else if (string.IsNullOrWhiteSpace(sequences[0].Value))
                            {
                                if (issues.Count < 999) issues.Add(new Issue("france-cdar-1.5", "error", "A public-platform status detail requires a sequence number.", "AFNOR-1.5-CARDINALITY-MDT-124-2"));
                                else complete = false;
                            }
                        }
                        Timestamp(detail, Ram + "ReferenceDateTime", "MDG-38", "MDT-110", false, Udt);
                    }
                }
            }
            if (!complete) issues.Add(new Issue("france-cdar-1.5", "information", "CDAR cardinality diagnostics were truncated."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-cdar-1.5", "information", "The CDAR cardinalities could not be checked.")]);
        }
    }
}
