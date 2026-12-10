// Validates fingerprinted XRechnung candidate fixtures against the rule package.

using System.Security.Cryptography;
using System.Text.Json;
using EInvoice.Validation;

namespace SmokeCases.Official;

/// <summary>Replays synthetic, explicitly unverified candidates against pinned KoSIT assets.</summary>
internal static class XrechnungCandidates
{
    internal static void Run(string packageRoot)
    {
        const string version = "2026-08-31";
        const string profile = "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0";
        const string process = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0";
        var registry = PortableRulePackage.Load(packageRoot);
        var validator = new Validator(SaxonSchematron.ForVerifiedBatch());
        var fixtures = new FixtureValidationCache(registry, version, validator);
        var earlyStageProbe = new SchemaFirstRuleProbe(packageRoot);
        var reachability = CiiReachability.ForPackage(packageRoot, "xrechnung");
        var output = new List<object>();
        int mismatches = 0;
        foreach (var (folder, syntax) in new[] {
   ("xrechnung-ubl-invoice", InvoiceSyntax.UblInvoice),
   ("xrechnung-ubl-creditnote", InvoiceSyntax.UblCreditNote),
   ("xrechnung-cii", InvoiceSyntax.CrossIndustryInvoice)
  })
        {
            var root = Path.Combine("tests", "Conformance", "generated", folder);
            using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "manifest.json")));
            var cases = manifest.RootElement.GetProperty("cases");
            if (cases.GetArrayLength() == 0)
                throw new InvalidDataException("Empty corpus: " + folder);
            foreach (var item in cases.EnumerateArray())
            {
                var file = item.GetProperty("path").GetString() ?? throw new InvalidDataException("Missing fixture path");
                if (Path.GetFileName(file) != file || !file.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Invalid fixture path");
                var bytes = File.ReadAllBytes(Path.Combine(root, file));
                var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                if (item.GetProperty("xmlSha256").GetString() != hash)
                    throw new InvalidDataException("Fixture hash mismatch: " + folder + "/" + file);
                var expected = item.GetProperty("expectedValid").GetBoolean();
                var expectedRule = item.TryGetProperty("expectedRule", out var rule) && rule.ValueKind == JsonValueKind.String ? rule.GetString() : null;
                var expectedSeverity = item.TryGetProperty("expectedSeverity", out var severity) && severity.ValueKind == JsonValueKind.String ? severity.GetString() : null;
                var identity = ProfileDetection.Detect(bytes).Identity;
                var result = fixtures.Validate(bytes, hash);
                var infrastructureFailed = result.Issues.Any(i => i.Stage is "profile" or "configuration" or "xml" or "validation" || i.Stage == "schematron" && i.Rule is null && i.Severity == "error");
                var matched = !infrastructureFailed && identity?.Syntax == syntax && identity.SpecificationId == profile && identity.ProcessId == process && result.IsValid == expected &&
                  (expectedRule is null || result.Complete && result.Issues.Any(i => i.Stage == "schematron" && i.Rule == expectedRule && (expectedSeverity is null || i.Severity == expectedSeverity)));
                if (!matched)
                    mismatches++;
                output.Add(new
                {
                    profile = folder,
                    fixture = file,
                    sha256 = hash,
                    expectedValid = expected,
                    expectedRule,
                    expectedSeverity,
                    actualValid = result.IsValid,
                    actualComplete = result.Complete,
                    matched,
                    issues = result.Issues
                });
                Console.WriteLine($"{(matched ? "PASS" : "FAIL")} {folder}/{file}: valid={result.IsValid} complete={result.Complete}");
                foreach (var issue in result.Issues)
                    Console.WriteLine($"  {issue.Stage}: {issue.Severity}: {issue.Rule} {issue.Message}");
            }
            foreach (var corpus in folder.EndsWith("-cii", StringComparison.Ordinal) ? new[] { "rule-direct", "rule-complex", "rule-kosit", "codelist-static" } : new[] { "rule-direct", "rule-complex", "rule-kosit" })
            {
                var directRoot = Path.Combine(root, corpus);
                using var direct = JsonDocument.Parse(File.ReadAllText(Path.Combine(directRoot, "manifest.json")));
                if (direct.RootElement.GetProperty("profile").GetString() != folder)
                    throw new InvalidDataException("Wrong direct corpus profile: " + folder);
                foreach (var item in direct.RootElement.GetProperty("cases").EnumerateArray())
                {
                    var file = item.GetProperty("path").GetString() ?? throw new InvalidDataException("Missing direct fixture path");
                    if (Path.GetFileName(file) != file || !file.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Invalid direct fixture path");
                    var bytes = File.ReadAllBytes(Path.Combine(directRoot, file));
                    var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                    if (item.GetProperty("sha256").GetString() != hash)
                        throw new InvalidDataException("Direct fixture hash mismatch: " + folder + "/" + file);
                    var expectedRule = item.GetProperty("expectedRule").GetString();
                    var outcome = item.GetProperty("expectedRuleOutcome").GetString();
                    if (string.IsNullOrWhiteSpace(expectedRule) || outcome is not ("success" or "error"))
                        throw new InvalidDataException("Invalid direct expectation");
                    var severity = item.TryGetProperty("expectedSeverity", out var sev) && sev.ValueKind == JsonValueKind.String ? sev.GetString() : null;
                    if (outcome == "error" && string.IsNullOrWhiteSpace(severity))
                        throw new InvalidDataException("Missing direct severity");
                    var expectedProfile = item.TryGetProperty("expectedSpecificationId", out var spec) && spec.ValueKind == JsonValueKind.String ? spec.GetString() : profile;
                    if (syntax == InvoiceSyntax.CrossIndustryInvoice && outcome == "error" && expectedRule is not null && reachability.TryGetValue(expectedRule, out var sourceProof))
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
                    var identity = ProfileDetection.Detect(bytes).Identity;
                    var actual = fixtures.Validate(bytes, hash);
                    var failed = !actual.Complete || actual.Issues.Any(i => i.Stage is "profile" or "configuration" or "xml" or "validation" || i.Stage == "schematron" && i.Rule is null && i.Severity == "error");
                    var found = actual.Issues.Any(i => i.Stage == "schematron" && i.Rule == expectedRule);
                    var matched = !failed && identity?.Syntax == syntax && identity.SpecificationId == expectedProfile && (outcome == "success" ? !found : actual.Issues.Any(i => i.Stage == "schematron" && i.Rule == expectedRule && i.Severity == severity));
                    if (outcome == "error" && item.TryGetProperty("expectedStage", out var earlyStage) && earlyStage.GetString() == "profile" && expectedProfile is not null && severity is not null)
                        matched = earlyStageProbe.Matches(bytes, expectedProfile, expectedRule!, severity, actual, syntax, "profile", identity?.ProcessId);
                    else if (outcome == "error" && item.TryGetProperty("expectedStage", out var schemaStage) && schemaStage.GetString() is "xsd" or "rule-or-schema" && !actual.Complete && expectedProfile is not null && severity is not null && identity?.Syntax == syntax && identity.SpecificationId == expectedProfile)
                        matched = earlyStageProbe.Matches(bytes, expectedProfile, expectedRule!, severity, actual, syntax, "xsd", identity.ProcessId);
                    if (!matched)
                        mismatches++;
                    output.Add(new
                    {
                        profile = folder,
                        fixture = corpus + "/" + file,
                        sha256 = hash,
                        expectedRule,
                        expectedRuleOutcome = outcome,
                        expectedSeverity = severity,
                        actualValid = actual.IsValid,
                        actualComplete = actual.Complete,
                        matched,
                        issues = actual.Issues
                    });
                    Console.WriteLine($"{(matched ? "PASS" : "FAIL")} {folder}/{corpus}/{file}: rule={expectedRule} outcome={outcome} complete={actual.Complete}");
                }
            }
        }
        var report = Environment.GetEnvironmentVariable("XRECHNUNG_CANDIDATE_REPORT");
        if (!string.IsNullOrWhiteSpace(report))
            File.WriteAllText(report, JsonSerializer.Serialize(output, new JsonSerializerOptions { WriteIndented = true }));
        if (mismatches != 0)
            throw new InvalidDataException($"XRechnung candidate mismatches: {mismatches}/{output.Count}");
    }
}
