// Checks foreign reporting identifiers using source facts bound to the exact report.
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Authenticated source country and legal name for a foreign reporting party.</summary>
public sealed record FrenchReportingForeignParty(string Country, string LegalName);
/// <summary>Source facts for each party of a reported invoice.</summary>
public sealed record FrenchReportingForeignContext(FrenchReportingForeignParty? Seller, FrenchReportingForeignParty? Buyer);
/// <summary>Source facts indexed by invoice/transaction group and bound to the report bytes.</summary>
public sealed record FrenchReportingForeignEvidence(string InputSha256, IReadOnlyDictionary<int, FrenchReportingForeignContext> ByGroup)
{
    /// <summary>Caller-authenticated registry matches indexed by scheme, colon and exact RIDET or TAHITI identifier.</summary>
    public IReadOnlyDictionary<string, bool>? RegistryMatches { get; init; }
}

public static partial class FrenchTransactionReporting15Validator
{
    /// <summary>Checks the country-and-name construction of scheme 0227 (G2.19).</summary>
    public static FrenchReporting15Result CheckForeignIdentifiers(byte[] xml, FrenchReportingForeignEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException();
            var snapshot = (byte[])xml.Clone();
            var hash = Convert.ToHexString(SHA256.HashData(snapshot));
            if (evidence is not null && (evidence.ByGroup is null || evidence.ByGroup.Count > 10000 || evidence.RegistryMatches?.Count > 10000 ||
                !string.Equals(evidence.InputSha256, hash, StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException();
            var root = FrenchBoundedXml.Load(snapshot);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length != 1) throw new InvalidDataException();
            var groups = reports[0].Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
            if (groups.Length is 0 or > 10000) throw new InvalidDataException();
            if (evidence?.ByGroup.Keys.Any(i => i < 0 || i >= groups.Length || groups[i].Name != XName.Get("Invoice")) == true) complete = false;
            for (var i = 0; i < groups.Length; i++)
            {
                if (groups[i].Name != XName.Get("Invoice")) continue;
                FrenchReportingForeignContext? facts = null;
                evidence?.ByGroup.TryGetValue(i, out facts);
                CheckParty(groups[i], "Seller", facts?.Seller);
                CheckParty(groups[i], "Buyer", facts?.Buyer);
                if (issues.Count >= 998) { complete = false; break; }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Foreign reporting identity facts are missing, ambiguous or not bound to this report."));
        return new(complete, issues.AsReadOnly());

        void CheckParty(XElement invoice, string name, FrenchReportingForeignParty? fact)
        {
            var parties = invoice.Elements(name).Take(2).ToArray();
            if (parties.Length > 1) { complete = false; return; }
            var identifiers = parties.Elements("CompanyId").Take(2).ToArray();
            if (identifiers.Length > 1 || identifiers.Any(e => e.HasElements)) { complete = false; return; }
            if (identifiers.Length == 0) return;
            var scheme = (string?)identifiers[0].Attribute("schemeId");
            if (scheme is "0228" or "0229")
            {
                var key = scheme + ":" + identifiers[0].Value;
                if (evidence?.RegistryMatches is null || !evidence.RegistryMatches.TryGetValue(key, out var matches)) complete = false;
                else if (!matches)
                    issues.Add(new Issue("france-reporting-1.5", "error", $"The {name.ToLowerInvariant()} identifier does not match the authenticated registry evidence.", "FR-PPF-G2-19"));
                return;
            }
            if (scheme != "0227") return;
            if (fact is null || fact.Country is null || fact.Country.Length != 2 || fact.Country.Any(c => c is < 'A' or > 'Z') || string.IsNullOrWhiteSpace(fact.LegalName))
            { complete = false; return; }
            var expected = fact.Country + FrenchReporting15Mapping.TruncateReportingText(fact.LegalName, 16);
            if (identifiers[0].Value != expected)
                issues.Add(new Issue("france-reporting-1.5", "error", $"The {name.ToLowerInvariant()} foreign identifier does not match the supplied country and legal name.", "FR-PPF-G2-19"));
        }
    }
}
