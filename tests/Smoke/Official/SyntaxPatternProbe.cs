// Probes verified syntax stylesheet patterns against fixtures.

using System.Security.Cryptography;
using System.Xml.Linq;
using EInvoice.Validation;

namespace SmokeCases.Official;

/// <summary>Execute the original compiled CEN syntax pattern on the same input after a documented model-pattern type error.</summary>
internal sealed class SyntaxPatternProbe
{
    private static readonly XNamespace Xsl = "http://www.w3.org/1999/XSL/Transform";
    private static readonly XNamespace Svrl = "http://purl.oclc.org/dsdl/svrl";
    private readonly SaxonSchematron engine = SaxonSchematron.ForVerifiedBatch();
    private sealed record Driver(string Path, Dictionary<string, string> Assets, string Context, string Pattern);
    private readonly Dictionary<(string, string), Driver?> drivers = new();

    internal static bool Supports(string? id) => id is "UBL-SR-09" or "UBL-SR-15" or "UBL-SR-22" or "UBL-SR-57" or
        "CII-SR-477" or "CII-SR-478" or "CII-SR-479" or "CII-SR-480" or "CII-SR-481" or "CII-SR-482" or "CII-SR-484" or "CII-SR-487";

    private static string? Literal(XElement node, string attribute) =>
        (string?)node.Attribute(attribute) ?? node.Elements(Xsl + "attribute")
            .FirstOrDefault(a => (string?)a.Attribute("name") == attribute && a.Attribute("select") == null && !a.HasElements)?.Value;

    private static bool IsCardinalityError(Exception error)
    {
        for (Exception? e = error; e is not null; e = e.InnerException)
        {
            var code = e.GetType().GetProperty("ErrorCode")?.GetValue(e)?.ToString();
            if (code?.EndsWith("XPTY0004", StringComparison.Ordinal) == true || e.Message.Contains("XPTY0004", StringComparison.Ordinal))
                return true;
            if (e.Message.StartsWith("A sequence of more than one item", StringComparison.Ordinal) &&
                e.Message.Contains("is not allowed", StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static Driver? Create(string stylesheet, Dictionary<string, string> assets, string rule)
    {
        var original = File.ReadAllBytes(stylesheet);
        var originalUri = new Uri(stylesheet).AbsoluteUri;
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(original)), assets[originalUri], StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Syntax probe stylesheet hash mismatch");
        using var buffer = new MemoryStream(original);
        var sheet = XDocument.Load(buffer).Root!;
        var assertions = sheet.Descendants(Svrl + "failed-assert").Where(n => Literal(n, "id") == rule).ToArray();
        if (assertions.Length != 1)
            return null;
        var assertion = assertions[0];
        var template = assertion.Ancestors(Xsl + "template").FirstOrDefault();
        if (template?.Attribute("mode") is not XAttribute mode || template.Attribute("match") is not XAttribute context)
            return null;
        var pattern = rule.StartsWith("UBL-", StringComparison.Ordinal) ? "UBL-syntax" : "EN16931-CII-Syntax";
        var apply = new XElement(Xsl + "apply-templates", new XAttribute("select", context.Value.StartsWith('/') ? context.Value : "//" + context.Value), new XAttribute("mode", mode.Value));
        var wrapper = new XElement(Xsl + "stylesheet", new XAttribute("version", "2.0"), new XAttribute(XNamespace.Xmlns + "xsl", Xsl));
        foreach (var attr in sheet.Attributes().Where(a => a.IsNamespaceDeclaration && a.Name.LocalName != "xsl" && a.Name.LocalName != "xmlns"))
            wrapper.SetAttributeValue(attr.Name, attr.Value);
        // Keep the published stylesheet byte-for-byte. The ISO skeleton compiles
        // each pattern to a distinct mode. SchXslt shares a mode and passes the
        // list of already visited patterns to its original template chain.
        var block = assertion.Ancestors().FirstOrDefault(n => n.Name.LocalName == "rule" && n.Attribute("pattern") != null);
        if (block is not null)
        {
            var blocks = sheet.Descendants(block.Name.Namespace + "pattern").Where(n => n.Attribute("id") != null).ToArray();
            var active = blocks.Where(n => n.Descendants(Svrl + "active-pattern").Any(a => Literal(a, "id") == pattern || Literal(a, "name") == pattern)).ToArray();
            if (active.Length != 1 || (string?)active[0].Attribute("id") != (string?)block.Attribute("pattern"))
                return null;
            var others = blocks.Where(b => b != active[0]).Select(b => b.Attribute("id")!.Value).Distinct().ToArray();
            if (others.Any(id => id.Any(c => !char.IsAsciiLetterOrDigit(c))))
                return null;
            wrapper.SetAttributeValue(XNamespace.Xmlns + "schxslt", block.Name.NamespaceName);
            apply.Add(new XElement(Xsl + "with-param", new XAttribute("name", "schxslt:patterns-matched"),
                new XAttribute("select", "(" + string.Join(",", others.Select(id => "'" + id + "'")) + ")")));
        }
        else
        {
            var declarations = sheet.Descendants(Svrl + "active-pattern").Where(n => Literal(n, "id") == pattern || Literal(n, "name") == pattern).ToArray();
            if (declarations.Length != 1 || !declarations[0].ElementsAfterSelf().TakeWhile(n => n.Name != Svrl + "active-pattern")
                .Any(n => n.Name == Xsl + "apply-templates" && (string?)n.Attribute("mode") == mode.Value))
                return null;
        }
        wrapper.Add(new XElement(Xsl + "import", new XAttribute("href", originalUri)),
            new XElement(Xsl + "template", new XAttribute("match", "/"), new XElement(Svrl + "schematron-output", apply)));
        var bytes = System.Text.Encoding.UTF8.GetBytes(wrapper.ToString(SaveOptions.DisableFormatting));
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var directory = Path.GetFullPath(Path.Combine("var", "ci", "syntax-pattern-probes"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, hash + ".xsl");
        File.WriteAllBytes(path, bytes);
        var verified = new Dictionary<string, string>(assets, StringComparer.Ordinal) { [new Uri(path).AbsoluteUri] = hash };
        return new Driver(path, verified, context.Value, pattern);
    }

    internal object? Observe(byte[] xml, string sha256, string stylesheet, Dictionary<string, string> assets, string rule, string severity, string? overridden)
    {
        if (!drivers.TryGetValue((stylesheet, rule), out var driver))
            drivers.Add((stylesheet, rule), driver = Create(stylesheet, assets, rule));
        if (driver is null)
            return null;
        try
        {
            engine.Evaluate(xml, stylesheet, assets);
            return null;
        }
        catch (Exception e) when (IsCardinalityError(e)) { }
        var report = engine.Evaluate(xml, driver.Path, driver.Assets);
        var findings = report.Descendants(Svrl + "failed-assert");
        if (!findings.Any(f => (string?)f.Attribute("id") == rule && (overridden ?? ((string?)f.Attribute("flag") switch { "warning" or "warn" => "warning", "information" or "info" => "information", _ => "error" })) == severity))
            return null;
        return new
        {
            kind = "original-syntax-pattern-after-upstream-type-error",
            documentSha256 = sha256,
            stylesheetSha256 = assets[new Uri(stylesheet).AbsoluteUri],
            pattern = driver.Pattern,
            context = driver.Context,
            rule,
            severity,
            fullTransformComplete = false
        };
    }
}
