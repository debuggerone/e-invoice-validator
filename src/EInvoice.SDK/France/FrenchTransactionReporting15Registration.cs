// Checks French VAT-registration-dependent SIREN obligations with report-bound evidence.
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Whether the party is subject to VAT in France and whether its reported SIREN is known to INSEE.</summary>
public sealed record FrenchReportingRegistrationParty(bool? SubjectToFrenchVat, bool? ReportedSirenKnownToInsee)
{
    /// <summary>Optional exact SIREN to which the authenticated registry result applies.</summary>
    public string? AssessedSiren { get; init; }
}
/// <summary>Caller-authenticated relationship between an aggregate seller and one XML party.</summary>
/// <param name="Source">Either issuer or invoiceSeller.</param>
/// <param name="InvoiceGroupIndex">Zero-based invoice/transaction group index, required only for invoiceSeller.</param>
public sealed record FrenchReportingAggregateSellerBinding(string Source, int? InvoiceGroupIndex = null);
/// <summary>Independent seller and buyer facts for one invoice.</summary>
public sealed record FrenchReportingRegistrationContext(FrenchReportingRegistrationParty? Seller, FrenchReportingRegistrationParty? Buyer,
    bool? AggregateIsB2C = null, string? AggregateSellerSiren = null)
{
    /// <summary>Authenticated presence or absence of the B2C aggregate seller's SIREN; null means unknown.</summary>
    public bool? AggregateSellerSirenPresent { get; init; }
    /// <summary>Explicit relationship to the report issuer or another invoice's seller; it is not inferred from the report.</summary>
    public FrenchReportingAggregateSellerBinding? AggregateSellerBinding { get; init; }
}
/// <summary>Facts indexed by transaction group order and bound to the exact report bytes.</summary>
public sealed record FrenchReportingRegistrationEvidence(string InputSha256, IReadOnlyDictionary<int, FrenchReportingRegistrationContext> ByGroup);

