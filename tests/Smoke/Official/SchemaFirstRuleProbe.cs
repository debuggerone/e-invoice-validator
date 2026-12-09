using System.Text.Json;
using System.Xml.Linq;
using EInvoice.Validation;

namespace SmokeCases.Official;

/// <summary>Observe a FeRD assertion independently when its negative case is rejected earlier by XSD.</summary>
internal sealed class SchemaFirstRuleProbe
{
    private sealed record Step(string Stylesheet, Dictionary<string, string> Assets);
    private static readonly XNamespace Svrl = "http://purl.oclc.org/dsdl/svrl";
    private readonly Dictionary<string, List<Step>> profiles = new(StringComparer.Ordinal);
    private readonly SaxonSchematron saxon = SaxonSchematron.ForVerifiedBatch();

    internal SchemaFirstRuleProbe(string packageRoot)
    {
        var root = Path.GetFullPath(packageRoot);
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "manifest.json")));
        var package = document.RootElement;
        if (package.GetProperty("standard").GetString() != "zugferd") return;
        var artifacts = package.GetProperty("artifacts");
        foreach (var entry in package.GetProperty("profiles").EnumerateObject())
        {
            var steps = new List<Step>();
            foreach (var step in entry.Value.GetProperty("steps").EnumerateArray())
            {
                if (step.GetProperty("type").GetString() != "xslt") continue;
                var principal = step.GetProperty("artifact").GetString()!;
                var ids = new List<string> { principal };
                if (step.TryGetProperty("dependencies", out var dependencies))
                    ids.AddRange(dependencies.EnumerateArray().Select(id => id.GetString()!));
                var assets = new Dictionary<string, string>(StringComparer.Ordinal);
                string? stylesheet = null;
                foreach (var id in ids.Distinct())
                {
                    var item = artifacts.GetProperty(id);
                    var path = Path.GetFullPath(Path.Combine(root, item.GetProperty("path").GetString()!));
                    if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                        throw new InvalidDataException("Profile asset outside the verified package.");
                    assets.Add(new Uri(path).AbsoluteUri, item.GetProperty("sha256").GetString()!);
                    if (id == principal) stylesheet = path;
                }
                steps.Add(new Step(stylesheet!, assets));
            }
            foreach (var id in entry.Value.GetProperty("documentIdentifiers").EnumerateArray()) profiles.Add(id.GetString()!, steps);
        }
    }

    internal bool Matches(byte[] xml, string profileId, string rule, string severity, Result pipeline)
    {
        if (pipeline.Complete || !pipeline.Issues.Any(i => i.Stage == "xsd" && i.Severity == "error")) return false;
        if (!profiles.TryGetValue(profileId, out var steps)) return false;
        foreach (var step in steps)
        {
            var report = saxon.Evaluate(xml, step.Stylesheet, step.Assets);
            if (report.Root?.Name != Svrl + "schematron-output") throw new InvalidDataException("Expected SVRL");
            if (report.Descendants(Svrl + "failed-assert").Any(a => (string?)a.Attribute("id") == rule &&
                ((string?)a.Attribute("flag") is "warning" or "information" ? (string?)a.Attribute("flag") : "error") == severity))
                return true;
        }
        return false;
    }
}
