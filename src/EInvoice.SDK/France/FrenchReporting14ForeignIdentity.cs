// Checks the 1.4 semantic construction of foreign party identifiers.
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

internal static class FrenchReporting14ForeignIdentity
{
    internal static FrenchReporting15Result Check(byte[] xml, string hash, XmlInputLimits limits, FrenchReportingForeignEvidence? evidence)
    {
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            var bound = evidence?.ByGroup is { Count: <= 10000 } && string.Equals(evidence.InputSha256, hash, StringComparison.OrdinalIgnoreCase);
            if (evidence is not null && (!bound || evidence.RegistryMatches is { Count: > 0 })) complete = false;
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length == 0)
            {
                if (evidence is not null) complete = false;
            }
            else
            {
                if (reports.Length != 1) throw new InvalidDataException();
                var groups = reports[0].Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
                if (groups.Length is 0 or > 10000) throw new InvalidDataException();
                if (bound && evidence!.ByGroup.Keys.Any(i => i < 0 || i >= groups.Length || groups[i].Name != XName.Get("Invoice"))) complete = false;
                for (var index = 0; index < groups.Length; index++)
                {
                    var group = groups[index];
                    if (group.Name != XName.Get("Invoice")) continue;
                    FrenchReportingForeignContext? facts = null;
                    if (bound) evidence!.ByGroup.TryGetValue(index, out facts);
                    CheckParty("Seller", facts?.Seller);
                    CheckParty("Buyer", facts?.Buyer);
                    if (issues.Count >= 998) { complete = false; break; }
                    void CheckParty(string name, FrenchReportingForeignParty? fact)
                    {
                        var parties = group.Elements(name).Take(2).ToArray();
                        var ids = parties.Elements("CompanyId").Take(2).ToArray();
                        if (parties.Length > 1 || ids.Length > 1 || ids.Any(id => id.HasElements || id.Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != XName.Get("schemeId"))))
                        { complete = false; return; }
                        if (ids.Length == 0) { if (fact is not null) complete = false; return; }
                        var scheme = (string?)ids[0].Attribute("schemeId");
                        if (scheme is "0223" or "0227" && string.IsNullOrWhiteSpace(ids[0].Value))
                            issues.Add(new Issue("france-reporting-1.4", "error", $"The {name.ToLowerInvariant()} foreign identifier must not be empty.", "FR-PPF-G2-19"));
                        if (scheme is "0002" or "0223")
                        {
                            if (fact is not null) complete = false;
                            var vats = parties.Elements("TaxRegistrationId").Take(2).ToArray();
                            if (vats.Length > 1 || vats.Any(v => v.HasElements || v.Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != XName.Get("qualifyingId"))))
                            { complete = false; return; }
                            if (vats.Length == 0 || string.IsNullOrWhiteSpace(vats[0].Value))
                                issues.Add(new Issue("france-reporting-1.4", "error", $"The {name.ToLowerInvariant()} requires a nonempty VAT identifier.", "FR-PPF-G2-33"));
                            else if ((string?)vats[0].Attribute("qualifyingId") != "VAT") complete = false;
                            else if (scheme == "0223" && !string.IsNullOrWhiteSpace(ids[0].Value) && ids[0].Value != vats[0].Value)
                                issues.Add(new Issue("france-reporting-1.4", "error", $"The {name.ToLowerInvariant()} EU identifier must match its VAT identifier.", "FR-PPF-G2-19"));
                            return;
                        }
                        if (scheme != "0227") { if (fact is not null) complete = false; return; }
                        if (fact is null || fact.Country is not { Length: 2 } || fact.Country.Any(c => c is < 'A' or > 'Z') || string.IsNullOrWhiteSpace(fact.LegalName))
                        { complete = false; return; }
                        var expected = fact.Country + FrenchReporting15Mapping.TruncateReportingText(fact.LegalName, 16);
                        if (ids[0].Value != expected)
                            issues.Add(new Issue("france-reporting-1.4", "error", $"The {name.ToLowerInvariant()} identifier does not match the authenticated country and legal name.", "FR-PPF-G2-19"));
                    }
                }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.4", "information", "Foreign identifier facts are missing, ambiguous or not bound to this report.", "FR-PPF-G2-19"));
        return new(complete, issues.AsReadOnly());
    }
}