public static partial class FrenchTransactionReporting15Validator
{
    /// <summary>Checks the reportable parts of G1.65 and G1.66 using caller-authenticated facts.</summary>
    public static FrenchReporting15Result CheckRegistration(byte[] xml, FrenchReportingRegistrationEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        var complete = true;
        var aggregateScopeUnresolved = false;
        var aggregateBindingUnresolved = false;
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException();
            var snapshot = (byte[])xml.Clone();
            var hash = Convert.ToHexString(SHA256.HashData(snapshot));
            if (evidence is not null && (evidence.ByGroup is null || evidence.ByGroup.Count > 10000 ||
                !string.Equals(evidence.InputSha256, hash, StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException();
            var root = FrenchBoundedXml.Load(snapshot);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length != 1) throw new InvalidDataException();
            var groups = reports[0].Elements().Where(x => x.Name == XName.Get("Invoice") || x.Name == XName.Get("Transactions")).Take(10001).ToArray();
            if (groups.Length is 0 or > 10000) throw new InvalidDataException();
            if (evidence?.ByGroup.Keys.Any(i => i < 0 || i >= groups.Length) == true) complete = false;
            for (var i = 0; i < groups.Length; i++)
            {
                FrenchReportingRegistrationContext? context = null;
                evidence?.ByGroup.TryGetValue(i, out context);
                if (groups[i].Name != XName.Get("Invoice"))
                {
                    CheckAggregate(root, groups, context);
                    if (issues.Count >= 998) { complete = false; break; }
                    continue;
                }
                if (context?.AggregateIsB2C is not null || context?.AggregateSellerSiren is not null || context?.AggregateSellerSirenPresent is not null || context?.AggregateSellerBinding is not null) complete = false;
                CheckParty(groups[i], "Seller", context?.Seller, "FR-PPF-G1-65");
                CheckParty(groups[i], "Buyer", context?.Buyer, "FR-PPF-G1-66");
                if (issues.Count >= 998) { complete = false; break; }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (aggregateScopeUnresolved)
            issues.Add(new Issue("france-reporting-1.5", "information", aggregateBindingUnresolved
                ? "The aggregate seller field or authenticated XML binding is ambiguous; rule scope remains unresolved."
                : "The aggregate seller field and rule scope are not unambiguously specified.", "FR-PPF-G1-69"));
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "French VAT registration or INSEE evidence is missing, ambiguous or does not match the report."));
        return new(complete, issues.AsReadOnly());

        void CheckAggregate(XElement root, XElement[] groups, FrenchReportingRegistrationContext? context)
        {
            if (context?.Buyer is not null) complete = false;
            if (context?.AggregateIsB2C is null) { complete = false; return; }
            var seller = context.Seller;
            var hasIdentityFacts = context.AggregateSellerBinding is not null || context.AggregateSellerSiren is not null ||
                context.AggregateSellerSirenPresent is not null || seller?.AssessedSiren is not null || seller?.ReportedSirenKnownToInsee is not null;
            if (context.AggregateIsB2C == false)
            {
                if (seller is not null || hasIdentityFacts) complete = false;
                return;
            }
            if (seller?.SubjectToFrenchVat is null) { complete = false; return; }
            if (seller.SubjectToFrenchVat == false)
            {
                if (hasIdentityFacts) complete = false;
                return;
            }
            // The workbook names an invoice seller field even though the
            // aggregate has none. A party link can check facts against XML,
            // but cannot itself resolve the conflicting applicability scope.
            complete = false;
            aggregateScopeUnresolved = true;
            if (seller.AssessedSiren is not null && context.AggregateSellerSiren is not null &&
                seller.AssessedSiren != context.AggregateSellerSiren)
            {
                aggregateBindingUnresolved = true;
                return;
            }
            string? xmlSiren = null;
            if (context.AggregateSellerBinding is { } binding)
            {
                XElement? party = null;
                if (binding.Source == "issuer" && binding.InvoiceGroupIndex is null)
                {
                    var documents = root.Elements("ReportDocument").Take(2).ToArray();
                    var issuers = documents.Elements("Issuer").Take(2).ToArray();
                    var roles = issuers.Elements("RoleCode").Take(2).ToArray();
                    if (documents.Length == 1 && issuers.Length == 1 && roles.Length == 1 && !roles[0].HasElements &&
                        !roles[0].Attributes().Any(a => !a.IsNamespaceDeclaration) && roles[0].Value == "SE")
                        party = issuers[0];
                }
                else if (binding.Source == "invoiceSeller" && binding.InvoiceGroupIndex is int index &&
                    index >= 0 && index < groups.Length && groups[index].Name == XName.Get("Invoice"))
                {
                    var sellers = groups[index].Elements("Seller").Take(2).ToArray();
                    if (sellers.Length == 1) party = sellers[0];
                }
                if (party is not null)
                {
                    var ids = party.Elements(binding.Source == "issuer" ? "Id" : "CompanyId").Take(2).ToArray();
                    if (ids.Length == 1 && !ids[0].HasElements && (string?)ids[0].Attribute("schemeId") == "0002" &&
                        !ids[0].Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != "schemeId") &&
                        FrenchReporting15Mapping.IsValidReportingPartyIdentifier("0002", ids[0].Value))
                    {
                        xmlSiren = ids[0].Value;
                        if (context.AggregateSellerSirenPresent == false ||
                            (context.AggregateSellerSiren is not null && context.AggregateSellerSiren != xmlSiren) ||
                            (seller.AssessedSiren is not null && seller.AssessedSiren != xmlSiren))
                        {
                            aggregateBindingUnresolved = true;
                            return;
                        }
                    }
                }
                if (xmlSiren is null) aggregateBindingUnresolved = true;
            }
            if (context.AggregateSellerSirenPresent == false)
            {
                if (context.AggregateSellerSiren is not null || seller.ReportedSirenKnownToInsee is not null || seller.AssessedSiren is not null) return;
                issues.Add(new Issue("france-reporting-1.5", "error", "The B2C seller has no SIREN according to the supplied evidence.", "FR-PPF-G1-69"));
                return;
            }
            if (xmlSiren is not null)
            {
                if (seller.ReportedSirenKnownToInsee == false)
                    issues.Add(new Issue("france-reporting-1.5", "error", "The XML-linked B2C seller SIREN is not known to INSEE according to the supplied evidence.", "FR-PPF-G1-69"));
                return;
            }
            if (context.AggregateSellerSiren is not string externalSiren) return;
            if (!FrenchReporting15Mapping.IsValidReportingPartyIdentifier("0002", externalSiren))
            {
                issues.Add(new Issue("france-reporting-1.5", "error", "The B2C seller requires a SIREN according to the supplied evidence.", "FR-PPF-G1-69"));
                return;
            }
            if (context.AggregateSellerBinding is not null && seller.AssessedSiren != externalSiren) return;
            if (seller.ReportedSirenKnownToInsee == false)
                issues.Add(new Issue("france-reporting-1.5", "error", "The independently supplied B2C seller SIREN is not known to INSEE according to the supplied evidence; no XML link was established.", "FR-PPF-G1-69"));
        }

        void CheckParty(XElement invoice, string name, FrenchReportingRegistrationParty? fact, string rule)
        {
            if (fact?.SubjectToFrenchVat == false)
            {
                if (fact.AssessedSiren is not null || fact.ReportedSirenKnownToInsee is not null) complete = false;
                return;
            }
            if (fact is null || fact.SubjectToFrenchVat is null) { complete = false; return; }
            var parties = invoice.Elements(name).Take(2).ToArray();
            if (parties.Length > 1) { complete = false; return; }
            var identifiers = parties.Elements("CompanyId").Take(2).ToArray();
            if (identifiers.Length > 1 || identifiers.Any(x => x.HasElements)) { complete = false; return; }
            if (identifiers.Any(id => id.Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != "schemeId"))) { complete = false; return; }
            if (identifiers.Length == 0 || (string?)identifiers[0].Attribute("schemeId") != "0002" ||
                !FrenchReporting15Mapping.IsValidReportingPartyIdentifier("0002", identifiers[0].Value))
            {
                if (fact.AssessedSiren is not null || fact.ReportedSirenKnownToInsee is not null) complete = false;
                issues.Add(new Issue("france-reporting-1.5", "error", $"The {name.ToLowerInvariant()} requires a SIREN.", rule));
                return;
            }
            if (fact.AssessedSiren is not null && fact.AssessedSiren != identifiers[0].Value) { complete = false; return; }
            if (fact.ReportedSirenKnownToInsee is null) { complete = false; return; }
            if (fact.ReportedSirenKnownToInsee == false)
                issues.Add(new Issue("france-reporting-1.5", "error", $"The reported {name.ToLowerInvariant()} SIREN is not known to INSEE according to the supplied evidence.", rule));
        }
    }
}
