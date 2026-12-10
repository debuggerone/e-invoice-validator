// Traces rule execution through fingerprinted stylesheets for positive fixtures.

using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using EInvoice.Validation;

namespace SmokeCases.Official;

// Proves rule-context activation using the original pinned XSLT and its full SVRL.
internal sealed class PositiveRuleTrace
{
    private static readonly XNamespace Xsl = "http://www.w3.org/1999/XSL/Transform";
    private static readonly XNamespace Svrl = "http://purl.oclc.org/dsdl/svrl";
    private static readonly XNamespace SchXslt = "https://doi.org/10.5281/zenodo.1495494";
    private sealed record Step(string Path, string Hash, Dictionary<string, string> Assets, Dictionary<string, (string Pattern, string Context)> Rules);
    private sealed record Binding(string? Process, bool IgnoreProcess, List<Step> Steps);
    private readonly Dictionary<(InvoiceSyntax, string), List<Binding>> profiles = new();
    private readonly SaxonSchematron engine = SaxonSchematron.ForVerifiedBatch();
    private readonly Dictionary<(string, string), HashSet<(string Pattern, string Context)>> traces = new();
    private readonly HashSet<(string, string)> failed = new();

    internal PositiveRuleTrace(string packageRoot)
    {
        string root = Path.GetFullPath(packageRoot);
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "manifest.json")));
        var assets = manifest.RootElement.GetProperty("artifacts");
        string? standard = manifest.RootElement.GetProperty("standard").GetString();
        foreach (var profile in manifest.RootElement.GetProperty("profiles").EnumerateObject())
        {
            var steps = new List<Step>();
            foreach (var step in profile.Value.GetProperty("steps").EnumerateArray())
            {
                if (step.GetProperty("type").GetString() != "xslt")
                    continue;
                string principal = step.GetProperty("artifact").GetString()!;
                var ids = new List<string> { principal };
                if (step.TryGetProperty("dependencies", out var deps))
                    ids.AddRange(deps.EnumerateArray().Select(x => x.GetString()!));
                var verified = new Dictionary<string, string>(StringComparer.Ordinal);
                string? path = null;
                string? hash = null;
                foreach (var id in ids.Distinct(StringComparer.Ordinal))
                {
                    var a = assets.GetProperty(id);
                    var file = Path.GetFullPath(Path.Combine(root, a.GetProperty("path").GetString()!));
                    if (!file.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                        throw new InvalidDataException("Invalid stylesheet path");
                    string digest = a.GetProperty("sha256").GetString()!;
                    verified.Add(new Uri(file).AbsoluteUri, digest);
                    if (id == principal)
                    {
                        path = file;
                        hash = digest;
                    }
                }
                byte[] source = File.ReadAllBytes(path!);
                if (!Convert.ToHexString(SHA256.HashData(source)).Equals(hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Stylesheet fingerprint mismatch");
                using var input = new MemoryStream(source, false);
                using var reader = System.Xml.XmlReader.Create(input, new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 64_000_000 });
                var sheet = XDocument.Load(reader);
                var modes = new Dictionary<string, List<int>>(StringComparer.Ordinal);
                int ordinal = 0;
                // Only an unconditional literal SVRL root in the / template
                // gives a stable static-to-runtime pattern ordinal. Anything
                // more dynamic is ambiguous and cannot support reuse.
                var outputs = sheet.Descendants(Svrl + "schematron-output").Where(o => o.Parent?.Name == Xsl + "template" && (string?)o.Parent.Attribute("match") == "/").ToArray();
                foreach (var parent in outputs.Length == 1 ? outputs : Array.Empty<XElement>())
                {
                    var children = parent.Elements().ToArray();
                    for (int i = 0; i < children.Length; i++)
                    if (children[i].Name == Svrl + "active-pattern")
                    {
                        ordinal++;
                        var next = i + 1 < children.Length ? children[i + 1] : null;
                        if (next?.Name != Xsl + "apply-templates")
                            continue;
                        string? mode = (string?)next.Attribute("mode");
                        if (mode is null)
                            continue;
                        if (!modes.TryGetValue(mode, out var list))
                            modes[mode] = list = [];
                        list.Add(ordinal);
                    }
                }
                var refs = new Dictionary<string, List<(string, string)>>(StringComparer.Ordinal);
                foreach (var template in sheet.Descendants(Xsl + "template"))
                {
                    string? mode = (string?)template.Attribute("mode");
                    var fired = template.Elements(Svrl + "fired-rule").ToArray();
                    if (mode is null || fired.Length != 1 || !modes.TryGetValue(mode, out var ordinals) || ordinals.Count != 1)
                        continue;
                    string? context = (string?)fired[0].Attribute("context");
                    if (string.IsNullOrEmpty(context))
                        continue;
                    foreach (var assertion in template.Descendants().Where(n => n.Name == Svrl + "failed-assert" || n.Name == Svrl + "successful-report"))
                    {
                        var generatedIds = assertion.Elements(Xsl + "attribute").Where(a => (string?)a.Attribute("name") == "id").ToArray();
                        if (generatedIds.Length > 1 || generatedIds.Any(a => a.HasElements))
                            continue;
                        string? id = (string?)assertion.Attribute("id") ?? generatedIds.SingleOrDefault()?.Value;
                        if (string.IsNullOrWhiteSpace(id))
                            continue;
                        if (!refs.TryGetValue(id, out var list))
                            refs[id] = list = [];
                        list.Add(("ordinal:" + ordinals[0].ToString(System.Globalization.CultureInfo.InvariantCulture), context));
                    }
                }
                // SchXslt assembles reports from keyed pattern/rule wrappers.
                // Bind only unique literal pattern IDs and unique literal contexts;
                // suppressed rules and dynamic attributes cannot establish a firing.
                var patternGroups = sheet.Descendants(SchXslt + "pattern").Where(p => p.Attribute("id") is not null)
                    .GroupBy(p => (string)p.Attribute("id")!, StringComparer.Ordinal).ToArray();
                var patternIds = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var group in patternGroups)
                {
                    if (group.Count() != 1)
                        continue;
                    var active = group.Single().Descendants(Svrl + "active-pattern").ToArray();
                    if (active.Length != 1)
                        continue;
                    string? id = (string?)active[0].Attribute("id");
                    string? name = (string?)active[0].Attribute("name");
                    if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name) || id != name)
                        continue;
                    patternIds[group.Key] = id;
                }
                var duplicateIds = patternIds.GroupBy(p => p.Value, StringComparer.Ordinal).Where(g => g.Count() != 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
                foreach (var wrapper in sheet.Descendants(SchXslt + "rule"))
                {
                    string? pattern = (string?)wrapper.Attribute("pattern");
                    if (pattern is null || !patternIds.TryGetValue(pattern, out var activeId) || duplicateIds.Contains(activeId))
                        continue;
                    var fired = wrapper.Elements(Svrl + "fired-rule").ToArray();
                    if (fired.Length != 1)
                        continue;
                    var dynamicContexts = fired[0].Elements(Xsl + "attribute").Where(a => (string?)a.Attribute("name") == "context").ToArray();
                    if (dynamicContexts.Length > 1 || dynamicContexts.Any(a => a.HasElements))
                        continue;
                    string? context = (string?)fired[0].Attribute("context") ?? dynamicContexts.SingleOrDefault()?.Value;
                    if (string.IsNullOrWhiteSpace(context))
                        continue;
                    foreach (var assertion in wrapper.Descendants().Where(n => n.Name == Svrl + "failed-assert" || n.Name == Svrl + "successful-report"))
                    {
                        var generated = assertion.Elements(Xsl + "attribute").Where(a => (string?)a.Attribute("name") == "id").ToArray();
                        if (generated.Length > 1 || generated.Any(a => a.HasElements))
                            continue;
                        string? id = (string?)assertion.Attribute("id") ?? generated.SingleOrDefault()?.Value;
                        if (string.IsNullOrWhiteSpace(id))
                            continue;
                        if (!refs.TryGetValue(id, out var list))
                            refs[id] = list = [];
                        list.Add(("id:" + activeId, context));
                    }
                }
                var unambiguous = refs.Where(p => p.Value.Distinct().Count() == 1).ToDictionary(p => p.Key, p => p.Value[0], StringComparer.Ordinal);
                steps.Add(new Step(path!, hash!, verified, unambiguous));
            }
            var syntax = Enum.Parse<InvoiceSyntax>(profile.Value.GetProperty("syntax").GetString()!);
            var processes = profile.Value.TryGetProperty("processIdentifiers", out var ps) ? ps.EnumerateArray().Select(x => x.GetString()).ToArray() : new string?[] { null };
            foreach (var identity in profile.Value.GetProperty("documentIdentifiers").EnumerateArray())
            {
                var key = (syntax, identity.GetString()!);
                if (!profiles.TryGetValue(key, out var list))
                    profiles[key] = list = [];
                foreach (var process in processes)
                    list.Add(new Binding(process, process is null && standard is ("zugferd" or "xrechnung" or "en16931"), steps));
            }
        }
    }

    internal object? Find(byte[] xml, string hash, ProfileIdentity identity, string rule)
    {
        var binding = Resolve(identity);
        if (binding is null)
            return null;
        var options = binding.Steps.Where(x => x.Rules.ContainsKey(rule)).ToArray();
        if (options.Length != 1)
            return null;
        var step = options[0];
        var expected = step.Rules[rule];
        var key = (step.Hash, hash);
        if (failed.Contains(key))
            return null;
        if (!traces.TryGetValue(key, out var fired))
        {
            try
            {
                var report = engine.Evaluate(xml, step.Path, step.Assets);
                if (report.Root?.Name != Svrl + "schematron-output")
                    return null;
                fired = new();
                int ordinal = 0;
                string? activeId = null;
                var patternCounts = report.Root.Elements(Svrl + "active-pattern").Select(n => (string?)n.Attribute("id")).Where(id => id is not null).GroupBy(id => id!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
                foreach (var node in report.Root.Elements())
                {
                    if (node.Name == Svrl + "active-pattern")
                    {
                        ordinal++;
                        activeId = (string?)node.Attribute("id");
                    }
                    else if (node.Name == Svrl + "fired-rule" && node.Attribute("context") is { } context)
                    {
                        fired.Add(("ordinal:" + ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture), context.Value));
                        if (activeId is not null && patternCounts.GetValueOrDefault(activeId) == 1)
                            fired.Add(("id:" + activeId, context.Value));
                    }
                }
                traces.Add(key, fired);
            }
            catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException or StackOverflowException)) { failed.Add(key); return null; }
        }
        if (!fired.Contains(expected))
            return null;
        return new
        {
            documentSha256 = hash,
            stylesheetSha256 = step.Hash,
            activePattern = expected.Pattern,
            firedRuleContext = expected.Context
        };
    }

    // Process-independent registrations deliberately accept different process
    // identifiers, but both identities must resolve to the very same binding.
    internal bool SameBinding(ProfileIdentity expected, ProfileIdentity candidate)
    {
        if (expected.Syntax != candidate.Syntax || expected.SpecificationId != candidate.SpecificationId)
            return false;
        var left = Resolve(expected);
        var right = Resolve(candidate);
        return left is not null && ReferenceEquals(left, right);
    }

    private Binding? Resolve(ProfileIdentity identity)
    {
        if (!profiles.TryGetValue((identity.Syntax, identity.SpecificationId), out var bindings))
            return null;
        var matches = bindings.Where(x => x.Process == identity.ProcessId).ToArray();
        if (matches.Length == 0)
            matches = bindings.Where(x => x.Process is null && x.IgnoreProcess).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }
}
