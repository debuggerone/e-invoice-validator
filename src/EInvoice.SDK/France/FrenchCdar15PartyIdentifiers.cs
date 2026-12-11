using System.Xml;
using System.Xml.Linq;
using System.Text;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks selected AFNOR 1.5 CDAR party identifier and endpoint schemes.</summary>
public static class FrenchCdar15PartyIdentifiers
{
    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";

    /// <remarks>Code-list identity must be independently trusted. This check does not authenticate party ownership or directory registration.</remarks>
    public static FrenchCdar15SupplementResult Check(byte[] xml, French15CodeLists? lists)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse")
                return new(false, [new Issue("france-cdar-1.5", "information", "The document is not a CDAR message.")]);
            var exchanged = root.Elements(Rsm + "ExchangedDocument").Take(2).ToArray();
            var acknowledgements = root.Elements(Rsm + "AcknowledgementDocument").Take(2).ToArray();
            if (exchanged.Length != 1 || acknowledgements.Length != 1)
                return new(false, [new Issue("france-cdar-1.5", "information", "The message or acknowledgement group is missing or ambiguous.")]);
            var issues = new List<Issue>();
            var missingLists = new HashSet<string>(StringComparer.Ordinal);
            var complete = true;
            var truncated = false;
            void AddIssue(Issue issue)
            {
                if (issues.Count < 999) issues.Add(issue);
                else if (!truncated)
                {
                    complete = false;
                    truncated = true;
                    if (issue.Severity == "error" && !issues.Any(i => i.Severity == "error")) issues[^1] = issue;
                    issues.Add(new Issue("france-cdar-1.5", "information", "Party identifier diagnostics were truncated."));
                }
                else if (issue.Severity == "error" && !issues.Any(i => i.Severity == "error")) issues[^2] = issue;
            }
            void CheckValues(IEnumerable<XElement> values, string list, string field, bool schemeRequired)
            {
                foreach (var value in values)
                {
                    if (value.HasElements) { complete = false; continue; }
                    var scheme = (string?)value.Attribute("schemeID");
                    if (string.IsNullOrWhiteSpace(scheme))
                    {
                        if (schemeRequired)
                            AddIssue(new Issue("france-cdar-1.5", "error", "The party identifier requires a scheme identifier.", "AFNOR-1.5-CARDINALITY-" + field));
                        continue;
                    }
                    if (lists is null || !lists.HasList(list))
                    {
                        complete = false;
                        if (missingLists.Add(list)) AddIssue(new Issue("france-cdar-1.5", "information", "A trusted code list is required: " + list + "."));
                    }
                    else if (!lists.Contains(list, scheme))
                        AddIssue(new Issue("france-cdar-1.5", "error", "The identifier scheme is not in the trusted code list.", "AFNOR-1.5-CODE-" + list));
                }
            }
            void CheckParties(IEnumerable<XElement> parties, string idField, string endpointField)
            {
                foreach (var party in parties)
                {
                    CheckValues(party.Elements(Ram + "GlobalID"), "partyIdentifierScheme", idField, true);
                    CheckValues(party.Elements(Ram + "URIUniversalCommunication").Elements(Ram + "URIID"), "endpointScheme", endpointField, true);
                }
            }
            CheckParties(exchanged[0].Elements(Ram + "SenderTradeParty"), "MDT-18", "MDT-35-1");
            CheckParties(exchanged[0].Elements(Ram + "IssuerTradeParty"), "MDT-37", "MDT-54-1");
            CheckParties(exchanged[0].Elements(Ram + "RecipientTradeParty"), "MDT-56", "MDT-73-1");
            foreach (var country in exchanged[0].Elements(Ram + "RecipientTradeParty").Elements(Ram + "PostalTradeAddress").Elements(Ram + "CountryID"))
            {
                if (country.HasElements) { complete = false; continue; }
                if (lists is null || !lists.HasList("country"))
                {
                    complete = false;
                    if (missingLists.Add("country")) AddIssue(new Issue("france-cdar-1.5", "information", "A trusted code list is required: country."));
                }
                else if (!lists.Contains("country", country.Value))
                    AddIssue(new Issue("france-cdar-1.5", "error", "The recipient country is not in the trusted code list.", "AFNOR-1.5-CODE-country"));
            }
            foreach (var reference in acknowledgements[0].Elements(Ram + "ReferenceReferencedDocument"))
            {
                CheckParties(reference.Elements(Ram + "IssuerTradeParty"), "MDT-130", "MDT-152-1");
                CheckParties(reference.Elements(Ram + "RecipientTradeParty"), "MDT-156", "MDT-178-1");
            }
            if (!complete && issues.Count < 1000 && !issues.Any(i => i.Severity == "information"))
                issues.Add(new Issue("france-cdar-1.5", "information", "A party identifier or code list is unavailable or ambiguous."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-cdar-1.5", "information", "The CDAR party identifier schemes could not be checked.")]);
        }
    }

