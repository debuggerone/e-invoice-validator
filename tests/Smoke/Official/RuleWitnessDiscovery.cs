// Discovers rule witnesses from seed fixtures and records validation evidence.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using System.Text.RegularExpressions;
using System.Globalization;
using EInvoice.Validation;

namespace SmokeCases.Official;

/// <summary>Finds candidate witnesses using only complete native validations.
/// A generated candidate is evidence for its own observed rule, not proof of overall coverage.
/// </summary>
internal static class RuleWitnessDiscovery
{
    internal static void Run(string packageRoot, string version, string seedDirectory, string outputDirectory)
    {
        var registry = PortableRulePackage.Load(packageRoot);
        var validator = new Validator(SaxonSchematron.ForVerifiedBatch());
        using var packageManifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(packageRoot, "manifest.json")));
        var package = packageManifest.RootElement;
        var output = Path.GetFullPath(outputDirectory);
        if (Directory.Exists(output))
            throw new IOException("Witness output directory already exists");
        Directory.CreateDirectory(output);
        var records = new List<object>();
        var baselines = new List<object>();
        var errors = new List<object>();
        var witnessed = new HashSet<string>(StringComparer.Ordinal);
        int baselineCount = 0, attempts = 0, schemaRejected = 0, executionFailures = 0;
        var targetFile = Environment.GetEnvironmentVariable("RULE_DISCOVERY_TARGETS");
        var targets = string.IsNullOrWhiteSpace(targetFile) ? new HashSet<string>(StringComparer.Ordinal) : JsonSerializer.Deserialize<string[]>(File.ReadAllText(targetFile))!.ToHashSet(StringComparer.Ordinal);
        int limit = int.TryParse(Environment.GetEnvironmentVariable("RULE_DISCOVERY_LIMIT"), out var configured) && configured > 0 ? configured : 1000;
        var boundedTargets = !string.IsNullOrWhiteSpace(targetFile);
        var remaining = new HashSet<string>(targets, StringComparer.Ordinal);
        bool Finished() => attempts >= limit || (boundedTargets && remaining.Count == 0);
        foreach (var seed in Directory.EnumerateFiles(seedDirectory, "*.xml", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            if (Finished())
                break;
            var original = File.ReadAllBytes(seed);
            var baseline = registry.Validate(original, version, validator);
            if (!baseline.IsValid || !baseline.Complete)
            {
                errors.Add(new
                {
                    seed = Path.GetRelativePath(seedDirectory, seed),
                    reason = "baseline-not-valid",
                    issues = baseline.Issues.Select(i => new { i.Stage, i.Rule, i.Severity })
                });
                continue;
            }
            baselineCount++;
            var identity = ProfileDetection.Detect(original).Identity!;
            var profiles = package.GetProperty("profiles").EnumerateObject().Where(entry =>
            {
                var p = entry.Value;
                if (p.GetProperty("syntax").GetString() != identity.Syntax.ToString() || !p.GetProperty("documentIdentifiers").EnumerateArray().Any(id => id.GetString() == identity.SpecificationId))
                    return false;
                if (p.TryGetProperty("processIdentifiers", out var processes))
                    return processes.EnumerateArray().Any(id => id.GetString() == identity.ProcessId);
                return identity.ProcessId is null || (package.GetProperty("standard").GetString() is "zugferd" or "xrechnung" or "en16931");
            }).ToArray();
            var exact = profiles.Where(entry => entry.Value.TryGetProperty("processIdentifiers", out var processes)
             ? processes.EnumerateArray().Any(id => id.GetString() == identity.ProcessId)
             : identity.ProcessId is null).ToArray();
            if (exact.Length > 0)
                profiles = exact;
            if (profiles.Length != 1)
                throw new InvalidDataException("Ambiguous portable package identity during discovery");
            var sheets = profiles[0].Value.GetProperty("steps").EnumerateArray().Where(step => step.GetProperty("type").GetString() == "xslt")
             .Select(step => package.GetProperty("artifacts").GetProperty(step.GetProperty("artifact").GetString()!)).ToArray();
            var baselineRules = baseline.Issues.Where(i => i.Stage == "schematron" && i.Rule is not null).Select(i => (i.StylesheetIndex, i.Rule, i.Severity)).ToHashSet();
            XDocument document;
            using (var reader = XmlReader.Create(new MemoryStream(original, false), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 20_000_000 }))
                document = XDocument.Load(reader);
            var leaves = document.Descendants().Where(e => !e.HasElements).ToArray();
            // Prioritize seed areas named by target rule contexts. Context expressions
            // stay inside the local CI job and are never emitted to artifacts.
            var contextNames = new HashSet<string>(StringComparer.Ordinal);
            if (targets.Count > 0)
            foreach (var sheet in sheets)
            {
                var sheetPath = Path.Combine(packageRoot, sheet.GetProperty("path").GetString()!);
                using var sheetReader = XmlReader.Create(sheetPath, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = 50_000_000 });
                var sheetDoc = XDocument.Load(sheetReader);
                XNamespace xsl = "http://www.w3.org/1999/XSL/Transform", svrl = "http://purl.oclc.org/dsdl/svrl";
                foreach (var template in sheetDoc.Descendants(xsl + "template"))
                {
                    var identifiers = template.Descendants().Where(n => n.Name == svrl + "failed-assert" || n.Name == svrl + "successful-report").Select(n => (string?)n.Attribute("id") ?? n.Elements(xsl + "attribute").FirstOrDefault(a => (string?)a.Attribute("name") == "id")?.Value).Where(id => id is not null && targets.Contains(id));
                    if (!identifiers.Any())
                        continue;
                    var context = (string?)template.Attribute("match") ?? "";
                    foreach (Match token in Regex.Matches(context, @"(?:ram|rsm|udt|cbc|cac|ubl|cn):([A-Za-z_][A-Za-z0-9_.-]*)"))
                        contextNames.Add(token.Groups[1].Value);
                }
            }
            var orderedLeaves = leaves.Select((element, index) => (element, index)).OrderByDescending(x => x.element.AncestorsAndSelf().Count(e => contextNames.Contains(e.Name.LocalName))).ThenBy(x => x.index).ToArray();
            var originalHash = Convert.ToHexString(SHA256.HashData(original)).ToLowerInvariant();
            var baselineFile = "positive-" + originalHash + ".xml";
            File.WriteAllBytes(Path.Combine(output, baselineFile), original);
            baselines.Add(new
            {
                path = baselineFile,
                xmlSha256 = originalHash,
                seed = Path.GetRelativePath(seedDirectory, seed),
                syntax = identity.Syntax.ToString(),
                profile = identity.SpecificationId,
                process = identity.ProcessId,
                expectedValid = true,
                issues = baseline.Issues.Select(i => new { i.Stage, i.Rule, i.Severity })
            });
            foreach (var ordered in orderedLeaves)
            {
                if (Finished())
                    break;
                var index = ordered.index;
                // Leave profile and process identifiers unchanged so the exact registered
                // profile remains selected. Other values receive deterministic mutations.
                var current = leaves[index];
                if (current.Name.LocalName is "CustomizationID" or "ProfileID" || current.Parent?.Name.LocalName is "GuidelineSpecifiedDocumentContextParameter" or "BusinessProcessSpecifiedDocumentContextParameter")
                    continue;
                var operations = new List<(string Name, XName? Attribute)>();
                operations.AddRange(new[] { "remove", "duplicate", "empty", "invalid-code", "zero", "negative", "fractional-cent", "large-amount", "plus-cent", "plus-tolerance" }.Select(name => (name, (XName?)null)));
                foreach (var attribute in current.Attributes().Where(a => !a.IsNamespaceDeclaration))
                {
                    operations.Add(("attribute-code", attribute.Name));
                    operations.Add(("attribute-remove", attribute.Name));
                }
                foreach (var mutation in operations)
                {
                    if (Finished())
                        break;
                    var operation = mutation.Name;
                    decimal number = 0;
                    if ((operation is "plus-cent" or "plus-tolerance") && !decimal.TryParse(current.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out number))
                        continue;
                    var mutated = new XDocument(document);
                    var target = mutated.Descendants().Where(e => !e.HasElements).ElementAt(index);
                    switch (operation)
                    {
                        case "remove":
                            target.Remove();
                            break;
                        case "duplicate":
                            target.AddAfterSelf(new XElement(target));
                            break;
                        case "empty":
                            target.Value = "";
                            break;
                        case "invalid-code":
                            target.Value = "ZZZZ";
                            break;
                        case "zero":
                            target.Value = "0";
                            break;
                        case "negative":
                            target.Value = "-1";
                            break;
                        case "fractional-cent":
                            target.Value = "1.005";
                            break;
                        case "large-amount":
                            target.Value = "999999999.99";
                            break;
                        case "plus-cent":
                            target.Value = (number + 0.01m).ToString(CultureInfo.InvariantCulture);
                            break;
                        case "plus-tolerance":
                            target.Value = (number + 1.01m).ToString(CultureInfo.InvariantCulture);
                            break;
                        case "attribute-code":
                            target.Attribute(mutation.Attribute!)!.Value = "ZZZZ";
                            break;
                        case "attribute-remove":
                            target.Attribute(mutation.Attribute!)!.Remove();
                            break;
                    }
                    byte[] bytes;
                    using (var stream = new MemoryStream())
                    {
                        using (var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false, CloseOutput = false }))
                            mutated.Save(writer);
                        bytes = stream.ToArray();
                    }
                    attempts++;
                    var actual = registry.Validate(bytes, version, validator);
                    if (!actual.Complete)
                    {
                        if (actual.Issues.Any(i => i.Stage == "xsd"))
                            schemaRejected++;
                        else
                            executionFailures++;
                        continue;
                    }
                    var observed = actual.Issues.Where(i => i.Stage == "schematron" && i.Rule is not null && (i.Severity is "error" or "warning" or "information") && !baselineRules.Any(b => b.StylesheetIndex == i.StylesheetIndex && b.Rule == i.Rule)).ToArray();
                    if (boundedTargets)
                        observed = observed.Where(i => targets.Contains(i.Rule!)).ToArray();
                    foreach (var finding in observed)
                        remaining.Remove(finding.Rule!);
                    var novel = observed.Where(i => witnessed.Add($"{identity.Syntax}|{identity.SpecificationId}|{identity.ProcessId}|{i.StylesheetIndex}|{i.Rule}|{i.Severity}")).ToArray();
                    if (novel.Length == 0)
                        continue;
                    var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                    var name = hash + ".xml";
                    File.WriteAllBytes(Path.Combine(output, name), bytes);
                    records.Add(new
                    {
                        path = name,
                        xmlSha256 = hash,
                        seed = Path.GetRelativePath(seedDirectory, seed),
                        seedSha256 = originalHash,
                        syntax = identity.Syntax.ToString(),
                        profile = identity.SpecificationId,
                        packageProfile = profiles[0].Name,
                        process = identity.ProcessId,
                        operation,
                        attribute = mutation.Attribute?.ToString(),
                        elementIndex = index,
                        element = current.Name.ToString(),
                        expectedValid = actual.IsValid,
                        positivePath = baselineFile,
                        positiveSha256 = originalHash,
                        diagnostics = novel.Select(i => new
                        {
                            rule = i.Rule,
                            severity = i.Severity,
                            stylesheetIndex = i.StylesheetIndex,
                            source = sheets[i.StylesheetIndex!.Value].GetProperty("path").GetString(),
                            sha256 = sheets[i.StylesheetIndex!.Value].GetProperty("sha256").GetString()
                        }).ToArray()
                    });
                }
            }
            if (Finished())
                break;
        }
        File.WriteAllText(Path.Combine(output, "manifest.json"), JsonSerializer.Serialize(new
        {
            status = "native-discovery-candidates",
            standard = package.GetProperty("standard").GetString(),
            version,
            baselineCount,
            attempts,
            schemaRejected,
            executionFailures,
            limit,
            targetCount = targets.Count,
            skippedCoveredTargets = boundedTargets && targets.Count == 0,
            baselines,
            cases = records,
            skipped = errors,
            limitations = new[] { "Candidate discovery is bounded and does not establish full rule coverage.", "Each witness must be compared with the relevant pinned source and an independent reference.", "Schema-rejected mutations are not business-rule witnesses." }
        }, new JsonSerializerOptions { WriteIndented = true }));
        if ((baselineCount == 0 && !(boundedTargets && targets.Count == 0)) || executionFailures > 0)
            throw new InvalidDataException($"Discovery incomplete: valid baselines={baselineCount}; execution failures={executionFailures}");
    }
}
