// Checks fingerprinted Peppol fixtures against the rule package.

using System.Security.Cryptography;
using System.Text.Json;
using EInvoice.Validation;

namespace SmokeCases.Official;

internal static class PeppolPackageCases
{
    internal static void Run(string packageRoot)
    {
        var registry = PortableRulePackage.Load(packageRoot);
        var validator = new Validator(new SaxonSchematron());
        var root = Path.Combine("tests", "Conformance", "generated", "peppol-bis-billing");
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "manifest.json")));
        int count = 0, failed = 0;
        var results = new List<object>();
        foreach (var item in manifest.RootElement.GetProperty("cases").EnumerateArray())
        {
            var file = item.GetProperty("path").GetString() ?? throw new InvalidDataException("Missing fixture path");
            if (!file.StartsWith("positive-", StringComparison.Ordinal))
                continue;
            if (Path.GetFileName(file) != file)
                throw new InvalidDataException("Invalid fixture path");
            var bytes = File.ReadAllBytes(Path.Combine(root, file));
            var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            if (item.GetProperty("sha256").GetString() != hash)
                throw new InvalidDataException("Fixture hash mismatch: " + file);
            var actual = registry.Validate(bytes, "3.0.22", validator);
            count++;
            if (!actual.IsValid)
                failed++;
            results.Add(new
            {
                fixture = file,
                sha256 = hash,
                actualValid = actual.IsValid,
                actualComplete = actual.Complete,
                issues = actual.Issues
            });
            Console.WriteLine($"{(actual.IsValid ? "PASS" : "FAIL")} Peppol {file}");
            foreach (var issue in actual.Issues)
                Console.WriteLine($"  {issue.Stage}: {issue.Severity}: {issue.Rule} {issue.Message}");
        }
        var report = Environment.GetEnvironmentVariable("PEPPOL_PACKAGE_REPORT");
        if (!string.IsNullOrWhiteSpace(report))
            File.WriteAllText(report, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
        if (count != 3 || failed != 0)
            throw new InvalidDataException($"Peppol package registration failed: {failed}/{count}");
    }
}
