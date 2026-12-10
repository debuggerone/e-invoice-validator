// Probes fingerprinted FeRD stylesheet patterns against fixtures.

using System.Security.Cryptography;
using System.Xml.Linq;
using EInvoice.Validation;

namespace SmokeCases.Official;

/// <summary>Replay a pinned FeRD syntax pattern after a documented cardinality type error.</summary>
internal sealed class FerdPatternProbe
{
    private static readonly XNamespace Xsl = "http://www.w3.org/1999/XSL/Transform";
    private static readonly XNamespace Svrl = "http://purl.oclc.org/dsdl/svrl";
    private static readonly HashSet<string> Rules = new(StringComparer.Ordinal)
    {
        "FX-SCH-A-000190", "FX-SCH-A-000191", "FX-SCH-A-000193", "FX-SCH-A-000290",
        "FX-SCH-A-000558", "FX-SCH-A-000559", "FX-SCH-A-000561", "FX-SCH-A-000562",
        "FX-SCH-A-000564", "FX-SCH-A-000565", "FX-SCH-A-000640", "FX-SCH-A-000643",
        "FX-SCH-A-000647", "FX-SCH-A-000382", "FX-SCH-A-000042"
    };
    private readonly SaxonSchematron engine = SaxonSchematron.ForVerifiedBatch();
    private sealed record Driver(string Path, Dictionary<string, string> Assets, string Context, string Mode);
    private readonly Dictionary<(string, string), Driver?> drivers = new();

    private static bool CardinalityError(Exception error)
    {
        for (Exception? e = error; e is not null; e = e.InnerException)
        {
            var code = e.GetType().GetProperty("ErrorCode")?.GetValue(e)?.ToString();
            if (code?.EndsWith("XPTY0004", StringComparison.Ordinal) == true || e.Message.Contains("XPTY0004", StringComparison.Ordinal))
                return true;
            if (e.Message.StartsWith("A sequence of more than one item", StringComparison.Ordinal) && e.Message.Contains("is not allowed", StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static Driver? Create(string stylesheet, Dictionary<string, string> assets, string rule)
    {
        var mode = Path.GetFileName(stylesheet) switch
        {
            "FACTUR-X_BASIC-WL.xslt" => "M51",
            "FACTUR-X_BASIC.xslt" => "M67",
            "FACTUR-X_EN16931.xslt" => "M70",
            "FACTUR-X_EXTENDED.xslt" => "M86",
            _ => null
        };
        if (mode is null)
            return null;
        var uri = new Uri(stylesheet).AbsoluteUri;
        var original = File.ReadAllBytes(stylesheet);
        if (!assets.TryGetValue(uri, out var expected) || !string.Equals(Convert.ToHexString(SHA256.HashData(original)), expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("FeRD pattern stylesheet hash mismatch.");
        using var buffer = new MemoryStream(original);
        var sheet = XDocument.Load(buffer).Root!;
        var assertions = sheet.Descendants(Svrl + "failed-assert").Where(n =>
            ((string?)n.Attribute("id") ?? n.Elements(Xsl + "attribute").FirstOrDefault(a => (string?)a.Attribute("name") == "id")?.Value) == rule).ToArray();
        if (assertions.Length != 1)
            return null;
        var template = assertions[0].Ancestors(Xsl + "template").FirstOrDefault();
        var context = (string?)template?.Attribute("match");
        if ((string?)template?.Attribute("mode") != mode || context is null ||
            !context.StartsWith("/rsm:CrossIndustryInvoice/rsm:SupplyChainTradeTransaction/", StringComparison.Ordinal))
            return null;
        var wrapper = new XElement(Xsl + "stylesheet", new XAttribute("version", "2.0"), new XAttribute(XNamespace.Xmlns + "xsl", Xsl));
        foreach (var attr in sheet.Attributes().Where(a => a.IsNamespaceDeclaration && a.Name.LocalName != "xsl" && a.Name.LocalName != "xmlns"))
            wrapper.SetAttributeValue(attr.Name, attr.Value);
        wrapper.Add(new XElement(Xsl + "import", new XAttribute("href", uri)),
            new XElement(Xsl + "template", new XAttribute("match", "/"), new XElement(Svrl + "schematron-output",
                new XElement(Xsl + "apply-templates", new XAttribute("select", context), new XAttribute("mode", mode)))));
        var bytes = System.Text.Encoding.UTF8.GetBytes(wrapper.ToString(SaveOptions.DisableFormatting));
        var digest = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var directory = Path.GetFullPath(Path.Combine("var", "ci", "ferd-pattern-probes"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, digest + ".xsl");
        File.WriteAllBytes(path, bytes);
        var verified = new Dictionary<string, string>(assets, StringComparer.Ordinal) { [new Uri(path).AbsoluteUri] = digest };
        return new Driver(path, verified, context, mode);
    }

    internal bool Matches(byte[] xml, string stylesheet, Dictionary<string, string> assets, string rule, string severity, Exception priorError)
    {
        if (!Rules.Contains(rule) || !CardinalityError(priorError))
            return false;
        if (!drivers.TryGetValue((stylesheet, rule), out var driver))
            drivers.Add((stylesheet, rule), driver = Create(stylesheet, assets, rule));
        if (driver is null)
            return false;
        XDocument report;
        try
        {
            report = engine.Evaluate(xml, driver.Path, driver.Assets);
        }
        catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException or StackOverflowException)) { return false; }
        if (report.Root?.Name != Svrl + "schematron-output")
            return false;
        var found = report.Descendants(Svrl + "failed-assert").Any(f => (string?)f.Attribute("id") == rule &&
            (((string?)f.Attribute("flag") ?? (string?)f.Attribute("role")) switch
            {
                "warning" or "warn" => "warning",
                "information" or "info" => "information",
                _ => "error"
            }) == severity);
        if (found)
            Console.WriteLine($"FeRD original pattern after XPTY0004: rule={rule} mode={driver.Mode} fixtureSha256={Convert.ToHexString(SHA256.HashData(xml)).ToLowerInvariant()} stylesheetSha256={assets[new Uri(stylesheet).AbsoluteUri]} context={driver.Context}");
        return found;
    }
}