    /// <summary>Checks the public-platform invoice reference seller SIREN requirement.</summary>
    /// <remarks>For invoice references; this does not establish that the SIREN belongs to the referenced seller.</remarks>
    public static FrenchCdar15SupplementResult CheckPublicInvoiceSiren(byte[] xml, bool addressedToPublicPlatform)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (!addressedToPublicPlatform) return new(true, []);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse")
                return new(false, [new Issue("france-cdar-1.5", "information", "The document is not a CDAR message.")]);
            var profiles = root.Elements(Rsm + "ExchangedDocumentContext").Elements(Ram + "GuidelineSpecifiedDocumentContextParameter").Elements(Ram + "ID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements || profiles[0].Value != "urn.cpro.gouv.fr:1p0:CDV:einvoicingF2")
                return new(false, [new Issue("france-cdar-1.5", "information", "The public-platform invoice reference profile is missing or ambiguous.")]);
            var acknowledgements = root.Elements(Rsm + "AcknowledgementDocument").Take(2).ToArray();
            if (acknowledgements.Length != 1)
                return new(false, [new Issue("france-cdar-1.5", "information", "The acknowledgement is missing or ambiguous.")]);
            var references = acknowledgements[0].Elements(Ram + "ReferenceReferencedDocument").ToArray();
            if (references.Length == 0) return new(false, [new Issue("france-cdar-1.5", "information", "The referenced invoice is missing.")]);
            var issues = new List<Issue>();
            var complete = true;
            void CheckPublicIds(IEnumerable<XElement> parties)
            {
                foreach (var id in parties.SelectMany(p => p.Elements(Ram + "GlobalID")))
                {
                    if (id.HasElements) { complete = false; continue; }
                    var scheme = (string?)id.Attribute("schemeID");
                    if (string.IsNullOrWhiteSpace(scheme)) { complete = false; continue; }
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
                    if (!valid)
                    {
                        if (issues.Count >= 999) { complete = false; return; }
                        issues.Add(new Issue("france-cdar-1.5", "error", "The public-platform party identifier or scheme is not permitted.", "FR-PPF-G1-73"));
                    }
                }
            }
            var exchanged = root.Elements(Rsm + "ExchangedDocument").Take(2).ToArray();
            if (exchanged.Length != 1) complete = false;
            else CheckPublicIds(exchanged[0].Elements().Where(p => p.Name == Ram + "IssuerTradeParty" || p.Name == Ram + "RecipientTradeParty"));
            foreach (var reference in references)
            {
                CheckPublicIds(reference.Elements().Where(p => p.Name == Ram + "IssuerTradeParty" || p.Name == Ram + "RecipientTradeParty"));
                var statuses = reference.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                if (statuses.Length != 1 || statuses[0].HasElements || string.IsNullOrWhiteSpace(statuses[0].Value)) { complete = false; continue; }
                if (statuses[0].Value == "501") continue;
                var groups = reference.Elements(Ram + "IssuerTradeParty").Take(2).ToArray();
                if (groups.Length > 1) { complete = false; continue; }
                var ids = groups.SelectMany(g => g.Elements(Ram + "GlobalID")).Where(id => (string?)id.Attribute("schemeID") == "0002").Take(2).ToArray();
                if (ids.Length == 1 && ids[0].HasElements) { complete = false; continue; }
                if (ids.Length != 1 || ids[0].Value.Length != 9 || !ids[0].Value.All(char.IsAsciiDigit))
                {
                    if (issues.Count >= 999)
                    {
                        issues.Add(new Issue("france-cdar-1.5", "information", "Seller SIREN diagnostics were truncated."));
                        return new(false, issues.AsReadOnly());
                    }
                    issues.Add(new Issue("france-cdar-1.5", "error", "A public-platform invoice reference requires exactly one nine-digit seller SIREN under scheme 0002.", "FR-PPF-G7-17"));
                }
            }
            if (!complete) issues.Add(new Issue("france-cdar-1.5", "information", "A referenced seller or status is ambiguous.", "FR-PPF-G7-17"));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-cdar-1.5", "information", "The public-platform seller SIREN could not be checked.")]);
        }
    }

    /// <summary>Checks the public-platform B2G message issuer SIRET requirement using authenticated invoice context.</summary>
    public static FrenchCdar15SupplementResult CheckPublicIssuerContext(byte[] xml, bool addressedToPublicPlatform, bool? isB2g)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (!addressedToPublicPlatform) return new(true, []);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse")
                return new(false, [new Issue("france-cdar-1.5", "information", "The document is not a CDAR message.")]);
            var profiles = root.Elements(Rsm + "ExchangedDocumentContext").Elements(Ram + "GuidelineSpecifiedDocumentContextParameter").Elements(Ram + "ID").Take(2).ToArray();
            var acknowledgements = root.Elements(Rsm + "AcknowledgementDocument").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements || profiles[0].Value != "urn.cpro.gouv.fr:1p0:CDV:einvoicingF2" || acknowledgements.Length != 1)
                return new(false, [new Issue("france-cdar-1.5", "information", "The public-platform invoice reference profile is missing or ambiguous.")]);
            var references = acknowledgements[0].Elements(Ram + "ReferenceReferencedDocument").ToArray();
            if (references.Length == 0) return new(false, [new Issue("france-cdar-1.5", "information", "The referenced invoice is missing.")]);
            var statuses = references.Select(r => r.Elements(Ram + "ProcessConditionCode").Take(2).ToArray()).ToArray();
            if (statuses.Any(s => s.Length != 1 || s[0].HasElements || string.IsNullOrWhiteSpace(s[0].Value)))
                return new(false, [new Issue("france-cdar-1.5", "information", "The referenced invoice status is missing or ambiguous.", "FR-PPF-G6-26")]);
            if (statuses.All(s => s[0].Value == "501")) return new(true, []);
            if (isB2g is null)
                return new(false, [new Issue("france-cdar-1.5", "information", "Authenticated B2B or B2G invoice context is required for the message issuer.", "FR-PPF-G6-26")]);
            if (!isB2g.Value) return new(true, []);
            var documents = root.Elements(Rsm + "ExchangedDocument").Take(2).ToArray();
            var issuers = documents.Length == 1 ? documents[0].Elements(Ram + "IssuerTradeParty").Take(2).ToArray() : [];
            if (issuers.Length != 1)
                return new(false, [new Issue("france-cdar-1.5", "information", "The message issuer is missing or ambiguous.", "FR-PPF-G6-26")]);
            var ids = issuers[0].Elements(Ram + "GlobalID").Where(id => (string?)id.Attribute("schemeID") == "0009").ToArray();
            if (ids.Any(id => !id.HasElements && id.Value.Length == 14 && id.Value.All(char.IsAsciiDigit))) return new(true, []);
            if (ids.Any(id => id.HasElements))
                return new(false, [new Issue("france-cdar-1.5", "information", "The message issuer SIRET is ambiguous.", "FR-PPF-G6-26")]);
            return new(true, [new Issue("france-cdar-1.5", "error", "A B2G invoice message requires an issuer SIRET under scheme 0009.", "FR-PPF-G6-26")]);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-cdar-1.5", "information", "The public-platform issuer context could not be checked.")]);
        }
    }
}
