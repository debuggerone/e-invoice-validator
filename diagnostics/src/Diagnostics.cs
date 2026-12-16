// SPDX-License-Identifier: MIT
// Explain existing findings without changing the validator's decision.
using System.Xml;
using System.Xml.Linq;

namespace EInvoice.Diagnostics;

public enum Language { English, German }

public sealed record Finding(string Rule, string Message, string? Severity = null, string? Location = null);

public sealed record Advice(Finding Source, string? BusinessTerm, string Explanation, string? SuggestedFix);

public static class Diagnostics
{
    public static Advice Explain(Finding finding, Language language = Language.English)
    {
        ArgumentNullException.ThrowIfNull(finding);
        if (!RuleCatalogue.Rules.TryGetValue(finding.Rule ?? "", out var guide))
            return new(finding, null, finding.Message, null);
        return language == Language.German
            ? new(finding, guide.Term, guide.German, guide.GermanFix)
            : new(finding, guide.Term, guide.English, guide.Fix);
    }

    /// <summary>Allow an application to supply its own translations without changing rule mappings.</summary>
    public static Advice ExplainLocalized(Finding finding, string locale,
        Func<RuleGuide, string, (string Cause, string Fix)?>? translate = null)
    {
        ArgumentNullException.ThrowIfNull(finding);
        ArgumentException.ThrowIfNullOrWhiteSpace(locale);
        if (RuleCatalogue.Rules.TryGetValue(finding.Rule ?? "", out var rule) &&
            translate?.Invoke(rule, locale) is { } translated)
            return new(finding, rule.Term, translated.Cause, translated.Fix);
        return Explain(finding, locale.Split('-', '_')[0].Equals("de", StringComparison.OrdinalIgnoreCase)
            ? Language.German : Language.English);
    }

    public static IReadOnlyList<Advice> ReadSvrl(Stream input, Language language = Language.English)
    {
        ArgumentNullException.ThrowIfNull(input);
        XNamespace svrl = "http://purl.oclc.org/dsdl/svrl";
        using var reader = XmlReader.Create(input, new XmlReaderSettings
        {
            XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 8_000_000
        });
        if (reader.MoveToContent() != XmlNodeType.Element || reader.LocalName != "schematron-output" ||
            reader.NamespaceURI != svrl.NamespaceName)
            throw new InvalidDataException("Expected an SVRL report.");
        var result = new List<Advice>();
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.NamespaceURI != svrl.NamespaceName ||
                reader.LocalName is not ("failed-assert" or "successful-report")) continue;
            using var subtree = reader.ReadSubtree();
            var node = XElement.Load(subtree);
            var message = string.Join(" ", node.Elements(svrl + "text").Select(t => t.Value.Trim()));
            var finding = new Finding((string?)node.Attribute("id") ?? "", message,
                (string?)node.Attribute("flag") ?? (string?)node.Attribute("role"), (string?)node.Attribute("location"));
            result.Add(Explain(finding, language));
        }
        return result;
    }
}
