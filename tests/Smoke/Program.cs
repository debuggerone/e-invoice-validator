using EInvoice.Validation;
using System.Xml;
using System.Xml.Schema;
using System.Text;
static void Check(bool ok, string name) { if (!ok) throw new Exception("Failed: " + name); Console.WriteLine("Passed: " + name); }
var suiteFailures = new List<string>();
int TraceSuite(string name, Func<int> run) {
 Console.Error.WriteLine("START suite: " + name);
 Console.Error.Flush();
 try {
  int count=run();
  Console.Error.WriteLine($"END suite: {name}; count={count}");
  Console.Error.Flush();
  return count;
 } catch(Exception ex) {
  Console.Error.WriteLine($"FAILED suite: {name}: {ex}");
  Console.Error.Flush();
  suiteFailures.Add(name);
  return 0;
 }
}
AppDomain.CurrentDomain.UnhandledException += (_, e) => {
 Console.Error.WriteLine("Unhandled smoke test exception: " + e.ExceptionObject);
 Console.Error.Flush();
};
if(args.Length==7 && args[0]=="--hybrid-integration-from-icc") { SmokeCases.Hybrid.Integration.Run(args[1],args[2],args[3],args[4],args[5],args[6],true); return; }
if(args.Length==1 && args[0]=="--adversarial") { SmokeCases.Adversarial.Cases.Run(); return; }
if(args.Length==2 && args[0]=="--webhook-crash-child") { await WebhookCases.CrashChildAsync(args[1]); return; }
if(args.Length==2 && args[0]=="--webhook-restart-child") { await WebhookCases.RestartChildAsync(args[1]); return; }
if(args.Length==7 && args[0]=="--hybrid-integration") { SmokeCases.Hybrid.Integration.Run(args[1],args[2],args[3],args[4],args[5],args[6]); return; }
if(args.Length==4 && args[0]=="--shared-contract-fixtures") { SmokeCases.Official.SharedContractFixtures.Run(args[1],args[2],args[3]); return; }
if(args.Length==2 && args[0]=="--official-assets") { SmokeCases.Official.Cases.Run(args[1]); return; }
if(args.Length==3 && args[0]=="--zugferd") { SmokeCases.Official.ZugferdCases.Run(args[1],args[2]); return; }
if(args.Length==2 && args[0]=="--xrechnung-candidates") { SmokeCases.Official.XrechnungCandidates.Run(args[1]); return; }
if(args.Length==2 && args[0]=="--en16931-candidates") { SmokeCases.Official.En16931Candidates.Run(args[1]); return; }
if(args.Length==3 && args[0]=="--peppol-code-parity") { SmokeCases.Official.PeppolCodeListParity.Run(args[1],args[2]); return; }
if(args.Length==2 && args[0]=="--peppol-package") { SmokeCases.Official.PeppolPackageCases.Run(args[1]); return; }
if(args.Length==4 && args[0]=="--replay-rule-corpus") { SmokeCases.Official.ConformanceCorpusReplay.Run(args[1],args[2],args[3]); return; }
if(args.Length==5 && args[0]=="--discover-rule-witnesses") { SmokeCases.Official.RuleWitnessDiscovery.Run(args[1],args[2],args[3],args[4]); return; }
if(args.Length==4 && args[0]=="--compare-xrechnung-batch") { SmokeCases.Official.XrechnungBatch.Run(args[1],args[2],args[3]); return; }
// Machine-readable native result for independent reference comparisons (#4).
if(args.Length==3 && args[0]=="--compare-xrechnung") {
 var registry=PortableRulePackage.Load(args[1]);
 var result=registry.Validate(File.ReadAllBytes(args[2]),"2026-08-31",new Validator(new SaxonSchematron()));
 Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new {
  valid=result.IsValid, complete=result.Complete,
  issues=result.Issues.Select(i=>new { stage=i.Stage, severity=i.Severity, rule=i.Rule })
 }));
 return;
}
SmokeCases.Amounts.ArithmeticProperties.Run();
await SmokeCases.Batch.Cases.Run();
if (OperatingSystem.IsLinux()) {
 var worker=new IsolatedValidator(new ValidationWorkerOptions("/bin/sh", ["-c", "exec /bin/sleep 10"],
  TimeSpan.FromMilliseconds(500), 128_000_000, 64_000_000, MaxConcurrency: 1, MaxQueued: 0));
 var pending=worker.ValidateAsync([], ".", "v1");
 var overflow=await worker.ValidateAsync([], ".", "v1");
 Check(!overflow.Complete && overflow.Issues.Any(i=>i.Message.Contains("queue is full")),"Worker queue is bounded");
 var timed=await pending;
 Check(!timed.Complete && timed.Issues.Any(i=>i.Message.Contains("time limit")),"Worker deadline terminates a stuck process");
 using var cancelled=new CancellationTokenSource();
 cancelled.Cancel();
 bool propagated=false;
 try { await worker.ValidateAsync([], ".", "v1",cancelled.Token); } catch(OperationCanceledException) { propagated=true; }
 Check(propagated,"Worker cancellation propagates");
 var unavailableSandbox=new IsolatedValidator(new ValidationWorkerOptions("/bin/sh", ["-c", "exit 0"],
  TimeSpan.FromSeconds(2),128_000_000,64_000_000,
  LinuxBubblewrap:"/nonexistent/einvoice-bwrap",LinuxWorkerRoot:"/usr"));
 var unavailableResult=await unavailableSandbox.ValidateAsync([], ".", "v1");
 Check(!unavailableResult.Complete && !unavailableResult.IsValid,"Missing sandbox fails closed");
 var fakeCgroup=Path.GetFullPath(Path.Combine("var","smoke-cgroup-"+Guid.NewGuid().ToString("N")));
 Directory.CreateDirectory(fakeCgroup);
 try {
  var joined=new IsolatedValidator(new ValidationWorkerOptions("/bin/sh", ["-c",
   "test \"$(/usr/bin/cat \"$1\"/einvoice-*/cgroup.procs)\" = \"$$\" || exit 1; /usr/bin/cat >/dev/null; printf '%s' '{\"Result\":{\"Issues\":[],\"Complete\":true},\"Error\":null}'", "worker",fakeCgroup],
   TimeSpan.FromSeconds(5),128_000_000,64_000_000,LinuxCgroupRoot:fakeCgroup));
  var joinedResult=await joined.ValidateAsync([], ".", "v1");
  Check(joinedResult.Complete && joinedResult.IsValid,"Worker starts only after launcher joins configured cgroup");
 } finally { Directory.Delete(fakeCgroup,true); }
 var bwrap=Environment.GetEnvironmentVariable("EINVOICE_TEST_BWRAP");
 if (!string.IsNullOrEmpty(bwrap)) {
  using var readlink=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/bin/readlink") {
   ArgumentList={"/proc/self/ns/net"},RedirectStandardOutput=true,UseShellExecute=false
  })!;
  var hostNet=readlink.StandardOutput.ReadToEnd().Trim();
  readlink.WaitForExit();
  Environment.SetEnvironmentVariable("EINVOICE_WORKER_TEST_SECRET","secret");
  try {
   var sandbox=new IsolatedValidator(new ValidationWorkerOptions("/bin/sh", ["-c",
    "test -z \"$EINVOICE_WORKER_TEST_SECRET\" && test ! -e /etc/passwd && test \"$(/usr/bin/readlink /proc/self/ns/net)\" != \"$1\" && /usr/bin/cat >/dev/null && printf '%s' '{\"Result\":{\"Issues\":[],\"Complete\":true},\"Error\":null}'", "sandbox",hostNet],
    TimeSpan.FromSeconds(10),128_000_000,64_000_000,LinuxBubblewrap:bwrap,LinuxWorkerRoot:"/usr"));
   var sandboxResult=await sandbox.ValidateAsync([], ".", "v1");
   Check(sandboxResult.Complete && sandboxResult.IsValid,"Bubblewrap separates network namespace, environment and host files");
  } finally { Environment.SetEnvironmentVariable("EINVOICE_WORKER_TEST_SECRET",null); }
 } else Console.WriteLine("SKIP bubblewrap integration: EINVOICE_TEST_BWRAP is not set");
}
if(args.Length==1 && args[0]=="--sandbox-only") return;
PersistenceCases.RunAsync().GetAwaiter().GetResult();
WebhookCases.Run();
var validator = new Validator(new SaxonSchematron());
Check(!validator.Validate([],new XmlSchemaSet(),[]).IsValid,"Missing rules");
var schemas = new XmlSchemaSet { XmlResolver = null };
using(var reader = XmlReader.Create(new StringReader("""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="invoice" type="xs:decimal"/></xs:schema>"""))) schemas.Add(null,reader);
schemas.Compile();
var folder = Directory.CreateTempSubdirectory("invoice-test-");
try {
 var sheet = Path.Combine(folder.FullName,"rules.xsl");
 File.WriteAllText(sheet,"""
<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl" xmlns:xs="http://www.w3.org/2001/XMLSchema">
<xsl:param name="globalAmount" as="xs:decimal" select="xs:decimal(/invoice)"/>
<xsl:template match="/"><svrl:schematron-output>
<xsl:if test="$globalAmount le 0"><svrl:failed-assert id="TEST-001" flag="fatal"><svrl:text>Positive amount required</svrl:text></svrl:failed-assert></xsl:if>
<xsl:if test="xs:decimal(invoice) gt 100"><svrl:failed-assert id="TEST-002" flag="warning"><svrl:text>Large amount</svrl:text></svrl:failed-assert></xsl:if>
</svrl:schematron-output></xsl:template></xsl:stylesheet>
""");
 Result Run(string xml) => validator.Validate(Encoding.UTF8.GetBytes(xml),schemas,[sheet]);
 if (args.Length == 1 && args[0] == "--benchmark") {
  const int count = 100;
  var payload = Encoding.UTF8.GetBytes("<invoice>10</invoice>");
  void ValidateOne() {
   if (!validator.Validate(payload,schemas,[sheet]).IsValid) throw new Exception("Benchmark validation failed");
  }
  for (int i=0;i<5;i++) ValidateOne();
  foreach (int workers in new[] { 1, 4 }) {
   GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
   long allocated = GC.GetTotalAllocatedBytes(true);
   using var process = System.Diagnostics.Process.GetCurrentProcess();
   var elapsed = System.Diagnostics.Stopwatch.StartNew();
   if (workers == 1) { for (int i=0;i<count;i++) ValidateOne(); }
   else Parallel.For(0,count,new ParallelOptions { MaxDegreeOfParallelism=workers },_=>ValidateOne());
   elapsed.Stop();
   long bytes = GC.GetTotalAllocatedBytes(true)-allocated;
   process.Refresh();
   Console.WriteLine(System.FormattableString.Invariant($"workers={workers}; invoices={count}; elapsed_ms={elapsed.Elapsed.TotalMilliseconds:F2}; throughput_per_second={count/elapsed.Elapsed.TotalSeconds:F2}; amortized_ms_per_invoice={elapsed.Elapsed.TotalMilliseconds/count:F2}; managed_allocated_bytes_per_invoice={(double)bytes/count:F0}; process_peak_working_set_bytes={process.PeakWorkingSet64}"));
  }
  return;
 }
 Check(Run("<invoice>10</invoice>").IsValid,"Valid document");
 var fatal=Run("<invoice>0</invoice>");
 Check(!fatal.IsValid && fatal.Complete && fatal.Issues.Any(i=>i.Rule=="TEST-001"),"Fatal assertion");
 var warning=Run("<invoice>101</invoice>");
 Check(warning.IsValid && warning.Issues.Any(i=>i.Rule=="TEST-002" && i.Severity=="warning"),"Warning");
 Check(!Run("<invoice>abc</invoice>").IsValid,"Invalid datatype");
 Check(!Run("<invoice>").IsValid,"Malformed XML");
 Check(!Run("<!DOCTYPE invoice [<!ENTITY x '10'>]><invoice>&x;</invoice>").IsValid,"DTD rejected");

 // Untrusted instance schema hints must not override the selected local bundle.
 var schemaHint = Run("<invoice xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xsi:noNamespaceSchemaLocation='file:///nonexistent-schema.xsd'>10</invoice>");
 Check(schemaHint.IsValid,"Schema hint must not load external schema");
 var unknownRoot = Run("<unknown xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xsi:noNamespaceSchemaLocation='file:///nonexistent-schema.xsd'>10</unknown>");
 Check(!unknownRoot.IsValid && !unknownRoot.Complete && unknownRoot.Issues.Any(i=>i.Stage=="xsd") && !unknownRoot.Issues.Any(i=>i.Stage=="schematron"),"Untrusted schema hint cannot authorize unknown root");

 // Deterministic amount mutations around the synthetic rule boundaries (#5).
 foreach (var mutation in new (string Amount, bool Valid, string? Rule, string? Severity)[] {
  ("-0.01", false, "TEST-001", "error"),
  ("0.00", false, "TEST-001", "error"),
  ("0.01", true, null, null),
  ("99.99", true, null, null),
  ("100.00", true, null, null),
  ("100.01", true, "TEST-002", "warning")
 }) {
  var actual = Run("<invoice>" + mutation.Amount + "</invoice>");
  var assertions = actual.Issues.Where(i => i.Stage == "schematron").ToArray();
  Check(actual.Complete && actual.IsValid == mutation.Valid &&
   (mutation.Rule is null ? assertions.Length == 0 :
    assertions.Length == 1 && assertions[0].Rule == mutation.Rule && assertions[0].Severity == mutation.Severity),
   "Amount mutation: " + mutation.Amount);
 }

 // Independent lexical, structural, security and business-rule cases.
 (string Name,string Xml,bool Valid,string? Rule)[] cases = [
 .. SmokeCases.Amounts.Cases.All,
 .. SmokeCases.Datatypes.Cases.All,
 .. SmokeCases.XmlStructure.Cases.All,
 .. SmokeCases.Security.Cases.All,
 .. SmokeCases.Encoding.Cases.All
 ];
 foreach(var item in cases) {
  var actual=Run(item.Xml);
  Check(actual.IsValid==item.Valid && (item.Rule==null || actual.Issues.Any(i=>i.Rule==item.Rule)),item.Name);
 }
 if (cases.Length != 65) throw new Exception("Expected exactly 65 validation cases");
 var nested = Run("<invoice>" + string.Concat(Enumerable.Repeat("<a>",130)) + string.Concat(Enumerable.Repeat("</a>",130)) + "</invoice>");
 Check(!nested.Complete && nested.Issues.Any(i=>i.Stage=="xml" && i.Message=="XML nesting exceeds depth limit"),"XML nesting limit");
 var oversized=validator.Validate(new byte[40_000_001],schemas,[sheet]);
 Check(!oversized.Complete && oversized.Issues.Any(i=>i.Stage=="xml" && i.Message=="XML input exceeds byte limit"),"XML input byte limit");
 // Ensure concurrent validations cannot leak diagnostics between invoices.
 var parallelFailures = new System.Collections.Concurrent.ConcurrentQueue<int>();
 Parallel.For(0,64,new ParallelOptions { MaxDegreeOfParallelism=4 },i => {
  bool valid = i % 2 == 0;
  var result = Run(valid ? "<invoice>10</invoice>" : "<invoice>0</invoice>");
  if (!result.Complete || result.IsValid != valid ||
      result.Issues.Any(issue => issue.Rule == "TEST-001") == valid)
   parallelFailures.Enqueue(i);
 });
 Check(parallelFailures.IsEmpty,"Parallel diagnostic isolation");
 // Exercise actual byte encodings and ensure malformed input never reaches Schematron.
 foreach (var encoding in new Encoding[] { new UTF8Encoding(true), Encoding.Unicode, Encoding.BigEndianUnicode }) {
  var document = $"<?xml version='1.0' encoding='{encoding.WebName}'?><invoice>10</invoice>";
  var bytes = encoding.GetPreamble().Concat(encoding.GetBytes(document)).ToArray();
  Check(validator.Validate(bytes,schemas,[sheet]).IsValid,"Byte encoding " + encoding.WebName);
 }
 var invalidUtf8 = Encoding.UTF8.GetBytes("<invoice>").Concat(new byte[] { 0xC3, 0x28 }).Concat(Encoding.UTF8.GetBytes("</invoice>")).ToArray();
 var malformedBytes = validator.Validate(invalidUtf8,schemas,[sheet]);
 Check(!malformedBytes.IsValid && !malformedBytes.Complete && malformedBytes.Issues.Any(i=>i.Stage=="xml"),"Malformed UTF-8 rejected");
 var forbiddenDtd = Run("<!DOCTYPE invoice [<!ENTITY x SYSTEM 'file:///nonexistent'>]><invoice>&x;</invoice>");
 Check(!forbiddenDtd.Complete && forbiddenDtd.Issues.Any(i=>i.Stage=="xml") && !forbiddenDtd.Issues.Any(i=>i.Stage=="schematron"),"External entity fails closed");
 // Issue #6: external resource declarations must fail before any Schematron evaluation.
 foreach(var (label,xml) in new (string,string)[] {
  ("external parameter entity","<!DOCTYPE invoice [<!ENTITY % ext SYSTEM 'file:///nonexistent'>%ext;]><invoice>10</invoice>"),
  ("network external DTD","<!DOCTYPE invoice SYSTEM 'https://example.invalid/invoice.dtd'><invoice>10</invoice>"),
  ("nested internal entities","<!DOCTYPE invoice [<!ENTITY a '10'><!ENTITY b '&a;&a;'>]><invoice>&b;</invoice>")
 }) {
  var blocked=Run(xml);
  Check(!blocked.IsValid && !blocked.Complete && blocked.Issues.Any(i=>i.Stage=="xml") && !blocked.Issues.Any(i=>i.Stage=="schematron"),"Fail closed: "+label);
 }
 var additional = TraceSuite("Dates.Cases",()=>SmokeCases.Dates.Cases.Run(Check,folder.FullName)) + TraceSuite("Currencies.Cases",()=>SmokeCases.Currencies.Cases.Run(Check,folder.FullName)) + TraceSuite("Rounding.Cases",()=>SmokeCases.Rounding.Cases.Run(Check,folder.FullName)) + TraceSuite("Tax.Cases",()=>SmokeCases.Tax.Cases.Run(Check,folder.FullName));
 Console.Error.WriteLine($"Additional cases: expected minimum=141, actual={additional}");
 Console.Error.Flush();
 if(additional < 141) { Console.Error.WriteLine($"Expected at least 141 additional cases, got {additional}"); suiteFailures.Add("Additional case count"); }
 var diagnostics=TraceSuite("Diagnostics.Cases",()=>SmokeCases.Diagnostics.Cases.Run(Check));
 var profiles=TraceSuite("Profiles.Cases",()=>SmokeCases.Profiles.Cases.Run(Check));
 var registry=TraceSuite("Profiles.RegistryCases",()=>SmokeCases.Profiles.RegistryCases.Run(Check));
 var portable=TraceSuite("Profiles.PortableCases",()=>SmokeCases.Profiles.PortableCases.Run(Check));
 var assets=TraceSuite("Profiles.AssetCases",()=>SmokeCases.Profiles.AssetCases.Run(Check,folder.FullName));
 var schemaCases=TraceSuite("Profiles.SchemaCases",()=>SmokeCases.Profiles.SchemaCases.Run(Check,folder.FullName));
 var documents=TraceSuite("Documents.Cases",()=>SmokeCases.Documents.Cases.Run(Check));
 var peppol=TraceSuite("Peppol.Cases",()=>SmokeCases.Peppol.Cases.Run(Check));
 Console.WriteLine($"Executed {cases.Length+26+additional+diagnostics+profiles+registry+portable+assets+schemaCases+documents+peppol} validation cases.");
 if(suiteFailures.Count != 0) throw new Exception("Smoke suites failed: " + string.Join(", ", suiteFailures));
} finally { folder.Delete(true); }
