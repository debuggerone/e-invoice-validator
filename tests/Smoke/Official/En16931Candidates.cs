// Checks fingerprinted EN 16931 candidate fixtures and rule reachability.

using System.Security.Cryptography;
using System.Text.Json;
using EInvoice.Validation;

namespace SmokeCases.Official;

internal static class En16931Candidates
{
    internal static void Run(string packageRoot)
    {
        var registry = PortableRulePackage.Load(packageRoot);
        var validator = new Validator(SaxonSchematron.ForVerifiedBatch());
        var directProbe = new SchemaFirstRuleProbe(packageRoot);
        var fixtures = new FixtureValidationCache(registry, "1.3.17", validator);
        using var proof = JsonDocument.Parse(File.ReadAllText(Path.Combine("docs", "validation", "inventories", "en16931-cii-source-runtime-1.3.17.json")));
        using var package = JsonDocument.Parse(File.ReadAllText(Path.Combine(packageRoot, "manifest.json")));
        var proofRoot = proof.RootElement;
        var runtimeHash = proofRoot.GetProperty("runtime_asset").GetProperty("sha256").GetString();
        bool matchingRuntime = package.RootElement.GetProperty("artifacts").EnumerateObject().Any(a => a.Value.GetProperty("sha256").GetString() == runtimeHash);
        bool ProvenUnreachable(string? ruleId) => matchingRuntime && ruleId is ("BR-IG-09" or "BR-IP-09") &&
         proofRoot.GetProperty("rule_ids").EnumerateArray().Any(r => r.GetProperty("id").GetString() == ruleId &&
          r.GetProperty("source").GetArrayLength() > 0 && r.GetProperty("runtime").GetArrayLength() > 0 &&
          r.GetProperty("source").EnumerateArray().All(a => a.GetProperty("constant_true").GetBoolean()) &&
          r.GetProperty("runtime").EnumerateArray().All(a => a.GetProperty("constant_true").GetBoolean()));
        var reachability = CiiReachability.ForPackage(packageRoot, "en16931");
        var output = new List<object>();
        int mismatches = 0;
        foreach (var folder in new[] { "en16931-ubl-invoice", "en16931-ubl-creditnote", "en16931-cii" })
        {
            var root = folder == "en16931-cii" ? Path.Combine("tests", "fixtures", folder) : Path.Combine("tests", "Conformance", "generated", folder);
            using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "manifest.json")));
            var cii = folder == "en16931-cii";
            var cases = manifest.RootElement.GetProperty(cii ? "fixtures" : "cases");
            if (cases.GetArrayLength() == 0)
                throw new InvalidDataException("Empty corpus: " + folder);
            foreach (var item in cases.EnumerateArray())
            {
                var file = item.GetProperty(cii ? "file" : "path").GetString() ?? throw new InvalidDataException("Missing fixture path");
                if (Path.GetFileName(file) != file || !file.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Invalid fixture path");
                var bytes = File.ReadAllBytes(Path.Combine(root, file));
                var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                if (item.GetProperty("xmlSha256").GetString() != hash)
                    throw new InvalidDataException("Fixture hash mismatch: " + folder + "/" + file);
                var expectedValue = cii ? item.GetProperty("expected").GetProperty("validationValid") : item.GetProperty("expectedValid");
                bool? expected = expectedValue.ValueKind == JsonValueKind.Null ? null : expectedValue.GetBoolean();
                var expectedRule = item.TryGetProperty("expectedRule", out var rule) && rule.ValueKind == JsonValueKind.String ? rule.GetString() : null;
                var expectedSeverity = item.TryGetProperty("expectedSeverity", out var severity) && severity.ValueKind == JsonValueKind.String ? severity.GetString() : null;
                var actual = fixtures.Validate(bytes, hash);
                bool configurationFailed = actual.Issues.Any(i => i.Stage == "configuration" || i.Stage == "validation" || i.Stage == "schematron" && i.Rule is null && i.Severity == "error");
                bool? matched = configurationFailed ? false : expected is null ? null : actual.IsValid == expected && (expectedRule is null || actual.Complete && actual.Issues.Any(i => i.Stage == "schematron" && i.Rule == expectedRule && (expectedSeverity is null || i.Severity == expectedSeverity)));
                if (matched == false)
                    mismatches++;
                output.Add(new
                {
                    profile = folder,
                    fixture = file,
                    sha256 = hash,
                    expectedValid = expected,
                    expectedRule,
                    expectedSeverity,
                    actualValid = actual.IsValid,
                    actualComplete = actual.Complete,
                    matched,
                    issues = actual.Issues
                });
                Console.WriteLine($"{(matched is null ? "UNASSESSED" : matched.Value ? "PASS" : "FAIL")} {folder}/{file}: valid={actual.IsValid} complete={actual.Complete}");
                foreach (var issue in actual.Issues)
                    Console.WriteLine($"  {issue.Stage}: {issue.Severity}: {issue.Rule} {issue.Message}");
            }
            foreach (var corpus in folder.EndsWith("-cii", StringComparison.Ordinal) ? new[] { "vefa-adapted", "rule-direct", "rule-complex", "codelist-static" } : new[] { "vefa-adapted", "rule-direct", "rule-complex" })
            {
                var adaptedRoot = Path.Combine("tests", "Conformance", "generated", folder, corpus);
                var adaptedManifest = Path.Combine(adaptedRoot, "manifest.json");
                if (!File.Exists(adaptedManifest))
                    throw new InvalidDataException("Missing VEFA adapted manifest: " + folder);
                using var adapted = JsonDocument.Parse(File.ReadAllText(adaptedManifest));
                if (adapted.RootElement.GetProperty("profile").GetString() != folder)
                    throw new InvalidDataException("Wrong VEFA profile: " + folder);
                var adaptedCases = adapted.RootElement.GetProperty("cases");
                if (adaptedCases.GetArrayLength() == 0)
                    throw new InvalidDataException("Empty VEFA corpus: " + folder);
                foreach (var item in adaptedCases.EnumerateArray())
                {
                    var file = item.GetProperty("path").GetString() ?? throw new InvalidDataException("Missing VEFA fixture path");
                    if (Path.GetFileName(file) != file || !file.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Invalid VEFA fixture path");
                    var bytes = File.ReadAllBytes(Path.Combine(adaptedRoot, file));
                    var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                    if (item.GetProperty("sha256").GetString() != hash)
                        throw new InvalidDataException("VEFA fixture hash mismatch: " + folder + "/" + file);
                    var expectedRule = item.GetProperty("expectedRule").GetString();
                    var outcome = item.GetProperty("expectedRuleOutcome").GetString();
                    if (string.IsNullOrWhiteSpace(expectedRule) || outcome is not ("success" or "error"))
                        throw new InvalidDataException("Invalid VEFA rule expectation");
                    var expectedSeverity = item.TryGetProperty("expectedSeverity", out var severity) && severity.ValueKind == JsonValueKind.String ? severity.GetString() : null;
                    if (outcome == "error" && string.IsNullOrWhiteSpace(expectedSeverity))
                        throw new InvalidDataException("Missing VEFA severity");
                    if (cii && outcome == "error" && expectedRule is not null && reachability.TryGetValue(expectedRule, out var sourceProof))
                    {
                        output.Add(new
                        {
                            profile = folder,
                            fixture = corpus + "/" + file,
                            sha256 = hash,
                            expectedRule,
                            expectedRuleOutcome = outcome,
                            matched = (bool?)null,
                            sourceProof
                        });
                        continue;
                    }
                    if (cii && outcome == "error" && ProvenUnreachable(expectedRule))
                    {
                        output.Add(new
                        {
                            profile = folder,
                            fixture = corpus + "/" + file,
                            sha256 = hash,
                            expectedRule,
                            expectedRuleOutcome = outcome,
                            matched = (bool?)null,
                            status = "unreachable_as_source_failure",
                            sourceSha256 = proofRoot.GetProperty("source_asset").GetProperty("sha256").GetString(),
                            runtimeSha256 = runtimeHash,
                            reason = "The pinned source and compiled assertions are unconditional true; this is not a passed negative test."
                        });
                        Console.WriteLine($"UNREACHABLE {folder}/{corpus}/{file}: {expectedRule} source and runtime predicates are constant true");
                        continue;
                    }
                    var actual = fixtures.Validate(bytes, hash);
                    bool executionFailed = !actual.Complete || actual.Issues.Any(i => i.Stage == "configuration" || i.Stage == "validation" || i.Stage == "schematron" && i.Rule is null && i.Severity == "error");
                    bool found = actual.Issues.Any(i => i.Stage == "schematron" && i.Rule == expectedRule);
                    bool matched = !executionFailed && (outcome == "success" ? !found : actual.Issues.Any(i => i.Stage == "schematron" && i.Rule == expectedRule && i.Severity == expectedSeverity));
                    if (!matched && outcome == "error" && !actual.Complete && expectedSeverity is not null &&
                        item.TryGetProperty("expectedStage", out var declaredStage) && declaredStage.GetString() is "xsd" or "rule-or-schema")
                    {
                        var bound = ProfileDetection.Detect(bytes).Identity;
                        var syntax = cii ? InvoiceSyntax.CrossIndustryInvoice : folder.EndsWith("creditnote", StringComparison.Ordinal) ? InvoiceSyntax.UblCreditNote : InvoiceSyntax.UblInvoice;
                        if (bound?.Syntax == syntax && bound.SpecificationId == "urn:cen.eu:en16931:2017")
                            matched = directProbe.Matches(bytes, bound.SpecificationId, expectedRule!, expectedSeverity, actual, syntax, "xsd", bound.ProcessId);
                    }
                    if (!matched)
                        mismatches++;
                    output.Add(new
                    {
                        profile = folder,
                        fixture = corpus + "/" + file,
                        sha256 = hash,
                        expectedRule,
                        expectedRuleOutcome = outcome,
                        expectedSeverity,
                        actualValid = actual.IsValid,
                        actualComplete = actual.Complete,
                        matched,
                        issues = actual.Issues
                    });
                    Console.WriteLine($"{(matched ? "PASS" : "FAIL")} {folder}/{corpus}/{file}: rule={expectedRule} outcome={outcome} complete={actual.Complete}");
                    foreach (var issue in actual.Issues)
                        Console.WriteLine($"  {issue.Stage}: {issue.Severity}: {issue.Rule} {issue.Message}");
                }
            }
        }
        var report = Environment.GetEnvironmentVariable("EN16931_CANDIDATE_REPORT");
        if (!string.IsNullOrWhiteSpace(report))
            File.WriteAllText(report, JsonSerializer.Serialize(output, new JsonSerializerOptions { WriteIndented = true }));
        if (mismatches != 0)
            throw new InvalidDataException($"EN 16931 candidate mismatches: {mismatches}/{output.Count}");
    }
}
