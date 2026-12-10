// Probes verified profile rules after schema validation and inspects SVRL evidence.

using System.Text.Json;
using System.Xml.Linq;
using EInvoice.Validation;

namespace SmokeCases.Official;

/// <summary>Observe a rule in its original profile when the public pipeline rejects a targeted negative fixture at an earlier stage.</summary>
internal sealed class SchemaFirstRuleProbe
{
    private sealed record Step(string Stylesheet, Dictionary<string, string> Assets);
    private static readonly XNamespace Svrl = "http://purl.oclc.org/dsdl/svrl";
    private sealed record ProfileSteps(string? Process, List<Step> Steps, Dictionary<string, string> Overrides);
    private readonly Dictionary<(InvoiceSyntax, string), List<ProfileSteps>> profiles = new();
    private readonly SaxonSchematron saxon = SaxonSchematron.ForVerifiedBatch();

    internal SchemaFirstRuleProbe(string packageRoot)
    {
        var root = Path.GetFullPath(packageRoot);
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "manifest.json")));
        var package = document.RootElement;
        var artifacts = package.GetProperty("artifacts");
        foreach (var entry in package.GetProperty("profiles").EnumerateObject())
        {
            var steps = new List<Step>();
            foreach (var step in entry.Value.GetProperty("steps").EnumerateArray())
            {
                if (step.GetProperty("type").GetString() != "xslt")
                    continue;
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
                    if (id == principal)
                        stylesheet = path;
                }
                steps.Add(new Step(stylesheet!, assets));
            }
            var syntax = Enum.Parse<InvoiceSyntax>(entry.Value.GetProperty("syntax").GetString()!);
            var processes = entry.Value.TryGetProperty("processIdentifiers", out var processIds)
                ? processIds.EnumerateArray().Select(p => p.GetString()).ToArray() : new string?[] { null };
            var overrides = entry.Value.TryGetProperty("severityOverrides", out var levels)
                ? levels.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!) : new Dictionary<string, string>();
            foreach (var id in entry.Value.GetProperty("documentIdentifiers").EnumerateArray())
            {
                var key = (syntax, id.GetString()!);
                if (!profiles.TryGetValue(key, out var entries))
                    profiles.Add(key, entries = []);
                foreach (var process in processes)
                    entries.Add(new ProfileSteps(process, steps, overrides));
            }
        }
    }

    private readonly SyntaxPatternProbe patterns = new();
    private readonly FerdPatternProbe ferdPatterns = new();

    internal object? ObserveSyntaxPattern(byte[] xml, string hash, string profileId, InvoiceSyntax syntax,
        string? process, string rule, string severity)
    {
        if (!profiles.TryGetValue((syntax, profileId), out var entries))
            return null;
        var selected = entries.SingleOrDefault(p => p.Process == process) ?? entries.SingleOrDefault(p => p.Process is null);
        if (selected is null)
            return null;
        foreach (var step in selected.Steps)
        {
            var evidence = patterns.Observe(xml, hash, step.Stylesheet, step.Assets, rule, severity, selected.Overrides.GetValueOrDefault(rule));
            if (evidence is not null)
                return evidence;
        }
        return null;
    }

    internal bool Matches(byte[] xml, string profileId, string rule, string severity, Result pipeline,
        InvoiceSyntax syntax = InvoiceSyntax.CrossIndustryInvoice, string expectedStage = "xsd", string? process = null)
    {
        return MatchesWithEvidence(xml, profileId, rule, severity, pipeline, out _, syntax, expectedStage, process);
    }

    internal bool MatchesWithEvidence(byte[] xml, string profileId, string rule, string severity, Result pipeline,
        out object? evidence, InvoiceSyntax syntax = InvoiceSyntax.CrossIndustryInvoice, string expectedStage = "xsd", string? process = null)
    {
        evidence = null;
        if (pipeline.Complete || !pipeline.Issues.Any(i => i.Stage == expectedStage && i.Severity == "error"))
            return false;
        if (!profiles.TryGetValue((syntax, profileId), out var entries))
            return false;
        var selected = entries.SingleOrDefault(p => p.Process == process) ?? entries.SingleOrDefault(p => p.Process is null);
        if (selected is null && entries.Count == 1)
            selected = entries[0];
        if (selected is null)
            throw new InvalidDataException("Ambiguous rule probe profile.");
        foreach (var step in selected.Steps)
        {
            XDocument report;
            try
            {
                report = saxon.Evaluate(xml, step.Stylesheet, step.Assets);
            }
            catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException or StackOverflowException))
            {
                // For the enumerated FeRD cases, an observed XPTY0004 in an
                // earlier mode may hide the original, independently run syntax pattern.
                if (!ferdPatterns.Matches(xml, step.Stylesheet, step.Assets, rule, severity, e))
                    return false;
                evidence = new
                {
                    kind = "original-pattern-after-pipeline-stop",
                    rule,
                    severity,
                    stylesheetSha256 = step.Assets[new Uri(step.Stylesheet).AbsoluteUri],
                    stoppedAt = expectedStage,
                    complete = false
                };
                return true;
            }
            if (report.Root?.Name != Svrl + "schematron-output")
                throw new InvalidDataException("Expected SVRL");
            foreach (var finding in report.Descendants().Where(n => n.Name == Svrl + "failed-assert" || n.Name == Svrl + "successful-report"))
            {
                if ((string?)finding.Attribute("id") != rule)
                    continue;
                var flag = selected.Overrides.GetValueOrDefault(rule) ?? (string?)finding.Attribute("flag") ?? (string?)finding.Attribute("role");
                var actualSeverity = flag is "warning" or "information" ? flag : "error";
                if (actualSeverity == severity)
                {
                    evidence = new
                    {
                        kind = "original-rule-after-pipeline-stop",
                        rule,
                        severity,
                        stylesheetSha256 = step.Assets[new Uri(step.Stylesheet).AbsoluteUri],
                        stoppedAt = expectedStage,
                        complete = false
                    };
                    return true;
                }
            }
        }
        return false;
    }
}
