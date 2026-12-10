// Checks shared fixture hashes and expected results across rule packages.

using System.Security.Cryptography;
using System.Text.Json;
using EInvoice.Validation;

namespace SmokeCases.Official;

internal static class SharedContractFixtures
{
    internal static void Run(string packageRoot, string standard, string version)
    {
        var shared = Path.GetFullPath("resources/validation-rules/tests/conformance");
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(shared, "manifest.json")));
        var registry = PortableRulePackage.Load(packageRoot);
        var validator = new Validator(new SaxonSchematron());
        var results = new List<object>();
        int failures = 0;
        foreach (var item in manifest.RootElement.GetProperty("cases").EnumerateArray())
        {
            if (item.GetProperty("standard").GetString() != standard || item.GetProperty("version").GetString() != version)
                continue;
            var path = item.GetProperty("path").GetString() ?? throw new InvalidDataException("Missing shared fixture path");
            if (Path.IsPathRooted(path) || path.Contains('\\') || path.Split('/').Any(p => p is "" or "." or ".."))
                throw new InvalidDataException("Unsafe shared fixture path");
            var bytes = File.ReadAllBytes(Path.Combine(shared, path));
            var sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            if (sha != item.GetProperty("sha256").GetString())
                throw new InvalidDataException("Shared fixture checksum mismatch");
            var expected = item.GetProperty("expectedValid").GetBoolean();
            var actual = registry.Validate(bytes, version, validator);
            var expectedDiagnostics = item.GetProperty("expectedDiagnostics").EnumerateArray().Select(d => new
            {
                Rule = d.GetProperty("rule").GetString(),
                Severity = d.GetProperty("severity").GetString(),
                Count = d.GetProperty("count").GetInt32()
            }).ToArray();
            var actualDiagnostics = actual.Issues.Where(i => i.Stage == "schematron" && i.Rule is not null)
             .GroupBy(i => (i.Rule, i.Severity)).Select(g => new { Rule = g.Key.Rule, Severity = g.Key.Severity, Count = g.Count() }).ToArray();
            var matched = actual.Complete && actual.IsValid == expected && expectedDiagnostics.Length == actualDiagnostics.Length &&
             expectedDiagnostics.All(e => actualDiagnostics.Any(a => a.Rule == e.Rule && a.Severity == e.Severity && a.Count == e.Count));
            if (!matched)
                failures++;
            results.Add(new
            {
                id = item.GetProperty("id").GetString(),
                path,
                sha256 = sha,
                matched,
                valid = actual.IsValid,
                complete = actual.Complete,
                issues = actual.Issues
            });
            Console.WriteLine($"{(matched ? "PASS" : "FAIL")} shared fixture {path}");
            foreach (var issue in actual.Issues)
                Console.WriteLine($"  {issue.Stage}: {issue.Severity}: {issue.Rule} {issue.Message}");
        }
        var output = Environment.GetEnvironmentVariable("SHARED_FIXTURE_REPORT");
        if (!string.IsNullOrWhiteSpace(output))
            File.WriteAllText(output, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
        var expectedCount = standard switch
        {
            "zugferd" => 5,
            "peppol" => 2,
            _ => throw new ArgumentException("Unsupported standard")
        };
        if (results.Count != expectedCount || failures != 0)
            throw new InvalidDataException($"Shared {standard} fixtures: {failures} mismatches in {results.Count}/{expectedCount} cases");
    }
}
