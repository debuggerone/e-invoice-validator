using System.Security.Cryptography;
using System.Text.Json;
using EInvoice.Validation;

namespace SmokeCases.Official;
internal static class ConformanceCorpusReplay
{
 internal static void Run(string packageRoot,string version,string corpusRoot)
 {
  var registry=PortableRulePackage.Load(packageRoot);
  var validator=new Validator(SaxonSchematron.ForVerifiedBatch());
  using var corpus=JsonDocument.Parse(File.ReadAllText(Path.Combine(corpusRoot,"manifest.json")));
  var cache=new Dictionary<string,(Result? Result,ProfileIdentity? Identity,string? ErrorType)>(StringComparer.Ordinal);
  var schemaFirst = new SchemaFirstRuleProbe(packageRoot);
  var results=new List<object>();int failures=0;
  foreach(var profile in corpus.RootElement.GetProperty("profiles").EnumerateArray())
  {
   var label=profile.GetProperty("profile").GetString();var identity=profile.GetProperty("document_identifier").GetString();var syntax=profile.GetProperty("syntax").GetString();
   cache.Clear();
   foreach(var rule in profile.GetProperty("rules").EnumerateArray())
   {
    var id=rule.GetProperty("id").GetString();var status=rule.GetProperty("status").GetString();
    if(status is "not_applicable_to_syntax" or "not_applicable_to_profile" or "unreachable_as_source_failure" or "unreachable_by_schema") { results.Add(new {profile=label,rule=id,status,matched=(bool?)null});continue; }
    bool positive=false,negative=false;
    var observed = new List<object>();
    foreach(var field in new[]{"positive","negative"}) foreach(var item in rule.GetProperty(field).EnumerateArray())
    {
     var relative=item.GetProperty("path").GetString() ?? throw new InvalidDataException("Missing corpus path");
     var parts=relative.Split('/');
     if(parts.Length!=2 || parts[0]!="xml" || Path.GetFileName(parts[1])!=parts[1] || !parts[1].EndsWith(".xml",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Unsafe corpus path");
     var expectedHash=item.GetProperty("sha256").GetString() ?? throw new InvalidDataException("Missing corpus hash");
     if(!cache.TryGetValue(expectedHash,out var record))
     {
      var bytes=File.ReadAllBytes(Path.Combine(corpusRoot,"xml",parts[1]));var hash=Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
      if(hash!=expectedHash)throw new InvalidDataException("Corpus hash mismatch: "+relative);
      var detected=ProfileDetection.Detect(bytes).Identity;
      try { record=(registry.Validate(bytes,version,validator),detected,null); }
      catch(Exception ex) when(ex is not (OutOfMemoryException or StackOverflowException)) { record=(null,detected,ex.GetType().FullName); }
      cache.Add(expectedHash,record);
     }
     var actual=record.Result;var detectedIdentity=record.Identity;
     if(actual is null)
     {
      observed.Add(new { field,sha256=expectedHash,Complete=false,IsValid=false,profile=detectedIdentity?.SpecificationId,errorType=record.ErrorType });
      continue;
     }
     observed.Add(new { field, sha256=expectedHash, actual.Complete, actual.IsValid,
         profile=detectedIdentity?.SpecificationId,
         diagnostics=actual.Issues.Take(6).Select(i => new { i.Stage, i.Rule, i.Severity, i.Line }).ToArray() });
     var expectedSyntax=syntax switch { "invoice"=>InvoiceSyntax.UblInvoice,"creditnote"=>InvoiceSyntax.UblCreditNote,"cii"=>InvoiceSyntax.CrossIndustryInvoice,_=>throw new InvalidDataException("Unknown corpus syntax") };
     if (field == "negative" && !actual.Complete && item.TryGetProperty("expected_stage", out var stage) &&
         stage.GetString() is "profile" or "xsd" or "rule-or-schema" && item.TryGetProperty("severity",out var expectedSeverity) &&
         expectedSeverity.GetString() is string directSeverity)
     {
      string expectedStage = stage.GetString()=="profile" ? "profile" : "xsd";
      if (expectedStage=="profile" || (detectedIdentity?.Syntax==expectedSyntax && detectedIdentity.SpecificationId==identity))
       try { negative |= schemaFirst.Matches(File.ReadAllBytes(Path.Combine(corpusRoot, "xml", parts[1])),
           identity!, id!, directSeverity, actual, expectedSyntax, expectedStage, detectedIdentity?.ProcessId); }
       catch(Exception ex) when(ex is not (OutOfMemoryException or StackOverflowException))
       { observed.Add(new {field,sha256=expectedHash,probeErrorType=ex.GetType().FullName}); }
      continue;
     }
     if (!actual.Complete || detectedIdentity is null || detectedIdentity.Syntax!=expectedSyntax || detectedIdentity.SpecificationId!=identity)continue;
     var findings=actual.Issues.Where(i=>i.Stage=="schematron" && i.Rule==id).ToArray();
     if(field=="positive" && actual.IsValid && findings.Length==0)positive=true;
     if(field=="negative")
     {
      var severity=item.TryGetProperty("severity",out var sev) && sev.ValueKind==JsonValueKind.String ? sev.GetString() : null;
      if(severity is not null && findings.Any(i=>i.Severity==severity))negative=true;
     }
    }
    var matched=positive && negative;if(!matched)failures++;
    results.Add(new {profile=label,rule=id,status,positiveWithoutDiagnostic=positive,negativeDiagnostic=negative,matched,observations=matched ? null : observed});
   }
  }
  var report=Environment.GetEnvironmentVariable("RULE_CORPUS_REPLAY_REPORT");
  if(!string.IsNullOrWhiteSpace(report)) File.WriteAllText(report,JsonSerializer.Serialize(new {results,limitations=new[]{"A positive case without the rule ID does not prove that the rule context fired.","Native outcomes do not replace independent reference comparison."}},new JsonSerializerOptions{WriteIndented=true}));
  if(failures!=0)throw new InvalidDataException($"Rule corpus replay has {failures} missing or mismatched pairs.");
 }
}
