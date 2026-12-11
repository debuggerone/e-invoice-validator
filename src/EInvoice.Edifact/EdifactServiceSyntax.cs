using EInvoice.Validation;

namespace EInvoice.SDK.Edifact;

/// <summary>Checks service-segment shapes for the supported single-message UNOC syntax 3 interchange.</summary>
internal static class EdifactServiceSyntax
{
    private static EdifactDirectoryRules.ComponentRule C(string id, bool required, string type, int length, bool variable = true) => new(id, required, type, length, variable);
    private static EdifactDirectoryRules.ElementRule E(bool required, params EdifactDirectoryRules.ComponentRule[] components) => new(required, components);
    private static readonly IReadOnlyDictionary<string, EdifactDirectoryRules.SegmentRule> Rules = new Dictionary<string, EdifactDirectoryRules.SegmentRule>(StringComparer.Ordinal)
    {
        ["UNB"] = new([
            E(true, C("0001", true, "a", 4, false), C("0002", true, "n", 1, false)),
            E(true, C("0004", true, "an", 35), C("0007", false, "an", 4), C("0008", false, "an", 14)),
            E(true, C("0010", true, "an", 35), C("0007", false, "an", 4), C("0014", false, "an", 14)),
            E(true, C("0017", true, "n", 6, false), C("0019", true, "n", 4, false)),
            E(true, C("0020", true, "an", 14)),
            E(false, C("0022", true, "an", 14), C("0025", false, "an", 2, false)),
            E(false, C("0026", false, "an", 14)), E(false, C("0029", false, "a", 1, false)),
            E(false, C("0031", false, "n", 1, false)), E(false, C("0032", false, "an", 35)), E(false, C("0035", false, "n", 1, false))]),
        ["UNH"] = new([
            E(true, C("0062", true, "an", 14)),
            E(true, C("0065", true, "an", 6), C("0052", true, "an", 3), C("0054", true, "an", 3), C("0051", true, "an", 2), C("0057", false, "an", 6)),
            E(false, C("0068", false, "an", 35)), E(false, C("0070", true, "n", 2), C("0073", false, "a", 1, false))]),
        ["UNT"] = new([E(true, C("0074", true, "n", 6)), E(true, C("0062", true, "an", 14))]),
        ["UNZ"] = new([E(true, C("0036", true, "n", 6)), E(true, C("0020", true, "an", 14))]),
        ["UNS"] = new([E(true, C("0081", true, "a", 1, false))])
    };
    private static readonly IReadOnlyDictionary<string, HashSet<string>> CodeLists = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)
    {
        ["0031"] = new(StringComparer.Ordinal) { "1" }, ["0035"] = new(StringComparer.Ordinal) { "1" },
        ["0073"] = new(StringComparer.Ordinal) { "C", "F" }, ["0081"] = new(StringComparer.Ordinal) { "D", "S" }
    };

    internal static void Validate(EdifactSegment segment, char decimalMark, List<Issue> issues)
    {
        if (Rules.TryGetValue(segment.Tag, out var rule))
        {
            EdifactDirectoryRules.ValidateSegment(segment, rule, decimalMark, CodeLists, issues);
            for (var e = 0; e < Math.Min(rule.Elements.Count, segment.Elements.Count); e++)
                for (var c = 0; c < Math.Min(rule.Elements[e].Components.Count, segment.Elements[e].Count); c++)
                {
                    var component = rule.Elements[e].Components[c];
                    var value = segment.Elements[e][c];
                    if (component.Representation == "n" && value.Length > 0 && value.Any(ch => !char.IsAsciiDigit(ch)) && issues.Count < 1000)
                        issues.Add(new Issue("edifact-service", "error", segment.Tag + ": component " + component.Id + " must contain only digits."));
                }
        }
        if (segment.Tag == "UNH" && segment.Elements.Count > 3 && segment.Elements[3].Count > 0 && segment.Elements[3][0] is { Length: > 0 } sequence &&
            (!int.TryParse(sequence, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number) || number < 1))
            issues.Add(new Issue("edifact-service", "error", "UNH transfer sequence must be a positive integer."));
    }
}
