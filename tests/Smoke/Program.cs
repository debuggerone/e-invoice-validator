// Runs smoke checks and worker isolation probes for validation and integration.

using EInvoice.Validation;
using EInvoice.SDK.Invoices;
using System.Xml;
using System.Xml.Schema;
using System.Xml.Linq;
using System.Text;
if (args is ["--managed-roundtrip", var iccFile, var invoiceFile, var outputPdf]) { SmokeCases.Hybrid.ManagedRoundTrip.Run(iccFile, invoiceFile, outputPdf); return; }
if (args.Length == 6 && args[0] == "--managed-verify") { SmokeCases.Hybrid.ManagedRoundTrip.Verify(args[1], args[2], args[3], args[4], args[5]); return; }
static void Check(bool ok, string name) { if (!ok) throw new Exception("Failed: " + name); Console.WriteLine("Passed: " + name); }
var suiteFailures = new List<string>();
int TraceSuite(string name, Func<int> run)
{
    Console.Error.WriteLine("START suite: " + name);
    Console.Error.Flush();
    try
    {
        int count = run();
        Console.Error.WriteLine($"END suite: {name}; count={count}");
        Console.Error.Flush();
        return count;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"FAILED suite: {name}: {ex}");
        Console.Error.Flush();
        suiteFailures.Add(name);
        return 0;
    }
}
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    Console.Error.WriteLine("Unhandled smoke test exception: " + e.ExceptionObject);
    Console.Error.Flush();
};
if (args.Length == 3 && args[0] == "--export-erp-json")
{
    var source = EInvoice.SDK.Invoices.InvoiceXml.Read(File.ReadAllBytes(args[1]));
    if (!source.Succeeded || source.Document is null || source.UnsupportedPaths.Count != 0)
        throw new InvalidDataException("The test invoice is not fully represented by the invoice model.");
    var input = new EInvoice.SDK.Invoices.InvoiceJsonInput("1", source.Document);
    _ = EInvoice.SDK.Invoices.InvoiceJson.PrepareXml(input);
    File.WriteAllBytes(args[2], EInvoice.SDK.Invoices.InvoiceJson.Write(input));
    return;
}
if (args.Length >= 2 && args[0] == "--windows-worker-test")
{
    if (args[1] == "sleep")
    {
        if (args.Length >= 3)
        {
            using var current = System.Diagnostics.Process.GetCurrentProcess();
            File.WriteAllText(args[2], System.Text.Json.JsonSerializer.Serialize(new { pid = current.Id, start = current.StartTime.ToUniversalTime().Ticks }));
        }
        await Task.Delay(TimeSpan.FromSeconds(30));
        return;
    }
    var configuredScratch = Environment.GetEnvironmentVariable("EINVOICE_WORKER_SCRATCH");
    if (configuredScratch is not null)
    {
        if (!Path.IsPathFullyQualified(configuredScratch) || !Directory.Exists(configuredScratch))
            throw new Exception("APPCONTAINER_TEST_SCRATCH_INVALID");
        Environment.SetEnvironmentVariable("TMP", configuredScratch);
        Environment.SetEnvironmentVariable("TEMP", configuredScratch);
    }
    Console.OpenStandardInput().CopyTo(Stream.Null);
    if (args[1] == "cpu")
    {
        File.WriteAllText(args[2], "started");
        while (true)
        {
            System.Threading.Thread.SpinWait(100_000);
        }
    }
    if (args[1] == "appcontainer")
    {
        if (!AppContainerTestIdentity.IsAppContainer())
            throw new Exception("Worker token is not an AppContainer");
        if (Environment.GetEnvironmentVariable("EINVOICE_PREWARM_RULES") != "true")
            throw new Exception("AppContainer lost worker prewarming setting");
        if (Environment.GetEnvironmentVariable("EINVOICE_APPCONTAINER_TEST_SECRET") is not null)
            throw new Exception("AppContainer inherited a host secret");
        bool denied = false;
        try
        {
            _ = File.ReadAllText(args[2]);
        }
        catch (UnauthorizedAccessException) { denied = true; }
        if (!denied)
            throw new Exception("AppContainer read a host-only canary");
        bool networkDenied = false;
        try
        {
            using var socket = new System.Net.Sockets.TcpClient();
            socket.Connect("127.0.0.1", int.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (System.Net.Sockets.SocketException) { networkDenied = true; }
        if (!networkDenied)
            throw new Exception("AppContainer reached the host network canary");
    }
    if (args[1] == "appcontainer-temp")
    {
        if (!AppContainerTestIdentity.IsAppContainer())
            throw new Exception("Worker token is not an AppContainer");
        var expected = Environment.GetEnvironmentVariable("EINVOICE_WORKER_SCRATCH") ?? throw new Exception("APPCONTAINER_TEST_SCRATCH_MISSING");
        if (!string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())),
         Path.TrimEndingDirectorySeparator(Path.GetFullPath(expected)), StringComparison.OrdinalIgnoreCase))
            throw new Exception("APPCONTAINER_TEST_TEMP_REDIRECTED");
        var marker = Path.Combine(Path.GetTempPath(), "einvoice-previous-job-marker");
        if (File.Exists(marker))
            throw new Exception("Prior job temporary data was visible");
        File.WriteAllText(marker, "synthetic temporary data");
    }
    if (args[1] == "appcontainer-cross")
    {
        if (!AppContainerTestIdentity.IsAppContainer())
            throw new Exception("Worker token is not an AppContainer");
        bool denied = false;
        try
        {
            _ = File.ReadAllText(args[2]);
        }
        catch (UnauthorizedAccessException) { denied = true; }
        if (!denied)
            throw new Exception("Another AppContainer job's scratch was readable");
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "private-marker"), "synthetic data");
        await Task.Delay(1000);
    }
    if (args[1] == "memory")
    {
        File.WriteAllText(args[2], "started");
        var allocations = new List<IntPtr>();
        try
        {
            // The Job Object limits committed memory, not resident pages. Avoid
            // faulting every page in: the separate working-set monitor would race
            // the commit-limit test and kill the worker before it can report OOM.
            for (var i = 0; i < 256; i++)
            {
                var allocation = System.Runtime.InteropServices.Marshal.AllocHGlobal(4 * 1024 * 1024);
                allocations.Add(allocation);
            }
            throw new Exception("Job memory limit did not prevent allocation");
        }
        catch (OutOfMemoryException)
        {
            if (allocations.Count < 4)
                throw;
        }
        finally { foreach (var allocation in allocations) System.Runtime.InteropServices.Marshal.FreeHGlobal(allocation); }
    }
    if (args[1] == "processes")
    {
        var children = new List<System.Diagnostics.Process>();
        bool limited = false;
        try
        {
            for (var i = 0; i < 8; i++)
            {
                var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
                start.ArgumentList.Add(System.Reflection.Assembly.GetExecutingAssembly().Location);
                start.ArgumentList.Add("--windows-worker-test");
                start.ArgumentList.Add("sleep");
                children.Add(System.Diagnostics.Process.Start(start) ?? throw new Exception("Child did not start"));
            }
        }
        catch (System.ComponentModel.Win32Exception) { limited = true; }
        finally { foreach (var child in children) { try { child.Kill(); } catch (InvalidOperationException) { } child.Dispose(); } }
        if (!limited || children.Count == 0)
            throw new Exception("Job process limit did not prevent a child from starting");
    }
    Console.Write("{\"Result\":{\"Issues\":[],\"Complete\":true},\"Error\":null}");
    return;
}
if (args.Length == 1 && args[0] == "--appcontainer-only")
{
    var root = Environment.GetEnvironmentVariable("DOTNET_ROOT") ?? throw new Exception("DOTNET_ROOT missing");
    var sid = Environment.GetEnvironmentVariable("EINVOICE_TEST_APPCONTAINER_SID") ?? throw new Exception("AppContainer SID missing");
    var launcher = Environment.GetEnvironmentVariable("EINVOICE_TEST_APPCONTAINER_LAUNCHER") ?? throw new Exception("AppContainer launcher missing");
    var scratch = Environment.GetEnvironmentVariable("EINVOICE_TEST_APPCONTAINER_SCRATCH") ?? throw new Exception("AppContainer scratch missing");
    var sid2 = Environment.GetEnvironmentVariable("EINVOICE_TEST_APPCONTAINER_SID2") ?? throw new Exception("Second AppContainer SID missing");
    var scratch2 = Environment.GetEnvironmentVariable("EINVOICE_TEST_APPCONTAINER_SCRATCH2") ?? throw new Exception("Second AppContainer scratch missing");
    var canary = Environment.GetEnvironmentVariable("EINVOICE_TEST_APPCONTAINER_CANARY") ?? throw new Exception("AppContainer canary missing");
    using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
    listener.Start();
    var portNumber = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
    using (var control = new System.Net.Sockets.TcpClient())
        control.Connect(System.Net.IPAddress.Loopback, portNumber);
    Check(File.ReadAllText(canary) == "synthetic host secret", "Host can read the file canary and reach the network canary");
    var port = portNumber.ToString(System.Globalization.CultureInfo.InvariantCulture);
    var settings = new ValidationWorkerOptions(Path.Combine(root, "dotnet.exe"), [System.Reflection.Assembly.GetExecutingAssembly().Location,
  "--windows-worker-test","appcontainer",canary,port], TimeSpan.FromSeconds(30), 512_000_000, 128_000_000, WindowsJobLimits: true)
    {
        PrewarmRules = true,
        WindowsAppContainerLauncher = launcher,
        WindowsAppContainerSid = sid,
        WindowsAppContainerWorkingDirectory = scratch,
        WindowsAppContainerDotnetRoot = root
    };
    Environment.SetEnvironmentVariable("EINVOICE_APPCONTAINER_TEST_SECRET", "synthetic secret");
    try
    {
        var absent = settings with
        {
            WindowsAppContainerLauncher = Path.Combine(scratch, "missing-launcher.exe")
        };
        Check(!(await new IsolatedValidator(absent).ValidateAsync([], ".", "v1")).Complete, "Missing AppContainer launcher fails closed");
        var result = await new IsolatedValidator(settings).ValidateAsync([], ".", "v1");
        if (!result.Complete)
        {
            // Synthetic-input-only diagnostic: exercise the supervisor separately to
            // distinguish its startup failure from Job Object assignment failure.
            var diagnostic = new System.Diagnostics.ProcessStartInfo(launcher) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            foreach (var argument in new[]{sid,scratch,"--",Path.Combine(root,"dotnet.exe"),System.Reflection.Assembly.GetExecutingAssembly().Location,
    "--windows-worker-test","appcontainer",canary,port})
                diagnostic.ArgumentList.Add(argument);
            diagnostic.Environment.Clear();
            diagnostic.Environment["DOTNET_ROOT"] = root;
            diagnostic.Environment["TEMP"] = scratch;
            diagnostic.Environment["TMP"] = scratch;
            diagnostic.Environment["EINVOICE_WORKER_SCRATCH"] = scratch;
            diagnostic.Environment["EINVOICE_PREWARM_RULES"] = "true";
            diagnostic.Environment["LOCALAPPDATA"] = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            diagnostic.Environment["SystemRoot"] = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            using var probe = System.Diagnostics.Process.Start(diagnostic) ?? throw new Exception("AppContainer diagnostic did not start");
            var stderr = probe.StandardError.ReadToEndAsync();
            var stdout = probe.StandardOutput.ReadToEndAsync();
            await probe.StandardInput.BaseStream.WriteAsync(new byte[] { 0 });
            probe.StandardInput.Close();
            try
            {
                await probe.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            }
            catch (TimeoutException) { probe.Kill(entireProcessTree: true); await probe.WaitForExitAsync(); }
            var errors = await stderr;
            _ = await stdout;
            var errorType = System.Text.RegularExpressions.Regex.Match(errors, @"[A-Za-z0-9_.]+Exception(?: \([0-9]+\))?").Value;
            var operation = System.Text.RegularExpressions.Regex.Match(errors, @"Native operation: [A-Za-z0-9_]+").Value;
            Console.Error.WriteLine($"AppContainer synthetic diagnostic exit={probe.ExitCode}; exception={errorType}; {operation}");
        }
        Check(result.Complete && result.IsValid, "AppContainer token blocks host file and network access and excludes host secrets");
        var tempSettings = settings with
        {
            Arguments = [System.Reflection.Assembly.GetExecutingAssembly().Location, "--windows-worker-test", "appcontainer-temp"]
        };
        var tempWorker = new IsolatedValidator(tempSettings);
        var firstTemp = await tempWorker.ValidateAsync([], ".", "v1");
        var secondTemp = firstTemp.Complete ? await tempWorker.ValidateAsync([], ".", "v1") : firstTemp;
        if (!firstTemp.Complete || !secondTemp.Complete)
        {
            var diagnostic = new System.Diagnostics.ProcessStartInfo(launcher) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            foreach (var argument in new[]{sid,scratch,"--",Path.Combine(root,"dotnet.exe"),System.Reflection.Assembly.GetExecutingAssembly().Location,
    "--windows-worker-test","appcontainer-temp"})
                diagnostic.ArgumentList.Add(argument);
            diagnostic.Environment.Clear();
            diagnostic.Environment["DOTNET_ROOT"] = root;
            diagnostic.Environment["TEMP"] = scratch;
            diagnostic.Environment["TMP"] = scratch;
            diagnostic.Environment["EINVOICE_WORKER_SCRATCH"] = scratch;
            diagnostic.Environment["LOCALAPPDATA"] = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            diagnostic.Environment["SystemRoot"] = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            using var probe = System.Diagnostics.Process.Start(diagnostic) ?? throw new Exception("AppContainer temporary diagnostic did not start");
            var stderr = probe.StandardError.ReadToEndAsync();
            var stdout = probe.StandardOutput.ReadToEndAsync();
            await probe.StandardInput.BaseStream.WriteAsync(new byte[] { 0 });
            probe.StandardInput.Close();
            try
            {
                await probe.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            }
            catch (TimeoutException) { probe.Kill(entireProcessTree: true); await probe.WaitForExitAsync(); }
            var errors = await stderr;
            _ = await stdout;
            var errorType = System.Text.RegularExpressions.Regex.Match(errors, @"[A-Za-z0-9_.]+Exception(?: \([0-9]+\))?").Value;
            var marker = System.Text.RegularExpressions.Regex.Match(errors, @"APPCONTAINER_TEST_[A-Z_]+").Value;
            var operation = System.Text.RegularExpressions.Regex.Match(errors, @"Native operation: [A-Za-z0-9_]+").Value;
            Console.Error.WriteLine($"AppContainer temporary synthetic diagnostic exit={probe.ExitCode}; exception={errorType}; marker={marker}; {operation}");
        }
        Check(firstTemp.Complete && secondTemp.Complete, "Consecutive AppContainer workers reset temp to per-request scratch");
        Check(!Directory.EnumerateDirectories(scratch, "einvoice-*").Any(), "Completed AppContainer job temporary directories are removed");
        var job1 = new WindowsAppContainerJob(sid, scratch);
        var job2 = new WindowsAppContainerJob(sid2, scratch2);
        IsolatedValidator CrossWorker(string otherRoot) => new(settings with
        {
            Arguments = [System.Reflection.Assembly.GetExecutingAssembly().Location,
   "--windows-worker-test","appcontainer-cross",Path.Combine(otherRoot,"other-job-canary")]
        });
        var crossResults = await Task.WhenAll(CrossWorker(scratch2).ValidateWithAppContainerJobAsync([], ".", "v1", job1),
         CrossWorker(scratch).ValidateWithAppContainerJobAsync([], ".", "v1", job2));
        Check(crossResults.All(r => r.Complete && r.IsValid), "Distinct AppContainer jobs cannot read each other's scratch");
        Check(!(await tempWorker.ValidateWithAppContainerJobAsync([], ".", "v1", job1)).Complete,
         "A previously used AppContainer identity is rejected");
    }
    finally { Environment.SetEnvironmentVariable("EINVOICE_APPCONTAINER_TEST_SECRET", null); }
    return;
}
if (args.Length == 6 && args[0] == "--interop-send") { await SmokeCases.Interop.As4Peer.SendAsync(args[1], args[2], args[3], args[4], args[5]); return; }
if (args.Length == 7 && args[0] == "--interop-receive") { await SmokeCases.Interop.As4Peer.ReceiveAsync(args[1], args[2], args[3], args[4], args[5], args[6]); return; }
if (args.Length == 7 && args[0] == "--interop-receive-duplicate") { await SmokeCases.Interop.As4Peer.ReceiveAsync(args[1], args[2], args[3], args[4], args[5], args[6], true); return; }
if (args.Length == 4 && args[0] == "--interop-smp") { SmokeCases.Interop.SmpPeer.Verify(args[1], args[2], args[3]); return; }
if (args.Length == 8 && args[0] == "--issue-hybrid") { SmokeCases.Hybrid.Integration.IssueFromBusinessData(args[1], args[2], args[3], args[4], args[5], args[6], args[7]); return; }
if (args.Length == 6 && args[0] == "--hybrid-large-integration") { SmokeCases.Hybrid.Integration.RunLarge(args[1], args[2], args[3], args[4], args[5]); return; }
if (args.Length == 7 && args[0] == "--hybrid-integration-from-icc") { SmokeCases.Hybrid.Integration.Run(args[1], args[2], args[3], args[4], args[5], args[6], true); return; }
if (args.Length == 1 && args[0] == "--adversarial") { SmokeCases.Adversarial.Cases.Run(); return; }
if (args.Length == 2 && args[0] == "--webhook-crash-child") { await WebhookCases.CrashChildAsync(args[1]); return; }
if (args.Length == 2 && args[0] == "--webhook-restart-child") { await WebhookCases.RestartChildAsync(args[1]); return; }
if (args.Length == 3 && args[0] == "--webhook-enqueue-child") { await WebhookCases.EnqueueChildAsync(args[1], args[2]); return; }
if (args.Length == 7 && args[0] == "--hybrid-integration") { SmokeCases.Hybrid.Integration.Run(args[1], args[2], args[3], args[4], args[5], args[6]); return; }
if (args.Length == 4 && args[0] == "--shared-contract-fixtures") { SmokeCases.Official.SharedContractFixtures.Run(args[1], args[2], args[3]); return; }
if (args.Length == 2 && args[0] == "--official-assets") { SmokeCases.Official.Cases.Run(args[1]); return; }
if (args.Length == 3 && args[0] == "--zugferd") { SmokeCases.Official.ZugferdCases.Run(args[1], args[2]); return; }
if (args.Length == 2 && args[0] == "--xrechnung-candidates") { SmokeCases.Official.XrechnungCandidates.Run(args[1]); return; }
if (args.Length == 2 && args[0] == "--en16931-candidates") { SmokeCases.Official.En16931Candidates.Run(args[1]); return; }
if (args.Length == 3 && args[0] == "--peppol-code-parity") { SmokeCases.Official.PeppolCodeListParity.Run(args[1], args[2]); return; }
if (args.Length == 3 && args[0] == "--peppol-time") { SmokeCases.Official.PeppolTimeCases.Run(args[1], args[2]); return; }
if (args.Length == 2 && args[0] == "--peppol-package") { SmokeCases.Official.PeppolPackageCases.Run(args[1]); return; }
if (args.Length == 4 && args[0] == "--replay-rule-corpus") { SmokeCases.Official.ConformanceCorpusReplay.Run(args[1], args[2], args[3]); return; }
if (args.Length == 5 && args[0] == "--discover-rule-witnesses") { SmokeCases.Official.RuleWitnessDiscovery.Run(args[1], args[2], args[3], args[4]); return; }
if (args.Length == 4 && args[0] == "--compare-xrechnung-batch") { SmokeCases.Official.XrechnungBatch.Run(args[1], args[2], args[3]); return; }
// Machine-readable native result for independent reference comparisons (#4).
if (args.Length == 3 && args[0] == "--compare-xrechnung")
{
    var registry = PortableRulePackage.Load(args[1]);
    var result = registry.Validate(File.ReadAllBytes(args[2]), "2026-08-31", new Validator(new SaxonSchematron()));
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
    {
        valid = result.IsValid,
        complete = result.Complete,
        issues = result.Issues.Select(i => new { stage = i.Stage, severity = i.Severity, rule = i.Rule })
    }));
    return;
}
SmokeCases.Amounts.ArithmeticProperties.Run();
OfflineAssetCases.Run();
await SmokeCases.Batch.Cases.Run();
var workerOptionsTypes = new[] { typeof(string), typeof(IReadOnlyList<string>), typeof(TimeSpan), typeof(long), typeof(long), typeof(string) };
Check(typeof(ValidationWorkerOptions).GetConstructor(workerOptionsTypes) is not null &&
 typeof(ValidationWorkerOptions).GetMethod("Deconstruct", workerOptionsTypes.Select(t => t.MakeByRefType()).ToArray()) is not null,
 "Validation worker options retain v0.1.1 binary signatures");
