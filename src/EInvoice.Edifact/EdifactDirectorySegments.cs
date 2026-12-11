using System.Text.RegularExpressions;
using EInvoice.Validation;

namespace EInvoice.SDK.Edifact;

public sealed partial class EdifactDirectoryRules
{
    internal sealed record ComponentRule(string Id, bool Required, string Representation, int Length, bool Variable);
    internal sealed record ElementRule(bool Required, IReadOnlyList<ComponentRule> Components);
    internal sealed record SegmentRule(IReadOnlyList<ElementRule> Elements);

    internal static Dictionary<string, SegmentRule> ParseSegments(string text)
    {
        var heading = new Regex(@"(?m)^[ \t]*[+*#|X-]?[ \t]*(?<tag>[A-Z]{3})[ \t]{2,}[A-Z]", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        var field = new Regex(@"(?m)^[ \t]*\d{3}[ \t]+[+*#|X-]?[ \t]*(?<id>C\d{3}|\d{4})[ \t]+", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        var component = new Regex(@"(?m)^[ \t]*[+*#|X-]?[ \t]*(?<id>\d{4})[ \t]{2,}", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        var representation = new Regex(@"[ \t]+(?<required>[MC])[ \t]+(?:(?<repetitions>\d+)[ \t]+)?(?<type>an|a|n)(?<variable>\.\.)?(?<length>\d+)", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        var groupStatus = new Regex(@"[ \t]+(?<required>[MC])[ \t]*(?:\d+)?[ \t\r\n]*$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        var result = new Dictionary<string, SegmentRule>(StringComparer.Ordinal);
        foreach (var block in Regex.Split(text, @"(?m)^[-─]{20,}\s*$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)))
        {
            var tag = heading.Match(block);
            if (!tag.Success) continue;
            var fields = field.Matches(block).Cast<Match>().ToArray();
            if (fields.Length == 0) continue;
            var elements = new List<ElementRule>();
            for (var i = 0; i < fields.Length; i++)
            {
                var start = fields[i].Index;
                var part = block[start..(i + 1 < fields.Length ? fields[i + 1].Index : block.Length)];
                var id = fields[i].Groups["id"].Value;
                if (id[0] != 'C')
                {
                    var m = representation.Match(part);
                    if (!m.Success) { elements.Clear(); break; }
                    elements.Add(new ElementRule(m.Groups["required"].Value == "M", [ToComponent(id, m)]));
                    continue;
                }
                var comps = component.Matches(part).Cast<Match>().ToArray();
                if (comps.Length == 0) { elements.Clear(); break; }
                var status = groupStatus.Match(part[..comps[0].Index]);
                if (!status.Success) { elements.Clear(); break; }
                var values = new List<ComponentRule>();
                for (var c = 0; c < comps.Length; c++)
                {
                    var item = part[comps[c].Index..(c + 1 < comps.Length ? comps[c + 1].Index : part.Length)];
                    var m = representation.Match(item);
                    if (!m.Success) { values.Clear(); break; }
                    values.Add(ToComponent(comps[c].Groups["id"].Value, m));
                }
                if (values.Count == 0) { elements.Clear(); break; }
                elements.Add(new ElementRule(status.Groups["required"].Value == "M", values));
            }
            if (elements.Count > 0) result.TryAdd(tag.Groups["tag"].Value, new SegmentRule(elements));
        }
        if (result.Count == 0) throw new InvalidDataException("The directory segment definitions could not be read.");
        return result;

        static ComponentRule ToComponent(string id, Match m) => new(id, m.Groups["required"].Value == "M", m.Groups["type"].Value,
            int.Parse(m.Groups["length"].Value, System.Globalization.CultureInfo.InvariantCulture), m.Groups["variable"].Success);
    }

    internal static void ValidateSegment(EdifactSegment segment, SegmentRule rule, char decimalMark,
        IReadOnlyDictionary<string, HashSet<string>> codes, List<Issue> issues)
    {
        void Error(string text) { if (issues.Count < 1000) issues.Add(new Issue("edifact-directory", "error", segment.Tag + ": " + text)); }
        for (var e = 0; e < rule.Elements.Count; e++)
        {
            var element = e < segment.Elements.Count ? segment.Elements[e] : Array.Empty<string>();
            var definition = rule.Elements[e];
            var present = element.Any(value => value.Length > 0);
            if (!present)
            {
                if (definition.Required) Error("mandatory element " + (e + 1) + " is missing.");
                continue;
            }
            for (var c = 0; c < definition.Components.Count; c++)
            {
                var value = c < element.Count ? element[c] : "";
                var component = definition.Components[c];
                if (value.Length == 0)
                {
                    if (component.Required) Error("mandatory component " + component.Id + " is missing.");
                    continue;
                }
                var numeric = component.Representation == "n";
                var length = numeric ? value.Count(ch => char.IsAsciiDigit(ch)) : value.Length;
                if ((component.Variable ? length > component.Length : length != component.Length) || length == 0)
                    Error("component " + component.Id + " has an invalid length.");
                if (numeric && !ValidNumber(value, decimalMark)) Error("component " + component.Id + " is not numeric.");
                if (component.Representation == "a" && value.Any(ch => !char.IsLetter(ch) && ch != ' ')) Error("component " + component.Id + " is not alphabetic.");
                if (codes.TryGetValue(component.Id, out var allowed) && !allowed.Contains(value)) Error("component " + component.Id + " has an unknown code.");
            }
            if (element.Skip(definition.Components.Count).Any(value => value.Length > 0)) Error("unexpected component in element " + (e + 1) + ".");
        }
        if (segment.Elements.Skip(rule.Elements.Count).Any(e => e.Any(value => value.Length > 0))) Error("unexpected element.");
    }

    private static bool ValidNumber(string value, char decimalMark)
    {
        var points = 0; var start = value.StartsWith('-') ? 1 : 0;
        if (start == value.Length) return false;
        for (var i = start; i < value.Length; i++)
        {
            if (char.IsAsciiDigit(value[i])) continue;
            if (value[i] == decimalMark && ++points == 1 && i > start && i < value.Length - 1) continue;
            return false;
        }
        return true;
    }
}
