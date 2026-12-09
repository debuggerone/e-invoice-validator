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
  var validator = new Validator(new SaxonSchematron());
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
   if (cases.GetArrayLength() == 0) throw new InvalidDataException("Empty corpus: " + folder);
   foreach (var item in cases.EnumerateArray())
   {
    var file = item.GetProperty("path").GetString() ?? throw new InvalidDataException("Missing fixture path");
    if (Path.GetFileName(file) != file || !file.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
     throw new InvalidDataException("Invalid fixture path");
    var bytes = File.ReadAllBytes(Path.Combine(root, file));
    var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    if (item.GetProperty("xmlSha256").GetString() != hash) throw new InvalidDataException("Fixture hash mismatch: " + folder + "/" + file);
    var expected = item.GetProperty("expectedValid").GetBoolean();
    var expectedRule = item.TryGetProperty("expectedRule", out var rule) && rule.ValueKind == JsonValueKind.String ? rule.GetString() : null;
    var expectedSeverity = item.TryGetProperty("expectedSeverity", out var severity) && severity.ValueKind == JsonValueKind.String ? severity.GetString() : null;
    var identity = ProfileDetection.Detect(bytes).Identity;
    var result = registry.Validate(bytes, version, validator);
    var infrastructureFailed = result.Issues.Any(i => i.Stage is "profile" or "configuration" or "xml" or "validation" || i.Stage == "schematron" && i.Rule is null && i.Severity == "error");
    var matched = !infrastructureFailed && identity?.Syntax == syntax && identity.SpecificationId == profile && identity.ProcessId == process && result.IsValid == expected &&
      (expectedRule is null || result.Complete && result.Issues.Any(i => i.Stage == "schematron" && i.Rule == expectedRule && (expectedSeverity is null || i.Severity == expectedSeverity)));
    if (!matched) mismatches++;
    output.Add(new { profile = folder, fixture = file, sha256 = hash, expectedValid = expected, expectedRule, expectedSeverity,
     actualValid = result.IsValid, actualComplete = result.Complete, matched, issues = result.Issues });
    Console.WriteLine($"{(matched ? "PASS" : "FAIL")} {folder}/{file}: valid={result.IsValid} complete={result.Complete}");
    foreach (var issue in result.Issues) Console.WriteLine($"  {issue.Stage}: {issue.Severity}: {issue.Rule} {issue.Message}");
   }
  }
  var report = Environment.GetEnvironmentVariable("XRECHNUNG_CANDIDATE_REPORT");
  if (!string.IsNullOrWhiteSpace(report)) File.WriteAllText(report, JsonSerializer.Serialize(output, new JsonSerializerOptions { WriteIndented = true }));
  if (mismatches != 0) throw new InvalidDataException($"XRechnung candidate mismatches: {mismatches}/{output.Count}");
 }
}
