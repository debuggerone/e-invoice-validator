using EInvoice.Validation;
using System.Xml;
using System.Xml.Linq;
using System.Text.Json;

namespace SmokeCases.Official;
internal static class ZugferdCases
{
 internal static void Run(string packageRoot,string fixturesRoot)
 {
  var registry=PortableRulePackage.Load(packageRoot);
  var validator=new Validator(SaxonSchematron.ForVerifiedBatch());
  var fixtures = new FixtureValidationCache(registry, "2.5.2", validator);
  var schemaFirst = new SchemaFirstRuleProbe(packageRoot);
  using var basicProof=JsonDocument.Parse(File.ReadAllText(Path.Combine("docs","validation","inventories","zugferd-basic-business-xsd-exclusions.json")));
  using var verifiedPackage=JsonDocument.Parse(File.ReadAllText(Path.Combine(packageRoot,"manifest.json")));
  var proofDoc=basicProof.RootElement;
  var packageHashes=verifiedPackage.RootElement.GetProperty("artifacts").EnumerateObject().Select(a=>a.Value.GetProperty("sha256").GetString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
  var proofAvailable=packageHashes.Contains(proofDoc.GetProperty("schema_sha256").GetString()) && packageHashes.Contains(proofDoc.GetProperty("runtime_sha256").GetString());
  int tested=0,failed=0;
  var officialAvailable=fixturesRoot!="-";
  var officialResults=new List<object>();
  foreach(var path in (officialAvailable ? Directory.EnumerateFiles(fixturesRoot,"*.xml",SearchOption.AllDirectories).Order(StringComparer.Ordinal) : Enumerable.Empty<string>()))
  {
   var relative=Path.GetRelativePath(fixturesRoot,path);
   var category=relative.Split(Path.DirectorySeparatorChar)[0];
   if(category.Length<2 || category[1]!='.' || category[0]<'0' || category[0]>'4') continue;
   using var reader=XmlReader.Create(path,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=20_000_000});
   if(reader.MoveToContent()!=XmlNodeType.Element || reader.LocalName!="CrossIndustryInvoice" || reader.NamespaceURI!="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100") continue;
   var result=registry.Validate(File.ReadAllBytes(path),"2.5.2",validator);
   tested++;
   officialResults.Add(new { fixture=relative, actualValid=result.IsValid, actualComplete=result.Complete, issues=result.Issues.Select(i => new { i.Stage, i.Severity, i.Rule }) });
   if(!result.IsValid)
   {
    failed++;
    Console.WriteLine("FAIL "+relative);
    foreach(var issue in result.Issues) Console.WriteLine($"{issue.Stage}: {issue.Severity}: {issue.Rule}");
   }
   else Console.WriteLine("PASS "+relative);
  }
  Console.WriteLine(officialAvailable ? $"Official ZUGFeRD XML fixtures: {tested-failed}/{tested} passed" : "Official ZUGFeRD examples unavailable: original archive not provided");
  var officialReport=Environment.GetEnvironmentVariable("ZUGFERD_OFFICIAL_REPORT");
  if(!string.IsNullOrWhiteSpace(officialReport)) File.WriteAllText(officialReport,JsonSerializer.Serialize(new { available=officialAvailable, expectedCount=57, tested, failed, cases=officialResults },new JsonSerializerOptions{WriteIndented=true}));
  // Replay every committed profile corpus against its exact registered package.
  // These are candidate expectations; only exact rule-ID matches can support
  // future rule-level evidence, and schema failures are reported separately.
  int candidateFailures=0;
  var results=new List<object>();
  var corpusRoot=Path.GetFullPath("tests/Conformance/generated");
  var profileIds=new Dictionary<string,string> {
   ["zugferd-minimum"]="urn:factur-x.eu:1p0:minimum",
   ["zugferd-basic-wl"]="urn:factur-x.eu:1p0:basicwl",
   ["zugferd-basic"]="urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic",
   ["zugferd-comfort"]="urn:cen.eu:en16931:2017",
   ["zugferd-extended"]="urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"
  };
  foreach(var folder in new[]{"zugferd-minimum","zugferd-basic-wl","zugferd-basic","zugferd-comfort","zugferd-extended"})
  {
   var root=Path.Combine(corpusRoot,folder);
   using var manifest=JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"manifest.json")));
   var data=manifest.RootElement;
   if(data.GetProperty("version").GetString()!="2.5.2") throw new InvalidDataException("Unexpected candidate corpus version: "+folder);
   var cases=data.GetProperty("cases");
   if(cases.GetArrayLength()==0) throw new InvalidDataException("Empty candidate corpus: "+folder);
   foreach(var item in cases.EnumerateArray())
   {
    var file=item.GetProperty("path").GetString() ?? throw new InvalidDataException("Missing fixture path");
    if(Path.GetFileName(file)!=file || !file.EndsWith(".xml",StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Invalid fixture path");
    var expected=item.GetProperty("expectedValid").GetBoolean();
    var expectedRule=item.TryGetProperty("expectedRule",out var rule) && rule.ValueKind==JsonValueKind.String ? rule.GetString() : null;
    var expectedSeverity=item.TryGetProperty("expectedSeverity",out var severity) && severity.ValueKind==JsonValueKind.String ? severity.GetString() : null;
    var bytes=File.ReadAllBytes(Path.Combine(root,file));
    var hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
    if(item.GetProperty("xmlSha256").GetString()!=hash) throw new InvalidDataException("Candidate fixture hash mismatch: "+folder+"/"+file);
    var detected=ProfileDetection.Detect(bytes);
    var actual=fixtures.Validate(bytes, hash);
    var infrastructureFailed=actual.Issues.Any(i=>i.Stage is "profile" or "configuration" or "xml" or "validation");
    var matched=!infrastructureFailed && detected.Identity?.Syntax==InvoiceSyntax.CrossIndustryInvoice && detected.Identity.SpecificationId==profileIds[folder] && actual.IsValid==expected && (expectedRule is null || actual.Complete && actual.Issues.Any(i=>i.Stage=="schematron" && i.Rule==expectedRule && (expectedSeverity is null || i.Severity==expectedSeverity)));
    if(!matched) candidateFailures++;
    results.Add(new { profile=data.GetProperty("profile").GetString(), fixture=file, sha256=hash, expectedValid=expected, expectedRule, expectedSeverity, actualValid=actual.IsValid, actualComplete=actual.Complete, matched, issues=actual.Issues });
    Console.WriteLine($"{(matched ? "PASS" : "FAIL")} candidate {folder}/{file}: valid={actual.IsValid} complete={actual.Complete}");
    foreach(var issue in actual.Issues) Console.WriteLine($"  {issue.Stage}: {issue.Severity}: {issue.Rule} {issue.Message}");
   }
   foreach(var corpus in folder=="zugferd-minimum" ? new[]{"codelist-static","rule-structure","rule-supplemental"} : new[]{"rule-presence","rule-complex","codelist-static","rule-structure","rule-supplemental"})
   {
    var presenceRoot=Path.Combine(root,corpus);
    var presenceManifest=Path.Combine(presenceRoot,"manifest.json");
    using var presence=JsonDocument.Parse(File.ReadAllText(presenceManifest));
    if(presence.RootElement.GetProperty("profile").GetString()!=folder || (presence.RootElement.TryGetProperty("version",out var corpusVersion) && corpusVersion.GetString()!="2.5.2")) throw new InvalidDataException("Invalid presence corpus: "+folder);
    foreach(var item in presence.RootElement.GetProperty("cases").EnumerateArray())
    {
     var file=item.GetProperty("path").GetString() ?? throw new InvalidDataException("Missing presence fixture path");
     if(Path.GetFileName(file)!=file || !file.EndsWith(".xml",StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Invalid presence fixture path");
     var bytes=File.ReadAllBytes(Path.Combine(presenceRoot,file));
     var hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
     if(item.GetProperty("sha256").GetString()!=hash) throw new InvalidDataException("Presence fixture hash mismatch: "+folder+"/"+file);
     var expectedRule=item.GetProperty("expectedRule").GetString();
     var outcome=item.GetProperty("expectedRuleOutcome").GetString();
     if(string.IsNullOrWhiteSpace(expectedRule) || outcome is not ("success" or "error")) throw new InvalidDataException("Invalid presence expectation");
     var expectedSeverity=item.TryGetProperty("expectedSeverity",out var sev) && sev.ValueKind==JsonValueKind.String ? sev.GetString() : null;
     if(outcome=="error" && string.IsNullOrWhiteSpace(expectedSeverity)) throw new InvalidDataException("Missing presence severity");
     var sourceProof=folder=="zugferd-basic" && proofAvailable ? proofDoc.GetProperty("proofs").EnumerateArray().Where(p=>p.GetProperty("id").GetString()==expectedRule).ToArray() : [];
     if(sourceProof.Length==1)
     {
      results.Add(new {profile=folder,fixture=corpus+"/"+file,sha256=hash,expectedRule,expectedRuleOutcome=outcome,matched=(bool?)null,
       status="unreachable_by_schema",reason=sourceProof[0].GetProperty("reason").GetString(),schemaSha256=proofDoc.GetProperty("schema_sha256").GetString(),runtimeSha256=proofDoc.GetProperty("runtime_sha256").GetString()});
      Console.WriteLine($"UNREACHABLE {folder}/{corpus}/{file}: {expectedRule} pinned BASIC XSD proof; not a passed test");
      continue;
     }
     var detected=ProfileDetection.Detect(bytes);
     var actual=fixtures.Validate(bytes, hash);
     var correctProfile=detected.Identity?.Syntax==InvoiceSyntax.CrossIndustryInvoice && detected.Identity.SpecificationId==profileIds[folder];
     var executionFailed=!actual.Complete || actual.Issues.Any(i=>i.Stage is "profile" or "configuration" or "xml" or "validation");
     var found=actual.Issues.Any(i=>i.Stage=="schematron" && i.Rule==expectedRule);
     var matched=correctProfile && !executionFailed && (outcome=="success" ? !found : actual.Issues.Any(i=>i.Stage=="schematron" && i.Rule==expectedRule && i.Severity==expectedSeverity));
     if (outcome=="error" && !actual.Complete && item.TryGetProperty("expectedStage", out var stage) &&
         stage.GetString() is "xsd" or "rule-or-schema" or "profile")
     {
      var expectedStage = stage.GetString()=="profile" ? "profile" : "xsd";
      matched = (correctProfile || expectedStage=="profile") && schemaFirst.Matches(bytes, profileIds[folder],
          expectedRule!, expectedSeverity!, actual, expectedStage:expectedStage);
     }
     if(!matched && folder=="zugferd-extended" && correctProfile && expectedRule=="FX-SCH-A-000042" && outcome=="error" &&
        expectedSeverity is not null && item.TryGetProperty("expectedStage",out var runtimeStage) && runtimeStage.GetString()=="upstream-schematron-error" &&
        actual.Issues.Any(i=>i.Stage=="schematron" && i.Rule is null && i.Severity=="error"))
      matched=schemaFirst.Matches(bytes,profileIds[folder],expectedRule,expectedSeverity,actual,expectedStage:"schematron");
     if(!matched) candidateFailures++;
     results.Add(new { profile=folder, fixture=corpus+"/"+file, sha256=hash, expectedRule, expectedRuleOutcome=outcome, expectedSeverity, actualValid=actual.IsValid, actualComplete=actual.Complete, matched, issues=actual.Issues });
     Console.WriteLine($"{(matched ? "PASS" : "FAIL")} {folder}/{corpus}/{file}: rule={expectedRule} outcome={outcome} complete={actual.Complete}");
    }
   }
  }
  var reportPath=Environment.GetEnvironmentVariable("ZUGFERD_CANDIDATE_REPORT");
  if(!string.IsNullOrWhiteSpace(reportPath)) File.WriteAllText(reportPath,JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
  if((officialAvailable && tested!=57) || failed!=0 || candidateFailures!=0) throw new InvalidDataException($"ZUGFeRD conformance incomplete or failed: official={failed}/{tested}, candidate mismatches={candidateFailures}");
 }
}
