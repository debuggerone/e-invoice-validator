// Checks the 1.4 B2C and DEEE context without inferring business facts from XML.
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Authenticated DEEE facts for a zero-based line. The note fact concerns the captured line's notes.</summary>
public sealed record FrenchReporting14WeeeLine(int LineIndex, bool? ConcernsWeee, bool? NoteIdentifiesWeee);
/// <summary>Authenticated market classification and line facts for one report group.</summary>
/// <param name="Market">One of b2c, internationalB2B or other; null means unknown.</param>
public sealed record FrenchReporting14BusinessGroup(string? Market, IReadOnlyList<FrenchReporting14WeeeLine>? WeeeLines);
/// <summary>Business facts indexed by invoice/transaction group and bound to the exact report.</summary>
public sealed record FrenchReporting14BusinessEvidence(string InputSha256, IReadOnlyDictionary<int, FrenchReporting14BusinessGroup> ByGroup);

internal static class FrenchReporting14BusinessContext
{
    internal static FrenchReporting15Result Check(byte[] xml, string hash, XmlInputLimits limits, FrenchReporting14BusinessEvidence? evidence)
    {
        var issues = new List<Issue>();
        var complete = true;
        var weeeUnresolved = false;
        var b2cUnresolved = false;
        var b2cAggregateConfirmed = false;
        try
        {
            var bound = evidence?.ByGroup is { Count: <= 10000 } && string.Equals(evidence.InputSha256, hash, StringComparison.OrdinalIgnoreCase);
            if (evidence is not null && !bound) complete = false;
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            if (reports.Length == 0)
            {
                if (evidence is not null) complete = false;
            }
            else
            {
                if (reports.Length != 1) throw new InvalidDataException();
                var groups = reports[0].Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
                if (groups.Length is 0 or > 10000) throw new InvalidDataException();
                if (bound && evidence!.ByGroup.Keys.Any(i => i < 0 || i >= groups.Length)) complete = false;
                // G6.28 depends only on the group and its report-bound market fact.
                // Establish it before bounded line processing can stop early.
                if (bound && groups.Select((group, index) => (group, index)).Any(entry =>
                    entry.group.Name == XName.Get("Invoice") &&
                    evidence!.ByGroup.TryGetValue(entry.index, out var marketFact) &&
                    marketFact?.Market is "b2c" or "other"))
                    issues.Add(new Issue("france-reporting-1.4", "error", "Invoice reporting is restricted to international B2B transactions.", "FR-PPF-G6-28"));
                var examined = 0;
                for (var index = 0; index < groups.Length; index++)
                {
                    var group = groups[index];
                    FrenchReporting14BusinessGroup? fact = null;
                    if (bound) evidence!.ByGroup.TryGetValue(index, out fact);
                    if (fact?.Market is not ("b2c" or "internationalB2B" or "other")) { complete = false; b2cUnresolved = true; }
                    else if (group.Name == XName.Get("Invoice") && fact.Market != "internationalB2B")
                    {
                        // The independent G6.28 finding was collected above.
                        if (fact.Market == "b2c") { complete = false; b2cUnresolved = true; }
                    }
                    else if (group.Name == XName.Get("Transactions") && fact.Market == "b2c")
                    {
                        // The exception says those invoice mentions are not required
                        // for B2C reporting; no aggregate field mapping is inferred.
                        b2cAggregateConfirmed = true;
                    }
                    if (group.Name != XName.Get("Invoice"))
                    {
                        if (fact?.WeeeLines is { Count: > 0 }) complete = false;
                        continue;
                    }
                    var lines = group.Elements("Line").Take(10001).ToArray();
                    examined += lines.Length;
                    if (examined > 10000) { complete = false; break; }
                    var byLine = new Dictionary<int, FrenchReporting14WeeeLine>();
                    if (fact?.WeeeLines is { } facts)
                    {
                        if (facts.Count > 10000) { complete = false; continue; }
                        foreach (var item in facts)
                        {
                            if (item is null || item.LineIndex < 0 || item.LineIndex >= lines.Length || !byLine.TryAdd(item.LineIndex, item))
                            { complete = false; weeeUnresolved = true; }
                        }
                    }
                    for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
                    {
                        if (!byLine.TryGetValue(lineIndex, out var item) || item.ConcernsWeee is null)
                        { complete = false; weeeUnresolved = true; continue; }
                        if (item.ConcernsWeee == false)
                        {
                            if (item.NoteIdentifiesWeee == true) { complete = false; weeeUnresolved = true; }
                            continue;
                        }
                        var comments = lines[lineIndex].Elements("Note").Elements("Comment").Take(10001).ToArray();
                        examined += comments.Length;
                        if (examined > 10000 || comments.Any(c => c.HasElements || c.Attributes().Any(a => !a.IsNamespaceDeclaration)))
                        { complete = false; weeeUnresolved = true; break; }
                        if (item.NoteIdentifiesWeee != true || !comments.Any(c => !string.IsNullOrWhiteSpace(c.Value)))
                        {
                            // The source identifies the note but does not state an unconditional
                            // obligation or prescribe the note wording; do not infer a violation.
                            complete = false;
                            weeeUnresolved = true;
                        }
                    }
                    if (examined > 10000 || issues.Count >= 998) { complete = false; break; }
                }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (weeeUnresolved) issues.Add(new Issue("france-reporting-1.4", "information", "DEEE note applicability or meaning cannot be established from the supplied facts and 1.4 rule.", "FR-PPF-G6-06"));
        if (b2cUnresolved) issues.Add(new Issue("france-reporting-1.4", "information", "The B2C exception and its invoice-field mapping cannot be fully resolved for this group.", "FR-PPF-G6-07"));
        if (b2cAggregateConfirmed) issues.Add(new Issue("france-reporting-1.4", "information", "The authenticated B2C aggregate qualifies for the G6.07 exception; no invoice-field mapping was inferred.", "FR-PPF-G6-07"));
        if (!complete) issues.Add(new Issue("france-reporting-1.4", "information", "Some reporting business context is missing, contradictory or not bound to this report."));
        return new(complete, issues.AsReadOnly());
    }
}
