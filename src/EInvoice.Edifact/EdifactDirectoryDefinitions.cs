using System.Globalization;
using System.Text.RegularExpressions;

namespace EInvoice.SDK.Edifact;

public sealed partial class EdifactDirectoryRules
{
    internal sealed record DataElementRule(string Representation, int Length, bool Variable, IReadOnlyList<string>? ExternalReferences = null);

    // The archive is held in memory only. The parsed tables are not distributed with the package.
    internal static Dictionary<string, DataElementRule> ParseDataElements(string text)
    {
        var headings = new Regex(@"(?m)^[ \t]*(?:[+*#|X-]+[ \t]+)?(?<id>\d{4})[ \t]{2,}[A-Za-z]", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        var repr = new Regex(@"(?m)^[ \t]*Repr:[ \t]*(?<type>an|a|n)(?<variable>\.\.)?(?<length>\d+)", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        var references = new Regex(@"\bISO\s+\d{3,5}(?:-\d+)?\b|\b(?:UN/ECE|UNECE)\s+Recommendation\s+(?:No\.?\s*)?\d+\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        var result = new Dictionary<string, DataElementRule>(StringComparer.Ordinal);
        foreach (var block in Regex.Split(text, @"(?m)^[-─]{20,}\s*$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)))
        {
            var heading = headings.Match(block); var representation = repr.Match(block);
            if (!heading.Success || !representation.Success) continue;
            var external = references.Matches(block).Cast<Match>().Select(m => Regex.Replace(m.Value, @"\s+", " ", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var rule = new DataElementRule(representation.Groups["type"].Value,
                int.Parse(representation.Groups["length"].Value, CultureInfo.InvariantCulture), representation.Groups["variable"].Success, external);
            if (!result.TryAdd(heading.Groups["id"].Value, rule)) throw new InvalidDataException("Duplicate data element definition.");
        }
        if (result.Count == 0) throw new InvalidDataException("The directory data element definitions could not be read.");
        return result;
    }

    internal static Dictionary<string, IReadOnlyList<ComponentRule>> ParseComposites(string text)
    {
        var heading = new Regex(@"(?m)^[ \t]*(?:[+*#|X-]+[ \t]+)?(?<id>C\d{3})[ \t]+[A-Z]", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        var row = new Regex(@"(?m)^[ \t]*\d{3}[ \t]+(?:[+*#|X-]+[ \t]+)?(?<id>\d{4})[ \t]+", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        var repr = new Regex(@"[ \t]+(?<required>[MC])[ \t]+(?<type>an|a|n)(?<variable>\.\.)?(?<length>\d+)", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        var result = new Dictionary<string, IReadOnlyList<ComponentRule>>(StringComparer.Ordinal);
        foreach (var block in Regex.Split(text, @"(?m)^[-─]{20,}\s*$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)))
        {
            var title = heading.Match(block); if (!title.Success) continue;
            var rows = row.Matches(block).Cast<Match>().ToArray();
            var components = new List<ComponentRule>();
            for (var i = 0; i < rows.Length; i++)
            {
                var section = block[rows[i].Index..(i + 1 < rows.Length ? rows[i + 1].Index : block.Length)];
                var representation = repr.Match(section);
                if (!representation.Success) { components.Clear(); break; }
                components.Add(new ComponentRule(rows[i].Groups["id"].Value, representation.Groups["required"].Value == "M", representation.Groups["type"].Value,
                    int.Parse(representation.Groups["length"].Value, CultureInfo.InvariantCulture), representation.Groups["variable"].Success));
            }
            if (components.Count > 0 && !result.TryAdd(title.Groups["id"].Value, components)) throw new InvalidDataException("Duplicate composite definition.");
        }
        if (result.Count == 0) throw new InvalidDataException("The directory composite definitions could not be read.");
        return result;
    }
}