var legacyOptions = new ValidationWorkerOptions("worker", [], TimeSpan.FromSeconds(1), 128_000_000, 64_000_000, null);
var smallWorker = new IsolatedValidator(legacyOptions with { InputLimits = new XmlInputLimits(4, 4) });
var tooLargeForWorker = await smallWorker.ValidateAsync(Encoding.UTF8.GetBytes("12345"), ".", "v1");
Check(!tooLargeForWorker.Complete && tooLargeForWorker.Issues.Any(i => i.Message.Contains("byte limit", StringComparison.OrdinalIgnoreCase)), "Isolated worker rejects input exceeding its configured limit before launch");
var (legacyExecutable, legacyArguments, legacyTimeout, legacyWorkingSet, legacyHeap, legacyCgroup) = legacyOptions;
Check(legacyExecutable == "worker" && legacyArguments.Count == 0 && legacyTimeout == TimeSpan.FromSeconds(1) &&
 legacyWorkingSet == 128_000_000 && legacyHeap == 64_000_000 && legacyCgroup is null && legacyOptions.MaxConcurrency == 4,
 "Legacy validation worker constructor and deconstruction preserve values and defaults");
if (OperatingSystem.IsLinux())
{
    var prewarmProbe = new IsolatedValidator(new ValidationWorkerOptions("/bin/sh", ["-c",
      "test \"$EINVOICE_PREWARM_RULES\" = true || exit 1; /usr/bin/cat >/dev/null; printf '%s' '{\"Result\":{\"Issues\":[],\"Complete\":true},\"Error\":null}'"],
      TimeSpan.FromSeconds(5), 128_000_000, 64_000_000) { PrewarmRules = true });
    Check((await prewarmProbe.ValidateAsync([], ".", "v1")).Complete, "Worker prewarming opt-in survives environment isolation");
    var unversionedWorker = new IsolatedValidator(new ValidationWorkerOptions("/bin/sh", ["-c",
      "/usr/bin/cat >/dev/null; printf '%s' '{\"Result\":{\"Issues\":[],\"Complete\":true},\"Error\":null}'"],
      TimeSpan.FromSeconds(5), 128_000_000, 64_000_000));
    Check(!(await unversionedWorker.ValidateWithExpectedContextAsync([], ".", "v1", new string('a', 64), ValidationEngineIdentity.Current)).Complete,
        "Shared validation rejects an older worker that does not confirm its rule and engine identities");
    var worker = new IsolatedValidator(new ValidationWorkerOptions("/bin/sh", ["-c", "exec /bin/sleep 10"],
     TimeSpan.FromMilliseconds(500), 128_000_000, 64_000_000, MaxConcurrency: 1, MaxQueued: 0));
    var pending = worker.ValidateAsync([], ".", "v1");
    var overflow = await worker.ValidateAsync([], ".", "v1");
    Check(!overflow.Complete && overflow.Issues.Any(i => i.Message.Contains("queue is full")), "Worker queue is bounded");
    var timed = await pending;
    Check(!timed.Complete && timed.Issues.Any(i => i.Message.Contains("time limit")), "Worker deadline terminates a stuck process");
    using var cancelled = new CancellationTokenSource();
    cancelled.Cancel();
    bool propagated = false;
    try
    {
        await worker.ValidateAsync([], ".", "v1", cancelled.Token);
    }
    catch (OperationCanceledException) { propagated = true; }
    Check(propagated, "Worker cancellation propagates");
    using var runningCancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
    propagated = false;
    try
    {
        await worker.ValidateAsync([], ".", "v1", runningCancellation.Token);
    }
    catch (OperationCanceledException) { propagated = true; }
    Check(propagated, "Cancellation terminates a running worker");
    var crash = new IsolatedValidator(new ValidationWorkerOptions("/bin/sh", ["-c", "exit 42"],
     TimeSpan.FromSeconds(5), 128_000_000, 64_000_000));
    Check(!(await crash.ValidateAsync([], ".", "v1")).Complete, "Worker crash returns an incomplete result");
    var excessiveOutput = new IsolatedValidator(new ValidationWorkerOptions("/bin/sh", ["-c", "exec /usr/bin/head -c 9000000 /dev/zero"],
     TimeSpan.FromSeconds(10), 128_000_000, 64_000_000));
    Check(!(await excessiveOutput.ValidateAsync([], ".", "v1")).Complete, "Worker output is bounded");
    var excessiveError = new IsolatedValidator(new ValidationWorkerOptions("/bin/sh", ["-c", "exec /usr/bin/head -c 9000000 /dev/zero >&2"],
     TimeSpan.FromSeconds(10), 128_000_000, 64_000_000));
    Check(!(await excessiveError.ValidateAsync([], ".", "v1")).Complete, "Worker error output is bounded");
    var recovery = new IsolatedValidator(new ValidationWorkerOptions("/bin/sh", ["-c",
  "/usr/bin/cat >/dev/null; printf '%s' '{\"Result\":{\"Issues\":[],\"Complete\":true},\"Error\":null}'"],
     TimeSpan.FromSeconds(5), 128_000_000, 64_000_000));
    Check((await recovery.ValidateAsync([], ".", "v1")).Complete, "A new worker runs after failures");
    var unavailableSandbox = new IsolatedValidator(new ValidationWorkerOptions("/bin/sh", ["-c", "exit 0"],
     TimeSpan.FromSeconds(2), 128_000_000, 64_000_000,
     LinuxBubblewrap: "/nonexistent/einvoice-bwrap", LinuxWorkerRoot: "/usr"));
    var unavailableResult = await unavailableSandbox.ValidateAsync([], ".", "v1");
    Check(!unavailableResult.Complete && !unavailableResult.IsValid, "Missing sandbox fails closed");
    var fakeCgroup = Path.GetFullPath(Path.Combine("var", "smoke-cgroup-" + Guid.NewGuid().ToString("N")));
    Directory.CreateDirectory(fakeCgroup);
    try
    {
        var joined = new IsolatedValidator(new ValidationWorkerOptions("/bin/sh", ["-c",
   "test \"$(/usr/bin/cat \"$1\"/einvoice-*/cgroup.procs)\" = \"$$\" || exit 1; /usr/bin/cat >/dev/null; printf '%s' '{\"Result\":{\"Issues\":[],\"Complete\":true},\"Error\":null}'", "worker",fakeCgroup],
         TimeSpan.FromSeconds(5), 128_000_000, 64_000_000, LinuxCgroupRoot: fakeCgroup));
        var joinedResult = await joined.ValidateAsync([], ".", "v1");
        Check(joinedResult.Complete && joinedResult.IsValid, "Worker starts only after launcher joins configured cgroup");
    }
    finally { Directory.Delete(fakeCgroup, true); }
    var realCgroup = Environment.GetEnvironmentVariable("EINVOICE_TEST_CGROUP_ROOT");
    if (!string.IsNullOrEmpty(realCgroup))
    {
        long OomKills() => long.Parse(File.ReadLines(Path.Combine(realCgroup, "memory.events"))
         .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
         .Single(parts => parts[0] == "oom_kill")[1], System.Globalization.CultureInfo.InvariantCulture);
        var oomBefore = OomKills();
        var memoryMarker = Path.GetFullPath(Path.Combine("var", "cgroup-memory-" + Guid.NewGuid().ToString("N")));
        try
        {
            var memoryExhaustion = new IsolatedValidator(new ValidationWorkerOptions("/usr/bin/python3", ["-c", """
import sys
with open('/proc/self/cgroup', encoding='utf-8') as f:
    group = f.read().strip().split(':', 2)[2]
with open('/sys/fs/cgroup' + group + '/memory.max', encoding='utf-8') as f:
    limit = f.read().strip()
with open(sys.argv[1], 'w', encoding='utf-8') as f:
    f.write(limit)
    f.flush()
a=bytearray(512*1024*1024)
""", memoryMarker], TimeSpan.FromSeconds(15), 128_000_000, 64_000_000, LinuxCgroupRoot: realCgroup));
            var memoryResult = await memoryExhaustion.ValidateAsync([], ".", "v1");
            Check(File.Exists(memoryMarker) && File.ReadAllText(memoryMarker) == "128000000" && !memoryResult.Complete && OomKills() > oomBefore,
             "Cgroup memory limit was applied and the kernel recorded an OOM kill");
        }
        finally { File.Delete(memoryMarker); }
        var processExhaustion = new IsolatedValidator(new ValidationWorkerOptions("/usr/bin/python3", ["-c", """
import subprocess, sys
children=[]
try:
    for _ in range(16):
        children.append(subprocess.Popen(['/bin/sleep', '30']))
    raise RuntimeError('process limit was not enforced')
except BlockingIOError:
    pass
finally:
    for child in children:
        child.terminate()
    for child in children:
        child.wait()
sys.stdin.buffer.read()
print('{"Result":{"Issues":[],"Complete":true},"Error":null}')
"""], TimeSpan.FromSeconds(15), 128_000_000, 64_000_000, LinuxCgroupRoot: realCgroup, LinuxMaxProcesses: 4));
        Check((await processExhaustion.ValidateAsync([], ".", "v1")).Complete, "Cgroup enforces process limit");
        Check((await processExhaustion.ValidateAsync([], ".", "v1")).Complete, "Cgroup worker recovers after exhaustion");
    }
    else
        Console.WriteLine("SKIP cgroup exhaustion: EINVOICE_TEST_CGROUP_ROOT is not set");
    var bwrap = Environment.GetEnvironmentVariable("EINVOICE_TEST_BWRAP");
    if (!string.IsNullOrEmpty(bwrap))
    {
        using var readlink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/bin/readlink")
        {
            ArgumentList = { "/proc/self/ns/net" },
            RedirectStandardOutput = true,
            UseShellExecute = false
        })!;
        var hostNet = readlink.StandardOutput.ReadToEnd().Trim();
        readlink.WaitForExit();
        Environment.SetEnvironmentVariable("EINVOICE_WORKER_TEST_SECRET", "secret");
        try
        {
            var sandbox = new IsolatedValidator(new ValidationWorkerOptions("/bin/sh", ["-c",
    "test \"$EINVOICE_PREWARM_RULES\" = true && test -z \"$EINVOICE_WORKER_TEST_SECRET\" && test ! -e /etc/passwd && test \"$(/usr/bin/readlink /proc/self/ns/net)\" != \"$1\" && /usr/bin/cat >/dev/null && printf '%s' '{\"Result\":{\"Issues\":[],\"Complete\":true},\"Error\":null}'", "sandbox",hostNet],
             TimeSpan.FromSeconds(10), 128_000_000, 64_000_000, LinuxBubblewrap: bwrap, LinuxWorkerRoot: "/usr") { PrewarmRules = true });
            var sandboxResult = await sandbox.ValidateAsync([], ".", "v1");
            Check(sandboxResult.Complete && sandboxResult.IsValid, "Bubblewrap separates network namespace, environment and host files");
            var privateTmp = new IsolatedValidator(new ValidationWorkerOptions("/bin/sh", ["-c",
    "test ! -e /tmp/einvoice-job-marker && touch /tmp/einvoice-job-marker && /usr/bin/cat >/dev/null && printf '%s' '{\"Result\":{\"Issues\":[],\"Complete\":true},\"Error\":null}'"],
             TimeSpan.FromSeconds(10), 128_000_000, 64_000_000, LinuxBubblewrap: bwrap, LinuxWorkerRoot: "/usr"));
            Check((await privateTmp.ValidateAsync([], ".", "v1")).Complete && (await privateTmp.ValidateAsync([], ".", "v1")).Complete,
             "Sandbox temporary files do not cross job boundaries");
        }
        finally { Environment.SetEnvironmentVariable("EINVOICE_WORKER_TEST_SECRET", null); }
    }
    else
        Console.WriteLine("SKIP bubblewrap integration: EINVOICE_TEST_BWRAP is not set");
}
if (OperatingSystem.IsWindows())
{
    var dotnetRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT") ?? throw new Exception("DOTNET_ROOT is required for Windows worker smoke tests");
    var dotnet = Path.Combine(dotnetRoot, "dotnet.exe");
    var assembly = System.Reflection.Assembly.GetExecutingAssembly().Location;
    IsolatedValidator WindowsWorker(string mode, int cpuSeconds = 20, int processes = 8, params string[] extra) =>
     new(new ValidationWorkerOptions(dotnet, [assembly, "--windows-worker-test", mode, .. extra],
      TimeSpan.FromSeconds(30), 512_000_000, 128_000_000, WindowsJobLimits: true, WindowsCpuSeconds: cpuSeconds, WindowsMaxProcesses: processes));
    var readyResult = await WindowsWorker("ready").ValidateAsync([], ".", "v1");
    if (!readyResult.Complete)
    {
        var start = new System.Diagnostics.ProcessStartInfo(dotnet) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var argument in new[] { assembly, "--windows-worker-test", "ready" })
            start.ArgumentList.Add(argument);
        start.Environment.Clear();
        start.Environment["DOTNET_GCHeapHardLimit"] = "7A12000";
        using var probe = System.Diagnostics.Process.Start(start) ?? throw new Exception("Windows worker diagnostic did not start");
        var stderr = probe.StandardError.ReadToEndAsync();
        var stdout = probe.StandardOutput.ReadToEndAsync();
        probe.StandardInput.Close();
        try
        {
            await probe.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
        }
        catch (TimeoutException) { probe.Kill(entireProcessTree: true); await probe.WaitForExitAsync(); }
        var error = await stderr;
        _ = await stdout;
        var missingRuntime = error.Contains("install or update .NET", StringComparison.OrdinalIgnoreCase) || error.Contains("No frameworks were found", StringComparison.OrdinalIgnoreCase);
        Console.Error.WriteLine($"Windows synthetic worker diagnostic exit={probe.ExitCode}; missingRuntime={missingRuntime}");
    }
    Check(readyResult.Complete && readyResult.IsValid, "Windows job worker starts before testing limits");
    var memoryMarker = Path.GetFullPath(Path.Combine("var", "windows-memory-" + Guid.NewGuid().ToString("N")));
    try
    {
        Directory.CreateDirectory(Path.GetDirectoryName(memoryMarker)!);
        var memoryResult = await WindowsWorker("memory", 20, 8, memoryMarker).ValidateAsync([], ".", "v1");
        if (!memoryResult.Complete || !memoryResult.IsValid)
            Console.Error.WriteLine($"Windows memory synthetic diagnostic started={File.Exists(memoryMarker)}; complete={memoryResult.Complete}; issues={string.Join(',', memoryResult.Issues.Select(i => i.Stage))}");
        Check(File.Exists(memoryMarker) && memoryResult.Complete && memoryResult.IsValid, "Windows job enforces commit memory limit");
    }
    finally { File.Delete(memoryMarker); }
    var processResult = await WindowsWorker("processes", processes: 2).ValidateAsync([], ".", "v1");
    Check(processResult.Complete && processResult.IsValid, "Windows job enforces active process limit");
    var marker = Path.GetFullPath(Path.Combine("var", "windows-cpu-" + Guid.NewGuid().ToString("N")));
    try
    {
        Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var cpuResult = await WindowsWorker("cpu", 1, 8, marker).ValidateAsync([], ".", "v1");
        Check(File.Exists(marker) && !cpuResult.Complete && clock.Elapsed < TimeSpan.FromSeconds(25), "Windows job terminates a worker exceeding CPU time");
    }
    finally { File.Delete(marker); }
    using var cancelledWindows = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
    bool windowsCancellation = false;
    try
    {
        await WindowsWorker("sleep").ValidateAsync([], ".", "v1", cancelledWindows.Token);
    }
    catch (OperationCanceledException) { windowsCancellation = true; }
    Check(windowsCancellation, "Windows worker cancellation propagates");
    Check((await WindowsWorker("processes", processes: 2).ValidateAsync([], ".", "v1")).Complete, "Windows job recovers after exhaustion and cancellation");
}
if (args.Length == 1 && args[0] == "--sandbox-only") return;
PersistenceCases.RunAsync().GetAwaiter().GetResult();
WebhookCases.Run();
var validator = new Validator(new SaxonSchematron());
var tinyInputLimit = new XmlInputLimits(4, 4);
var profileTooLarge = ProfileDetection.Detect(Encoding.UTF8.GetBytes("<Invoice/>"), tinyInputLimit);
Check(profileTooLarge.Error is not null && profileTooLarge.Error.Message.Contains("limit", StringComparison.OrdinalIgnoreCase), "Profile detection applies explicit XML byte limits");
const string profileStructure = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:CustomizationID>urn:cen.eu:en16931:2017</cbc:CustomizationID><cbc:Note>test</cbc:Note></Invoice>""";
var limitedStructure = ProfileDetection.Detect(Encoding.UTF8.GetBytes(profileStructure), new XmlInputLimits { MaxNodes = 2 });
var acceptedStructure = ProfileDetection.Detect(Encoding.UTF8.GetBytes(profileStructure), new XmlInputLimits { MaxNodes = 50 });
Check(limitedStructure.Error is not null && limitedStructure.Error.Message.Contains("node", StringComparison.OrdinalIgnoreCase) && acceptedStructure.Identity is not null,
    "XML profile detection honors configurable structural limits");
var workerLimitRequest = new ValidationWorkerRequest(Path.GetFullPath("rules"), "v1", 1)
{
    InputLimits = new XmlInputLimits(100_000_000, 100_000_000) { MaxNodes = 4_000_000, MaxDepth = 64 }
};
var workerLimitRoundTrip = System.Text.Json.JsonSerializer.Deserialize<ValidationWorkerRequest>(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(workerLimitRequest));
Check(workerLimitRoundTrip?.InputLimits?.MaxBytes == 100_000_000 && workerLimitRoundTrip.InputLimits.MaxCharacters == 100_000_000 &&
      workerLimitRoundTrip.InputLimits.MaxNodes == 4_000_000 && workerLimitRoundTrip.InputLimits.MaxDepth == 64,
    "Worker protocol preserves configured byte, character and structural limits");
var tinyInvoiceRead = InvoiceXml.Read(Encoding.UTF8.GetBytes("<Invoice/>"), new InvoiceReadLimits(4, 4, 2, 2));
Check(!tinyInvoiceRead.Succeeded && tinyInvoiceRead.Issues.Count > 0, "Invoice model reading applies explicitly configured XML byte limits");
var modelStructuralInput = Encoding.UTF8.GetBytes(profileStructure);
var modelTooMany = InvoiceXml.Read(modelStructuralInput, new InvoiceReadLimits { MaxNodes = 2 });
var modelAccepted = InvoiceXml.Read(modelStructuralInput, new InvoiceReadLimits { MaxNodes = 50 });
Check(!modelTooMany.Succeeded && modelTooMany.Issues.Any(i => i.Message.Contains("node", StringComparison.OrdinalIgnoreCase)) && modelAccepted.Succeeded,
    "Invoice model reading enforces configurable node and attribute limits");
var modelSdk = new EInvoice.SDK.EInvoiceSdk(new ProfileRuleRegistry([]));
Check(!modelSdk.Read(modelStructuralInput, new InvoiceReadLimits { MaxDepth = 1 }).Succeeded &&
      modelSdk.Read(modelStructuralInput, new InvoiceReadLimits { MaxDepth = 8 }).Succeeded,
    "SDK model reading forwards explicit depth limits");
var smallHybridLimits = ApiHybridReadLimits.Create(1024, 3, 2048, 40_000_000);
var frenchHybridLimits = ApiHybridReadLimits.Create(100_000_000, 32, 8_000_000, 40_000_000);
Check(smallHybridLimits.MaxPdfBytes == 1024 && smallHybridLimits.MaxAttachmentBytes == 1024 && smallHybridLimits.MaxTotalAttachmentBytes == 1024 &&
      smallHybridLimits.InvoiceXmlLimits.MaxBytes == 1024 && smallHybridLimits.InvoiceXmlLimits.MaxSupportingDocumentTotalBytes == 1024 &&
      frenchHybridLimits.MaxPdfBytes == 100_000_000 && frenchHybridLimits.MaxTotalAttachmentBytes == 100_000_000 &&
      frenchHybridLimits.InvoiceXmlLimits.MaxNodes == XmlInputLimits.HardMaxNodes,
    "API hybrid extraction propagates lowered and French-sized limits to attachments and invoice XML");
var cgroupFixture = Directory.CreateDirectory(Path.Combine("var", "tests", "model-cgroup-" + Guid.NewGuid().ToString("N"))).FullName;
try
{
    var child = Directory.CreateDirectory(Path.Combine(cgroupFixture, "child")).FullName;
    var membership = Path.Combine(cgroupFixture, "membership");
    File.WriteAllText(membership, "0::/child\n");
    File.WriteAllText(Path.Combine(child, "memory.max"), "max");
    File.WriteAllText(Path.Combine(cgroupFixture, "memory.max"), "1000000000");
    var inherited = ApiModelIsolation.HasFiniteMemoryLimit(membership, cgroupFixture);
    File.WriteAllText(Path.Combine(cgroupFixture, "memory.max"), "max");
    var unlimited = ApiModelIsolation.HasFiniteMemoryLimit(membership, cgroupFixture);
    File.WriteAllText(membership, "0::/../../outside\n");
    Check(inherited && !unlimited && !ApiModelIsolation.HasFiniteMemoryLimit(membership, cgroupFixture),
        "Large model admission requires a finite cgroup limit and rejects paths outside the hierarchy");
}
finally { Directory.Delete(cgroupFixture, true); }
const string supportingBudgetXml = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cac:AdditionalDocumentReference><cbc:ID>one</cbc:ID><cac:Attachment><cbc:EmbeddedDocumentBinaryObject>AQI=</cbc:EmbeddedDocumentBinaryObject></cac:Attachment></cac:AdditionalDocumentReference><cac:AdditionalDocumentReference><cbc:ID>two</cbc:ID><cac:Attachment><cbc:EmbeddedDocumentBinaryObject>AwQ=</cbc:EmbeddedDocumentBinaryObject></cac:Attachment></cac:AdditionalDocumentReference></Invoice>""";
var smallAttachmentBudget = InvoiceXml.Read(Encoding.UTF8.GetBytes(supportingBudgetXml), new InvoiceReadLimits(10000, 10000, 2, 3));
var exactAttachmentBudget = InvoiceXml.Read(Encoding.UTF8.GetBytes(supportingBudgetXml), new InvoiceReadLimits(10000, 10000, 2, 4));
Check(!smallAttachmentBudget.Succeeded && exactAttachmentBudget.Succeeded, "Invoice reader enforces the aggregate attachment budget while decoding");
var invalidInputLimitsRejected = false;
try { _ = new Validator(new SaxonSchematron(), null, new XmlInputLimits(100_000_001, 100_000_000)); }
catch (ArgumentOutOfRangeException) { invalidInputLimitsRejected = true; }
Check(invalidInputLimitsRejected, "XML input limits reject values above the hard cap");
Check(!validator.Validate([], new XmlSchemaSet(), []).IsValid, "Missing rules");
var schemas = new XmlSchemaSet { XmlResolver = null };
using (var reader = XmlReader.Create(new StringReader("""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="invoice" type="xs:decimal"/></xs:schema>"""))) schemas.Add(null, reader);
schemas.Compile();
var folder = Directory.CreateTempSubdirectory("invoice-test-");
try
{
    var sheet = Path.Combine(folder.FullName, "rules.xsl");
    File.WriteAllText(sheet, """
<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl" xmlns:xs="http://www.w3.org/2001/XMLSchema">
<xsl:param name="globalAmount" as="xs:decimal" select="xs:decimal(/invoice)"/>
<xsl:template match="/"><svrl:schematron-output>
<xsl:if test="$globalAmount le 0"><svrl:failed-assert id="TEST-001" flag="fatal"><svrl:text>Positive amount required</svrl:text></svrl:failed-assert></xsl:if>
<xsl:if test="xs:decimal(invoice) gt 100"><svrl:failed-assert id="TEST-002" flag="warning"><svrl:text>Large amount</svrl:text></svrl:failed-assert></xsl:if>
</svrl:schematron-output></xsl:template></xsl:stylesheet>
""");
    Result Run(string xml) => validator.Validate(Encoding.UTF8.GetBytes(xml), schemas, [sheet]);
    if (args.Length == 1 && args[0] == "--benchmark")
    {
        const int count = 100;
        var payload = Encoding.UTF8.GetBytes("<invoice>10</invoice>");
        void ValidateOne()
        {
            if (!validator.Validate(payload, schemas, [sheet]).IsValid)
                throw new Exception("Benchmark validation failed");
        }
        for (int i = 0; i < 5; i++)
            ValidateOne();
        foreach (int workers in new[] { 1, 4 })
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long allocated = GC.GetTotalAllocatedBytes(true);
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            if (workers == 1)
            {
                for (int i = 0; i < count; i++)
                    ValidateOne();
            }
            else
                Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = workers }, _ => ValidateOne());
            elapsed.Stop();
            long bytes = GC.GetTotalAllocatedBytes(true) - allocated;
            process.Refresh();
            Console.WriteLine(System.FormattableString.Invariant($"workers={workers}; invoices={count}; elapsed_ms={elapsed.Elapsed.TotalMilliseconds:F2}; throughput_per_second={count / elapsed.Elapsed.TotalSeconds:F2}; amortized_ms_per_invoice={elapsed.Elapsed.TotalMilliseconds / count:F2}; managed_allocated_bytes_per_invoice={(double)bytes / count:F0}; process_peak_working_set_bytes={process.PeakWorkingSet64}"));
        }
        return;
    }
    Check(Run("<invoice>10</invoice>").IsValid, "Valid document");
    var fatal = Run("<invoice>0</invoice>");
    Check(!fatal.IsValid && fatal.Complete && fatal.Issues.Any(i => i.Rule == "TEST-001"), "Fatal assertion");
    var warning = Run("<invoice>101</invoice>");
    Check(warning.IsValid && warning.Issues.Any(i => i.Rule == "TEST-002" && i.Severity == "warning"), "Warning");
    Check(!Run("<invoice>abc</invoice>").IsValid, "Invalid datatype");
    Check(!Run("<invoice>").IsValid, "Malformed XML");
    Check(!Run("<!DOCTYPE invoice [<!ENTITY x '10'>]><invoice>&x;</invoice>").IsValid, "DTD rejected");

    // Untrusted instance schema hints must not override the selected local bundle.
    var schemaHint = Run("<invoice xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xsi:noNamespaceSchemaLocation='file:///nonexistent-schema.xsd'>10</invoice>");
    Check(schemaHint.IsValid, "Schema hint must not load external schema");
    var unknownRoot = Run("<unknown xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xsi:noNamespaceSchemaLocation='file:///nonexistent-schema.xsd'>10</unknown>");
    Check(!unknownRoot.IsValid && !unknownRoot.Complete && unknownRoot.Issues.Any(i => i.Stage == "xsd") && !unknownRoot.Issues.Any(i => i.Stage == "schematron"), "Untrusted schema hint cannot authorize unknown root");

    // Deterministic amount mutations around the synthetic rule boundaries (#5).
    foreach (var mutation in new (string Amount, bool Valid, string? Rule, string? Severity)[] {
  ("-0.01", false, "TEST-001", "error"),
  ("0.00", false, "TEST-001", "error"),
  ("0.01", true, null, null),
  ("99.99", true, null, null),
  ("100.00", true, null, null),
  ("100.01", true, "TEST-002", "warning")
 })
    {
        var actual = Run("<invoice>" + mutation.Amount + "</invoice>");
        var assertions = actual.Issues.Where(i => i.Stage == "schematron").ToArray();
        Check(actual.Complete && actual.IsValid == mutation.Valid &&
         (mutation.Rule is null ? assertions.Length == 0 :
          assertions.Length == 1 && assertions[0].Rule == mutation.Rule && assertions[0].Severity == mutation.Severity),
         "Amount mutation: " + mutation.Amount);
    }

    // Independent lexical, structural, security and business-rule cases.
    (string Name, string Xml, bool Valid, string? Rule)[] cases = [
    .. SmokeCases.Amounts.Cases.All,
 .. SmokeCases.Datatypes.Cases.All,
 .. SmokeCases.XmlStructure.Cases.All,
 .. SmokeCases.Security.Cases.All,
 .. SmokeCases.EncodingChecks.Cases.All
    ];
    foreach (var item in cases)
    {
        var actual = Run(item.Xml);
        Check(actual.IsValid == item.Valid && (item.Rule == null || actual.Issues.Any(i => i.Rule == item.Rule)), item.Name);
    }
    if (cases.Length != 65)
        throw new Exception("Expected exactly 65 validation cases");
    var nested = Run("<invoice>" + string.Concat(Enumerable.Repeat("<a>", 130)) + string.Concat(Enumerable.Repeat("</a>", 130)) + "</invoice>");
    Check(!nested.Complete && nested.Issues.Any(i => i.Stage == "xml" && i.Message == "XML nesting exceeds depth limit"), "XML nesting limit");
    var oversized = validator.Validate(new byte[40_000_001], schemas, [sheet]);
    Check(!oversized.Complete && oversized.Issues.Any(i => i.Stage == "xml" && i.Message == "XML input exceeds byte limit"), "XML input byte limit");
    var characterLimit = Run("<invoice>" + new string('1', 20_000_001) + "</invoice>");
    Check(!characterLimit.Complete && !characterLimit.RejectedDuringSchema && characterLimit.Outcome == "incomplete",
        "XML character limit is an incomplete validation, not a schema rejection");
    // Ensure concurrent validations cannot leak diagnostics between invoices.
    var parallelFailures = new System.Collections.Concurrent.ConcurrentQueue<int>();
    Parallel.For(0, 64, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
    {
        bool valid = i % 2 == 0;
        var result = Run(valid ? "<invoice>10</invoice>" : "<invoice>0</invoice>");
        if (!result.Complete || result.IsValid != valid ||
            result.Issues.Any(issue => issue.Rule == "TEST-001") == valid)
            parallelFailures.Enqueue(i);
    });
    Check(parallelFailures.IsEmpty, "Parallel diagnostic isolation");
    // Exercise actual byte encodings and ensure malformed input never reaches Schematron.
    foreach (var encoding in new Encoding[] { new UTF8Encoding(true), Encoding.Unicode, Encoding.BigEndianUnicode })
    {
        var document = $"<?xml version='1.0' encoding='{encoding.WebName}'?><invoice>10</invoice>";
        var bytes = encoding.GetPreamble().Concat(encoding.GetBytes(document)).ToArray();
        Check(validator.Validate(bytes, schemas, [sheet]).IsValid, "Byte encoding " + encoding.WebName);
    }
    var invalidUtf8 = Encoding.UTF8.GetBytes("<invoice>").Concat(new byte[] { 0xC3, 0x28 }).Concat(Encoding.UTF8.GetBytes("</invoice>")).ToArray();
    var malformedBytes = validator.Validate(invalidUtf8, schemas, [sheet]);
    Check(!malformedBytes.IsValid && !malformedBytes.Complete && malformedBytes.Issues.Any(i => i.Stage == "xml"), "Malformed UTF-8 rejected");
    var forbiddenDtd = Run("<!DOCTYPE invoice [<!ENTITY x SYSTEM 'file:///nonexistent'>]><invoice>&x;</invoice>");
    Check(!forbiddenDtd.Complete && forbiddenDtd.Issues.Any(i => i.Stage == "xml") && !forbiddenDtd.Issues.Any(i => i.Stage == "schematron"), "External entity fails closed");
    // Issue #6: external resource declarations must fail before any Schematron evaluation.
    foreach (var (label, xml) in new (string, string)[] {
  ("external parameter entity","<!DOCTYPE invoice [<!ENTITY % ext SYSTEM 'file:///nonexistent'>%ext;]><invoice>10</invoice>"),
  ("network external DTD","<!DOCTYPE invoice SYSTEM 'https://example.invalid/invoice.dtd'><invoice>10</invoice>"),
  ("nested internal entities","<!DOCTYPE invoice [<!ENTITY a '10'><!ENTITY b '&a;&a;'>]><invoice>&b;</invoice>")
 })
    {
        var blocked = Run(xml);
        Check(!blocked.IsValid && !blocked.Complete && blocked.Issues.Any(i => i.Stage == "xml") && !blocked.Issues.Any(i => i.Stage == "schematron"), "Fail closed: " + label);
    }
    var additional = TraceSuite("Dates.Cases", () => SmokeCases.Dates.Cases.Run(Check, folder.FullName)) + TraceSuite("Currencies.Cases", () => SmokeCases.Currencies.Cases.Run(Check, folder.FullName)) + TraceSuite("Rounding.Cases", () => SmokeCases.Rounding.Cases.Run(Check, folder.FullName)) + TraceSuite("Tax.Cases", () => SmokeCases.Tax.Cases.Run(Check, folder.FullName));
    Console.Error.WriteLine($"Additional cases: expected minimum=141, actual={additional}");
    Console.Error.Flush();
    if (additional < 141)
    {
        Console.Error.WriteLine($"Expected at least 141 additional cases, got {additional}");
        suiteFailures.Add("Additional case count");
    }
    var diagnostics = TraceSuite("Diagnostics.Cases", () => SmokeCases.Diagnostics.Cases.Run(Check));
    var profiles = TraceSuite("Profiles.Cases", () => SmokeCases.Profiles.Cases.Run(Check));
    var registry = TraceSuite("Profiles.RegistryCases", () => SmokeCases.Profiles.RegistryCases.Run(Check));
    var portable = TraceSuite("Profiles.PortableCases", () => SmokeCases.Profiles.PortableCases.Run(Check));
    var assets = TraceSuite("Profiles.AssetCases", () => SmokeCases.Profiles.AssetCases.Run(Check, folder.FullName));
    var schemaCases = TraceSuite("Profiles.SchemaCases", () => SmokeCases.Profiles.SchemaCases.Run(Check, folder.FullName));
    var documents = TraceSuite("Documents.Cases", () => SmokeCases.Documents.Cases.Run(Check));
    var modular = TraceSuite("Modular.Cases", () => SmokeCases.Modular.Cases.Run(Check));
    TraceSuite("Edifact.Cases", () => SmokeCases.Edifact.Cases.Run(Check));
    TraceSuite("Documents.JsonCases", () => SmokeCases.Documents.JsonCases.Run(Check));
    TraceSuite("Documents.IssuanceSafety", () => SmokeCases.Documents.IssuanceSafetyCases.Run(Check));
    var peppol = TraceSuite("Peppol.Cases", () => SmokeCases.Peppol.Cases.Run(Check));
    var france = TraceSuite("France.LifecycleStatus", () => FrenchLifecycleSmokeCases.Run(folder));
    int FrenchSuite(string name, Action<Action<bool, string>> run) => TraceSuite("France." + name, () =>
    {
        var count = 0;
        var failures = new List<string>();
        run((ok, description) =>
        {
            count++;
            if (!ok) failures.Add(description);
        });
        if (failures.Count != 0)
            throw new Exception(string.Join(Environment.NewLine, failures));
        return count;
    });
    france += FrenchSuite("Invoice", FrenchLtsInvoiceCases.Run);
    france += FrenchSuite("Amounts", SmokeCases.France.FrenchLtsAmountsCases.Run);
    france += FrenchSuite("Chorus", SmokeCases.France.FrenchLtsChorusCases.Run);
    france += FrenchSuite("Cdar", SmokeCases.France.FrenchLtsCdarCases.Run);
    france += FrenchSuite("Reporting", SmokeCases.France.FrenchLtsReportingCases.Run);
    france += FrenchSuite("Packages", SmokeCases.France.FrenchLtsPackageCases.Run);
    Console.WriteLine($"Executed {cases.Length + 26 + additional + diagnostics + profiles + registry + portable + assets + schemaCases + documents + modular + peppol + france} validation cases.");
    if (suiteFailures.Count != 0)
        throw new Exception("Smoke suites failed: " + string.Join(", ", suiteFailures));
}
finally { folder.Delete(true); }
