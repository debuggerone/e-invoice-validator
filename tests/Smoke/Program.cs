// Runs smoke checks and worker isolation probes for validation and integration.

using EInvoice.Validation;
using System.Xml;
using System.Xml.Schema;
using System.Text;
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
 .. SmokeCases.Encoding.Cases.All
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
    TraceSuite("Documents.JsonCases", () => SmokeCases.Documents.JsonCases.Run(Check));
    var peppol = TraceSuite("Peppol.Cases", () => SmokeCases.Peppol.Cases.Run(Check));
    var france = TraceSuite("France.LifecycleStatus", () =>
    {
        var frenchFailures = new List<string>();
        void CheckFrench(bool ok, string name)
        {
            if (ok) Console.WriteLine("Passed: " + name);
            else { frenchFailures.Add(name); Console.Error.WriteLine("Failed: " + name); }
        }
        CheckFrench(EInvoice.SDK.France.FrenchLifecycleStatusCatalog.TryResolve(EInvoice.SDK.France.FrenchStatusSubject.Invoice, "210", out var status) && status?.Label == "Refusée",
            "French invoice status resolves within its published subject");
        CheckFrench(!EInvoice.SDK.France.FrenchLifecycleStatusCatalog.TryResolve(EInvoice.SDK.France.FrenchStatusSubject.LifecycleMessage, "210", out _),
            "French lifecycle status codes cannot be substituted across subjects");
        CheckFrench(!EInvoice.SDK.France.FrenchLifecycleStatusCatalog.TryResolve(EInvoice.SDK.France.FrenchStatusSubject.Invoice, "999", out _),
            "Unknown French status is not inferred");
        var root = Directory.CreateDirectory(Path.Combine(folder.FullName, "french-schema")).FullName;
        var schema = Encoding.UTF8.GetBytes("""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:example:fr" elementFormDefault="qualified"><xs:element name="Invoice" type="xs:decimal"/></xs:schema>""");
        File.WriteAllBytes(Path.Combine(root, "invoice.xsd"), schema);
        var manifest = new RuleAssetManifest("fixture", "https://example.org", "fixture", [new RuleAsset("invoice.xsd", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(schema)))]);
        var validator = new EInvoice.SDK.France.FrenchExchangeSchemaValidator(root, manifest, "invoice.xsd", "Invoice", "urn:example:fr");
        var accepted = validator.Check(Encoding.UTF8.GetBytes("<Invoice xmlns='urn:example:fr'>1.50</Invoice>"));
        var rejected = validator.Check(Encoding.UTF8.GetBytes("<Invoice xmlns='urn:example:fr'>wrong</Invoice>"));
        var wrongRoot = validator.Check(Encoding.UTF8.GetBytes("<Other xmlns='urn:example:fr'/>"));
        CheckFrench(accepted.Complete && accepted.SchemaConformant, "French schema accepts the expected root and type");
        CheckFrench(rejected.Complete && !rejected.SchemaConformant, "French schema reports invalid content");
        CheckFrench(wrongRoot.Complete && !wrongRoot.SchemaConformant, "French schema rejects an undeclared document root");
        const string cdar = """
            <r:CrossDomainAcknowledgementAndResponse xmlns:r="urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100" xmlns:u="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100">
              <r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>urn.cpro.gouv.fr:1p0:CDV:einvoicingF2</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext>
              <r:ExchangedDocument><a:ID>message-1</a:ID><a:IssueDateTime><u:DateTimeString format="204">20261210123000</u:DateTimeString></a:IssueDateTime><a:SenderTradeParty><a:GlobalID schemeID="0238">1234</a:GlobalID><a:RoleCode>WK</a:RoleCode></a:SenderTradeParty><a:IssuerTradeParty><a:GlobalID>issuer-1</a:GlobalID><a:RoleCode>SE</a:RoleCode><a:Name>Issuer</a:Name></a:IssuerTradeParty><a:RecipientTradeParty><a:GlobalID schemeID="0238">0000</a:GlobalID><a:RoleCode>DFH</a:RoleCode></a:RecipientTradeParty></r:ExchangedDocument>
              <r:AcknowledgementDocument><a:TypeCode>23</a:TypeCode><a:IssueDateTime><u:DateTimeString format="204">20261210123000</u:DateTimeString></a:IssueDateTime>
                <a:ReferenceReferencedDocument><a:TypeCode>380</a:TypeCode><a:ProcessConditionCode>212</a:ProcessConditionCode>
                  <a:FormattedIssueDateTime><q:DateTimeString xmlns:q="urn:un:unece:uncefact:data:standard:QualifiedDataType:100">20261201</q:DateTimeString></a:FormattedIssueDateTime><a:IssuerTradeParty><a:GlobalID>123456789</a:GlobalID></a:IssuerTradeParty>
                  <a:SpecifiedDocumentStatus><a:SequenceNumeric>1</a:SequenceNumeric><a:SpecifiedDocumentCharacteristic><a:TypeCode>MEN</a:TypeCode>
                    <a:ValueAmount currencyID="EUR">12.50</a:ValueAmount><a:ValueDateTime><u:DateTimeString>20261210</u:DateTimeString></a:ValueDateTime><a:ValuePercent>20</a:ValuePercent>
                  </a:SpecifiedDocumentCharacteristic></a:SpecifiedDocumentStatus>
                </a:ReferenceReferencedDocument></r:AcknowledgementDocument>
            </r:CrossDomainAcknowledgementAndResponse>
            """;
        EInvoice.SDK.France.FrenchCdar15SupplementResult Supplement(string input, bool ppf = true) =>
            EInvoice.SDK.France.FrenchCdar15Supplement.Check(Encoding.UTF8.GetBytes(input), ppf);
        bool HasRule(string input, string id, bool ppf = true) => Supplement(input, ppf).Issues.Any(i => i.Rule == id);
        CheckFrench(Supplement(cdar).Complete && Supplement(cdar).Issues.Count == 0, "French CDAR 1.5 supplemental positive case");
        var noCdarReference = cdar.Replace("<a:ReferenceReferencedDocument>", "<a:OtherDocument>").Replace("</a:ReferenceReferencedDocument>", "</a:OtherDocument>");
        CheckFrench(!Supplement(noCdarReference).Complete, "French CDAR status checks are incomplete without a referenced document");
        var cdarAttachment = cdar.Replace("</a:ReferenceReferencedDocument>", "<a:AttachmentBinaryObject>AQ==</a:AttachmentBinaryObject></a:ReferenceReferencedDocument>");
        CheckFrench(HasRule(cdarAttachment, "FR-PPF-G7-49") && !HasRule(cdarAttachment, "FR-PPF-G7-49", false),
              "French public-platform lifecycle messages do not allow attachments");
        CheckFrench(HasRule(cdar.Replace("<a:ProcessConditionCode>212</a:ProcessConditionCode>", "<a:ProcessConditionCode>999</a:ProcessConditionCode>"), "BR-FR-CDV-CL-06") &&
              HasRule(cdar.Replace("<a:SequenceNumeric>1</a:SequenceNumeric>", "<a:SequenceNumeric>1</a:SequenceNumeric><a:ProcessConditionCode>999</a:ProcessConditionCode>"), "BR-FR-CDV-CL-06"),
              "French CDAR checks both invoice and detail status codes against the invoice list");
        var partialApproval = cdar.Replace("<a:ProcessConditionCode>212</a:ProcessConditionCode>", "<a:StatusCode>49</a:StatusCode><a:ProcessConditionCode>206</a:ProcessConditionCode>");
        var otherProcessing = cdar.Replace("<a:ProcessConditionCode>212</a:ProcessConditionCode>", "<a:StatusCode>5</a:StatusCode><a:ProcessConditionCode>214</a:ProcessConditionCode>");
        CheckFrench(!HasRule(partialApproval, "BR-FR-CDV-CL-05", false) && HasRule(partialApproval.Replace("<a:StatusCode>49</a:StatusCode>", "<a:StatusCode>5</a:StatusCode>"), "BR-FR-CDV-CL-05", false) &&
              !HasRule(otherProcessing, "BR-FR-CDV-CL-05", false) && HasRule(otherProcessing.Replace("<a:StatusCode>5</a:StatusCode>", "<a:StatusCode>1</a:StatusCode>"), "BR-FR-CDV-CL-05", false),
              "French CDAR maps partial approval and other processing statuses to the prescribed standard status");
        var cdarMissingHeader = cdar.Replace("<a:ID>urn.cpro.gouv.fr:1p0:CDV:einvoicingF2</a:ID>", "").Replace("<a:ID>message-1</a:ID>", "")
            .Replace("<a:IssueDateTime><u:DateTimeString format=\"204\">20261210123000</u:DateTimeString></a:IssueDateTime>", "")
            .Replace("<a:SenderTradeParty><a:GlobalID schemeID=\"0238\">1234</a:GlobalID><a:RoleCode>WK</a:RoleCode></a:SenderTradeParty>", "");
        CheckFrench(HasRule(cdarMissingHeader, "BR-FR-CDV-01") && HasRule(cdarMissingHeader, "BR-FR-CDV-03") && HasRule(cdarMissingHeader, "BR-FR-CDV-04") &&
              HasRule(cdarMissingHeader, "BR-FR-CDV-05") && HasRule(cdar.Replace("CDV:einvoicingF2", "CDV:invoice"), "BR-FR-CDV-02"),
              "French CDAR requires message identification, timestamp, sender and recipient-specific profile");
        CheckFrench(HasRule(cdar.Replace("<a:RoleCode>WK</a:RoleCode>", ""), "BR-FR-CDV-06") &&
              HasRule(cdar.Replace("<a:TypeCode>23</a:TypeCode>", "<a:TypeCode>999</a:TypeCode>"), "BR-FR-CDV-09") &&
              HasRule(cdar.Replace("<a:TypeCode>23</a:TypeCode>", "<a:TypeCode>305</a:TypeCode>").Replace("<a:RoleCode>WK</a:RoleCode>", "<a:RoleCode>SE</a:RoleCode>"), "BR-FR-CDV-CL-02") &&
              !HasRule(cdar.Replace("<a:TypeCode>23</a:TypeCode>", "<a:TypeCode>305</a:TypeCode>"), "BR-FR-CDV-CL-02"),
              "French CDAR type and sender role are checked together");
        CheckFrench(HasRule(cdar.Replace("<a:RoleCode>WK</a:RoleCode>", "<a:RoleCode>SE</a:RoleCode>"), "FR-PPF-G7-51") &&
              HasRule(cdar.Replace(">1234</a:GlobalID>", ">12x4</a:GlobalID>"), "FR-PPF-G7-54") &&
              !HasRule(cdar.Replace(">1234</a:GlobalID>", ">12x4</a:GlobalID>"), "FR-PPF-G7-54", false),
              "French public-platform CDAR senders require a platform role and four-digit platform identifier");
        CheckFrench(HasRule(cdar.Replace("format=\"204\"", "format=\"102\""), "FR-PPF-G7-06") &&
              !HasRule(cdar.Replace("format=\"204\"", "format=\"102\""), "FR-PPF-G7-06", false) && !HasRule(cdar, "FR-PPF-G7-06"),
              "French public-platform CDAR timestamps require format 204");
        var noIssuer = cdar.Replace("<a:IssuerTradeParty><a:GlobalID>issuer-1</a:GlobalID><a:RoleCode>SE</a:RoleCode><a:Name>Issuer</a:Name></a:IssuerTradeParty>", "");
        var recipient = cdar.Replace("<a:RecipientTradeParty><a:GlobalID schemeID=\"0238\">0000</a:GlobalID><a:RoleCode>DFH</a:RoleCode></a:RecipientTradeParty>", "<a:RecipientTradeParty><a:RoleCode>BY</a:RoleCode></a:RecipientTradeParty>");
        var recipientWithEndpoint = recipient.Replace("<a:RoleCode>BY</a:RoleCode>", "<a:RoleCode>BY</a:RoleCode><a:URIUniversalCommunication><a:URIID>buyer</a:URIID></a:URIUniversalCommunication>");
        CheckFrench(HasRule(cdar.Replace("<a:Name>Issuer</a:Name>", ""), "FR-PPF-G7-46") &&
              !HasRule(cdar.Replace("<a:Name>Issuer</a:Name>", ""), "FR-PPF-G7-46", false) &&
              !HasRule(cdar, "FR-PPF-G7-46"),
              "French public-platform messages require names for non-platform parties");
        CheckFrench(HasRule(noIssuer, "BR-FR-CDV-07") && !HasRule(cdar.Replace("<a:TypeCode>23</a:TypeCode>", "<a:TypeCode>305</a:TypeCode>"), "BR-FR-CDV-07") &&
              HasRule(recipient.Replace("<a:TypeCode>23</a:TypeCode>", "<a:TypeCode>305</a:TypeCode>"), "BR-FR-CDV-07") &&
              HasRule(recipient, "BR-FR-CDV-08") && !HasRule(recipientWithEndpoint, "BR-FR-CDV-08"), "French CDAR issuer and recipient requirements respect message context");
        CheckFrench(HasRule(cdar.Replace("<a:GlobalID>issuer-1</a:GlobalID><a:RoleCode>SE", "<a:GlobalID>issuer-1</a:GlobalID><a:RoleCode>WK"), "BR-FR-CDV-CL-03") &&
              HasRule(recipient.Replace("<a:RoleCode>BY</a:RoleCode>", "<a:RoleCode>UNKNOWN</a:RoleCode>"), "BR-FR-CDV-CL-04") &&
              HasRule(cdar.Replace("<a:GlobalID>123456789</a:GlobalID>", "<a:GlobalID>123456789</a:GlobalID><a:RoleCode>BY</a:RoleCode>"), "BR-FR-CDV-CL-07"),
              "French CDAR issuer and recipient roles use the applicable lists");
        var platformRecipient = cdar;
        CheckFrench(!HasRule(platformRecipient, "FR-PPF-G7-55") && HasRule(platformRecipient.Replace(">0000<", ">0001<"), "FR-PPF-G7-55") &&
              HasRule(platformRecipient.Replace("<a:RoleCode>DFH</a:RoleCode>", "<a:RoleCode>WK</a:RoleCode>"), "FR-PPF-G7-55"), "French CDAR platform role and identifier agree");
        var missingPlatformRecipient = cdar.Replace("<a:RecipientTradeParty><a:GlobalID schemeID=\"0238\">0000</a:GlobalID><a:RoleCode>DFH</a:RoleCode></a:RecipientTradeParty>", "");
        CheckFrench(HasRule(missingPlatformRecipient, "FR-PPF-G7-32") && HasRule(missingPlatformRecipient, "FR-PPF-G7-55") &&
              !HasRule(missingPlatformRecipient.Replace("<a:ProcessConditionCode>212", "<a:ProcessConditionCode>501"), "FR-PPF-G7-32"),
              "French public-platform invoice statuses identify the recipient, with the irreceivable-flow exception");
        var platformSender = cdar.Replace("<a:GlobalID schemeID=\"0238\">1234</a:GlobalID><a:RoleCode>WK</a:RoleCode>", "<a:GlobalID schemeID=\"0238\">0000</a:GlobalID><a:RoleCode>DFH</a:RoleCode>");
        CheckFrench(!HasRule(platformSender, "BR-FR-CDV-CL-02") && !HasRule(platformSender, "FR-PPF-G7-55") &&
              HasRule(platformSender.Replace(">0000<", ">0001<"), "FR-PPF-G7-55"), "French CDAR accepts a correctly identified public-platform sender");
        var cdarProcess = cdar.Replace("<r:ExchangedDocumentContext>", "<r:ExchangedDocumentContext><a:BusinessProcessSpecifiedDocumentContextParameter><a:ID>B2CINT</a:ID></a:BusinessProcessSpecifiedDocumentContextParameter>");
        CheckFrench(!HasRule(cdarProcess, "BR-FR-CDV-CL-01") && HasRule(cdarProcess.Replace(">B2CINT<", ">UNKNOWN<"), "BR-FR-CDV-CL-01"), "French CDAR process uses the 1.5 code list");
        var cdarRefused = cdar.Replace("<a:ProcessConditionCode>212", "<a:ProcessConditionCode>210");
        var cdarRefusedWithNote = cdarRefused.Replace("<a:SequenceNumeric>1</a:SequenceNumeric>", "<a:SequenceNumeric>1</a:SequenceNumeric><a:IncludedNote><a:Content>Reason</a:Content></a:IncludedNote>");
        CheckFrench(HasRule(cdarRefused, "FR-PPF-G7-25") && !HasRule(cdarRefusedWithNote, "FR-PPF-G7-25") && !HasRule(cdarRefused, "FR-PPF-G7-25", false),
              "French public-platform refusals require an explanatory note");
        CheckFrench(HasRule(cdar.Replace("<a:ProcessConditionCode>212</a:ProcessConditionCode>", ""), "BR-FR-CDV-12") &&
              HasRule(cdarRefused, "BR-FR-CDV-15") && !HasRule(cdarRefused.Replace("<a:SequenceNumeric>1</a:SequenceNumeric>", "<a:ReasonCode>OTHER</a:ReasonCode><a:SequenceNumeric>1</a:SequenceNumeric>"), "BR-FR-CDV-15") &&
              HasRule(cdar.Replace("<a:SequenceNumeric>1</a:SequenceNumeric>", ""), "BR-FR-CDV-16"),
              "French CDAR status, reason and detail sequence are checked");
        var optionalStatus = cdar.Replace("<a:ProcessConditionCode>212", "<a:ProcessConditionCode>202");
        CheckFrench(HasRule(optionalStatus, "FR-PPF-G7-44") && !HasRule(optionalStatus, "FR-PPF-G7-44", false), "French public-platform invoice statuses respect the recipient context");
        var standardStatus = cdar.Replace("<a:ProcessConditionCode>212", "<a:StatusCode>47</a:StatusCode><a:ProcessConditionCode>212");
        CheckFrench(!HasRule(standardStatus, "BR-FR-CDV-CL-05") && HasRule(standardStatus.Replace("<a:StatusCode>47</a:StatusCode>", "<a:StatusCode>10</a:StatusCode>"), "BR-FR-CDV-CL-05") &&
              HasRule(standardStatus.Replace("<a:StatusCode>47</a:StatusCode>", "<a:StatusCode>45</a:StatusCode>"), "BR-FR-CDV-CL-05"),
            "French CDAR standard status codes match the lifecycle phase and known status");
        var cdarAction = cdar.Replace("<a:SequenceNumeric>1</a:SequenceNumeric>", "<a:SequenceNumeric>1</a:SequenceNumeric><a:RequestedActionCode>NOA</a:RequestedActionCode>");
        CheckFrench(!HasRule(cdarAction, "BR-FR-CDV-CL-10") && HasRule(cdarAction.Replace(">NOA<", ">UNKNOWN<"), "BR-FR-CDV-CL-10"), "French CDAR requested actions use the AFNOR code list");
        var unknownCharacteristic = cdar.Replace("<a:ProcessConditionCode>212", "<a:ProcessConditionCode>200").Replace("<a:TypeCode>MEN</a:TypeCode>", "<a:TypeCode>NEW</a:TypeCode>");
        var unknownCharacteristicResult = Supplement(unknownCharacteristic);
        CheckFrench(!unknownCharacteristicResult.Complete && unknownCharacteristicResult.Issues.Any(i => i.Rule == "BR-FR-CDV-CL-11" && i.Severity == "information"),
            "French CDAR unknown extensible characteristic codes remain inconclusive");
        var sellerMatch = EInvoice.SDK.France.FrenchCdar15Supplement.CheckSellerReference(Encoding.UTF8.GetBytes(cdar), "123456789");
        var sellerMismatch = EInvoice.SDK.France.FrenchCdar15Supplement.CheckSellerReference(Encoding.UTF8.GetBytes(cdar), "987654321");
        var sellerUnknown = EInvoice.SDK.France.FrenchCdar15Supplement.CheckSellerReference(Encoding.UTF8.GetBytes(cdar), null);
        CheckFrench(sellerMatch.Complete && sellerMatch.Issues.Count == 0 && sellerMismatch.Issues.Any(i => i.Rule == "BR-FR-CDV-13") && !sellerUnknown.Complete &&
              HasRule(cdar.Replace("<a:IssuerTradeParty><a:GlobalID>123456789</a:GlobalID></a:IssuerTradeParty>", ""), "BR-FR-CDV-13") &&
              HasRule(cdar.Replace("<a:FormattedIssueDateTime><q:DateTimeString xmlns:q=\"urn:un:unece:uncefact:data:standard:QualifiedDataType:100\">20261201</q:DateTimeString></a:FormattedIssueDateTime>", ""), "BR-FR-CDV-11"),
              "French CDAR requires referenced invoice date and compares seller against supplied evidence");
        CheckFrench(HasRule(cdar.Replace("<a:TypeCode>380</a:TypeCode>", ""), "BR-FR-CDV-17") &&
              !HasRule(cdar.Replace("<a:TypeCode>380</a:TypeCode>", ""), "BR-FR-CDV-17", false), "French CDAR invoice type respects PPF context");
        CheckFrench(!HasRule(cdar.Replace("<a:TypeCode>380</a:TypeCode>", "").Replace("<a:ProcessConditionCode>212", "<a:ProcessConditionCode>501"), "BR-FR-CDV-17"),
            "French CDAR irreceivable status does not require the invoice type");
        CheckFrench(HasRule(cdar.Replace("20261210123000", "20261310123000"), "BR-FR-CDV-18"), "French CDAR rejects invalid status dates");
        CheckFrench(HasRule(cdar.Replace("<a:TypeCode>MEN</a:TypeCode>", "<a:TypeCode>MPA</a:TypeCode>"), "BR-FR-CDV-19"), "French CDAR collected status requires MEN");
        CheckFrench(HasRule(cdar.Replace("<a:TypeCode>MEN</a:TypeCode>", "<a:TypeCode>MPA</a:TypeCode>"), "BR-FR-CDV-14") &&
              HasRule(cdar.Replace("<a:ValuePercent>20</a:ValuePercent>", ""), "BR-FR-CDV-14") &&
              !HasRule(cdar.Replace("<a:ProcessConditionCode>212</a:ProcessConditionCode>", "<a:ProcessConditionCode>200</a:ProcessConditionCode>").Replace("<a:ValuePercent>20</a:ValuePercent>", ""), "BR-FR-CDV-14"),
              "French CDAR collected-status rule requires the MEN amount and VAT rate");
        CheckFrench(HasRule(cdar.Replace("<a:ValuePercent>20</a:ValuePercent>", ""), "BR-FR-CDV-20"), "French CDAR MEN requires VAT rate");
        var nonMenAmountWithoutRate = cdar.Replace("<a:ProcessConditionCode>212</a:ProcessConditionCode>", "<a:ProcessConditionCode>200</a:ProcessConditionCode>").Replace("<a:TypeCode>MEN</a:TypeCode>", "<a:TypeCode>MPA</a:TypeCode>").Replace("<a:ValuePercent>20</a:ValuePercent>", "");
        CheckFrench(HasRule(nonMenAmountWithoutRate, "FR-PPF-P1-18") && !HasRule(nonMenAmountWithoutRate, "FR-PPF-P1-18", false),
              "French public-platform status amounts require a VAT rate even outside MEN details");
        CheckFrench(!HasRule(cdar.Replace("<a:ValuePercent>20</a:ValuePercent>", "<a:ValuePercent>20.00</a:ValuePercent>"), "FR-PPF-G1-24") &&
              HasRule(cdar.Replace("<a:ValuePercent>20</a:ValuePercent>", "<a:ValuePercent>19</a:ValuePercent>"), "FR-PPF-G1-24") &&
              HasRule(cdar.Replace("<a:ValuePercent>20</a:ValuePercent>", "<a:ValuePercent>20.000</a:ValuePercent>"), "FR-PPF-G1-24"),
              "French public-platform VAT rates use the allowed values and field precision");
        var reversedCollection = cdar.Replace(">12.50</a:ValueAmount>", ">-12.50</a:ValueAmount>");
        var explainedReversal = reversedCollection.Replace("<a:SequenceNumeric>1</a:SequenceNumeric>", "<a:SequenceNumeric>1</a:SequenceNumeric><a:IncludedNote><a:Content>Cancellation</a:Content></a:IncludedNote>");
        CheckFrench(HasRule(reversedCollection, "FR-PPF-P1-17") && !HasRule(explainedReversal, "FR-PPF-P1-17") && !HasRule(reversedCollection, "FR-PPF-P1-17", false),
              "French public-platform collection reversals require a cancellation reason in their status detail");
        CheckFrench(HasRule(cdar.Replace("20261210</u:DateTimeString>", "20260230</u:DateTimeString>"), "BR-FR-CDV-20") &&
              HasRule(cdar.Replace("currencyID=\"EUR\"", ""), "BR-FR-CDV-20"), "French CDAR MEN requires a valid date and currency");
        CheckFrench(HasRule(cdar.Replace("12.50", "12.501"), "BR-FR-DEC-01"), "French CDAR amount rejects excess decimal places");
        CheckFrench(!HasRule(cdar.Replace("12.50", "12345678901234567.89"), "BR-FR-DEC-01") &&
              HasRule(cdar.Replace("12.50", "-12345678901234567.89"), "BR-FR-DEC-01"), "French CDAR amount limit counts the sign and excludes the decimal point");
        var irreceivable = cdar.Replace("<a:ProcessConditionCode>212", "<a:IssuerAssignedID>SBDHDI_abc</a:IssuerAssignedID><a:ProcessConditionCode>501");
        var referenceOk = EInvoice.SDK.France.FrenchCdar15Supplement.CheckIrreceivableReference(Encoding.UTF8.GetBytes(irreceivable), "invoice.xml", "abc");
        var referenceBad = EInvoice.SDK.France.FrenchCdar15Supplement.CheckIrreceivableReference(Encoding.UTF8.GetBytes(irreceivable), "invoice.xml", "other");
        var referenceUnknown = EInvoice.SDK.France.FrenchCdar15Supplement.CheckIrreceivableReference(Encoding.UTF8.GetBytes(irreceivable), null, null);
        var datedInvoiceReference = cdar.Replace("<a:TypeCode>380</a:TypeCode>", "<a:IssuerAssignedID>invoice-1</a:IssuerAssignedID><a:TypeCode>380</a:TypeCode>")
            .Replace("<q:DateTimeString xmlns:q=\"urn:un:unece:uncefact:data:standard:QualifiedDataType:100\">", "<q:DateTimeString xmlns:q=\"urn:un:unece:uncefact:data:standard:QualifiedDataType:100\" format=\"102\">");
        var knownInvoiceDate = new Dictionary<string, DateOnly> { ["invoice-1"] = new DateOnly(2026, 12, 1) };
        var invoiceDateOk = EInvoice.SDK.France.FrenchCdar15Supplement.CheckInvoiceDates(Encoding.UTF8.GetBytes(datedInvoiceReference), knownInvoiceDate);
        var invoiceDateBad = EInvoice.SDK.France.FrenchCdar15Supplement.CheckInvoiceDates(Encoding.UTF8.GetBytes(datedInvoiceReference.Replace("20261201</q:DateTimeString>", "20261202</q:DateTimeString>")), knownInvoiceDate);
        CheckFrench(invoiceDateOk.Complete && invoiceDateOk.Issues.Count == 0 && invoiceDateBad.Issues.Any(i => i.Rule == "FR-PPF-G7-31"),
              "French CDAR referenced invoice dates match independently supplied invoice dates");
        var sellerByInvoice = new Dictionary<string, string> { ["invoice-1"] = "123456789" };
        var matchedSeller = EInvoice.SDK.France.FrenchCdar15Supplement.CheckSellerReferences(Encoding.UTF8.GetBytes(datedInvoiceReference), sellerByInvoice);
        var mismatchedSeller = EInvoice.SDK.France.FrenchCdar15Supplement.CheckSellerReferences(Encoding.UTF8.GetBytes(datedInvoiceReference), new Dictionary<string, string> { ["invoice-1"] = "987654321" });
        var missingSellerContext = EInvoice.SDK.France.FrenchCdar15Supplement.CheckSellerReferences(Encoding.UTF8.GetBytes(datedInvoiceReference), new Dictionary<string, string>());
        CheckFrench(matchedSeller.Complete && matchedSeller.Issues.Count == 0 && mismatchedSeller.Issues.Any(i => i.Rule == "BR-FR-CDV-13") && !missingSellerContext.Complete,
              "French CDAR seller identities are compared per referenced invoice");
        var directIrreceivable = irreceivable.Replace("SBDHDI_abc", "invoice.xml");
        var directReferenceOk = EInvoice.SDK.France.FrenchCdar15Supplement.CheckIrreceivableReference(Encoding.UTF8.GetBytes(directIrreceivable), "invoice.xml", null);
        var directReferenceBad = EInvoice.SDK.France.FrenchCdar15Supplement.CheckIrreceivableReference(Encoding.UTF8.GetBytes(directIrreceivable), "other.xml", null);
        CheckFrench(directReferenceOk.Complete && directReferenceOk.Issues.Count == 0 && directReferenceBad.Issues.Any(i => i.Rule == "BR-FR-CDV-10"),
              "French irreceivable CDAR references match the original filename when no SBDH identifier is supplied");
        var reportingCdar = cdar.Replace("<a:TypeCode>380</a:TypeCode>", "<a:IssuerAssignedID>flow-1</a:IssuerAssignedID><a:TypeCode>380</a:TypeCode><a:ValiditySpecifiedPeriod><a:StartDateTime><u:DateTimeString>20261201</u:DateTimeString></a:StartDateTime><a:EndDateTime><u:DateTimeString>20261231</u:DateTimeString></a:EndDateTime></a:ValiditySpecifiedPeriod>");
        var reportingPeriods = new Dictionary<string, EInvoice.SDK.France.FrenchReportingPeriod15> { ["flow-1"] = new(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)) };
        var reportingPeriodOk = EInvoice.SDK.France.FrenchCdar15Supplement.CheckReportingPeriods(Encoding.UTF8.GetBytes(reportingCdar), reportingPeriods);
        var reportingPeriodBad = EInvoice.SDK.France.FrenchCdar15Supplement.CheckReportingPeriods(Encoding.UTF8.GetBytes(reportingCdar.Replace("20261231", "20261230")), reportingPeriods);
        CheckFrench(reportingPeriodOk.Complete && reportingPeriodOk.Issues.Count == 0 && reportingPeriodBad.Issues.Any(i => i.Rule == "FR-PPF-G7-35"),
              "French CDAR reporting periods match caller-supplied transmission periods");
        const string missingReference = "<a:ReferenceReferencedDocument><a:ProcessConditionCode>200</a:ProcessConditionCode></a:ReferenceReferencedDocument>";
        var dateWithAmbiguousReference = datedInvoiceReference.Replace("20261201</q:DateTimeString>", "20261202</q:DateTimeString>")
            .Replace("</r:AcknowledgementDocument>", missingReference + "</r:AcknowledgementDocument>");
        var datePartial = EInvoice.SDK.France.FrenchCdar15Supplement.CheckInvoiceDates(Encoding.UTF8.GetBytes(dateWithAmbiguousReference), knownInvoiceDate);
        var sellerPartial = EInvoice.SDK.France.FrenchCdar15Supplement.CheckSellerReferences(Encoding.UTF8.GetBytes(dateWithAmbiguousReference), new Dictionary<string, string> { ["invoice-1"] = "987654321" });
        var reportingWithAmbiguousReference = reportingCdar.Replace("20261231", "20261230")
            .Replace("</r:AcknowledgementDocument>", missingReference + "</r:AcknowledgementDocument>");
        var reportingPartial = EInvoice.SDK.France.FrenchCdar15Supplement.CheckReportingPeriods(Encoding.UTF8.GetBytes(reportingWithAmbiguousReference), reportingPeriods);
        CheckFrench(!datePartial.Complete && datePartial.Issues.Any(i => i.Rule == "FR-PPF-G7-31" && i.Severity == "error") &&
              !sellerPartial.Complete && sellerPartial.Issues.Any(i => i.Rule == "BR-FR-CDV-13" && i.Severity == "error") &&
              !reportingPartial.Complete && reportingPartial.Issues.Any(i => i.Rule == "FR-PPF-G7-35" && i.Severity == "error"),
              "French CDAR context checks preserve independent findings when another reference is ambiguous");
        var longFlowId = new string('A', 51);
        var longFlowPeriods = new Dictionary<string, EInvoice.SDK.France.FrenchReportingPeriod15> { [longFlowId] = reportingPeriods["flow-1"] };
        var longFlowResult = EInvoice.SDK.France.FrenchCdar15Supplement.CheckReportingPeriods(Encoding.UTF8.GetBytes(reportingCdar.Replace("flow-1", longFlowId)), longFlowPeriods);
        CheckFrench(longFlowResult.Issues.Any(i => i.Rule == "FR-PPF-G7-34"), "French CDAR reporting transmission identifiers cannot exceed 50 characters");
        var multiReference = irreceivable.Replace("</r:AcknowledgementDocument>", "<a:ReferenceReferencedDocument><a:ProcessConditionCode>200</a:ProcessConditionCode></a:ReferenceReferencedDocument></r:AcknowledgementDocument>");
        var multiReferenceResult = EInvoice.SDK.France.FrenchCdar15Supplement.CheckIrreceivableReference(Encoding.UTF8.GetBytes(multiReference), null, null);
        CheckFrench(!multiReferenceResult.Complete && multiReferenceResult.Issues.Any(i => i.Rule == "BR-FR-CDV-10" && i.Severity == "error"),
              "French CDAR reports invalid references even when another reference lacks transport context");
        CheckFrench(referenceOk.Complete && referenceOk.Issues.Count == 0 && referenceBad.Issues.Any(i => i.Rule == "BR-FR-CDV-10") && !referenceUnknown.Complete,
            "French CDAR validates the SBDH reference against supplied transport context");
        const string ublAmount = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cac:LegalMonetaryTotal><cbc:PayableAmount>12.50</cbc:PayableAmount></cac:LegalMonetaryTotal></Invoice>""";
        var amountOk = EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(ublAmount));
        var amountBad = EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(ublAmount.Replace("12.50", "12.501")));
        CheckFrench(amountOk.Complete && amountOk.Issues.Count == 0 && amountBad.Issues.Any(i => i.Rule == "BR-FR-DEC-01"), "French invoice amount supplement checks UBL payable amount");
        const string ciiAmount = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:SpecifiedTradeSettlementHeaderMonetarySummation><a:DuePayableAmount>123.456</a:DuePayableAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(ciiAmount)).Issues.Any(i => i.Rule == "BR-FR-DEC-01"), "French invoice amount supplement checks CII payable amount");
        const string ciiLineTotals = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeSettlement><a:SpecifiedTradeSettlementLineMonetarySummation><a:LineTotalAmount>10.00</a:LineTotalAmount><a:TaxTotalAmount>2.00</a:TaxTotalAmount><a:GrandTotalAmount>12.00</a:GrandTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var lineTotalsOk = EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(ciiLineTotals));
        var lineTotalsBad = EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(ciiLineTotals.Replace(">2.00<", ">2.001<").Replace(">12.00<", ">12.001<")));
        CheckFrench(lineTotalsOk.Complete && lineTotalsOk.Issues.Count == 0 && lineTotalsBad.Issues.Count(i => i.Rule == "BR-FR-DEC-01") == 2, "French line tax and gross amounts obey the amount precision limit");
        const string precisionInvoice = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:ProfileID>S1</cbc:ProfileID><cac:InvoiceLine><cbc:InvoicedQuantity>1.2345</cbc:InvoicedQuantity><cac:Item><cac:ClassifiedTaxCategory><cbc:Percent>20.00</cbc:Percent></cac:ClassifiedTaxCategory></cac:Item><cac:Price><cbc:PriceAmount>1.123456</cbc:PriceAmount></cac:Price></cac:InvoiceLine></Invoice>""";
        var precisionOk = EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(precisionInvoice));
        var precisionBad = EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(precisionInvoice.Replace("1.2345", "1.23456").Replace("1.123456", "1.1234567").Replace("20.00", "020.00")));
        var negativePrice = precisionInvoice.Replace("1.123456", "-1.123456");
        var negativeOrdinary = EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(negativePrice));
        var negativeBidi = EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(negativePrice.Replace(">S1<", ">S9<")));
        CheckFrench(precisionOk.Complete && precisionOk.Issues.Count == 0 && precisionBad.Issues.Any(i => i.Rule == "BR-FR-DEC-02") &&
              precisionBad.Issues.Any(i => i.Rule == "BR-FR-DEC-03") && precisionBad.Issues.Any(i => i.Rule == "BR-FR-DEC-04") &&
              negativeOrdinary.Issues.Any(i => i.Rule == "BR-FR-DEC-03") && !negativeBidi.Issues.Any(i => i.Rule == "BR-FR-DEC-03"),
              "French quantity, price and VAT-rate precision checks include bidirectional price signs");
        const string ciiPrecision = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeAgreement><a:NetPriceProductTradePrice><a:ChargeAmount>1.123456</a:ChargeAmount><a:BasisQuantity>1.2345</a:BasisQuantity></a:NetPriceProductTradePrice></a:SpecifiedLineTradeAgreement><a:SpecifiedLineTradeDelivery><a:BilledQuantity>1.2345</a:BilledQuantity></a:SpecifiedLineTradeDelivery><a:SpecifiedLineTradeSettlement><a:ApplicableTradeTax><a:RateApplicablePercent>20.00</a:RateApplicablePercent></a:ApplicableTradeTax></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var ciiPrecisionOk = EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(ciiPrecision));
        var ciiPrecisionBad = EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(ciiPrecision.Replace("1.2345", "1.23456").Replace("1.123456", "1.1234567").Replace("20.00", "020.00")));
        CheckFrench(ciiPrecisionOk.Complete && ciiPrecisionOk.Issues.Count == 0 && ciiPrecisionBad.Issues.Count(i => i.Rule == "BR-FR-DEC-02") == 2 &&
              ciiPrecisionBad.Issues.Any(i => i.Rule == "BR-FR-DEC-03") && ciiPrecisionBad.Issues.Any(i => i.Rule == "BR-FR-DEC-04"),
              "French CII billed and price quantities, unit prices and VAT rates use their specified precision");
        var ublOtherRate = precisionInvoice.Replace("<cac:ClassifiedTaxCategory>", "<cac:ClassifiedTaxCategory><cac:TaxScheme><cbc:ID>OTHER</cbc:ID></cac:TaxScheme>").Replace("20.00", "020.00");
        var ciiOtherRate = ciiPrecision.Replace("<a:ApplicableTradeTax>", "<a:ApplicableTradeTax><a:TypeCode>OTHER</a:TypeCode>").Replace("20.00", "020.00");
        CheckFrench(!EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(ublOtherRate)).Issues.Any(i => i.Rule == "BR-FR-DEC-04") &&
              EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(ublOtherRate.Replace(">OTHER<", ">VAT<"))).Issues.Any(i => i.Rule == "BR-FR-DEC-04") &&
              !EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(ciiOtherRate)).Issues.Any(i => i.Rule == "BR-FR-DEC-04") &&
              EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(ciiOtherRate.Replace(">OTHER<", ">VAT<"))).Issues.Any(i => i.Rule == "BR-FR-DEC-04"),
              "French VAT-rate precision excludes explicitly non-VAT taxes in UBL and CII");
        const string ublOtherAmounts = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cac:TaxTotal><cbc:TaxAmount>1.234</cbc:TaxAmount><cac:TaxSubtotal><cbc:TaxableAmount>10.123</cbc:TaxableAmount><cbc:TaxAmount>1.234</cbc:TaxAmount><cac:TaxCategory><cac:TaxScheme><cbc:ID>OTHER</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal></Invoice>""";
        const string ciiOtherAmounts = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:ApplicableTradeTax><a:TypeCode>OTHER</a:TypeCode><a:BasisAmount>10.123</a:BasisAmount><a:CalculatedAmount>1.234</a:CalculatedAmount></a:ApplicableTradeTax></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        CheckFrench(!EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(ublOtherAmounts)).Issues.Any(i => i.Rule == "BR-FR-DEC-01") &&
              EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(ublOtherAmounts.Replace(">OTHER<", ">VAT<"))).Issues.Count(i => i.Rule == "BR-FR-DEC-01") == 3 &&
              !EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(ciiOtherAmounts)).Issues.Any(i => i.Rule == "BR-FR-DEC-01") &&
              EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(ciiOtherAmounts.Replace(">OTHER<", ">VAT<"))).Issues.Count(i => i.Rule == "BR-FR-DEC-01") == 2,
              "French VAT amount precision excludes explicitly non-VAT breakdowns in UBL and CII");
        const string ciiTaxInclusive = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeAgreement><a:NetPriceProductTradePrice><a:IncludedTradeTax><a:GrandTotalAmount>12.123456</a:GrandTotalAmount></a:IncludedTradeTax></a:NetPriceProductTradePrice></a:SpecifiedLineTradeAgreement><a:SpecifiedLineTradeSettlement><a:SpecifiedTradeAllowanceCharge><a:CategoryTradeTax><a:GrandTotalAmount>5.00</a:GrandTotalAmount></a:CategoryTradeTax></a:SpecifiedTradeAllowanceCharge></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var taxInclusiveOk = EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(ciiTaxInclusive));
        var taxInclusiveBad = EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(ciiTaxInclusive.Replace("12.123456", "12.1234567").Replace(">5.00<", ">5.001<")));
        CheckFrench(taxInclusiveOk.Complete && taxInclusiveOk.Issues.Count == 0 && taxInclusiveBad.Issues.Any(i => i.Rule == "BR-FR-DEC-01") && taxInclusiveBad.Issues.Any(i => i.Rule == "BR-FR-DEC-03"), "French tax-inclusive allowances and unit prices use their respective precision");
        const string exemption = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cac:TaxTotal><cac:TaxSubtotal><cac:TaxCategory><cbc:TaxExemptionReasonCode>VATEX-FR-CNWVAT</cbc:TaxExemptionReasonCode></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal></Invoice>""";
        var exemptionBad = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(exemption));
        var longVatReason = exemption.Replace("<cac:TaxCategory>", "<cac:TaxCategory><cbc:TaxExemptionReason>" + new string('A', 1025) + "</cbc:TaxExemptionReason><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15TextLimits.Check(Encoding.UTF8.GetBytes(longVatReason)).Issues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-BT-120") &&
                    !EInvoice.SDK.France.FrenchInvoice15TextLimits.Check(Encoding.UTF8.GetBytes(longVatReason.Replace(">VAT<", ">OTH<"))).Issues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-BT-120"),
            "French VAT exemption text limit excludes explicitly non-VAT taxes");
        var exemptionAllowed = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(exemption.Replace(">380<", ">381<")));
        CheckFrench(exemptionBad.Complete && exemptionBad.Issues.Any(i => i.Rule == "BR-FR-CO-18") && exemptionAllowed.Issues.Count == 0, "French VAT credit-note exemption is restricted by document type");
        var unknownFranchise = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(exemption), requireFranchiseContext: true);
        var knownNonFranchise = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(exemption), sellerInFranchise: false, requireFranchiseContext: true);
        CheckFrench(!unknownFranchise.Complete && unknownFranchise.Issues.Any(i => i.Rule == "BR-FR-CO-18") && knownNonFranchise.Complete,
            "French VAT franchise status remains incomplete when unknown without suppressing independent findings");
        var franchise = exemption.Replace("VATEX-FR-CNWVAT", "VATEX-FR-FRANCHISE").Replace("<cac:TaxCategory>", "<cac:TaxCategory><cbc:ID>E</cbc:ID>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(franchise)).Issues.Any(i => i.Rule == "BR-FR-CO-16"), "French franchise without a VAT number requires the seller fiscal identifier");
        var conflictingFranchiseStatus = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(franchise), sellerInFranchise: false, requireFranchiseContext: true);
        CheckFrench(!conflictingFranchiseStatus.Complete && conflictingFranchiseStatus.Issues.Any(i => i.Message.Contains("conflicts", StringComparison.Ordinal)),
            "French VAT franchise context must agree with the invoice exemption code");
        const string routingAndNote = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cbc:Note>#BAR#B2B</cbc:Note><cac:AccountingCustomerParty><cac:Party><cac:PartyIdentification><cbc:ID schemeID="0224">ROUTE_1.test</cbc:ID></cac:PartyIdentification></cac:Party></cac:AccountingCustomerParty></Invoice>""";
        var maximumFrenchNote = routingAndNote.Replace("#BAR#B2B", "#AAI#" + string.Concat(Enumerable.Repeat("😀", 1024)));
        var excessiveFrenchNote = routingAndNote.Replace("#BAR#B2B", "#AAI#" + string.Concat(Enumerable.Repeat("😀", 1025)));
        CheckFrench(!EInvoice.SDK.France.FrenchInvoice15NotesSupplement.Check(Encoding.UTF8.GetBytes(maximumFrenchNote)).Issues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-BT-22") &&
                    EInvoice.SDK.France.FrenchInvoice15NotesSupplement.Check(Encoding.UTF8.GetBytes(excessiveFrenchNote)).Issues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-BT-22"),
            "French invoice note limit counts Unicode characters without the UBL subject prefix");
        var excessiveLineNote = routingAndNote.Replace("</Invoice>", "<cac:InvoiceLine><cbc:Note>" + new string('A', 1025) + "</cbc:Note></cac:InvoiceLine></Invoice>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15NotesSupplement.Check(Encoding.UTF8.GetBytes(excessiveLineNote)).Issues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-BT-127"),
            "French invoice line notes have their own length limit");
        var maximumItemName = routingAndNote.Replace("</Invoice>", "<cac:InvoiceLine><cac:Item><cbc:Name>" + new string('A', 255) + "</cbc:Name></cac:Item></cac:InvoiceLine></Invoice>");
        var excessiveItemName = maximumItemName.Replace(new string('A', 255), new string('A', 256));
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15TextLimits.Check(Encoding.UTF8.GetBytes(maximumItemName)).Issues.Count == 0 &&
                    EInvoice.SDK.France.FrenchInvoice15TextLimits.Check(Encoding.UTF8.GetBytes(excessiveItemName)).Issues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-BT-153"),
            "French item name length is bounded at 255 characters");
        var longDeliveryPostalCode = routingAndNote.Replace("</Invoice>", "<cac:Delivery><cac:DeliveryLocation><cac:Address><cbc:PostalZone>12345678901</cbc:PostalZone></cac:Address></cac:DeliveryLocation></cac:Delivery></Invoice>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15TextLimits.Check(Encoding.UTF8.GetBytes(longDeliveryPostalCode)).Issues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-BT-78"),
            "French delivery postal code has a ten-character limit");
        var longLineDelivery = routingAndNote.Replace("</Invoice>", "<cac:InvoiceLine><cac:Delivery><cac:DeliveryLocation><cac:Address><cbc:PostalZone>12345678901</cbc:PostalZone></cac:Address></cac:DeliveryLocation><cac:DeliveryParty><cac:PartyName><cbc:Name>" + new string('A', 101) + "</cbc:Name></cac:PartyName></cac:DeliveryParty></cac:Delivery></cac:InvoiceLine></Invoice>");
        var longLineDeliveryIssues = EInvoice.SDK.France.FrenchInvoice15TextLimits.Check(Encoding.UTF8.GetBytes(longLineDelivery)).Issues;
        CheckFrench(longLineDeliveryIssues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-EXT-FR-FE-149") && longLineDeliveryIssues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-EXT-FR-FE-155"),
            "French line delivery name and postal code have separate length limits");
        var longSellerVat = routingAndNote.Replace("</Invoice>", "<cac:AccountingSupplierParty><cac:Party><cac:PartyTaxScheme><cbc:CompanyID>1234567890123456789</cbc:CompanyID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:PartyTaxScheme></cac:Party></cac:AccountingSupplierParty></Invoice>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15TextLimits.Check(Encoding.UTF8.GetBytes(longSellerVat)).Issues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-BT-31") &&
                    !EInvoice.SDK.France.FrenchInvoice15TextLimits.Check(Encoding.UTF8.GetBytes(longSellerVat.Replace(">VAT<", ">OTH<"))).Issues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-BT-31"),
            "French VAT identifier length applies to VAT registrations only");
        var ambiguousLifecycleXml = routingAndNote.Replace("<cac:PartyIdentification>", "<cbc:EndpointID>one</cbc:EndpointID><cbc:EndpointID>two</cbc:EndpointID><cac:PartyIdentification>");
        var ambiguousLifecycle = EInvoice.SDK.France.FrenchInvoice15RoutingSupplement.CheckLifecycleAddresses(Encoding.UTF8.GetBytes(ambiguousLifecycleXml), true);
        CheckFrench(!ambiguousLifecycle.Complete && ambiguousLifecycle.Issues.Any(i => i.Rule == "BR-FR-13") && !ambiguousLifecycle.Issues.Any(i => i.Rule == "BR-FR-12"),
            "French lifecycle address check retains an independent missing seller address");
        var reviewedNotesXml = routingAndNote.Replace("<cbc:Note>#BAR#B2B</cbc:Note>", "<cbc:Note>#PMT#reviewed</cbc:Note><cbc:Note>#PMD#reviewed</cbc:Note><cbc:Note>#AAB#reviewed</cbc:Note>");
        var requiredNoteReview = new Dictionary<string, bool> { ["PMT"] = true, ["PMD"] = false, ["AAB"] = true };
        var requiredNoteResult = EInvoice.SDK.France.FrenchInvoice15NotesSupplement.CheckRequiredContent(Encoding.UTF8.GetBytes(reviewedNotesXml), requiredNoteReview);
        var partialNoteResult = EInvoice.SDK.France.FrenchInvoice15NotesSupplement.CheckRequiredContent(Encoding.UTF8.GetBytes(reviewedNotesXml), new Dictionary<string, bool> { ["PMD"] = false });
        CheckFrench(requiredNoteResult.Complete && requiredNoteResult.Issues.Any(i => i.Rule == "BR-FR-05") &&
                    !partialNoteResult.Complete && partialNoteResult.Issues.Any(i => i.Rule == "BR-FR-05"), "French mandatory note content uses explicit reviewed evidence");
        var ublPayeeBusiness = routingAndNote.Replace("</Invoice>", "<cac:PayeeParty><cbc:EndpointID schemeID=\"0225\">bad/address</cbc:EndpointID><cac:PartyIdentification><cbc:ID schemeID=\"0231\">123456789</cbc:ID></cac:PartyIdentification></cac:PayeeParty></Invoice>");
        var ublPayeeBusinessResult = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(ublPayeeBusiness));
        CheckFrench(ublPayeeBusinessResult.Issues.Any(i => i.Rule == "BR-FR-23") && ublPayeeBusinessResult.Issues.Any(i => i.Rule == "BR-FR-CO-11"),
              "French UBL payee parties use the same endpoint and private-identifier rules");
        var ublDeliverySiret = routingAndNote.Replace("</Invoice>", "<cac:Delivery><cac:DeliveryLocation><cbc:ID schemeID=\"0009\">12345678900001</cbc:ID></cac:DeliveryLocation></cac:Delivery></Invoice>");
        var deliverySiretUnknown = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(ublDeliverySiret));
        var deliverySiretInvalid = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(ublDeliverySiret.Replace("12345678900001", "1234567890000X")));
        var knownDeliverySiren = new Dictionary<string, string> { ["12345678900001"] = "123456789" };
        var wrongDeliverySiren = new Dictionary<string, string> { ["12345678900001"] = "987654321" };
        var deliverySiretMatched = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(ublDeliverySiret), deliverySirens: knownDeliverySiren);
        var deliverySiretMismatch = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(ublDeliverySiret), deliverySirens: wrongDeliverySiren);
        CheckFrench(!deliverySiretUnknown.Complete && !deliverySiretUnknown.Issues.Any(i => i.Rule == "BR-FR-09" && i.Severity == "error") &&
              deliverySiretInvalid.Issues.Any(i => i.Rule == "BR-FR-09" && i.Severity == "error") && deliverySiretMatched.Complete &&
              !deliverySiretMatched.Issues.Any(i => i.Rule == "BR-FR-09") && deliverySiretMismatch.Issues.Any(i => i.Rule == "BR-FR-09" && i.Severity == "error"),
              "French delivery SIRET length is checked without guessing the delivery party's legal SIREN");
        const string ciiDeliverySiret = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocument><a:TypeCode>380</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeDelivery><a:ShipToTradeParty><a:GlobalID schemeID="0009">12345678900001</a:GlobalID></a:ShipToTradeParty></a:ApplicableHeaderTradeDelivery></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var ciiDeliveryUnknown = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(ciiDeliverySiret));
        var ciiDeliveryInvalid = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(ciiDeliverySiret.Replace("12345678900001", "1234567890000X")));
        var ciiDeliveryMatched = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(ciiDeliverySiret), deliverySirens: knownDeliverySiren);
        CheckFrench(!ciiDeliveryUnknown.Complete && !ciiDeliveryUnknown.Issues.Any(i => i.Rule == "BR-FR-09" && i.Severity == "error") &&
              ciiDeliveryInvalid.Issues.Any(i => i.Rule == "BR-FR-09" && i.Severity == "error") && ciiDeliveryMatched.Complete,
              "French CII delivery SIRET checks do not infer an unmapped legal SIREN");
        var ublAgentBusiness = routingAndNote.Replace("<cac:PartyIdentification><cbc:ID schemeID=\"0224\">ROUTE_1.test</cbc:ID></cac:PartyIdentification>",
            "<cac:AgentParty><cbc:EndpointID schemeID=\"0225\">bad/address</cbc:EndpointID><cac:PartyIdentification><cbc:ID schemeID=\"0231\">123456789</cbc:ID></cac:PartyIdentification></cac:AgentParty>");
        var ublAgentBusinessResult = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(ublAgentBusiness));
        CheckFrench(ublAgentBusinessResult.Issues.Any(i => i.Rule == "BR-FR-23") && ublAgentBusinessResult.Issues.Any(i => i.Rule == "BR-FR-CO-11"),
              "French UBL agent parties use the same endpoint and private-identifier rules");
        var requiredNotesInvoice = routingAndNote.Replace("<cbc:Note>#BAR#B2B</cbc:Note>", "<cbc:Note>#PMT#40 EUR</cbc:Note><cbc:Note>#PMD#penalty</cbc:Note><cbc:Note>#AAB#discount</cbc:Note>");
        var frenchIdentity = routingAndNote.Replace("<cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode>", "<cbc:ProfileID>B1</cbc:ProfileID><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode>");
        var identityGood = EInvoice.SDK.France.FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(frenchIdentity));
        var identityBad = EInvoice.SDK.France.FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(frenchIdentity.Replace(">B1<", ">B3<").Replace(">380<", ">999<")));
        CheckFrench(identityGood.Complete && !identityGood.Issues.Any(i => i.Rule is "BR-FR-04" or "BR-FR-08") && identityBad.Issues.Any(i => i.Rule == "BR-FR-04") && identityBad.Issues.Any(i => i.Rule == "BR-FR-08"), "French document type and framework use the exact allowed values");
        var idTooLong = frenchIdentity.Replace("<cbc:ProfileID>", "<cbc:ID>" + new string('A', 36) + "</cbc:ID><cbc:ProfileID>");
        var idBadCharacter = frenchIdentity.Replace("<cbc:ProfileID>", "<cbc:ID>invalid.id</cbc:ID><cbc:ProfileID>");
        var idGood = frenchIdentity.Replace("<cbc:ProfileID>", "<cbc:ID>A_1+2/3-4</cbc:ID><cbc:ProfileID>");
        var oldDate = frenchIdentity.Replace("<cbc:ProfileID>", "<cbc:IssueDate>1999-12-31</cbc:IssueDate><cbc:ProfileID>");
        var validDate = frenchIdentity.Replace("<cbc:ProfileID>", "<cbc:IssueDate>2000-01-01</cbc:IssueDate><cbc:ProfileID>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(oldDate)).Issues.Any(i => i.Rule == "BR-FR-03") &&
              !EInvoice.SDK.France.FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(validDate)).Issues.Any(i => i.Rule == "BR-FR-03"),
              "French invoice issue dates observe the minimum year");
        var oldDelivery = frenchIdentity.Replace("</Invoice>", "<cac:InvoiceLine><cac:Delivery><cbc:ActualDeliveryDate>2100-01-01</cbc:ActualDeliveryDate></cac:Delivery></cac:InvoiceLine></Invoice>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(oldDelivery)).Issues.Any(i => i.Rule == "BR-FR-03") &&
              EInvoice.SDK.France.FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(oldDelivery.Replace("2100-01-01", "2099-12-31"))).Issues.Count == 0,
              "French line delivery dates observe the maximum year");
        var mixedDates = oldDelivery.Replace("</Invoice>", "<cbc:DueDate>invalid</cbc:DueDate></Invoice>");
        var mixedDateResult = EInvoice.SDK.France.FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(mixedDates));
        CheckFrench(!mixedDateResult.Complete && mixedDateResult.Issues.Any(i => i.Rule == "BR-FR-03"),
              "French date checks retain independent findings when another date cannot be interpreted");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(idTooLong)).Issues.Any(i => i.Rule == "BR-FR-01") &&
              EInvoice.SDK.France.FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(idBadCharacter)).Issues.Any(i => i.Rule == "BR-FR-02") &&
              !EInvoice.SDK.France.FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(idGood)).Issues.Any(i => i.Rule is "BR-FR-01" or "BR-FR-02"),
              "French invoice identifiers enforce length and allowed characters");
        var priorInvoice = frenchIdentity.Replace("</Invoice>", "<cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>" + new string('A', 36) + "</cbc:ID></cac:InvoiceDocumentReference></cac:BillingReference></Invoice>");
        var priorTooLong = EInvoice.SDK.France.FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(priorInvoice));
        var priorAtLimit = EInvoice.SDK.France.FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(priorInvoice.Replace(new string('A', 36), new string('A', 35))));
        CheckFrench(priorTooLong.Issues.Any(i => i.Rule == "BR-FR-01") && !priorAtLimit.Issues.Any(i => i.Rule == "BR-FR-01"),
              "French preceding invoice identifiers respect the 35-character limit");
        const string ciiPriorIdentity = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocumentContext><a:BusinessProcessSpecifiedDocumentContextParameter><a:ID>B1</a:ID></a:BusinessProcessSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:ExchangedDocument><a:TypeCode>380</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:InvoiceReferencedDocument><a:IssuerAssignedID>PRIOR_ID</a:IssuerAssignedID></a:InvoiceReferencedDocument></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var ciiPriorTooLong = EInvoice.SDK.France.FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(ciiPriorIdentity.Replace("PRIOR_ID", new string('B', 36))));
        var ciiPriorAtLimit = EInvoice.SDK.France.FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(ciiPriorIdentity.Replace("PRIOR_ID", new string('B', 35))));
        CheckFrench(ciiPriorTooLong.Issues.Any(i => i.Rule == "BR-FR-01") && !ciiPriorAtLimit.Issues.Any(i => i.Rule == "BR-FR-01"),
              "French CII preceding invoice identifiers respect the 35-character limit");
        var ublLinePrior = priorInvoice.Replace("<cac:BillingReference>", "<cac:InvoiceLine><cac:BillingReference>")
            .Replace("</cac:BillingReference>", "</cac:BillingReference></cac:InvoiceLine>");
        var ciiLinePrior = ciiPriorIdentity.Replace("<a:ApplicableHeaderTradeSettlement>", "<a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeSettlement>")
            .Replace("</a:ApplicableHeaderTradeSettlement>", "</a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem>")
            .Replace("PRIOR_ID", new string('B', 36));
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(ublLinePrior)).Issues.Any(i => i.Rule == "BR-FR-01") &&
              EInvoice.SDK.France.FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(ciiLinePrior)).Issues.Any(i => i.Rule == "BR-FR-01"),
              "French line-level preceding invoice identifiers respect the 35-character limit in UBL and CII");
        var notesGood = EInvoice.SDK.France.FrenchInvoice15NotesSupplement.Check(Encoding.UTF8.GetBytes(requiredNotesInvoice));
        var notesMissing = EInvoice.SDK.France.FrenchInvoice15NotesSupplement.Check(Encoding.UTF8.GetBytes(routingAndNote));
        var notesDuplicate = EInvoice.SDK.France.FrenchInvoice15NotesSupplement.Check(Encoding.UTF8.GetBytes(requiredNotesInvoice.Replace("<cbc:Note>#AAB#discount</cbc:Note>", "<cbc:Note>#AAB#discount</cbc:Note><cbc:Note>#AAB#second</cbc:Note>")));
        CheckFrench(notesGood.Complete && notesGood.Issues.Count == 0 && notesMissing.Issues.Any(i => i.Rule == "BR-FR-05") && notesDuplicate.Issues.Any(i => i.Rule == "BR-FR-06"), "French mandatory note subjects are present and unique");
        var businessOk = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(routingAndNote));
        const string vatCategory = "<cac:TaxTotal><cac:TaxSubtotal><cac:TaxCategory><cbc:ID>S</cbc:ID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal>";
        var vatCategoryInvoice = routingAndNote.Replace("</Invoice>", vatCategory + "</Invoice>");
        var vatCategoryGood = EInvoice.SDK.France.FrenchVatCategory15Supplement.Check(Encoding.UTF8.GetBytes(vatCategoryInvoice));
        var vatCategoryBad = EInvoice.SDK.France.FrenchVatCategory15Supplement.Check(Encoding.UTF8.GetBytes(vatCategoryInvoice.Replace("<cbc:ID>S</cbc:ID>", "<cbc:ID>L</cbc:ID>")));
        var otherTax = EInvoice.SDK.France.FrenchVatCategory15Supplement.Check(Encoding.UTF8.GetBytes(vatCategoryInvoice.Replace("<cbc:ID>S</cbc:ID>", "<cbc:ID>L</cbc:ID>").Replace("<cbc:ID>VAT</cbc:ID>", "<cbc:ID>OTHER</cbc:ID>")));
        CheckFrench(vatCategoryGood.Complete && vatCategoryGood.Issues.Count == 0 && vatCategoryBad.Issues.Any(i => i.Rule == "BR-FR-15") && otherTax.Issues.Count == 0,
              "French VAT categories are restricted without treating other taxes as VAT");
        var vatDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"invoiceType":["380"],"taxType":["VAT","OTHER"],"vatCategory":["S"]}}""");
        var vatLists = EInvoice.SDK.France.French15CodeLists.Load(vatDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(vatDescriptor)));
        var otherTaxCodes = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(vatCategoryInvoice.Replace("<cbc:ID>S</cbc:ID>", "<cbc:ID>L</cbc:ID>").Replace("<cbc:ID>VAT</cbc:ID>", "<cbc:ID>OTHER</cbc:ID>")), vatLists);
        CheckFrench(!otherTaxCodes.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-vatCategory"), "French VAT code lists do not classify a different explicit tax type as VAT");
        var typeDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"invoiceType":["380"],"taxType":["VAT"]}}""");
        var typeLists = EInvoice.SDK.France.French15CodeLists.Load(typeDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(typeDescriptor)));
        var lineTaxTypeInvoice = routingAndNote.Replace("</Invoice>", "<cac:InvoiceLine><cac:Item><cac:ClassifiedTaxCategory><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:ClassifiedTaxCategory></cac:Item></cac:InvoiceLine></Invoice>");
        var lineTaxTypeBad = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(lineTaxTypeInvoice.Replace("<cbc:ID>VAT</cbc:ID>", "<cbc:ID>OTHER</cbc:ID>")), typeLists);
        CheckFrench(lineTaxTypeBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-taxType"), "French VAT type code lists apply to line tax categories");
        const string readableAttachment = "<cac:AdditionalDocumentReference><cbc:DocumentDescription>LISIBLE</cbc:DocumentDescription></cac:AdditionalDocumentReference>";
        var duplicateReadable = routingAndNote.Replace("</Invoice>", readableAttachment + readableAttachment + "</Invoice>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(duplicateReadable)).Issues.Any(i => i.Rule == "BR-FR-18") &&
              !EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(routingAndNote.Replace("</Invoice>", readableAttachment + "</Invoice>"))).Issues.Any(i => i.Rule == "BR-FR-18"),
              "French invoice has at most one readable supporting document");
        var businessBad = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(routingAndNote.Replace("#BAR#B2B", "#BAR#OTHER").Replace("ROUTE_1.test", "ROUTE/1")));
        var conflictingNotes = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(routingAndNote.Replace("<cbc:Note>#BAR#B2B</cbc:Note>", "<cbc:Note>#BAR#B2B</cbc:Note><cbc:Note>#BAR#B2CINT</cbc:Note>")));
        CheckFrench(conflictingNotes.Issues.Any(i => i.Rule == "BR-FR-31"), "French BAR processing notes cannot conflict");
        var duplicateObjects = routingAndNote.Replace("</Invoice>", "<cac:AdditionalDocumentReference><cbc:ID schemeID=\"AFL\">1</cbc:ID></cac:AdditionalDocumentReference><cac:AdditionalDocumentReference><cbc:ID schemeID=\"AFL\">2</cbc:ID></cac:AdditionalDocumentReference><cac:InvoiceLine><cac:DocumentReference><cbc:ID schemeID=\"AVV\">3</cbc:ID></cac:DocumentReference><cac:DocumentReference><cbc:ID schemeID=\"AVV\">4</cbc:ID></cac:DocumentReference></cac:InvoiceLine></Invoice>");
        var duplicateObjectResult = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(duplicateObjects));
        CheckFrench(duplicateObjectResult.Issues.Any(i => i.Rule == "BR-FR-29") && duplicateObjectResult.Issues.Any(i => i.Rule == "BR-FR-30") &&
              !businessOk.Issues.Any(i => i.Rule is "BR-FR-29" or "BR-FR-30"), "French invoiced-object identifiers are unique per header and line");
        CheckFrench(businessOk.Complete && businessOk.Issues.Count == 0 && businessBad.Issues.Any(i => i.Rule == "BR-FR-20") && businessBad.Issues.Any(i => i.Rule == "BR-FR-24"), "French processing notes and routing identifiers use the 1.5 values");
        var routingTooLong = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(routingAndNote.Replace("ROUTE_1.test", new string('A', 101))));
        CheckFrench(routingTooLong.Issues.Any(i => i.Rule == "BR-FR-26"), "French routing identifiers respect the length limit");
        const string partyIds = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cac:AccountingSupplierParty><cac:Party><cac:PartyIdentification><cbc:ID schemeID="0009">12345678900012</cbc:ID></cac:PartyIdentification><cac:PartyLegalEntity><cbc:CompanyID schemeID="0002">123456789</cbc:CompanyID></cac:PartyLegalEntity></cac:Party></cac:AccountingSupplierParty><cac:AccountingCustomerParty><cac:Party><cac:PartyIdentification><cbc:ID schemeID="0224">ROUTE</cbc:ID></cac:PartyIdentification></cac:Party></cac:AccountingCustomerParty></Invoice>""";
        var partiesOk = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(partyIds));
        var missingLifecycleAddresses = EInvoice.SDK.France.FrenchInvoice15RoutingSupplement.CheckLifecycleAddresses(Encoding.UTF8.GetBytes(partyIds), true);
        var ignoredLifecycleAddresses = EInvoice.SDK.France.FrenchInvoice15RoutingSupplement.CheckLifecycleAddresses(Encoding.UTF8.GetBytes(partyIds), false);
        CheckFrench(missingLifecycleAddresses.Issues.Any(i => i.Rule == "BR-FR-12") && missingLifecycleAddresses.Issues.Any(i => i.Rule == "BR-FR-13") &&
              ignoredLifecycleAddresses.Complete && ignoredLifecycleAddresses.Issues.Count == 0 &&
              !EInvoice.SDK.France.FrenchInvoice15RoutingSupplement.CheckLifecycleAddresses(Encoding.UTF8.GetBytes(partyIds), null).Complete,
              "French lifecycle addresses depend on the supplied transport context");
        var buyerRoute = partyIds.Replace("<cac:AccountingCustomerParty><cac:Party>", "<cac:AccountingCustomerParty><cac:Party><cbc:EndpointID schemeID=\"0225\">987654321_DEP</cbc:EndpointID><cac:PartyLegalEntity><cbc:CompanyID schemeID=\"0002\">987654321</cbc:CompanyID></cac:PartyLegalEntity>");
        var directoryGood = EInvoice.SDK.France.FrenchInvoice15DirectorySupplement.Check(Encoding.UTF8.GetBytes(buyerRoute), true, true, true);
        var directoryBad = EInvoice.SDK.France.FrenchInvoice15DirectorySupplement.Check(Encoding.UTF8.GetBytes(buyerRoute), true, false, true);
        var directoryUnknown = EInvoice.SDK.France.FrenchInvoice15DirectorySupplement.Check(Encoding.UTF8.GetBytes(buyerRoute), null, true, true);
        CheckFrench(directoryGood.Complete && directoryGood.Issues.Count == 0 && directoryBad.Issues.Any(i => i.Rule == "BR-FR-11") && !directoryUnknown.Complete,
              "French directory checks distinguish active, inactive and unavailable party evidence");
        var routeOk = EInvoice.SDK.France.FrenchInvoice15RoutingSupplement.Check(Encoding.UTF8.GetBytes(buyerRoute), true);
        var routeBad = EInvoice.SDK.France.FrenchInvoice15RoutingSupplement.Check(Encoding.UTF8.GetBytes(buyerRoute.Replace("987654321_DEP", "123456789_DEP")), true);
        var noBuyerAddress = EInvoice.SDK.France.FrenchInvoice15RoutingSupplement.Check(Encoding.UTF8.GetBytes(partyIds), true);
        CheckFrench(routeOk.Complete && routeOk.Issues.Count == 0 && routeBad.Issues.Any(i => i.Rule == "BR-FR-21") &&
              noBuyerAddress.Complete && noBuyerAddress.Issues.Any(i => i.Rule == "BR-FR-21") &&
              !EInvoice.SDK.France.FrenchInvoice15RoutingSupplement.Check(Encoding.UTF8.GetBytes(buyerRoute)).Complete,
              "French buyer routing uses B2B context and the buyer's SIREN");
        var sellerRoute = buyerRoute.Replace(">380</cbc:InvoiceTypeCode>", ">389</cbc:InvoiceTypeCode>")
            .Replace("<cac:AccountingSupplierParty><cac:Party>", "<cac:AccountingSupplierParty><cac:Party><cbc:EndpointID schemeID=\"0225\">123456789_DEP</cbc:EndpointID>");
        var sellerRouteOk = EInvoice.SDK.France.FrenchInvoice15RoutingSupplement.Check(Encoding.UTF8.GetBytes(sellerRoute), true);
        var sellerRouteBad = EInvoice.SDK.France.FrenchInvoice15RoutingSupplement.Check(Encoding.UTF8.GetBytes(sellerRoute.Replace("123456789_DEP", "987654321_DEP")), true);
        CheckFrench(sellerRouteOk.Complete && sellerRouteOk.Issues.Count == 0 && sellerRouteBad.Issues.Any(i => i.Rule == "BR-FR-22"),
              "French self-billing routing uses the seller's SIREN");
        var invalidEndpoint = partyIds.Replace("<cac:PartyLegalEntity>", "<cbc:EndpointID schemeID=\"0225\">" + new string('A', 125) + "/</cbc:EndpointID><cac:PartyLegalEntity>");
        var endpointIssues = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(invalidEndpoint));
        CheckFrench(endpointIssues.Issues.Any(i => i.Rule == "BR-FR-23") && endpointIssues.Issues.Any(i => i.Rule == "BR-FR-25"),
            "French UBL electronic addresses enforce scheme characters and length");
        var partiesBad = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(partyIds.Replace("12345678900012", "99945678900012").Replace("</cac:AccountingCustomerParty>", "</cac:AccountingCustomerParty><cac:TaxRepresentativeParty><cac:PartyIdentification><cbc:ID schemeID=\"0231\">123456789</cbc:ID><cbc:ID schemeID=\"0231\">987654321</cbc:ID></cac:PartyIdentification></cac:TaxRepresentativeParty>")));
        CheckFrench(partiesOk.Complete && partiesOk.Issues.Count == 0 && partiesBad.Issues.Any(i => i.Rule == "BR-FR-09") &&
              partiesBad.Issues.Any(i => i.Rule == "BR-FR-CO-10") && partiesBad.Issues.Any(i => i.Rule == "BR-FR-CO-11"),
              "French party identifiers enforce SIRET, distinct schemes and seller-only 0231");
        const string ciiHeaderSeller = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocument><a:TypeCode>380</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeAgreement><a:SellerTradeParty><a:GlobalID schemeID="0231">123456789</a:GlobalID></a:SellerTradeParty></a:ApplicableHeaderTradeAgreement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var ciiLongText = ciiHeaderSeller.Replace("</r:SupplyChainTradeTransaction>",
            "<a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:IncludedNote><a:Content>" + new string('A', 1025) + "</a:Content></a:IncludedNote></a:AssociatedDocumentLineDocument><a:SpecifiedTradeProduct><a:Name>" + new string('B', 256) + "</a:Name></a:SpecifiedTradeProduct></a:IncludedSupplyChainTradeLineItem><a:ApplicableHeaderTradeDelivery><a:ShipToTradeParty><a:PostalTradeAddress><a:PostcodeCode>12345678901</a:PostcodeCode></a:PostalTradeAddress></a:ShipToTradeParty></a:ApplicableHeaderTradeDelivery></r:SupplyChainTradeTransaction>");
        var ciiTextIssues = EInvoice.SDK.France.FrenchInvoice15TextLimits.Check(Encoding.UTF8.GetBytes(ciiLongText)).Issues;
        CheckFrench(ciiTextIssues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-BT-153") && ciiTextIssues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-BT-78") &&
                    EInvoice.SDK.France.FrenchInvoice15NotesSupplement.Check(Encoding.UTF8.GetBytes(ciiLongText)).Issues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-BT-127"),
            "French CII mapped item, delivery and line-note text limits");
        var ciiExtendedText = ciiHeaderSeller.Replace("</r:SupplyChainTradeTransaction>",
            "<a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeDelivery><a:ShipToTradeParty><a:PostalTradeAddress><a:PostcodeCode>12345678901</a:PostcodeCode></a:PostalTradeAddress></a:ShipToTradeParty></a:SpecifiedLineTradeDelivery><a:SpecifiedLineTradeSettlement><a:ApplicableTradeTax><a:TypeCode>VAT</a:TypeCode><a:ExemptionReason>" + new string('A', 1025) + "</a:ExemptionReason></a:ApplicableTradeTax></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction>");
        var ciiExtendedTextIssues = EInvoice.SDK.France.FrenchInvoice15TextLimits.Check(Encoding.UTF8.GetBytes(ciiExtendedText)).Issues;
        CheckFrench(ciiExtendedTextIssues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-EXT-FR-FE-155") && ciiExtendedTextIssues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-EXT-FR-FE-178"),
            "French CII line delivery and VAT exemption text limits");
        var ciiLongVat = ciiHeaderSeller.Replace("</a:SellerTradeParty>", "<a:SpecifiedTaxRegistration><a:ID schemeID=\"VA\">1234567890123456789</a:ID></a:SpecifiedTaxRegistration></a:SellerTradeParty>")
            .Replace("</r:SupplyChainTradeTransaction>", "<a:ApplicableHeaderTradeSettlement><a:ApplicableTradeTax><a:TypeCode>VAT</a:TypeCode><a:ExemptionReason>" + new string('A', 1025) + "</a:ExemptionReason></a:ApplicableTradeTax></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction>");
        var ciiLongVatIssues = EInvoice.SDK.France.FrenchInvoice15TextLimits.Check(Encoding.UTF8.GetBytes(ciiLongVat)).Issues;
        CheckFrench(ciiLongVatIssues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-BT-31") && ciiLongVatIssues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-BT-120"),
            "French CII mapped VAT identifier and exemption reason limits");
        var ciiDueDate = ciiHeaderSeller.Replace("</r:SupplyChainTradeTransaction>", "<a:ApplicableHeaderTradeSettlement><a:SpecifiedTradePaymentTerms><a:DueDateDateTime><u:DateTimeString xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\" format=\"102\">19991231</u:DateTimeString></a:DueDateDateTime></a:SpecifiedTradePaymentTerms></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(ciiDueDate)).Issues.Any(i => i.Rule == "BR-FR-03") &&
              EInvoice.SDK.France.FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(ciiDueDate.Replace("19991231", "20000101"))).Issues.Count == 0,
              "French CII payment due dates observe the minimum year");
        var ciiSelfBillingRoute = ciiHeaderSeller.Replace(">380</a:TypeCode>", ">389</a:TypeCode>").Replace("</a:SellerTradeParty>",
            "<a:SpecifiedLegalOrganization><a:ID schemeID=\"0002\">123456789</a:ID></a:SpecifiedLegalOrganization><a:URIUniversalCommunication><a:URIID schemeID=\"0225\">123456789_DEP</a:URIID></a:URIUniversalCommunication></a:SellerTradeParty>");
        var ciiRoutingOk = EInvoice.SDK.France.FrenchInvoice15RoutingSupplement.Check(Encoding.UTF8.GetBytes(ciiSelfBillingRoute), true);
        var ciiRoutingBad = EInvoice.SDK.France.FrenchInvoice15RoutingSupplement.Check(Encoding.UTF8.GetBytes(ciiSelfBillingRoute.Replace("123456789_DEP", "000000000_DEP")), true);
        CheckFrench(ciiRoutingOk.Complete && ciiRoutingOk.Issues.Count == 0 && ciiRoutingBad.Issues.Any(i => i.Rule == "BR-FR-22"),
              "French CII self-billing routing uses the seller's SIREN");
        var ciiInvalidEndpoint = ciiHeaderSeller.Replace("</a:SellerTradeParty>", "<a:URIUniversalCommunication><a:URIID schemeID=\"0225\">BAD/ENDPOINT</a:URIID></a:URIUniversalCommunication></a:SellerTradeParty>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(ciiInvalidEndpoint)).Issues.Any(i => i.Rule == "BR-FR-23"),
            "French CII electronic addresses enforce scheme characters");
        const string ciiObject = "<a:AdditionalReferencedDocument><a:IssuerAssignedID>1</a:IssuerAssignedID><a:ReferenceTypeCode>AFL</a:ReferenceTypeCode></a:AdditionalReferencedDocument>";
        var ciiDuplicateObjects = ciiHeaderSeller.Replace("</a:ApplicableHeaderTradeAgreement>", ciiObject + ciiObject + "</a:ApplicableHeaderTradeAgreement>")
            .Replace("</r:SupplyChainTradeTransaction>", "<a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeSettlement>" + ciiObject + ciiObject + "</a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction>");
        var ciiObjectResult = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(ciiDuplicateObjects));
        CheckFrench(ciiObjectResult.Issues.Any(i => i.Rule == "BR-FR-29") && ciiObjectResult.Issues.Any(i => i.Rule == "BR-FR-30"), "French CII object schemes are unique at each level");
        var ciiSeparateLines = ciiHeaderSeller.Replace("</r:SupplyChainTradeTransaction>",
            "<a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeSettlement>" + ciiObject + "</a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem>" +
            "<a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeSettlement>" + ciiObject + "</a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction>");
        CheckFrench(!EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(ciiSeparateLines)).Issues.Any(i => i.Rule == "BR-FR-30"),
            "French object scheme uniqueness is scoped to each line");
        var ciiLineSeller = ciiHeaderSeller.Replace("<a:ApplicableHeaderTradeAgreement>", "<a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeAgreement>").Replace("</a:ApplicableHeaderTradeAgreement>", "</a:SpecifiedLineTradeAgreement></a:IncludedSupplyChainTradeLineItem>");
        var shortSiren = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(partyIds.Replace(">123456789</cbc:CompanyID>", ">12345678</cbc:CompanyID>")));
        var nonNumericSiren = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(ciiHeaderSeller.Replace("123456789", "12345678X")));
        CheckFrench(shortSiren.Issues.Any(i => i.Rule == "BR-FR-32") && nonNumericSiren.Issues.Any(i => i.Rule == "BR-FR-32") &&
              !partiesOk.Issues.Any(i => i.Rule == "BR-FR-32"), "French party SIREN identifiers require nine digits in UBL and CII");
        CheckFrench(!EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(ciiHeaderSeller)).Issues.Any(i => i.Rule == "BR-FR-CO-11") &&
              EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(ciiLineSeller)).Issues.Any(i => i.Rule == "BR-FR-CO-11"),
              "French CII single-taxable-entity identifiers are limited to the invoice header seller");
        var bidirectional = routingAndNote.Replace("<cbc:InvoiceTypeCode>380", "<cbc:ProfileID>S9</cbc:ProfileID><cbc:InvoiceTypeCode>380");
        var bidirectionalBad = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(bidirectional));
        var bidirectionalOk = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(bidirectional.Replace(">380<", ">389<")));
        CheckFrench(bidirectionalBad.Issues.Any(i => i.Rule == "BR-FR-BD-13") && !bidirectionalOk.Issues.Any(i => i.Rule == "BR-FR-BD-13"), "French bidirectional invoice type must be self-billed");
        const string multiSeller = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocumentContext><a:BusinessProcessSpecifiedDocumentContextParameter><a:ID>S8</a:ID></a:BusinessProcessSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>1</a:LineID></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeAgreement><a:ItemSellerTradeParty><a:SpecifiedLegalOrganization><a:ID>123456789</a:ID></a:SpecifiedLegalOrganization></a:ItemSellerTradeParty></a:SpecifiedLineTradeAgreement></a:IncludedSupplyChainTradeLineItem><a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>2</a:LineID><a:ParentLineID>1</a:ParentLineID></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeAgreement><a:ItemSellerTradeParty><a:SpecifiedLegalOrganization><a:ID>123456789</a:ID></a:SpecifiedLegalOrganization></a:ItemSellerTradeParty></a:SpecifiedLineTradeAgreement></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var sellerOk = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(multiSeller));
        var partialSellerXml = multiSeller.Replace("<a:ID>123456789</a:ID>", "")
            .Replace("<a:LineID>1</a:LineID>", "<a:LineID>1</a:LineID><a:LineStatusReasonCode>GROUP</a:LineStatusReasonCode>");
        var partialSeller = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(partialSellerXml));
        CheckFrench(!partialSeller.Complete && partialSeller.Issues.Any(i => i.Rule == "BR-FR-MV-06" && i.Severity == "error"),
              "French multi-seller checks preserve an established seller violation when group amounts are missing");
        var sellerFacts = new EInvoice.SDK.France.FrenchBusinessContext15Evidence(new DateOnly(2026, 12, 10), null, false, false,
            null, null, null, null, false, false, false, false, [new("S8", true, true, false)]);
        var boundSellerFacts = EInvoice.SDK.France.FrenchBusinessContext15.BindInvoice(Encoding.UTF8.GetBytes(partialSellerXml), sellerFacts);
        CheckFrench(EInvoice.SDK.France.FrenchBusinessContext15.Check(boundSellerFacts).Issues.Any(i => i.Rule == "BR-FR-MV-04") &&
              boundSellerFacts.LineSellers[0].LineId == "1" &&
              !EInvoice.SDK.France.FrenchBusinessContext15.BindInvoice(Encoding.UTF8.GetBytes(partialSellerXml), sellerFacts with { LineSellers = [] }).LineSellers[0].SellerHasVatNumber.HasValue,
              "French group seller facts bind to mapped invoice groups without guessing VAT registration");
        var wrongLineRejected = false;
        try
        {
            var wrongFacts = sellerFacts with { LineSellers = [new("S8", true, true, false) { LineId = "other" }] };
            EInvoice.SDK.France.FrenchBusinessContext15.BindInvoice(Encoding.UTF8.GetBytes(partialSellerXml), wrongFacts);
        }
        catch (InvalidDataException) { wrongLineRejected = true; }
        CheckFrench(wrongLineRejected, "French group seller evidence must match the invoice line ID when supplied");
        var duplicateLineRejected = false;
        try
        {
            var duplicateLineXml = partialSellerXml.Replace("<a:LineID>2</a:LineID>", "<a:LineID>1</a:LineID>");
            EInvoice.SDK.France.FrenchBusinessContext15.BindInvoice(Encoding.UTF8.GetBytes(duplicateLineXml), sellerFacts);
        }
        catch (InvalidDataException) { duplicateLineRejected = true; }
        CheckFrench(duplicateLineRejected, "French group seller evidence rejects a group ID shared with another invoice line");
        var ambiguousGroupRejected = false;
        try
        {
            var duplicateSubtype = partialSellerXml.Replace("<a:LineStatusReasonCode>GROUP</a:LineStatusReasonCode>",
                "<a:LineStatusReasonCode>GROUP</a:LineStatusReasonCode><a:LineStatusReasonCode>DETAIL</a:LineStatusReasonCode>");
            EInvoice.SDK.France.FrenchBusinessContext15.BindInvoice(Encoding.UTF8.GetBytes(duplicateSubtype), sellerFacts);
        }
        catch (InvalidDataException) { ambiguousGroupRejected = true; }
        CheckFrench(ambiguousGroupRejected, "French group seller context rejects ambiguous line subtypes");
        var sellerWithVat = partialSellerXml.Replace("</a:ItemSellerTradeParty>", "<a:SpecifiedTaxRegistration><a:ID schemeID=\"VA\">FR123</a:ID></a:SpecifiedTaxRegistration></a:ItemSellerTradeParty>");
        var sellerWithOtherTax = sellerWithVat.Replace("schemeID=\"VA\"", "schemeID=\"FC\"");
        var vatFacts = sellerFacts with { LineSellers = [new("S8", true, true, true)] };
        var boundVatFacts = EInvoice.SDK.France.FrenchBusinessContext15.BindInvoice(Encoding.UTF8.GetBytes(sellerWithVat), vatFacts);
        var boundOtherTaxFacts = EInvoice.SDK.France.FrenchBusinessContext15.BindInvoice(Encoding.UTF8.GetBytes(sellerWithOtherTax), sellerFacts);
        CheckFrench(!EInvoice.SDK.France.FrenchBusinessContext15.Check(boundVatFacts).Issues.Any(i => i.Rule == "BR-FR-MV-04") &&
              EInvoice.SDK.France.FrenchBusinessContext15.Check(boundOtherTaxFacts).Issues.Any(i => i.Rule == "BR-FR-MV-04"),
              "French group seller context distinguishes VAT identifiers from other tax identifiers");
        var invalidStructure = multiSeller.Replace("<r:SupplyChainTradeTransaction>", "<r:ExchangedDocument><a:TypeCode>389</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction>");
        var structureIssues = EInvoice.SDK.France.FrenchMultiSeller15Structure.Check(Encoding.UTF8.GetBytes(invalidStructure));
        CheckFrench(structureIssues.Complete && structureIssues.Issues.Any(i => i.Rule == "BR-FR-MV-01") &&
              structureIssues.Issues.Any(i => i.Rule == "BR-FR-MV-02") && structureIssues.Issues.Any(i => i.Rule == "BR-FR-MV-13"),
              "French multi-seller structure checks line subtype, group presence and document type");
        var partialStructureXml = multiSeller.Replace(">S8<", ">S9<")
            .Replace("<r:SupplyChainTradeTransaction>", "<r:ExchangedDocument><a:TypeCode>389</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction>")
            .Replace("<a:LineID>1</a:LineID>", "<a:LineID>1</a:LineID><a:LineStatusReasonCode>GROUP</a:LineStatusReasonCode>")
            .Replace("<a:LineID>2</a:LineID><a:ParentLineID>1</a:ParentLineID>", "<a:LineID>2</a:LineID><a:LineStatusReasonCode>GROUP</a:LineStatusReasonCode>")
            .Replace("</r:SupplyChainTradeTransaction>", "<a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>3</a:LineID></a:AssociatedDocumentLineDocument></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction>");
        var partialStructure = EInvoice.SDK.France.FrenchMultiSeller15Structure.Check(Encoding.UTF8.GetBytes(partialStructureXml));
        CheckFrench(!partialStructure.Complete && partialStructure.Issues.Any(i => i.Rule == "BR-FR-MV-01" && i.Severity == "error"),
              "French group-structure findings survive unavailable header-party context");
        const string creditWithLineReference = """<CreditNote xmlns="urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:ID>CN</cbc:ID><cbc:CreditNoteTypeCode>381</cbc:CreditNoteTypeCode><cac:CreditNoteLine><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>OLD</cbc:ID><cbc:IssueDate>2026-01-01</cbc:IssueDate></cac:InvoiceDocumentReference></cac:BillingReference></cac:CreditNoteLine><cac:CreditNoteLine><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>CN</cbc:ID><cbc:DocumentStatusCode>GROUP</cbc:DocumentStatusCode></cac:InvoiceDocumentReference></cac:BillingReference></cac:CreditNoteLine></CreditNote>""";
        var creditReferencesOk = EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(creditWithLineReference));
        var sameIdCreditReference = EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(creditWithLineReference.Replace("<cbc:ID>OLD</cbc:ID>", "<cbc:ID>CN</cbc:ID>")));
        var creditReferencesBad = EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(creditWithLineReference.Replace("<cbc:IssueDate>2026-01-01</cbc:IssueDate>", "")));
        const string corrective = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:InvoiceTypeCode>384</cbc:InvoiceTypeCode><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>OLD</cbc:ID><cbc:IssueDate>2026-01-01</cbc:IssueDate></cac:InvoiceDocumentReference></cac:BillingReference></Invoice>""";
        var correctionOk = EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(corrective));
        var correctionBad = EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(corrective.Replace("<cbc:IssueDate>2026-01-01</cbc:IssueDate>", "")));
        var rebate = corrective.Replace(">384<", ">262<").Replace("<cac:BillingReference>", "<cac:ContractDocumentReference><cbc:ID>C1</cbc:ID></cac:ContractDocumentReference><cac:InvoicePeriod><cbc:StartDate>2026-01-01</cbc:StartDate></cac:InvoicePeriod><cac:BillingReference>");
        var rebateOk = EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(rebate));
        var rebateBad = EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(rebate.Replace("<cbc:StartDate>2026-01-01</cbc:StartDate>", "")));
        CheckFrench(correctionOk.Complete && correctionOk.Issues.Count == 0 && correctionBad.Issues.Any(i => i.Rule == "BR-FR-CO-04") &&
              rebateOk.Complete && rebateOk.Issues.Count == 0 && rebateBad.Issues.Any(i => i.Rule == "BR-FR-CO-03"),
              "French corrective and global rebate invoices require their mapped references and periods");
        var creditHeader = creditWithLineReference.Replace("<cbc:CreditNoteTypeCode>381</cbc:CreditNoteTypeCode>", "<cbc:CreditNoteTypeCode>381</cbc:CreditNoteTypeCode><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>OLD</cbc:ID><cbc:IssueDate>2026-01-01</cbc:IssueDate></cac:InvoiceDocumentReference></cac:BillingReference>")
            .Replace("<cac:CreditNoteLine><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>OLD</cbc:ID><cbc:IssueDate>2026-01-01</cbc:IssueDate>", "<cac:CreditNoteLine><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>OLD</cbc:ID>");
        var creditHeaderOk = EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(creditHeader));
        CheckFrench(creditReferencesOk.Complete && creditReferencesOk.Issues.Count == 0 && sameIdCreditReference.Complete && sameIdCreditReference.Issues.Count == 0 && creditReferencesBad.Issues.Any(i => i.Rule == "BR-FR-CO-05"),
              "French credit reference checks dated detail references while excluding GROUP lines");
        CheckFrench(creditHeaderOk.Complete && creditHeaderOk.Issues.Count == 0, "French dated header reference satisfies the credit rule");
        const string ciiCreditWithLineReference = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100" xmlns:q="urn:un:unece:uncefact:data:standard:QualifiedDataType:100"><r:ExchangedDocument><a:TypeCode>381</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineStatusReasonCode>DETAIL</a:LineStatusReasonCode></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeSettlement><a:InvoiceReferencedDocument><a:IssuerAssignedID>OLD</a:IssuerAssignedID><a:FormattedIssueDateTime><q:DateTimeString format="102">20260101</q:DateTimeString></a:FormattedIssueDateTime></a:InvoiceReferencedDocument></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem><a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineStatusReasonCode>GROUP</a:LineStatusReasonCode></a:AssociatedDocumentLineDocument></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var ciiCreditOk = EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(ciiCreditWithLineReference));
        var ciiCreditBad = EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(ciiCreditWithLineReference.Replace("<q:DateTimeString format=\"102\">20260101</q:DateTimeString>", "")));
        const string ciiCorrection = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100" xmlns:q="urn:un:unece:uncefact:data:standard:QualifiedDataType:100"><r:ExchangedDocument><a:TypeCode>384</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:InvoiceReferencedDocument><a:IssuerAssignedID>OLD</a:IssuerAssignedID><a:FormattedIssueDateTime><q:DateTimeString format="102">20260101</q:DateTimeString></a:FormattedIssueDateTime></a:InvoiceReferencedDocument></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        CheckFrench(EInvoice.SDK.France.FrenchInvoiceContext15.ReadDocumentType(Encoding.UTF8.GetBytes(ciiCorrection)) == "384" &&
              EInvoice.SDK.France.FrenchInvoiceContext15.ReadDocumentType(Encoding.UTF8.GetBytes(ciiCorrection.Replace("<a:TypeCode>384</a:TypeCode>", "<a:TypeCode>384</a:TypeCode><a:TypeCode>381</a:TypeCode>"))) is null &&
              EInvoice.SDK.France.FrenchInvoiceContext15.ReadDocumentType(Encoding.UTF8.GetBytes(creditWithLineReference)) == "381",
              "French document-type context reads CII and UBL credit notes without guessing ambiguous types");
        var ciiCorrectionOk = EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(ciiCorrection));
        var ciiCorrectionBad = EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(ciiCorrection.Replace("<a:IssuerAssignedID>OLD</a:IssuerAssignedID>", "")));
        CheckFrench(ciiCorrectionOk.Complete && ciiCorrectionOk.Issues.Count == 0 && ciiCorrectionBad.Issues.Any(i => i.Rule == "BR-FR-CO-04"),
              "French CII corrective invoices require exactly one dated prior-invoice reference");
        var ciiRebate = ciiCorrection.Replace(">384<", ">262<")
            .Replace("<a:ApplicableHeaderTradeSettlement>", "<a:ApplicableHeaderTradeAgreement><a:ContractReferencedDocument><a:IssuerAssignedID>C1</a:IssuerAssignedID></a:ContractReferencedDocument></a:ApplicableHeaderTradeAgreement><a:ApplicableHeaderTradeSettlement><a:BillingSpecifiedPeriod><a:StartDateTime><u:DateTimeString xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\" format=\"102\">20260101</u:DateTimeString></a:StartDateTime></a:BillingSpecifiedPeriod>");
        var ciiRebateOk = EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(ciiRebate));
        var ciiRebateBad = EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(ciiRebate.Replace("<a:IssuerAssignedID>C1</a:IssuerAssignedID>", "")));
        CheckFrench(ciiRebateOk.Complete && ciiRebateOk.Issues.Count == 0 && ciiRebateBad.Issues.Any(i => i.Rule == "BR-FR-CO-03"),
              "French CII global rebate credits require a contract and billing period");
        var ciiDue = ciiRebate.Replace("<a:ApplicableHeaderTradeSettlement>", "<a:ApplicableHeaderTradeSettlement><a:SpecifiedTradePaymentTerms><a:DueDateDateTime><u:DateTimeString xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\" format=\"102\">20260131</u:DateTimeString></a:DueDateDateTime></a:SpecifiedTradePaymentTerms>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoiceContext15.HasPaymentDueDate(Encoding.UTF8.GetBytes(ciiRebate)) == false &&
              EInvoice.SDK.France.FrenchInvoiceContext15.HasPaymentDueDate(Encoding.UTF8.GetBytes(ciiDue)) == true &&
              EInvoice.SDK.France.FrenchInvoiceContext15.HasDeliveryDateOrPeriod(Encoding.UTF8.GetBytes(ciiRebate)) == true,
              "French CII context detects mapped payment dates and billing periods");
        CheckFrench(ciiCreditOk.Complete && ciiCreditOk.Issues.Count == 0 && ciiCreditBad.Issues.Any(i => i.Rule == "BR-FR-CO-05"),
              "French CII credit references require a date on each relevant detail line");
        var sellerBad = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(multiSeller.Replace("<a:ID>123456789</a:ID></a:SpecifiedLegalOrganization></a:ItemSellerTradeParty></a:SpecifiedLineTradeAgreement></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction>", "<a:ID>999999999</a:ID></a:SpecifiedLegalOrganization></a:ItemSellerTradeParty></a:SpecifiedLineTradeAgreement></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction>")));
        CheckFrench(sellerOk.Complete && !sellerOk.Issues.Any(i => i.Rule == "BR-FR-MV-06") && sellerBad.Issues.Any(i => i.Rule == "BR-FR-MV-06"), "French multi-seller lines inherit their parent seller identity");
        var grouped = multiSeller.Replace("<a:LineID>1</a:LineID>", "<a:LineID>1</a:LineID><a:LineStatusReasonCode>GROUP</a:LineStatusReasonCode>")
            .Replace("</a:SpecifiedLineTradeAgreement>", "</a:SpecifiedLineTradeAgreement><a:SpecifiedLineTradeSettlement><a:SpecifiedTradeSettlementLineMonetarySummation><a:LineTotalAmount>12.50</a:LineTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement>");
        var groupedOk = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(grouped));
        var amountIndex = grouped.LastIndexOf("12.50", StringComparison.Ordinal);
        var groupedMismatch = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(grouped.Remove(amountIndex, 5).Insert(amountIndex, "12.49")));
        var groupedBad = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(grouped.Replace("12.50", "12.501")));
        CheckFrench(groupedOk.Complete && !groupedOk.Issues.Any(i => i.Rule == "BR-FR-MV-05") && groupedMismatch.Issues.Any(i => i.Rule == "BR-FR-MV-05") && !groupedBad.Complete, "French multi-seller totals are compared exactly");
        var detailed = grouped.Replace("<a:ParentLineID>1</a:ParentLineID>", "<a:ParentLineID>1</a:ParentLineID><a:LineStatusReasonCode>DETAIL</a:LineStatusReasonCode>");
        var groupEnd = detailed.IndexOf("</a:SpecifiedTradeSettlementLineMonetarySummation>", StringComparison.Ordinal);
        var grossGroup = detailed.Insert(groupEnd, "<a:TaxTotalAmount>2.50</a:TaxTotalAmount><a:GrandTotalAmount>15.01</a:GrandTotalAmount>");
        var grossOk = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(grossGroup));
        var grossBad = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(grossGroup.Replace("15.01", "15.02")));
        CheckFrench(grossOk.Complete && !grossOk.Issues.Any(i => i.Rule == "BR-FR-MV-10") && grossBad.Issues.Any(i => i.Rule == "BR-FR-MV-10"), "French grouped gross totals respect the detail-line tolerance");
        var referenced = grouped.Replace("</a:SpecifiedTradeSettlementLineMonetarySummation>", "</a:SpecifiedTradeSettlementLineMonetarySummation><a:AdditionalReferencedDocument><a:IssuerAssignedID>F123</a:IssuerAssignedID><a:ReferenceTypeCode>AFL</a:ReferenceTypeCode></a:AdditionalReferencedDocument><a:ApplicableTradeTax><a:ExemptionReason>#F123#</a:ExemptionReason></a:ApplicableTradeTax>");
        var referencesOk = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(referenced));
        var referencesBad = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(referenced.Replace("F123", "F.123").Replace("#F.123#", "other")));
        CheckFrench(referencesOk.Complete && !referencesOk.Issues.Any(i => i.Rule is "BR-FR-MV-07" or "BR-FR-MV-08" or "BR-FR-MV-12") && referencesBad.Issues.Any(i => i.Rule == "BR-FR-MV-08") && referencesBad.Issues.Any(i => i.Rule == "BR-FR-MV-12"), "French multi-seller invoice references and exemption notes are checked");
        var referencedGroupEnd = referenced.IndexOf("</a:SpecifiedTradeSettlementLineMonetarySummation>", StringComparison.Ordinal);
        var taxGroup = referenced.Insert(referencedGroupEnd, "<a:TaxTotalAmount>2.50</a:TaxTotalAmount>")
            .Replace("</r:SupplyChainTradeTransaction>", "<a:ApplicableHeaderTradeSettlement><a:ApplicableTradeTax><a:CalculatedAmount>2.50</a:CalculatedAmount><a:ExemptionReason>#F123#</a:ExemptionReason></a:ApplicableTradeTax></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction>");
        var taxOk = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(taxGroup));
        var taxBad = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(taxGroup.Replace("<a:CalculatedAmount>2.50", "<a:CalculatedAmount>2.49")));
        CheckFrench(taxOk.Complete && !taxOk.Issues.Any(i => i.Rule == "BR-FR-MV-09") && taxBad.Issues.Any(i => i.Rule == "BR-FR-MV-09"), "French grouped tax amounts match the linked tax breakdowns");
        var sellerDetails = taxGroup.Replace("<a:ItemSellerTradeParty>", "<a:ItemSellerTradeParty><a:Name>Seller</a:Name><a:PostalTradeAddress><a:CountryID>FR</a:CountryID></a:PostalTradeAddress>")
            .Replace("</a:ReferenceTypeCode></a:AdditionalReferencedDocument>", "</a:ReferenceTypeCode></a:AdditionalReferencedDocument><a:AdditionalReferencedDocument><a:IssuerAssignedID>S1</a:IssuerAssignedID><a:ReferenceTypeCode>AVV</a:ReferenceTypeCode></a:AdditionalReferencedDocument>")
            .Replace("<a:TaxTotalAmount>2.50</a:TaxTotalAmount>", "<a:TaxTotalAmount>2.50</a:TaxTotalAmount><a:GrandTotalAmount>15.00</a:GrandTotalAmount>");
        var detailsOk = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(sellerDetails));
        var detailsBad = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(sellerDetails.Replace("<a:ReferenceTypeCode>AVV", "<a:ReferenceTypeCode>OTHER")));
        CheckFrench(!detailsOk.Issues.Any(i => i.Rule == "BR-FR-MV-03") && detailsBad.Issues.Any(i => i.Rule == "BR-FR-MV-03"), "French grouped lines include seller details and seller process");
        var groupCurrency = sellerDetails.Replace("<a:ApplicableHeaderTradeSettlement>", "<a:ApplicableHeaderTradeSettlement><a:InvoiceCurrencyCode>EUR</a:InvoiceCurrencyCode>")
            .Replace("<a:GrandTotalAmount>15.00", "<a:GrandTotalAmount currencyID=\"EUR\">15.00");
        var groupCurrencyOk = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(groupCurrency));
        var groupCurrencyBad = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(groupCurrency.Replace("currencyID=\"EUR\"", "currencyID=\"USD\"")));
        CheckFrench(!groupCurrencyOk.Issues.Any(i => i.Rule == "BR-FR-MV-03") && groupCurrencyBad.Issues.Any(i => i.Rule == "BR-FR-MV-03"), "French grouped gross amounts use the invoice currency");
        var multipleTaxCurrencies = groupCurrency.Replace("<a:TaxTotalAmount>2.50</a:TaxTotalAmount>", "<a:TaxTotalAmount currencyID=\"USD\">9.99</a:TaxTotalAmount><a:TaxTotalAmount currencyID=\"EUR\">2.50</a:TaxTotalAmount>");
        var selectedTaxCurrency = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(multipleTaxCurrencies));
        var ambiguousTaxCurrency = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(multipleTaxCurrencies.Replace("currencyID=\"USD\"", "currencyID=\"EUR\"")));
        CheckFrench(selectedTaxCurrency.Complete && !selectedTaxCurrency.Issues.Any(i => i.Rule is "BR-FR-MV-09" or "BR-FR-MV-10") && !ambiguousTaxCurrency.Complete,
              "French group tax selects the invoice currency and rejects ambiguous amounts");
        var mainSeller = taxGroup.Replace("</r:ExchangedDocumentContext>", "</r:ExchangedDocumentContext><r:ExchangedDocument><a:ID>F123</a:ID></r:ExchangedDocument>")
            .Replace("</r:SupplyChainTradeTransaction>", "<a:ApplicableHeaderTradeAgreement><a:SellerTradeParty><a:SpecifiedLegalOrganization><a:ID>123456789</a:ID></a:SpecifiedLegalOrganization></a:SellerTradeParty></a:ApplicableHeaderTradeAgreement></r:SupplyChainTradeTransaction>");
        var mainSellerOk = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(mainSeller));
        var mainSellerBad = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(mainSeller.Replace("<r:ExchangedDocument><a:ID>F123", "<r:ExchangedDocument><a:ID>F124")));
        CheckFrench(!mainSellerOk.Issues.Any(i => i.Rule == "BR-FR-MV-11") && mainSellerBad.Issues.Any(i => i.Rule == "BR-FR-MV-11"), "French multi-seller groups include the main seller invoice number");
        const string ublMulti = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:ID>INV</cbc:ID><cbc:ProfileID>S8</cbc:ProfileID><cac:InvoiceLine><cbc:ID>1</cbc:ID><cbc:LineExtensionAmount>10.00</cbc:LineExtensionAmount><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>INV</cbc:ID><cbc:DocumentStatusCode>GROUP</cbc:DocumentStatusCode></cac:InvoiceDocumentReference></cac:BillingReference><cac:DocumentReference><cbc:ID schemeID="AFL">F1</cbc:ID></cac:DocumentReference><cac:DocumentReference><cbc:ID schemeID="AVV">S1</cbc:ID></cac:DocumentReference><cac:TaxTotal><cbc:TaxAmount>0.00</cbc:TaxAmount></cac:TaxTotal><cac:Item><cac:ManufacturerParty><cac:PartyLegalEntity><cbc:RegistrationName>Seller</cbc:RegistrationName><cbc:CompanyID>123456789</cbc:CompanyID></cac:PartyLegalEntity><cac:PostalAddress><cac:Country><cbc:IdentificationCode>FR</cbc:IdentificationCode></cac:Country></cac:PostalAddress></cac:ManufacturerParty><cac:ClassifiedTaxCategory><cbc:TaxExemptionReason>#F1#</cbc:TaxExemptionReason></cac:ClassifiedTaxCategory></cac:Item></cac:InvoiceLine><cac:InvoiceLine><cbc:ID>2</cbc:ID><cbc:LineExtensionAmount>10.00</cbc:LineExtensionAmount><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>INV</cbc:ID><cbc:DocumentStatusCode>DETAIL</cbc:DocumentStatusCode></cac:InvoiceDocumentReference><cac:BillingReferenceLine><cbc:ID>1</cbc:ID></cac:BillingReferenceLine></cac:BillingReference><cac:DocumentReference><cbc:ID schemeID="AFL">F1</cbc:ID></cac:DocumentReference><cac:Item><cac:ManufacturerParty><cac:PartyLegalEntity><cbc:CompanyID>123456789</cbc:CompanyID></cac:PartyLegalEntity></cac:ManufacturerParty><cac:ClassifiedTaxCategory><cbc:TaxExemptionReason>#F1#</cbc:TaxExemptionReason></cac:ClassifiedTaxCategory></cac:Item></cac:InvoiceLine></Invoice>""";
        var ublMultiResult = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublMulti));
        var ublMultiBad = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublMulti.Replace("<cbc:LineExtensionAmount>10.00</cbc:LineExtensionAmount>", "<cbc:LineExtensionAmount>11.00</cbc:LineExtensionAmount>").Replace("<cbc:ID>2</cbc:ID><cbc:LineExtensionAmount>11.00", "<cbc:ID>2</cbc:ID><cbc:LineExtensionAmount>10.00")));
        CheckFrench(!ublMultiResult.Complete && !ublMultiResult.Issues.Any(i => i.Rule == "BR-FR-MV-05") && ublMultiBad.Issues.Any(i => i.Rule == "BR-FR-MV-05"), "French UBL groups compare child amounts and report unmapped gross field as incomplete");
        var ublWithGross = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublMulti), new Dictionary<string, string> { ["1"] = "10.00" });
        var ublWithBadGross = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublMulti), new Dictionary<string, string> { ["1"] = "10.02" });
        var ublWithUnknownGross = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublMulti), new Dictionary<string, string> { ["unknown"] = "10.00" });
        CheckFrench(ublWithGross.Complete && !ublWithGross.Issues.Any(i => i.Rule == "BR-FR-MV-10") &&
              ublWithBadGross.Issues.Any(i => i.Rule == "BR-FR-MV-10") && !ublWithUnknownGross.Complete, "French UBL group gross context is explicit and matched to line IDs");
        CheckFrench(new[] { ("389", "380"), ("261", "381"), ("501", "393"), ("502", "396"), ("500", "386"), ("471", "384"), ("473", "472") }
            .All(pair => EInvoice.SDK.France.FrenchReporting15Mapping.MapBidirectionalInverseType(pair.Item1) == pair.Item2), "French bidirectional inverse document types are mapped explicitly");
        var sellerView = new EInvoice.SDK.France.FrenchReportingParty15("seller", "Seller");
        var buyerView = new EInvoice.SDK.France.FrenchReportingParty15("buyer", "Buyer") { City = "Paris", Country = "FR", VatId = "FR123" };
        var groupedViews = new[]
        {
            new EInvoice.SDK.France.FrenchReportingGroup15("seller", "INV-1", "B1", null, 20m, null, 100m, 120m, null, null) { LineId = "G1" },
            new EInvoice.SDK.France.FrenchReportingGroup15("buyer", "INV-2", "B1", null, -4m, null, -20m, -24m, null, null) { LineId = "G2" }
        };
        var detailViews = new[]
        {
            new EInvoice.SDK.France.FrenchReportingDetail15("1", "seller", "INV-1", 100m, 100m, [2m], [1m]),
            new EInvoice.SDK.France.FrenchReportingDetail15("2", "buyer", "INV-2", -20m, -20m, [-2m], [-1m]) { ParentId = "G2", Quantity = 2m, QuantityUnit = "C62", PriceBaseQuantity = 100m, PriceBaseUnit = "C62", GrossUnitPrice = -19m, Description = "Item", SellerItemId = "seller-item", BuyerItemId = "buyer-item", LineCharges = [-3m], LineAllowances = [-4m] }
        };
        var reportingTaxes = new[] { new EInvoice.SDK.France.FrenchReportingTax15("#INV-1# first", 100m, 20m), new EInvoice.SDK.France.FrenchReportingTax15("#INV-2# second", -20m, -4m) { CategoryCode = "S", Rate = 20m } };
        var splitViews = EInvoice.SDK.France.FrenchBidirectional15Mapping.Split("INV-1", "389", "B9", sellerView, buyerView, groupedViews, detailViews, reportingTaxes);
        var missingEurVatRejected = false;
        try { EInvoice.SDK.France.FrenchReporting15Mapping.SelectReportingVatAmount("USD", 10m, null, null); }
        catch (InvalidDataException) { missingEurVatRejected = true; }
        CheckFrench(EInvoice.SDK.France.FrenchReporting15Mapping.SelectReportingVatAmount("EUR", 10m, null, null) == 10m &&
              EInvoice.SDK.France.FrenchReporting15Mapping.SelectReportingVatAmount("USD", 10m, "EUR", 9m) == 9m && missingEurVatRejected,
              "French reporting VAT amount requires an explicitly supplied EUR amount");
        CheckFrench(splitViews.SelfBilled.Details.Count == 1 && splitViews.SelfBilled.TaxBreakdowns.Count == 1 &&
              splitViews.Inverse.InvoiceType == "380" && splitViews.Inverse.Seller.Id == "buyer" && splitViews.Inverse.Buyer.Id == "seller" &&
              splitViews.Inverse.Seller.City == "Paris" && splitViews.Inverse.Seller.Country == "FR" && splitViews.Inverse.Seller.VatId == "FR123" &&
              splitViews.Inverse.Details[0].UnitPrice == 20m && splitViews.Inverse.Details[0].Charges[0] == 2m && splitViews.Inverse.TaxBreakdowns.Count == 1 &&
              splitViews.Inverse.NetAmount == 20m && splitViews.Inverse.VatAmount == 4m && splitViews.Inverse.TaxBreakdowns[0].TaxableAmount == 20m &&
              splitViews.Inverse.TaxBreakdowns[0].CategoryCode == "S" && splitViews.Inverse.TaxBreakdowns[0].Rate == 20m &&
              splitViews.Inverse.Details[0].LineCharges[0] == 3m && splitViews.Inverse.Details[0].LineAllowances[0] == 4m &&
              splitViews.Inverse.Details[0].SellerItemId == "buyer-item" && splitViews.Inverse.Details[0].BuyerItemId == "seller-item" &&
              splitViews.Inverse.Details[0].Quantity == 2m && splitViews.Inverse.Details[0].QuantityUnit == "C62" &&
              splitViews.Inverse.Details[0].GrossUnitPrice == 19m &&
              splitViews.Inverse.Details[0].PriceBaseQuantity == 100m && splitViews.Inverse.Details[0].PriceBaseUnit == "C62",
              "French bidirectional views split parties, lines, taxes and reverse signed values");
        var fragmentView = splitViews.Inverse with
        {
            IssueDate = new DateOnly(2026, 12, 10), InvoiceCurrency = "EUR",
            Delivery = new EInvoice.SDK.France.FrenchReportingDelivery15(null, null, null, new DateOnly(2026, 12, 9), "Street", null, "Paris", "75001", "FR"),
            Seller = splitViews.Inverse.Seller with { IdScheme = "0002" }, Buyer = splitViews.Inverse.Buyer with { IdScheme = "0002" },
            Details = [splitViews.Inverse.Details[0] with { PriceBaseQuantity = 1m, LineCharges = [], LineAllowances = [] }]
        };
        var reportingFragment = EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView);
        CheckFrench((string?)reportingFragment.Element("ID") == "INV-2" && (string?)reportingFragment.Element("MonetaryTotal")?.Element("TaxAmount") == "4" &&
              (string?)reportingFragment.Element("Delivery")?.Element("Date") == "20261209" &&
              (string?)reportingFragment.Element("Delivery")?.Element("Location")?.Element("CountryId") == "FR" &&
              (string?)reportingFragment.Element("TaxSubTotal")?.Element("TaxCategory")?.Element("Percent") == "20",
              "French reporting invoice fragment maps selected inverse amounts and tax rate");
        var reportingEnvelope = new EInvoice.SDK.France.FrenchReporting15Envelope("REPORT-1", "IN", new DateTime(2026, 12, 9),
            "123456789", "0002", "Sender", "SE", "123456789", "Issuer", "SE",
            new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 8), new DateOnly(2026, 12, 10));
        var report = EInvoice.SDK.France.FrenchReporting15DocumentBuilder.Create(reportingEnvelope, [fragmentView]);
        var reportFields = EInvoice.SDK.France.FrenchReporting15Supplement.CheckXml(report.Xml);
        CheckFrench(!report.FullCoverageEstablished && reportFields.Complete && reportFields.Issues.Count == 0,
              "French reporting document combines explicit envelope and selected invoice fields without claiming full coverage");
        var correctionEnvelope = reportingEnvelope with { TransmissionType = "RE", PreviousTransmissionId = "REPORT-0", PreviousTransmissionType = "IN" };
        var correction = EInvoice.SDK.France.FrenchReporting15DocumentBuilder.Create(correctionEnvelope, [fragmentView]);
        var correctionDocument = System.Xml.Linq.XDocument.Parse(Encoding.UTF8.GetString(correction.Xml));
        var previousReport = correctionDocument.Root?.Element("ReportDocument")?.Element("References")?.Element("ReportId");
        CheckFrench(previousReport?.Value == "REPORT-0" && (string?)previousReport?.Attribute("schemeId") == "IN",
              "French reporting preserves the explicitly supplied previous transmission reference");
        var ambiguousGroupsRejected = false;
        try
        {
            EInvoice.SDK.France.FrenchBidirectional15Mapping.Split("INV-1", "389", "B9", sellerView, buyerView,
                [groupedViews[0], groupedViews[1] with { InvoiceId = "INV-1" }], detailViews, reportingTaxes);
        }
        catch (InvalidDataException) { ambiguousGroupsRejected = true; }
        CheckFrench(ambiguousGroupsRejected, "French bidirectional views reject ambiguous group invoice identifiers");
        var foreignParentRejected = false;
        try
        {
            EInvoice.SDK.France.FrenchBidirectional15Mapping.Split("INV-1", "389", "B9", sellerView, buyerView,
                groupedViews, [detailViews[0], detailViews[1] with { ParentId = "G1" }], reportingTaxes);
        }
        catch (InvalidDataException) { foreignParentRejected = true; }
        CheckFrench(foreignParentRejected, "French bidirectional views reject parent lines from another seller");
        var unmatchedTaxRejected = false;
        try
        {
            EInvoice.SDK.France.FrenchBidirectional15Mapping.Split("INV-1", "389", "B9", sellerView, buyerView,
                groupedViews, detailViews, [new EInvoice.SDK.France.FrenchReportingTax15("#OTHER#", 1m, 1m)]);
        }
        catch (InvalidDataException) { unmatchedTaxRejected = true; }
        CheckFrench(unmatchedTaxRejected, "French bidirectional views do not silently discard unmatched tax breakdowns");
        var groupedCorrection = referenced.Replace("</r:ExchangedDocumentContext>", "</r:ExchangedDocumentContext><r:ExchangedDocument><a:TypeCode>381</a:TypeCode></r:ExchangedDocument>");
        var correctionMissing = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(groupedCorrection));
        var correctionWithReference = groupedCorrection.Replace("</a:SpecifiedTradeSettlementLineMonetarySummation>", "</a:SpecifiedTradeSettlementLineMonetarySummation><a:InvoiceReferencedDocument><a:IssuerAssignedID>old-invoice</a:IssuerAssignedID><a:FormattedIssueDateTime><q:DateTimeString xmlns:q=\"urn:un:unece:uncefact:data:standard:QualifiedDataType:100\">20260101</q:DateTimeString></a:FormattedIssueDateTime></a:InvoiceReferencedDocument>");
        var groupedCorrectionOk = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(correctionWithReference));
        var selfBilledMissing = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(groupedCorrection.Replace(">S8<", ">S9<").Replace(">381<", ">261<")));
        CheckFrench(correctionMissing.Issues.Any(i => i.Rule == "BR-FR-MV-14") && !groupedCorrectionOk.Issues.Any(i => i.Rule == "BR-FR-MV-14") && selfBilledMissing.Issues.Any(i => i.Rule == "BR-FR-BD-14"), "French grouped corrections require a prior invoice and date");
        const string chorus = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cac:AccountingCustomerParty><cac:Party><cbc:EndpointID>123456789_12345678900012_ROUTE</cbc:EndpointID><cac:PartyIdentification><cbc:ID schemeID="0009">12345678900012</cbc:ID></cac:PartyIdentification><cac:PartyIdentification><cbc:ID schemeID="0224">ROUTE</cbc:ID></cac:PartyIdentification><cac:PartyLegalEntity><cbc:CompanyID schemeID="0002">123456789</cbc:CompanyID></cac:PartyLegalEntity></cac:Party></cac:AccountingCustomerParty></Invoice>""";
        var chorusOk = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorus), true);
        var chorusUnknown = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorus), null);
        var chorusUnknownSiren = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorus.Replace("schemeID=\"0002\"", "schemeID=\"9999\"")), true);
        CheckFrench(!chorusUnknownSiren.Complete && !chorusUnknownSiren.Issues.Any(i => i.Rule == "BR-FR-CPRO-55"), "French Chorus Pro does not treat an unrelated legal identifier as a SIREN");
        var chorusUnmarkedSiren = Encoding.UTF8.GetBytes(chorus.Replace(" schemeID=\"0002\"", ""));
        var chorusBoundSiren = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(chorusUnmarkedSiren, true, "123456789");
        var chorusMismatchedSiren = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(chorusUnmarkedSiren, true, "987654321");
        CheckFrench(chorusBoundSiren.Complete && chorusBoundSiren.Issues.Count == 0 && !chorusMismatchedSiren.Complete,
            "French Chorus Pro binds externally identified SIREN to the invoice legal identifier");
        var chorusBadSirenContext = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorus.Replace(">380<", ">389<")), true, "987654321");
        CheckFrench(!chorusBadSirenContext.Complete && chorusBadSirenContext.Issues.Any(i => i.Rule == "BR-FR-CPRO-51") && !chorusBadSirenContext.Issues.Any(i => i.Rule == "BR-FR-CPRO-55"),
            "French Chorus Pro preserves independent findings when supplied SIREN conflicts");
        var chorusBad = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorus.Replace(">380<", ">389<")), true);
        var chorusBadUnknown = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorus.Replace(">380<", ">389<")), null);
        CheckFrench(!chorusBadUnknown.Complete && chorusBadUnknown.Issues.Any(i => i.Rule == "BR-FR-CPRO-51"), "French Chorus Pro retains an independent finding without directory evidence");
        var chorusAmbiguous = chorus.Replace(">380<", ">389<").Replace("<cac:PartyLegalEntity>", "<cac:PartyIdentification><cbc:ID schemeID=\"0009\">12345678900013</cbc:ID></cac:PartyIdentification><cac:PartyLegalEntity>");
        var chorusAmbiguousResult = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorusAmbiguous), true);
        CheckFrench(!chorusAmbiguousResult.Complete && chorusAmbiguousResult.Issues.Any(i => i.Rule == "BR-FR-CPRO-51") && !chorusAmbiguousResult.Issues.Any(i => i.Rule == "BR-FR-CPRO-56"), "French Chorus Pro retains independent findings without guessing an ambiguous SIRET");
        CheckFrench(chorusOk.Complete && chorusOk.Issues.Count == 0 && !chorusUnknown.Complete && chorusBad.Issues.Any(i => i.Rule == "BR-FR-CPRO-51"), "French Chorus Pro checks preserve directory uncertainty and reject unsupported types");
        const string taxable = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:Note>#TXD#MEMBRE_ASSUJETTI_UNIQUE</cbc:Note><cac:AccountingSupplierParty><cac:Party><cac:PartyIdentification><cbc:ID schemeID="0231">123456789</cbc:ID></cac:PartyIdentification></cac:Party></cac:AccountingSupplierParty><cac:TaxRepresentativeParty><cac:PartyTaxScheme><cbc:CompanyID>FR00123456789</cbc:CompanyID></cac:PartyTaxScheme></cac:TaxRepresentativeParty></Invoice>""";
        var taxableOk = EInvoice.SDK.France.FrenchSingleTaxableEntity15Supplement.Check(Encoding.UTF8.GetBytes(taxable), true);
        var taxableUnknown = EInvoice.SDK.France.FrenchSingleTaxableEntity15Supplement.Check(Encoding.UTF8.GetBytes(taxable), null);
        var taxableMissing = EInvoice.SDK.France.FrenchSingleTaxableEntity15Supplement.Check(Encoding.UTF8.GetBytes(taxable.Replace("#TXD#MEMBRE_ASSUJETTI_UNIQUE", "other")), true);
        CheckFrench(taxableOk.Complete && taxableOk.Issues.Count == 0 && !taxableUnknown.Complete && taxableMissing.Issues.Any(i => i.Rule == "BR-FR-CO-14"), "French single taxable entity checks require note and explicit directory evidence");
        var invalidEntitySiren = EInvoice.SDK.France.FrenchSingleTaxableEntity15Supplement.Check(Encoding.UTF8.GetBytes(taxable.Replace("123456789", "invalid")), true);
        var invalidRepresentativeVat = EInvoice.SDK.France.FrenchSingleTaxableEntity15Supplement.Check(Encoding.UTF8.GetBytes(taxable.Replace("FR00123456789", "123")), true);
        CheckFrench(invalidEntitySiren.Issues.Any(i => i.Rule == "BR-FR-CO-13") && invalidRepresentativeVat.Issues.Any(i => i.Rule == "BR-FR-CO-15"),
              "French single taxable entity checks require a SIREN and a country-prefixed VAT identifier");
        var foreignRate = exemption.Replace("<cac:TaxCategory>", "<cac:TaxCategory><cbc:Percent>19</cbc:Percent>");
        var domesticRate = EInvoice.SDK.France.FrenchVatRate15Supplement.Check(Encoding.UTF8.GetBytes(foreignRate), false);
        var internationalRate = EInvoice.SDK.France.FrenchVatRate15Supplement.Check(Encoding.UTF8.GetBytes(foreignRate), true);
        CheckFrench(domesticRate.Issues.Any(i => i.Rule == "BR-FR-16") && internationalRate.Complete && internationalRate.Issues.Count == 0, "French VAT-rate check respects international B2C context");
        var standardRate = EInvoice.SDK.France.FrenchVatRate15Supplement.Check(Encoding.UTF8.GetBytes(foreignRate.Replace(">19<", ">20.00<")), false);
        var paddedRate = EInvoice.SDK.France.FrenchVatRate15Supplement.Check(Encoding.UTF8.GetBytes(foreignRate.Replace(">19<", ">020<")), false);
        CheckFrench(standardRate.Issues.Count == 0 && paddedRate.Issues.Any(i => i.Rule == "BR-FR-16"), "French VAT-rate values use the specified lexical forms");
        var nonVatRate = foreignRate.Replace("</cac:TaxCategory>", "<cac:TaxScheme><cbc:ID>OTHER</cbc:ID></cac:TaxScheme></cac:TaxCategory>");
        CheckFrench(EInvoice.SDK.France.FrenchVatRate15Supplement.Check(Encoding.UTF8.GetBytes(nonVatRate), false).Issues.Count == 0,
              "French VAT-rate restrictions do not apply to a different explicit tax type");
        var reportingOk = EInvoice.SDK.France.FrenchReporting15Supplement.Check(new("PAPPF_123", "IN", "IN", "0238", "1234", "WK"));
        var reportingWithoutReference = EInvoice.SDK.France.FrenchReporting15Supplement.Check(new("PAPPF_123", "IN", null, "0238", "1234", "WK"));
        CheckFrench(reportingWithoutReference.Complete && reportingWithoutReference.Issues.Count == 0,
              "French reporting permits the optional previous-transmission reference to be absent");
        var longReportingId = EInvoice.SDK.France.FrenchReporting15Supplement.Check(new("PAPPF_" + new string('A', 45), "IN", "IN", "0238", "1234", "WK"));
        CheckFrench(longReportingId.Issues.Any(i => i.Rule == "FR-PPF-G7-34"), "French public-platform transmission identifiers cannot exceed 50 characters");
        const string reportingXml = """<Report><ReportDocument><Id>PAPPF_123</Id><TypeCode>IN</TypeCode><Sender><Id schemeId="0238">1234</Id><RoleCode>WK</RoleCode></Sender><References><ReportId schemeId="IN">ref</ReportId></References></ReportDocument></Report>""";
        var parsedReport = EInvoice.SDK.France.FrenchReporting15Supplement.CheckXml(Encoding.UTF8.GetBytes(reportingXml));
        var ambiguousReport = EInvoice.SDK.France.FrenchReporting15Supplement.CheckXml(Encoding.UTF8.GetBytes(reportingXml.Replace("<TypeCode>IN</TypeCode>", "<TypeCode>IN</TypeCode><TypeCode>RE</TypeCode>")));
        var incompleteReference = EInvoice.SDK.France.FrenchReporting15Supplement.CheckXml(Encoding.UTF8.GetBytes(reportingXml.Replace("<ReportId schemeId=\"IN\">", "<ReportId>")));
        CheckFrench(parsedReport.Complete && parsedReport.Issues.Count == 0 && !ambiguousReport.Complete,
              "French reporting field checks extract the DGFiP report and reject ambiguous XML fields");
        CheckFrench(!incompleteReference.Complete, "French reporting marks an existing reference without its required type incomplete");
        const string timedReport = """<Report><ReportDocument><IssueDateTime><DateTimeString>20261210120000</DateTimeString></IssueDateTime></ReportDocument><TransactionsReport><ReportPeriod><StartDate>20261201</StartDate><EndDate>20261209</EndDate></ReportPeriod></TransactionsReport></Report>""";
        var timingOk = EInvoice.SDK.France.FrenchReporting15Supplement.CheckXmlTiming(Encoding.UTF8.GetBytes(timedReport), new DateOnly(2026, 12, 11));
        var timingBad = EInvoice.SDK.France.FrenchReporting15Supplement.CheckXmlTiming(Encoding.UTF8.GetBytes(timedReport.Replace("20261209", "20261210")), new DateOnly(2026, 12, 11));
        CheckFrench(timingOk.Complete && timingOk.Issues.Count == 0 && timingBad.Issues.Any(i => i.Rule == "FR-PPF-G7-43"),
              "French reporting timing requires the period, creation and control dates in order");
        var reversedPeriod = EInvoice.SDK.France.FrenchReporting15Supplement.CheckXmlTiming(Encoding.UTF8.GetBytes(timedReport.Replace("20261201", "20261209")), new DateOnly(2026, 12, 11));
        CheckFrench(reversedPeriod.Issues.Any(i => i.Rule == "FR-PPF-G6-25"), "French reporting period end must be after the start");
        var paymentPeriod = EInvoice.SDK.France.FrenchReporting15Supplement.CheckXmlTiming(Encoding.UTF8.GetBytes(timedReport.Replace("TransactionsReport", "PaymentsReport").Replace("20261201", "20261209")), new DateOnly(2026, 12, 11));
        CheckFrench(!paymentPeriod.Issues.Any(i => i.Rule == "FR-PPF-G6-25"), "French G6.25 is limited to the transaction reporting period");
        var reportingBad = EInvoice.SDK.France.FrenchReporting15Supplement.Check(new("PAPPF_123", "CO", "CO", "0002", "123456789", "SE"));
        CheckFrench(reportingOk.Complete && reportingOk.Issues.Count == 0 && reportingBad.Issues.Any(i => i.Rule == "BR-FR-EREP-01") && reportingBad.Issues.Any(i => i.Rule == "BR-FR-EREP-03"), "French reporting checks use the transmission context");
        var codeDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"endpointScheme":["0002","0251"]}}""");
        var codeHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(codeDescriptor));
        var codes = EInvoice.SDK.France.French15CodeLists.Load(codeDescriptor, codeHash);
        bool badIdentityRejected = false;
        try { EInvoice.SDK.France.French15CodeLists.Load(codeDescriptor, new string('0', 64)); }
        catch (InvalidDataException) { badIdentityRejected = true; }
        CheckFrench(codes.Contains("endpointScheme", "0251") && !codes.Contains("endpointScheme", "9999") && badIdentityRejected, "French code lists require a trusted descriptor and exact code membership");
        var invoiceTypeDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"invoiceType":["380"]}}""");
        var typeCodes = EInvoice.SDK.France.French15CodeLists.Load(invoiceTypeDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(invoiceTypeDescriptor)));
        const string typedInvoice = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode></Invoice>""";
        var typeOk = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(typedInvoice), typeCodes);
        var typeBad = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(typedInvoice.Replace(">380<", ">999<")), typeCodes);
        CheckFrench(typeOk.Complete && typeOk.Issues.Count == 0 && typeBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-invoiceType"), "French code-list check uses the explicitly trusted invoice-type list");
        var cdarDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"invoiceType":["380"],"currency":["EUR"]}}""");
        var cdarCodes = EInvoice.SDK.France.French15CodeLists.Load(cdarDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(cdarDescriptor)));
        var cdarCodeOk = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(cdar), cdarCodes);
        var cdarCodeBad = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(cdar.Replace("currencyID=\"EUR\"", "currencyID=\"ZZZ\"")), cdarCodes);
        CheckFrench(cdarCodeOk.Complete && cdarCodeOk.Issues.Count == 0 && cdarCodeBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-currency"), "French CDAR currency uses the trusted code list");
        var reasonDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"cdarReason210B2B":["COMMON"],"cdarReason210B2G":["COMMON","B2G"],"cdarReason207":["DISPUTE"],"cdarReason213":["COMMON","EMIT","RECV"],"cdarReason213Emission":["COMMON","EMIT"],"cdarReason213Reception":["COMMON","RECV"]}}""");
        var reasonCodes = EInvoice.SDK.France.French15CodeLists.Load(reasonDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(reasonDescriptor)));
        const string cdarReason = """<r:CrossDomainAcknowledgementAndResponse xmlns:r="urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocument><a:SenderTradeParty><a:GlobalID schemeID="0238">9999</a:GlobalID></a:SenderTradeParty></r:ExchangedDocument><r:AcknowledgementDocument><a:ReferenceReferencedDocument><a:ProcessConditionCode>210</a:ProcessConditionCode><a:SpecifiedDocumentStatus><a:ReasonCode>B2G</a:ReasonCode></a:SpecifiedDocumentStatus></a:ReferenceReferencedDocument></r:AcknowledgementDocument></r:CrossDomainAcknowledgementAndResponse>""";
        var reasonOk = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(cdarReason), reasonCodes);
        var reasonBad = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(cdarReason.Replace(">B2G<", ">UNKNOWN<")), reasonCodes);
        var reasonUnknown = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(cdarReason.Replace("<a:GlobalID schemeID=\"0238\">9999</a:GlobalID>", "")), reasonCodes);
        var reasonEmpty = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(cdarReason.Replace(">9999<", "><")), reasonCodes);
        CheckFrench(reasonOk.Complete && reasonOk.Issues.Count == 0 && reasonBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-cdarReason210B2G") && !reasonUnknown.Complete && !reasonEmpty.Complete,
              "French CDAR reason codes respect status and explicit B2G context");
        var detailReason = cdarReason.Replace("<a:ReasonCode>B2G</a:ReasonCode>", "<a:ProcessConditionCode>207</a:ProcessConditionCode><a:ReasonCode>DISPUTE</a:ReasonCode>");
        var detailReasonOk = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(detailReason), reasonCodes);
        var detailReasonBad = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(detailReason.Replace(">DISPUTE<", ">B2G<")), reasonCodes);
        CheckFrench(detailReasonOk.Complete && detailReasonOk.Issues.Count == 0 && detailReasonBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-cdarReason207"),
              "French CDAR reason list follows the detail status when present");
        var rejectedReason = cdarReason.Replace(">210<", ">213<").Replace(">B2G<", ">EMIT<");
        var emittedReason = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(rejectedReason), reasonCodes, true);
        var receivedReason = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(rejectedReason), reasonCodes, false);
        var directionUnknown = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(rejectedReason), reasonCodes);
        CheckFrench(emittedReason.Complete && emittedReason.Issues.Count == 0 && receivedReason.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-cdarReason213Reception") && !directionUnknown.Complete,
              "French rejected status reason distinguishes emission and reception context");
        var taxDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"invoiceType":["380"],"taxType":["VAT"]}}""");
        var taxCodes = EInvoice.SDK.France.French15CodeLists.Load(taxDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(taxDescriptor)));
        const string taxTypeInvoice = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cac:TaxTotal><cac:TaxSubtotal><cac:TaxCategory><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal></Invoice>""";
        var taxTypeOk = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(taxTypeInvoice), taxCodes);
        var taxTypeBad = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(taxTypeInvoice.Replace(">VAT<", ">OTHER<")), taxCodes);
        CheckFrench(taxTypeOk.Complete && taxTypeOk.Issues.Count == 0 && taxTypeBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-taxType"), "French header tax type uses the trusted VAT list");
        var lineDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"invoiceType":["380"],"lineReason":["DETAIL","GROUP","INFORMATION"]}}""");
        var lineCodes = EInvoice.SDK.France.French15CodeLists.Load(lineDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(lineDescriptor)));
        const string lineReasonInvoice = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:ID>INV</cbc:ID><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cac:InvoiceLine><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>INV</cbc:ID><cbc:DocumentStatusCode>GROUP</cbc:DocumentStatusCode></cac:InvoiceDocumentReference></cac:BillingReference></cac:InvoiceLine></Invoice>""";
        var lineReasonOk = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(lineReasonInvoice), lineCodes);
        var lineReasonBad = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(lineReasonInvoice.Replace(">GROUP<", ">OTHER<")), lineCodes);
        CheckFrench(lineReasonOk.Complete && lineReasonOk.Issues.Count == 0 && lineReasonBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-lineReason"), "French invoice line subtype is checked using its own code list");
        var referenceDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"invoiceType":["380"],"referenceType":["AFL"]}}""");
        var referenceCodes = EInvoice.SDK.France.French15CodeLists.Load(referenceDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(referenceDescriptor)));
        const string ublReferenceCodes = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cac:AdditionalDocumentReference><cbc:ID schemeID="AFL">H</cbc:ID></cac:AdditionalDocumentReference><cac:InvoiceLine><cac:DocumentReference><cbc:ID schemeID="AFL">L</cbc:ID></cac:DocumentReference></cac:InvoiceLine></Invoice>""";
        const string ciiReferenceCodes = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocument><a:TypeCode>380</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeAgreement><a:AdditionalReferencedDocument><a:ReferenceTypeCode>AFL</a:ReferenceTypeCode></a:AdditionalReferencedDocument></a:ApplicableHeaderTradeAgreement><a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeSettlement><a:AdditionalReferencedDocument><a:ReferenceTypeCode>AFL</a:ReferenceTypeCode></a:AdditionalReferencedDocument></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        CheckFrench(!EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ublReferenceCodes), referenceCodes).Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-referenceType") &&
              EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ublReferenceCodes.Replace("schemeID=\"AFL\"", "schemeID=\"BAD\"")), referenceCodes).Issues.Count(i => i.Rule == "AFNOR-1.5-CODE-referenceType") == 2 &&
              EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ciiReferenceCodes.Replace(">AFL<", ">BAD<")), referenceCodes).Issues.Count(i => i.Rule == "AFNOR-1.5-CODE-referenceType") == 2,
              "French document reference schemes use the trusted list at header and line level");
        var sellerListDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"invoiceType":["380"],"partyIdentifierScheme":["0002"],"endpointScheme":["0225"],"country":["FR"]}}""");
        var sellerLists = EInvoice.SDK.France.French15CodeLists.Load(sellerListDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(sellerListDescriptor)));
        const string lineSellerUbl = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cac:InvoiceLine><cac:Item><cac:ManufacturerParty><cbc:EndpointID schemeID="0225">address</cbc:EndpointID><cac:PartyLegalEntity><cbc:CompanyID schemeID="0002">123456789</cbc:CompanyID></cac:PartyLegalEntity><cac:PostalAddress><cac:Country><cbc:IdentificationCode>FR</cbc:IdentificationCode></cac:Country></cac:PostalAddress></cac:ManufacturerParty></cac:Item></cac:InvoiceLine></Invoice>""";
        var lineSellerCodesOk = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(lineSellerUbl), sellerLists);
        var lineSellerCodesBad = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(lineSellerUbl.Replace("schemeID=\"0002\"", "schemeID=\"9999\"").Replace(">FR<", ">ZZ<")), sellerLists);
        CheckFrench(lineSellerCodesOk.Complete && lineSellerCodesOk.Issues.Count == 0 &&
              lineSellerCodesBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-partyIdentifierScheme") && lineSellerCodesBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-country"),
              "French UBL line-seller identifier and country use trusted code lists");
        var ublPayee = lineSellerUbl.Replace("<cac:InvoiceLine>", "<cac:PayeeParty><cac:PartyIdentification><cbc:ID schemeID=\"0002\">payee</cbc:ID></cac:PartyIdentification><cac:PartyLegalEntity><cbc:CompanyID schemeID=\"0002\">123456789</cbc:CompanyID></cac:PartyLegalEntity></cac:PayeeParty><cac:InvoiceLine>");
        const string ciiPayee = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocument><a:TypeCode>380</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:PayeeTradeParty><a:GlobalID schemeID="0002">payee</a:GlobalID><a:SpecifiedLegalOrganization><a:ID schemeID="0002">123456789</a:ID></a:SpecifiedLegalOrganization></a:PayeeTradeParty></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        CheckFrench(!EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ublPayee), sellerLists).Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-partyIdentifierScheme") &&
              EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ublPayee.Replace("schemeID=\"0002\">payee", "schemeID=\"9999\">payee")), sellerLists).Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-partyIdentifierScheme") &&
              EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ciiPayee.Replace("schemeID=\"0002\">payee", "schemeID=\"9999\">payee")), sellerLists).Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-partyIdentifierScheme"),
              "French payee identifiers use the trusted ISO 6523 list in UBL and CII");
        var ublExtraParties = lineSellerUbl.Replace("<cac:InvoiceLine>", "<cac:AccountingCustomerParty><cac:Party><cac:AgentParty><cac:PartyIdentification><cbc:ID schemeID=\"9999\">agent</cbc:ID></cac:PartyIdentification><cbc:EndpointID schemeID=\"BAD\">endpoint</cbc:EndpointID><cac:PostalAddress><cac:Country><cbc:IdentificationCode>ZZ</cbc:IdentificationCode></cac:Country></cac:PostalAddress></cac:AgentParty></cac:Party></cac:AccountingCustomerParty><cac:Delivery><cac:DeliveryLocation><cbc:ID schemeID=\"9999\">location</cbc:ID></cac:DeliveryLocation></cac:Delivery><cac:InvoiceLine>");
        var ublExtraResult = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ublExtraParties), sellerLists);
        var ciiExtraParties = ciiPayee.Replace("<a:ApplicableHeaderTradeSettlement>", "<a:ApplicableHeaderTradeAgreement><a:BuyerAgentTradeParty><a:GlobalID schemeID=\"9999\">agent</a:GlobalID><a:URIUniversalCommunication><a:URIID schemeID=\"BAD\">endpoint</a:URIID></a:URIUniversalCommunication><a:PostalTradeAddress><a:CountryID>ZZ</a:CountryID></a:PostalTradeAddress></a:BuyerAgentTradeParty></a:ApplicableHeaderTradeAgreement><a:ApplicableHeaderTradeDelivery><a:ShipToTradeParty><a:GlobalID schemeID=\"9999\">location</a:GlobalID></a:ShipToTradeParty></a:ApplicableHeaderTradeDelivery><a:ApplicableHeaderTradeSettlement>");
        var ciiExtraResult = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ciiExtraParties), sellerLists);
        var ublExtraIso = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ublExtraParties.Replace("schemeID=\"BAD\"", "schemeID=\"0002\"")), sellerLists);
        var ciiExtraIso = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ciiExtraParties.Replace("schemeID=\"BAD\"", "schemeID=\"0002\"")), sellerLists);
        CheckFrench(ublExtraResult.Issues.Count(i => i.Rule == "AFNOR-1.5-CODE-partyIdentifierScheme") == 3 &&
              ciiExtraResult.Issues.Count(i => i.Rule == "AFNOR-1.5-CODE-partyIdentifierScheme") == 3 &&
              ublExtraResult.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-country") && ciiExtraResult.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-country") &&
              ublExtraIso.Issues.Count(i => i.Rule == "AFNOR-1.5-CODE-partyIdentifierScheme") == 2 &&
              ciiExtraIso.Issues.Count(i => i.Rule == "AFNOR-1.5-CODE-partyIdentifierScheme") == 2,
              "French agent endpoints and delivery-location schemes use ISO 6523 in UBL and CII");
        var lineDeliveryCountry = lineSellerUbl.Replace("<cac:InvoiceLine>", "<cac:InvoiceLine><cac:Delivery><cac:DeliveryLocation><cac:Address><cac:Country><cbc:IdentificationCode>ZZ</cbc:IdentificationCode></cac:Country></cac:Address></cac:DeliveryLocation></cac:Delivery>");
        var invalidLineDelivery = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(lineDeliveryCountry), sellerLists);
        CheckFrench(invalidLineDelivery.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-country"), "French UBL line-delivery country uses the trusted country list");
        var standardItemUbl = lineSellerUbl.Replace("<cac:ManufacturerParty>", "<cac:StandardItemIdentification><cbc:ID schemeID=\"0002\">item</cbc:ID></cac:StandardItemIdentification><cac:ManufacturerParty>");
        var standardItemGood = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(standardItemUbl), sellerLists);
        var standardItemBad = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(standardItemUbl.Replace("schemeID=\"0002\">item", "schemeID=\"9999\">item")), sellerLists);
        CheckFrench(standardItemGood.Complete && standardItemGood.Issues.Count == 0 && standardItemBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-partyIdentifierScheme"),
              "French standard item identifiers use the ISO 6523 scheme list");
        var measureDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"invoiceType":["380"],"unit":["KGM"]}}""");
        var measureLists = EInvoice.SDK.France.French15CodeLists.Load(measureDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(measureDescriptor)));
        const string attributeMeasureUbl = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cac:InvoiceLine><cac:Item><cac:AdditionalItemProperty><cbc:ValueQuantity unitCode="KGM">25</cbc:ValueQuantity></cac:AdditionalItemProperty></cac:Item></cac:InvoiceLine></Invoice>""";
        var measureGood = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(attributeMeasureUbl), measureLists);
        var measureBad = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(attributeMeasureUbl.Replace("KGM", "ZZZ")), measureLists);
        CheckFrench(measureGood.Complete && measureGood.Issues.Count == 0 && measureBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-unit"),
              "French UBL attribute measurements use the trusted unit code list");
        var extensionListDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"invoiceType":["380"],"language":["fra"],"lineStatus":["1"],"transportMode":["3"],"priceSpecification":["AAK"]}}""");
        var extensionLists = EInvoice.SDK.France.French15CodeLists.Load(extensionListDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(extensionListDescriptor)));
        const string ciiExtensionLists = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocument><a:TypeCode>380</a:TypeCode><a:LanguageID>fra</a:LanguageID></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineStatusCode>1</a:LineStatusCode></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeAgreement><a:GrossPriceProductTradePrice><a:TypeCode>AAK</a:TypeCode></a:GrossPriceProductTradePrice></a:SpecifiedLineTradeAgreement></a:IncludedSupplyChainTradeLineItem><a:ApplicableHeaderTradeDelivery><a:RelatedSupplyChainConsignment><a:SpecifiedLogisticsTransportMovement><a:ModeCode>3</a:ModeCode></a:SpecifiedLogisticsTransportMovement></a:RelatedSupplyChainConsignment></a:ApplicableHeaderTradeDelivery></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var extensionListOk = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ciiExtensionLists), extensionLists);
        var extensionListBad = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ciiExtensionLists.Replace(">fra<", ">zzz<").Replace(">AAK<", ">BAD<")), extensionLists);
        CheckFrench(extensionListOk.Complete && extensionListOk.Issues.Count == 0 && extensionListBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-language") &&
              extensionListBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-priceSpecification"), "French CII extended fields use their trusted code lists");
        var dueTypeDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"invoiceType":["380"],"taxType":["VAT","OTHER"],"taxDueDateTypeCii":["5"]}}""");
        var dueTypeLists = EInvoice.SDK.France.French15CodeLists.Load(dueTypeDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(dueTypeDescriptor)));
        const string ciiOtherTaxDue = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocument><a:TypeCode>380</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:ApplicableTradeTax><a:TypeCode>OTHER</a:TypeCode><a:DueDateTypeCode>BAD</a:DueDateTypeCode></a:ApplicableTradeTax></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var otherDueCode = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ciiOtherTaxDue), dueTypeLists);
        var vatDueCode = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ciiOtherTaxDue.Replace(">OTHER<", ">VAT<")), dueTypeLists);
        CheckFrench(!otherDueCode.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-taxDueDateTypeCii") && vatDueCode.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-taxDueDateTypeCii"),
              "French VAT due-date codes are assessed only for VAT tax entries");
        var ciiLineTaxDue = ciiOtherTaxDue.Replace("<a:ApplicableHeaderTradeSettlement>", "<a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeSettlement>")
            .Replace("</a:ApplicableHeaderTradeSettlement>", "</a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem>");
        var otherLineDueCode = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ciiLineTaxDue), dueTypeLists);
        var vatLineDueCode = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ciiLineTaxDue.Replace(">OTHER<", ">VAT<")), dueTypeLists);
        CheckFrench(!otherLineDueCode.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-taxDueDateTypeCii") && vatLineDueCode.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-taxDueDateTypeCii"),
              "French line-level VAT due-date codes are assessed only for VAT tax entries");
        var extensionDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"invoiceType":["380","381"],"taxDueDateTypeUbl":["3"]}}""");
        var extensionCodes = EInvoice.SDK.France.French15CodeLists.Load(extensionDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(extensionDescriptor)));
        const string extensionInvoice = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:ID>INV</cbc:ID><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cac:InvoiceLine><cac:InvoicePeriod><cbc:DescriptionCode>3</cbc:DescriptionCode></cac:InvoicePeriod><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>OLD</cbc:ID><cbc:DocumentTypeCode>381</cbc:DocumentTypeCode></cac:InvoiceDocumentReference></cac:BillingReference></cac:InvoiceLine></Invoice>""";
        var extensionOk = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(extensionInvoice), extensionCodes);
        var extensionBad = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(extensionInvoice.Replace(">381<", ">999<").Replace(">3<", ">9<")), extensionCodes);
        CheckFrench(extensionOk.Complete && extensionOk.Issues.Count == 0 && extensionBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-invoiceType") && extensionBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-taxDueDateTypeUbl"), "French extension codes for preceding invoices and line tax dates are checked");
        var noDocumentId = extensionInvoice.Replace("<cbc:ID>INV</cbc:ID>", "")
            .Replace("<cbc:DocumentTypeCode>381</cbc:DocumentTypeCode>", "<cbc:DocumentTypeCode>999</cbc:DocumentTypeCode><cbc:DocumentStatusCode>unknown</cbc:DocumentStatusCode>");
        var ambiguousLineStatus = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(noDocumentId), extensionCodes);
        CheckFrench(!ambiguousLineStatus.Complete && ambiguousLineStatus.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-invoiceType") &&
              !ambiguousLineStatus.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-lineReason"),
              "An ambiguous UBL line status preserves independent code-list findings");
        var characteristicDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"characteristic":["BRL"]}}""");
        var characteristicCodes = EInvoice.SDK.France.French15CodeLists.Load(characteristicDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(characteristicDescriptor)));
        const string characteristicInvoice = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cac:InvoiceLine><cac:Item><cac:AdditionalItemProperty><cbc:NameCode listID="6313">BRL</cbc:NameCode></cac:AdditionalItemProperty></cac:Item></cac:InvoiceLine></Invoice>""";
        var characteristicOk = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(characteristicInvoice), characteristicCodes);
        var characteristicBad = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(characteristicInvoice.Replace(">BRL<", ">NOPE<")), characteristicCodes);
        var characteristicOther = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(characteristicInvoice.Replace("6313", "FACTUR-X").Replace(">BRL<", ">NOPE<")), characteristicCodes);
        CheckFrench(characteristicOk.Complete && characteristicOk.Issues.Count == 0 && characteristicBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-characteristic") && characteristicOther.Issues.Count == 0, "French characteristic values use only their declared code list");
        var propertyInvoice = characteristicInvoice.Replace("<cac:InvoiceLine>", "<cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cac:InvoiceLine>")
            .Replace("</cac:AdditionalItemProperty>", "<cbc:Value>red</cbc:Value></cac:AdditionalItemProperty>");
        var propertyOk = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(propertyInvoice));
        var propertyMissing = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(propertyInvoice.Replace("<cbc:NameCode listID=\"6313\">BRL</cbc:NameCode>", "")));
        var propertyListBad = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(propertyInvoice.Replace("6313", "unknown")));
        CheckFrench(propertyOk.Complete && propertyOk.Issues.Count == 0 && propertyMissing.Issues.Any(i => i.Rule == "BR-FR-27") && propertyListBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-characteristicList"), "French item properties require a name or code and a permitted list identifier");
        var propertyBoth = propertyInvoice.Replace("<cbc:Value>red</cbc:Value>", "<cbc:Value>red</cbc:Value><cbc:ValueQuantity unitCode=\"KGM\">25</cbc:ValueQuantity>");
        var propertyQuantity = propertyInvoice.Replace("<cbc:Value>red</cbc:Value>", "<cbc:ValueQuantity unitCode=\"KGM\">25</cbc:ValueQuantity>");
        var propertyNoUnit = propertyQuantity.Replace(" unitCode=\"KGM\"", "");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(propertyBoth)).Issues.Any(i => i.Rule == "BR-FR-28") &&
              EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(propertyNoUnit)).Issues.Any(i => i.Rule == "BR-FR-28") &&
              !EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(propertyQuantity)).Issues.Any(i => i.Rule == "BR-FR-28"),
              "French item properties require one value form and a unit for quantities");
        var chargeDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"chargeReason":["FC"],"nonVatTaxType":["AAA"]}}""");
        var countryDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"country":["DE"]}}""");
        var countryCodes = EInvoice.SDK.France.French15CodeLists.Load(countryDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(countryDescriptor)));
        var currencyDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"currency":["EUR"]}}""");
        var currencyCodes = EInvoice.SDK.France.French15CodeLists.Load(currencyDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(currencyDescriptor)));
        var dateDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"dateFormat":["102"]}}""");
        var dateCodes = EInvoice.SDK.France.French15CodeLists.Load(dateDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(dateDescriptor)));
        const string ciiReferenceDate = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100" xmlns:q="urn:un:unece:uncefact:data:standard:QualifiedDataType:100"><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:InvoiceReferencedDocument><a:FormattedIssueDateTime><q:DateTimeString format="999">20261201</q:DateTimeString></a:FormattedIssueDateTime></a:InvoiceReferencedDocument></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        CheckFrench(EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ciiReferenceDate), dateCodes).Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-dateFormat"),
              "French CII qualified referenced-document dates use the date-format code list");
        const string cdarMissingReasonList = """<r:CrossDomainAcknowledgementAndResponse xmlns:r="urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:AcknowledgementDocument><a:ReferenceReferencedDocument><a:ProcessConditionCode>213</a:ProcessConditionCode><a:SpecifiedDocumentStatus><a:ReasonCode>reason</a:ReasonCode><a:SpecifiedDocumentCharacteristic><a:ValueAmount currencyID="ZZZ">1</a:ValueAmount></a:SpecifiedDocumentCharacteristic></a:SpecifiedDocumentStatus></a:ReferenceReferencedDocument></r:AcknowledgementDocument></r:CrossDomainAcknowledgementAndResponse>""";
        var incompleteReasonCodes = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(cdarMissingReasonList), currencyCodes);
        CheckFrench(!incompleteReasonCodes.Complete && incompleteReasonCodes.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-currency"),
              "French CDAR currency findings survive missing status-reason context");
        const string countryUbl = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cac:Delivery><cac:DeliveryLocation><cac:Address><cac:Country><cbc:IdentificationCode>ZZ</cbc:IdentificationCode></cac:Country></cac:Address></cac:DeliveryLocation></cac:Delivery><cac:InvoiceLine><cac:Item><cac:OriginCountry><cbc:IdentificationCode>ZZ</cbc:IdentificationCode></cac:OriginCountry></cac:Item></cac:InvoiceLine></Invoice>""";
        const string countryCii = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:SpecifiedTradeProduct><a:OriginTradeCountry><a:ID>ZZ</a:ID></a:OriginTradeCountry></a:SpecifiedTradeProduct></a:IncludedSupplyChainTradeLineItem><a:ApplicableHeaderTradeDelivery><a:ShipToTradeParty><a:PostalTradeAddress><a:CountryID>ZZ</a:CountryID></a:PostalTradeAddress></a:ShipToTradeParty></a:ApplicableHeaderTradeDelivery></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        CheckFrench(EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(countryUbl), countryCodes).Issues.Count(i => i.Rule == "AFNOR-1.5-CODE-country") == 2 &&
              EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(countryCii), countryCodes).Issues.Count(i => i.Rule == "AFNOR-1.5-CODE-country") == 2,
              "French CII and UBL country lists cover delivery and item origin");
        var partialListDocument = countryUbl.Replace("<cac:Delivery>", "<cac:AccountingSupplierParty><cac:Party><cac:PartyIdentification><cbc:ID schemeID=\"unknown\">id</cbc:ID></cac:PartyIdentification></cac:Party></cac:AccountingSupplierParty><cac:Delivery>");
        var partialListResult = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(partialListDocument), countryCodes);
        CheckFrench(!partialListResult.Complete && partialListResult.Issues.Count(i => i.Rule == "AFNOR-1.5-CODE-country") == 2,
              "French code-list checks retain known findings when another list is absent");
        var ciiSellerDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"country":["DE"],"partyIdentifierScheme":["0002"],"endpointScheme":["EM"]}}""");
        var sellerCodeLists = EInvoice.SDK.France.French15CodeLists.Load(ciiSellerDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(ciiSellerDescriptor)));
        const string ciiLineSellerCodes = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeAgreement><a:ItemSellerTradeParty><a:GlobalID schemeID="bad">id</a:GlobalID><a:SpecifiedLegalOrganization><a:ID schemeID="bad">id</a:ID></a:SpecifiedLegalOrganization><a:PostalTradeAddress><a:CountryID>ZZ</a:CountryID></a:PostalTradeAddress><a:URIUniversalCommunication><a:URIID schemeID="bad">id</a:URIID></a:URIUniversalCommunication></a:ItemSellerTradeParty></a:SpecifiedLineTradeAgreement></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var lineSellerCodeResult = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ciiLineSellerCodes), sellerCodeLists);
        CheckFrench(lineSellerCodeResult.Issues.Count(i => i.Rule == "AFNOR-1.5-CODE-partyIdentifierScheme") == 2 &&
              lineSellerCodeResult.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-endpointScheme") &&
              lineSellerCodeResult.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-country"),
              "French CII line seller identifiers, endpoint and country use their code lists");
        var chargeCodes = EInvoice.SDK.France.French15CodeLists.Load(chargeDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(chargeDescriptor)));
        const string extendedCharge = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:CustomizationID>urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr</cbc:CustomizationID><cac:AllowanceCharge><cbc:ChargeIndicator>true</cbc:ChargeIndicator><cbc:AllowanceChargeReasonCode>AAA</cbc:AllowanceChargeReasonCode></cac:AllowanceCharge></Invoice>""";
        var extendedTaxCode = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(extendedCharge), chargeCodes);
        var ordinaryTaxCode = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(extendedCharge.Replace("extended-ctc-fr", "en16931")), chargeCodes);
        CheckFrench(extendedTaxCode.Complete && extendedTaxCode.Issues.Count == 0 && ordinaryTaxCode.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-chargeReason"), "French non-VAT tax codes are accepted only in the extended CTC profile");
        var priceCharge = extendedCharge.Replace("</Invoice>", "<cac:InvoiceLine><cac:Price><cac:AllowanceCharge><cbc:ChargeIndicator>true</cbc:ChargeIndicator><cbc:AllowanceChargeReasonCode listID=\"5153\">AAA</cbc:AllowanceChargeReasonCode></cac:AllowanceCharge></cac:Price></cac:InvoiceLine></Invoice>");
        var priceCodeOk = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(priceCharge), chargeCodes);
        var priceCodeBad = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(priceCharge.Replace("listID=\"5153\">AAA", "listID=\"5153\">INVALID")), chargeCodes);
        var priceListMissing = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(priceCharge.Replace(" listID=\"5153\"", "")), chargeCodes);
        CheckFrench(priceCodeOk.Complete && priceCodeOk.Issues.Count == 0 && priceCodeBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-nonVatTaxType") &&
              priceListMissing.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-nonVatTaxList"), "French unit-price non-VAT tax codes require the 5153 list identifier");
        var discountDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"allowanceReason":["95"]}}""");
        var discountCodes = EInvoice.SDK.France.French15CodeLists.Load(discountDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(discountDescriptor)));
        const string priceDiscount = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:CustomizationID>urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr</cbc:CustomizationID><cac:InvoiceLine><cac:Price><cac:AllowanceCharge><cbc:ChargeIndicator>false</cbc:ChargeIndicator><cbc:AllowanceChargeReasonCode>95</cbc:AllowanceChargeReasonCode></cac:AllowanceCharge></cac:Price></cac:InvoiceLine></Invoice>""";
        var priceDiscountOk = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(priceDiscount), discountCodes);
        var priceDiscountBad = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(priceDiscount.Replace(">95<", ">INVALID<")), discountCodes);
        CheckFrench(priceDiscountOk.Complete && priceDiscountOk.Issues.Count == 0 && priceDiscountBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-allowanceReason"), "French extended unit-price discount reasons use the trusted allowance list");
        var mappedNotes = EInvoice.SDK.France.FrenchReporting15Mapping.MapNotes([new("AAB", "one"), new("TXD", "two"), new("OTHER", "three")]);
        var noteMeanings = EInvoice.SDK.France.FrenchNoteMeaning15.Check([new("ACC", EInvoice.SDK.France.FrenchNoteMeaning.FactoringSubrogation), new("SUR", EInvoice.SDK.France.FrenchNoteMeaning.LegalInformation)]);
        var unknownMeaning = EInvoice.SDK.France.FrenchNoteMeaning15.Check([new("AAI", EInvoice.SDK.France.FrenchNoteMeaning.Unknown)]);
        var partialMeaning = EInvoice.SDK.France.FrenchNoteMeaning15.Check([new("SUR", EInvoice.SDK.France.FrenchNoteMeaning.LegalInformation), new("AAI", EInvoice.SDK.France.FrenchNoteMeaning.Unknown)]);
        var otherMeaning = EInvoice.SDK.France.FrenchNoteMeaning15.Check([new("TXD", EInvoice.SDK.France.FrenchNoteMeaning.Other)]);
        CheckFrench(noteMeanings.Complete && noteMeanings.Issues.Count == 1 && noteMeanings.Issues[0].Rule == "BR-FR-07" && !unknownMeaning.Complete,
              "French note subjects use caller-supplied meaning and leave unknown meaning incomplete");
        CheckFrench(otherMeaning.Complete && otherMeaning.Issues.Count == 0, "French notes outside BR-FR-07 can be classified explicitly");
        CheckFrench(!partialMeaning.Complete && partialMeaning.Issues.Any(i => i.Rule == "BR-FR-07" && i.Severity == "error"),
              "French classified-note violations remain visible alongside unknown meanings");
        const string classifiedUblNote = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:Note>#ABL#legal text</cbc:Note></Invoice>""";
        var boundNote = EInvoice.SDK.France.FrenchNoteMeaning15.CheckInvoiceXml(Encoding.UTF8.GetBytes(classifiedUblNote), new Dictionary<int, EInvoice.SDK.France.FrenchNoteMeaning> { [0] = EInvoice.SDK.France.FrenchNoteMeaning.LegalInformation });
        var unboundNote = EInvoice.SDK.France.FrenchNoteMeaning15.CheckInvoiceXml(Encoding.UTF8.GetBytes(classifiedUblNote), new Dictionary<int, EInvoice.SDK.France.FrenchNoteMeaning>());
        CheckFrench(boundNote.Complete && boundNote.Issues.Count == 0 && !unboundNote.Complete,
              "French note classifications bind to ordered UBL invoice notes");
        var classifiedCiiNote = ciiHeaderSeller.Replace("<a:TypeCode>380</a:TypeCode>", "<a:IncludedNote><a:Content>Factoring</a:Content><a:SubjectCode>ACC</a:SubjectCode></a:IncludedNote><a:TypeCode>380</a:TypeCode>");
        var requiredCiiNotes = ciiHeaderSeller.Replace("<a:TypeCode>380</a:TypeCode>", "<a:IncludedNote><a:Content>reviewed</a:Content><a:SubjectCode>PMT</a:SubjectCode></a:IncludedNote><a:IncludedNote><a:Content>reviewed</a:Content><a:SubjectCode>PMD</a:SubjectCode></a:IncludedNote><a:IncludedNote><a:Content>reviewed</a:Content><a:SubjectCode>AAB</a:SubjectCode></a:IncludedNote><a:TypeCode>380</a:TypeCode>");
        var requiredCiiReview = EInvoice.SDK.France.FrenchInvoice15NotesSupplement.CheckRequiredContent(Encoding.UTF8.GetBytes(requiredCiiNotes), new Dictionary<string, bool> { ["PMT"] = true, ["PMD"] = true, ["AAB"] = false });
        CheckFrench(requiredCiiReview.Complete && requiredCiiReview.Issues.Any(i => i.Rule == "BR-FR-05"), "French required CII note content uses reviewed evidence");
        var ciiNoteGood = EInvoice.SDK.France.FrenchNoteMeaning15.CheckInvoiceXml(Encoding.UTF8.GetBytes(classifiedCiiNote), new Dictionary<int, EInvoice.SDK.France.FrenchNoteMeaning> { [0] = EInvoice.SDK.France.FrenchNoteMeaning.FactoringSubrogation });
        var ciiNoteWrong = EInvoice.SDK.France.FrenchNoteMeaning15.CheckInvoiceXml(Encoding.UTF8.GetBytes(classifiedCiiNote), new Dictionary<int, EInvoice.SDK.France.FrenchNoteMeaning> { [0] = EInvoice.SDK.France.FrenchNoteMeaning.LegalInformation });
        var ciiNoteOutOfRange = EInvoice.SDK.France.FrenchNoteMeaning15.CheckInvoiceXml(Encoding.UTF8.GetBytes(classifiedCiiNote), new Dictionary<int, EInvoice.SDK.France.FrenchNoteMeaning> { [1] = EInvoice.SDK.France.FrenchNoteMeaning.FactoringSubrogation });
        CheckFrench(ciiNoteGood.Complete && ciiNoteGood.Issues.Count == 0 && ciiNoteWrong.Issues.Any(i => i.Rule == "BR-FR-07") && !ciiNoteOutOfRange.Complete,
              "French CII note classifications reject mismatches and invalid positions");
        var entityNotes = EInvoice.SDK.France.FrenchReporting15Mapping.MapNotes([new("TXD", "MEMBRE_ASSUJETTI_UNIQUE"), new("AAB", "MEMBRE_ASSUJETTI_UNIQUE")]);
        CheckFrench(entityNotes.Count == 2 && entityNotes[0].Content == "Membre d'un assujetti unique" && entityNotes[1].Content == "MEMBRE_ASSUJETTI_UNIQUE", "French reporting translates only the TXD single-taxable-entity marker");
        var longReportingNote = new string('a', 1023) + "\U0001F4C4" + "trailing";
        var truncatedReportingNote = EInvoice.SDK.France.FrenchReporting15Mapping.MapNotes([new("AAB", longReportingNote)])[0].Content;
        CheckFrench(truncatedReportingNote == new string('a', 1023) + "\U0001F4C4" && EInvoice.SDK.France.FrenchReporting15Mapping.TruncateReportingText("short") == "short", "French reporting text is limited without splitting a supplementary character");
        var rejectedReportingRate = false;
        try { EInvoice.SDK.France.FrenchReporting15Mapping.MapReportingVatRate("S", 19m); }
        catch (InvalidDataException) { rejectedReportingRate = true; }
        CheckFrench(EInvoice.SDK.France.FrenchReporting15Mapping.MapReportingVatRate("O", null) == 0m &&
              EInvoice.SDK.France.FrenchReporting15Mapping.MapReportingVatRate("S", 19.6m) == 19.6m && rejectedReportingRate,
              "French reporting mapping uses permitted VAT rates and rejects unsupported rates");
        CheckFrench(mappedNotes.Count == 2 && mappedNotes[0].Content == "one" && mappedNotes[1].Content == "two" &&
              EInvoice.SDK.France.FrenchReporting15Mapping.MapVatRate("O", null) == 0m &&
              EInvoice.SDK.France.FrenchReporting15Mapping.MapUblDate("2026-12-10") == "20261210" &&
              EInvoice.SDK.France.FrenchReporting15Mapping.MapItemPriceAdjustment([3m, 2m], [7m]) == -2m,
              "French reporting mapping preserves individual notes, zero rate, date and negative adjustment");
        const string extendedCii = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100" xmlns:u="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100"><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>1</a:LineID></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeAgreement><a:NetPriceProductTradePrice><a:IncludedTradeTax><a:GrandTotalAmount>12.345678901234567890</a:GrandTotalAmount></a:IncludedTradeTax></a:NetPriceProductTradePrice><a:GrossPriceProductTradePrice><a:AppliedTradeAllowanceCharge><a:ChargeIndicator><u:Indicator>true</u:Indicator></a:ChargeIndicator><a:ActualAmount>2.50</a:ActualAmount></a:AppliedTradeAllowanceCharge></a:GrossPriceProductTradePrice></a:SpecifiedLineTradeAgreement></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var extensions = EInvoice.SDK.France.French15ExtendedReader.Read(Encoding.UTF8.GetBytes(extendedCii));
        CheckFrench(extensions.Lines.Count == 1 && extensions.Lines[0].TaxInclusiveNetPrices.Single() == "12.345678901234567890" &&
              extensions.Lines[0].PriceAdjustments.Single().ChargeIndicator == "true", "French EXTENDED reader preserves exact price and charge fields");
        var groupedExtendedCii = extendedCii.Replace("<a:LineID>1</a:LineID>", "<a:LineID>1</a:LineID><a:ParentLineID>0</a:ParentLineID><a:LineStatusReasonCode>GROUP</a:LineStatusReasonCode>")
            .Replace("<a:SpecifiedLineTradeAgreement>", "<a:SpecifiedLineTradeAgreement><a:ItemSellerTradeParty><a:SpecifiedTaxRegistration><a:ID schemeID=\"VA\">FR123</a:ID></a:SpecifiedTaxRegistration></a:ItemSellerTradeParty>")
            .Replace("</a:SpecifiedLineTradeAgreement>", "</a:SpecifiedLineTradeAgreement><a:SpecifiedLineTradeSettlement><a:AdditionalReferencedDocument><a:ReferenceTypeCode>AFL</a:ReferenceTypeCode><a:IssuerAssignedID>INV-1</a:IssuerAssignedID></a:AdditionalReferencedDocument><a:SpecifiedTradeSettlementLineMonetarySummation><a:TaxTotalAmount currencyID=\"EUR\">2.000</a:TaxTotalAmount><a:GrandTotalAmount currencyID=\"EUR\">12.000</a:GrandTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement>");
        var groupedCiiLine = EInvoice.SDK.France.French15ExtendedReader.Read(Encoding.UTF8.GetBytes(groupedExtendedCii)).Lines.Single();
        const string groupedExtendedUbl = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:ID>INV-1</cbc:ID><cac:InvoiceLine><cbc:ID>1</cbc:ID><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>INV-1</cbc:ID><cbc:DocumentStatusCode>GROUP</cbc:DocumentStatusCode></cac:InvoiceDocumentReference><cac:BillingReferenceLine><cbc:ID>0</cbc:ID></cac:BillingReferenceLine></cac:BillingReference><cac:DocumentReference><cbc:ID schemeID="AFL">INV-1</cbc:ID></cac:DocumentReference><cac:TaxTotal><cbc:TaxAmount currencyID="EUR">2.000</cbc:TaxAmount></cac:TaxTotal><cac:Item><cac:ManufacturerParty><cac:PartyTaxScheme><cbc:CompanyID>FR123</cbc:CompanyID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:PartyTaxScheme></cac:ManufacturerParty></cac:Item></cac:InvoiceLine></Invoice>""";
        var groupedUblLine = EInvoice.SDK.France.French15ExtendedReader.Read(Encoding.UTF8.GetBytes(groupedExtendedUbl)).Lines.Single();
        var ciiPriorLine = EInvoice.SDK.France.French15ExtendedReader.Read(Encoding.UTF8.GetBytes(groupedExtendedCii.Replace("</a:SpecifiedLineTradeSettlement>", "<a:InvoiceReferencedDocument><a:IssuerAssignedID>OLD</a:IssuerAssignedID><a:FormattedIssueDateTime><q:DateTimeString xmlns:q=\"urn:un:unece:uncefact:data:standard:QualifiedDataType:100\" format=\"102\">20260101</q:DateTimeString></a:FormattedIssueDateTime></a:InvoiceReferencedDocument></a:SpecifiedLineTradeSettlement>"))).Lines.Single();
        var ublPriorLine = EInvoice.SDK.France.French15ExtendedReader.Read(Encoding.UTF8.GetBytes(groupedExtendedUbl.Replace("<cac:DocumentReference>", "<cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>OLD</cbc:ID><cbc:IssueDate>2026-01-01</cbc:IssueDate></cac:InvoiceDocumentReference></cac:BillingReference><cac:DocumentReference>"))).Lines.Single();
        var ublSameIdPriorLine = EInvoice.SDK.France.French15ExtendedReader.Read(Encoding.UTF8.GetBytes(groupedExtendedUbl.Replace("<cac:DocumentReference>", "<cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>INV-1</cbc:ID><cbc:IssueDate>2026-01-01</cbc:IssueDate></cac:InvoiceDocumentReference></cac:BillingReference><cac:DocumentReference>"))).Lines.Single();
        var sameIdGroupedCorrection = groupedExtendedUbl.Replace("<cbc:ID>INV-1</cbc:ID><cac:InvoiceLine>", "<cbc:ID>INV-1</cbc:ID><cbc:ProfileID>S9</cbc:ProfileID><cbc:InvoiceTypeCode>389</cbc:InvoiceTypeCode><cac:InvoiceLine>")
            .Replace("<cac:BillingReferenceLine><cbc:ID>0</cbc:ID></cac:BillingReferenceLine>", "")
            .Replace("<cac:DocumentReference>", "<cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>INV-1</cbc:ID><cbc:IssueDate>2026-01-01</cbc:IssueDate></cac:InvoiceDocumentReference></cac:BillingReference><cac:DocumentReference>");
        var sameIdGroupStructure = EInvoice.SDK.France.FrenchMultiSeller15Structure.Check(Encoding.UTF8.GetBytes(sameIdGroupedCorrection));
        CheckFrench(groupedCiiLine.LineSubtype == "GROUP" && groupedCiiLine.ParentLineId == "0" && groupedCiiLine.AflReferenceIds.Single() == "INV-1" &&
              groupedCiiLine.SellerVatIds.Single() == "FR123" && groupedCiiLine.LineTaxAmounts.Single() == new EInvoice.SDK.France.French15LexicalAmount("2.000", "EUR") &&
              groupedCiiLine.LineGrossAmounts.Single() == new EInvoice.SDK.France.French15LexicalAmount("12.000", "EUR") &&
              groupedUblLine.LineSubtype == "GROUP" && groupedUblLine.ParentLineId == "0" && groupedUblLine.AflReferenceIds.Single() == "INV-1" &&
              groupedUblLine.SellerVatIds.Single() == "FR123" && groupedUblLine.LineTaxAmounts.Single() == new EInvoice.SDK.France.French15LexicalAmount("2.000", "EUR") && groupedUblLine.LineGrossAmounts.Count == 0,
              "French extended reader preserves mapped group fields and exact tax amounts without inventing UBL gross amounts");
        CheckFrench(ciiPriorLine.PriorInvoiceReferences.Single() == new EInvoice.SDK.France.French15PriorInvoiceReference("OLD", "20260101", "102") &&
              ublPriorLine.PriorInvoiceReferences.Single() == new EInvoice.SDK.France.French15PriorInvoiceReference("OLD", "2026-01-01", null) &&
              ublSameIdPriorLine.PriorInvoiceReferences.Single() == new EInvoice.SDK.France.French15PriorInvoiceReference("INV-1", "2026-01-01", null),
              "French extended reader preserves line-level prior invoice references without including the current invoice");
        CheckFrench(sameIdGroupStructure.Complete && sameIdGroupStructure.Issues.Any(i => i.Rule == "BR-FR-BD-02"),
              "French group structure distinguishes a same-ID prior invoice from group metadata");
        var negativeCharge = EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(extendedCii.Replace(">2.50<", ">-2.500001<")));
        CheckFrench(negativeCharge.Issues.Any(i => i.Rule == "BR-FR-DEC-03"), "French item-price charge checks the allowed sign and precision");
        var context = EInvoice.SDK.France.FrenchInvoiceContext15.Check(new DateOnly(2026, 12, 11), new DateOnly(2026, 12, 10), true);
        var missingContext = EInvoice.SDK.France.FrenchInvoiceContext15.Check(new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 10), null);
        CheckFrench(context.Complete && context.Issues.Any(i => i.Rule == "BR-FR-CO-01") && context.Issues.Any(i => i.Rule == "BR-FR-CO-02") && !missingContext.Complete,
              "French contextual checks require external date and duplicate evidence");
        const string identityXml = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:ID>INV-1</cbc:ID><cbc:IssueDate>2026-12-10</cbc:IssueDate><cac:AccountingSupplierParty><cac:Party><cac:PartyLegalEntity><cbc:CompanyID schemeID="0002">123456789</cbc:CompanyID></cac:PartyLegalEntity></cac:Party></cac:AccountingSupplierParty></Invoice>""";
        var missingPartyFields = EInvoice.SDK.France.FrenchInvoice15PartyRequirements.Check(Encoding.UTF8.GetBytes(identityXml));
        CheckFrench(missingPartyFields.Complete && new[] { "BR-06", "BR-07", "BR-09", "BR-11" }.All(rule => missingPartyFields.Issues.Any(i => i.Rule == rule)),
            "French invoice requires seller and buyer legal names and postal countries");
        var partialIdentityXml = identityXml.Replace("INV-1", "invalid id").Replace("2026-12-10", "not-a-date");
        var partialIdentity = EInvoice.SDK.France.FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(partialIdentityXml));
        CheckFrench(!partialIdentity.Complete && partialIdentity.Issues.Any(i => i.Rule == "BR-FR-02"),
            "French identity retains an independently invalid identifier when its date is unreadable");
        var missingInvoiceIdentity = identityXml.Replace("<cbc:ID>INV-1</cbc:ID>", "").Replace("<cbc:IssueDate>2026-12-10</cbc:IssueDate>", "");
        var missingInvoiceIdentityIssues = EInvoice.SDK.France.FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(missingInvoiceIdentity)).Issues;
        CheckFrench(missingInvoiceIdentityIssues.Any(i => i.Rule == "BR-01") && missingInvoiceIdentityIssues.Any(i => i.Rule == "BR-02") &&
                    missingInvoiceIdentityIssues.Any(i => i.Rule == "BR-03") && missingInvoiceIdentityIssues.Any(i => i.Rule == "BR-05"),
            "French invoice validation requires a profile, number, issue date and currency");
        var identity = EInvoice.SDK.France.FrenchInvoiceContext15.ReadIdentity(Encoding.UTF8.GetBytes(identityXml));
        var deliveryContext = identityXml.Replace("</Invoice>", "<cac:InvoiceLine><cac:Delivery><cbc:ActualDeliveryDate>2026-12-01</cbc:ActualDeliveryDate></cac:Delivery></cac:InvoiceLine></Invoice>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoiceContext15.HasDeliveryDateOrPeriod(Encoding.UTF8.GetBytes(identityXml)) == false &&
              EInvoice.SDK.France.FrenchInvoiceContext15.HasDeliveryDateOrPeriod(Encoding.UTF8.GetBytes(deliveryContext)) == true,
              "French business context detects mapped line delivery dates");
        var typeBound = identityXml.Replace("<cbc:IssueDate>", "<cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cbc:IssueDate>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoiceContext15.ReadDocumentType(Encoding.UTF8.GetBytes(typeBound)) == "380" &&
              EInvoice.SDK.France.FrenchInvoiceContext15.ReadDocumentType(Encoding.UTF8.GetBytes(typeBound.Replace("<cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode>", "<cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cbc:InvoiceTypeCode>381</cbc:InvoiceTypeCode>"))) is null,
              "French document-type extraction rejects ambiguous invoice types");
        CheckFrench(EInvoice.SDK.France.FrenchInvoiceContext15.ReadIssueDate(Encoding.UTF8.GetBytes(identityXml)) == new DateOnly(2026, 12, 10) &&
              EInvoice.SDK.France.FrenchInvoiceContext15.ReadIssueDate(Encoding.UTF8.GetBytes(identityXml.Replace("<cbc:IssueDate>2026-12-10</cbc:IssueDate>", "<cbc:IssueDate>2026-12-10</cbc:IssueDate><cbc:IssueDate>2026-12-11</cbc:IssueDate>"))) is null,
              "French issue date extraction rejects ambiguous invoice dates");
        CheckFrench(identity is { InvoiceNumber: "INV-1", InvoiceYear: 2026, SellerSiren: "123456789" } &&
              EInvoice.SDK.France.FrenchInvoiceContext15.ReadIdentity(Encoding.UTF8.GetBytes(identityXml.Replace("schemeID=\"0002\"", "schemeID=\"0009\""))) is null,
              "French duplicate identity requires a correctly sized explicit seller identifier");
        var siretIdentity = identityXml.Replace("schemeID=\"0002\">123456789", "schemeID=\"0009\">12345678900001");
        CheckFrench(EInvoice.SDK.France.FrenchInvoiceContext15.ReadIdentity(Encoding.UTF8.GetBytes(siretIdentity)) is null &&
              EInvoice.SDK.France.FrenchInvoiceContext15.ReadIdentity(Encoding.UTF8.GetBytes(siretIdentity.Replace("12345678900001", "1234567890000x"))) is null,
              "French duplicate identity requires the legal SIREN, not a SIRET in its place");
        var identifiedParty = identityXml.Replace("<cac:PartyLegalEntity>", "<cac:PartyIdentification><cbc:ID schemeID=\"0009\">12345678900001</cbc:ID></cac:PartyIdentification><cac:PartyLegalEntity>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoiceContext15.ReadIdentity(Encoding.UTF8.GetBytes(identifiedParty)) is { SellerSiren: "123456789" } &&
              EInvoice.SDK.France.FrenchInvoiceContext15.ReadIdentity(Encoding.UTF8.GetBytes(identifiedParty.Replace("12345678900001", "98765432100001"))) is null &&
              EInvoice.SDK.France.FrenchInvoiceContext15.ReadIdentity(Encoding.UTF8.GetBytes(identifiedParty.Replace("<cbc:CompanyID schemeID=\"0002\">123456789</cbc:CompanyID>", ""))) is null,
              "French duplicate identity accepts consistent seller identifiers and rejects conflicts");
        CheckFrench(EInvoice.SDK.France.FrenchInvoiceContext15.ReadIdentity(Encoding.UTF8.GetBytes(identityXml.Replace("<cbc:ID>INV-1</cbc:ID>", "<cbc:ID>INV-1</cbc:ID><cbc:ID>INV-2</cbc:ID>"))) is null,
              "French duplicate identity rejects ambiguous invoice numbers");
        CheckFrench(EInvoice.SDK.France.FrenchInvoiceContext15.ReadIdentity(Encoding.UTF8.GetBytes(identityXml.Replace("<cbc:ID>INV-1</cbc:ID>", "<cbc:ID>INV<cbc:ID>1</cbc:ID></cbc:ID>"))) is null,
              "French duplicate identity rejects mixed-content identifiers");
        var facts = new EInvoice.SDK.France.FrenchBusinessContext15Evidence(new DateOnly(2027, 9, 1), "386", true, true,
            null, null, null, null, true, false, true, false, [new("S8", true, true, false)]);
        var factResult = EInvoice.SDK.France.FrenchBusinessContext15.Check(facts);
        var partialFacts = EInvoice.SDK.France.FrenchBusinessContext15.Check(facts with { DeliveryDateKnownAndDifferent = null });
        CheckFrench(factResult.Complete && new[] { "BR-FR-14", "BR-FR-CO-06", "BR-FR-CO-17", "BR-FR-MV-04" }.All(rule => factResult.Issues.Any(i => i.Rule == rule)),
              "French business-context checks apply the supplied delivery, deposit and line-seller facts");
        CheckFrench(!partialFacts.Complete && partialFacts.Issues.Any(i => i.Rule == "BR-FR-14" && i.Severity == "error"),
              "French established business-context violations remain visible alongside missing facts");
        if (frenchFailures.Count != 0)
            throw new Exception("French smoke checks failed: " + string.Join(", ", frenchFailures));
        return 34;
    });
    Console.WriteLine($"Executed {cases.Length + 26 + additional + diagnostics + profiles + registry + portable + assets + schemaCases + documents + peppol + france} validation cases.");
    if (suiteFailures.Count != 0)
        throw new Exception("Smoke suites failed: " + string.Join(", ", suiteFailures));
}
finally { folder.Delete(true); }
