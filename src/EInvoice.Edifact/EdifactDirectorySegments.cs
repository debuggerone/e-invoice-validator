using System.Text.RegularExpressions;
using EInvoice.Validation;

namespace EInvoice.SDK.Edifact;

public sealed partial class EdifactDirectoryRules
{
    internal sealed record ComponentRule(string Id, bool Required, string Representation, int Length, bool Variable);
    internal sealed record ElementRule(bool Required, IReadOnlyList<ComponentRule> Components);
    internal sealed record SegmentRule(IReadOnlyList<ElementRule> Elements, IReadOnlyList<string>? DefinitionWarnings = null);

    internal static Dictionary<string, SegmentRule> ParseSegments(string text,
        IReadOnlyDictionary<string, DataElementRule>? dataElements = null,
        IReadOnlyDictionary<string, IReadOnlyList<ComponentRule>>? composites = null)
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
            var warnings = new List<string>();
            for (var i = 0; i < fields.Length; i++)
            {
                var start = fields[i].Index;
                var part = block[start..(i + 1 < fields.Length ? fields[i + 1].Index : block.Length)];
                var id = fields[i].Groups["id"].Value;
                if (id[0] != 'C')
                {
                    var m = representation.Match(part);
                    ComponentRule componentRule;
                    if (m.Success) componentRule = ToComponent(id, m);
                    else if (dataElements is not null && dataElements.TryGetValue(id, out var definition) && groupStatus.Match(part) is { Success: true } simpleStatus)
                        componentRule = new ComponentRule(id, simpleStatus.Groups["required"].Value == "M", definition.Representation, definition.Length, definition.Variable);
                    else { elements.Clear(); break; }
                    elements.Add(new ElementRule(componentRule.Required, [componentRule]));
                    continue;
                }
                var comps = component.Matches(part).Cast<Match>().ToArray();
                var status = groupStatus.Match(comps.Length == 0 ? part : part[..comps[0].Index]);
                if (!status.Success) { elements.Clear(); break; }
                var values = new List<ComponentRule>();
                for (var c = 0; c < comps.Length; c++)
                {
                    var item = part[comps[c].Index..(c + 1 < comps.Length ? comps[c + 1].Index : part.Length)];
                    var m = representation.Match(item);
                    if (!m.Success) { values.Clear(); break; }
                    values.Add(ToComponent(comps[c].Groups["id"].Value, m));
                }
                if (values.Count == 0 && composites is not null && composites.TryGetValue(id, out var composite))
                {
                    values.AddRange(composite);
                    warnings.Add("segment component details for " + id + " were taken from the composite directory");
                }
                if (values.Count == 0) { elements.Clear(); break; }
                if (composites is not null)
                {
                    if (!composites.TryGetValue(id, out var directoryComposite)) warnings.Add("composite definition is missing for " + id);
                    else if (!values.SequenceEqual(directoryComposite)) warnings.Add("segment and composite component definitions differ for " + id);
                }
                elements.Add(new ElementRule(status.Groups["required"].Value == "M", values));
            }
            if (elements.Count > 0)
            {
                if (dataElements is not null)
                    foreach (var value in elements.SelectMany(x => x.Components))
                        if (!dataElements.TryGetValue(value.Id, out var definition) || definition.Representation != value.Representation || definition.Length != value.Length || definition.Variable != value.Variable)
                            warnings.Add("segment and data element representations differ or are missing for " + value.Id);
                result.TryAdd(tag.Groups["tag"].Value, new SegmentRule(elements, warnings.Distinct(StringComparer.Ordinal).ToArray()));
            }
        }
        if (result.Count == 0) throw new InvalidDataException("The directory segment definitions could not be read.");
        return result;

        static ComponentRule ToComponent(string id, Match m) => new(id, m.Groups["required"].Value == "M", m.Groups["type"].Value,
            int.Parse(m.Groups["length"].Value, System.Globalization.CultureInfo.InvariantCulture), m.Groups["variable"].Success);
    }

    internal static void ValidateSegment(EdifactSegment segment, SegmentRule rule, char decimalMark,
        IReadOnlyDictionary<string, HashSet<string>> codes, List<Issue> issues,
        EdifactDirectory directory = EdifactDirectory.Unspecified,
        IReadOnlyDictionary<string, DataElementRule>? dataElements = null,
        IReadOnlyList<EdifactExternalCodeList>? externalLists = null)
    {
        void Error(string text) { if (issues.Count < 1000) issues.Add(new Issue("edifact-directory", "error", segment.Tag + ": " + text)); }
        void Warning(string text) { if (issues.Count < 1000) issues.Add(new Issue("edifact-directory", "warning", segment.Tag + ": " + text)); }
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
                string? listId = null, agency = null;
                if (component.Id is not ("1131" or "3055"))
                {
                    // Qualifiers apply only to the immediately preceding coded component.
                    for (var k = c + 1; k < definition.Components.Count && (definition.Components[k].Id is "1131" or "3055"); k++)
                    {
                        var nextId = definition.Components[k].Id;
                        var qualifier = k < element.Count && element[k].Length > 0 ? element[k] : null;
                        if (nextId == "1131") listId = qualifier; else agency = qualifier;
                    }
                }
                var externallyQualified = listId is not null || agency is not null;
                var supplied = externalLists?.FirstOrDefault(x => x.Directory == directory && x.ElementId == component.Id && x.CodeList == listId && x.Agency == agency);
                var reference = dataElements is not null && dataElements.TryGetValue(component.Id, out var dataDefinition) ? dataDefinition.ExternalReferences : null;
                if (supplied is not null)
                {
                    if (!supplied.Contains(value)) Error("component " + component.Id + " is absent from its trusted external code list.");
                }
                else if (reference is { Count: > 0 }) Warning("component " + component.Id + " refers to " + string.Join(", ", reference) + "; no matching trusted external code list was supplied.");
                else if (externallyQualified) Warning("component " + component.Id + " has an externally qualified code list that was not supplied.");
                if (codes.TryGetValue(component.Id, out var allowed) && !allowed.Contains(value))
                {
                    if (supplied is null && reference is not { Count: > 0 } && !externallyQualified)
                        Error("component " + component.Id + " has an unknown code.");
                }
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
