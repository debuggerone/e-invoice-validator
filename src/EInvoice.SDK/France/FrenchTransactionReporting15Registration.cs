// Checks French VAT-registration-dependent SIREN obligations with report-bound evidence.
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Whether the party is subject to VAT in France and whether its reported SIREN is known to INSEE.</summary>
public sealed record FrenchReportingRegistrationParty(bool? SubjectToFrenchVat, bool? ReportedSirenKnownToInsee);
/// <summary>Independent seller and buyer facts for one invoice.</summary>
public sealed record FrenchReportingRegistrationContext(FrenchReportingRegistrationParty? Seller, FrenchReportingRegistrationParty? Buyer,
    bool? AggregateIsB2C = null, string? AggregateSellerSiren = null)
{
    /// <summary>Authenticated presence or absence of the B2C aggregate seller's SIREN; null means unknown.</summary>
    public bool? AggregateSellerSirenPresent { get; init; }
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
                    CheckAggregate(context);
                    if (issues.Count >= 998) { complete = false; break; }
                    continue;
                }
                if (context?.AggregateIsB2C is not null || context?.AggregateSellerSiren is not null || context?.AggregateSellerSirenPresent is not null) complete = false;
                CheckParty(groups[i], "Seller", context?.Seller, "FR-PPF-G1-65");
                CheckParty(groups[i], "Buyer", context?.Buyer, "FR-PPF-G1-66");
                if (issues.Count >= 998) { complete = false; break; }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "French VAT registration or INSEE evidence is missing, ambiguous or does not match the report."));
        return new(complete, issues.AsReadOnly());

        void CheckAggregate(FrenchReportingRegistrationContext? context)
        {
            // The supplied specification does not identify a seller field in an
            // aggregate group. These facts must be authenticated independently.
            if (context?.Buyer is not null) complete = false;
            if (context?.AggregateIsB2C is null) { complete = false; return; }
            if (context.AggregateIsB2C == false) return;
            var seller = context.Seller;
            if (seller?.SubjectToFrenchVat is null) { complete = false; return; }
            if (seller.SubjectToFrenchVat == false) return;
            if (context.AggregateSellerSirenPresent == false)
            {
                if (context.AggregateSellerSiren is not null || seller.ReportedSirenKnownToInsee is not null) { complete = false; return; }
                issues.Add(new Issue("france-reporting-1.5", "error", "The B2C seller has no SIREN according to the supplied evidence.", "FR-PPF-G1-69"));
                return;
            }
            if (context.AggregateSellerSiren is null) { complete = false; return; }
            if (!FrenchReporting15Mapping.IsValidReportingPartyIdentifier("0002", context.AggregateSellerSiren))
            {
                issues.Add(new Issue("france-reporting-1.5", "error", "The B2C seller requires a SIREN according to the supplied evidence.", "FR-PPF-G1-69"));
                return;
            }
            if (seller.ReportedSirenKnownToInsee is null) { complete = false; return; }
            if (seller.ReportedSirenKnownToInsee == false)
                issues.Add(new Issue("france-reporting-1.5", "error", "The B2C seller SIREN is not known to INSEE according to the supplied evidence.", "FR-PPF-G1-69"));
        }

        void CheckParty(XElement invoice, string name, FrenchReportingRegistrationParty? fact, string rule)
        {
            if (fact?.SubjectToFrenchVat == false) return;
            if (fact is null || fact.SubjectToFrenchVat is null) { complete = false; return; }
            var parties = invoice.Elements(name).Take(2).ToArray();
            if (parties.Length > 1) { complete = false; return; }
            var identifiers = parties.Elements("CompanyId").Take(2).ToArray();
            if (identifiers.Length > 1 || identifiers.Any(x => x.HasElements)) { complete = false; return; }
            if (identifiers.Length == 0 || (string?)identifiers[0].Attribute("schemeId") != "0002" ||
                !FrenchReporting15Mapping.IsValidReportingPartyIdentifier("0002", identifiers[0].Value))
            {
                issues.Add(new Issue("france-reporting-1.5", "error", $"The {name.ToLowerInvariant()} requires a SIREN.", rule));
                return;
            }
            if (fact.ReportedSirenKnownToInsee is null) { complete = false; return; }
            if (fact.ReportedSirenKnownToInsee == false)
                issues.Add(new Issue("france-reporting-1.5", "error", $"The reported {name.ToLowerInvariant()} SIREN is not known to INSEE according to the supplied evidence.", rule));
        }
    }
}
