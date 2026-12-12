// Runs smoke checks and worker isolation probes for validation and integration.

using EInvoice.Validation;
using EInvoice.SDK.Invoices;
using System.Xml;
using System.Xml.Schema;
using System.Xml.Linq;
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
    var france = TraceSuite("France.LifecycleStatus", () =>
    {
        var frenchFailures = new List<string>();
        var oldFrenchInvoiceSignature = typeof(EInvoice.SDK.France.French15CompositeValidator).GetMethods().Any(m => m.Name == "CheckInvoice" && m.GetParameters().Length == 18);
        var oldFrenchCdarSignature = typeof(EInvoice.SDK.France.French15CompositeValidator).GetMethods().Any(m => m.Name == "CheckCdar" && m.GetParameters().Length == 10);
        var oldFrenchBusinessSignature = typeof(EInvoice.SDK.France.FrenchInvoice15BusinessSupplement).GetMethods().Any(m => m.Name == "Check" && m.GetParameters().Length == 4);
        void CheckFrench(bool ok, string name)
        {
            if (ok) Console.WriteLine("Passed: " + name);
            else { frenchFailures.Add(name); Console.Error.WriteLine("Failed: " + name); }
        }
        CheckFrench(oldFrenchInvoiceSignature && oldFrenchCdarSignature && oldFrenchBusinessSignature,
              "French validation retains the previous public method signatures");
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
        var limitedExchange = validator.Check(Encoding.UTF8.GetBytes("<Invoice xmlns='urn:example:fr'>1.50</Invoice>"), new XmlInputLimits(4, 4));
        CheckFrench(!limitedExchange.Complete && limitedExchange.Issues.Any(i => i.Stage == "xml"), "French exchange schema respects explicit input limits");
        var rejected = validator.Check(Encoding.UTF8.GetBytes("<Invoice xmlns='urn:example:fr'>wrong</Invoice>"));
        var wrongRoot = validator.Check(Encoding.UTF8.GetBytes("<Other xmlns='urn:example:fr'/>"));
        CheckFrench(accepted.Complete && accepted.SchemaConformant, "French schema accepts the expected root and type");
        CheckFrench(rejected.Complete && !rejected.SchemaConformant, "French schema reports invalid content");
        CheckFrench(wrongRoot.Complete && !wrongRoot.SchemaConformant, "French schema rejects an undeclared document root");
        const string ciiNs = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        var boundSchemaBytes = Encoding.UTF8.GetBytes($"<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\" targetNamespace=\"{ciiNs}\"><xs:element name=\"CrossIndustryInvoice\" type=\"xs:anyType\"/></xs:schema>");
        File.WriteAllBytes(Path.Combine(root, "bound.xsd"), boundSchemaBytes);
        var boundManifest = new RuleAssetManifest("fixture-version", "https://example.org", "fixture", [new RuleAsset("bound.xsd", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(boundSchemaBytes)))]);
        var boundDefinition = new EInvoice.SDK.France.FrenchSchemaPackageDefinition(boundManifest, "bound.xsd", "CrossIndustryInvoice", ciiNs, [], []) { DocumentIdentifiers = ["urn:cen.eu:en16931:2017"] };
        var boundDescriptor = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(boundDefinition);
        var boundValidator = EInvoice.SDK.France.FrenchExchangeSchemaValidator.Load(root, boundDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(boundDescriptor)));
        EInvoice.SDK.France.FrenchExchangeSchemaValidator Bounded(EInvoice.SDK.France.FrenchSchemaPackageDefinition definition)
        {
            var bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(definition with { ValidFrom = new DateOnly(2026, 1, 1), ValidThrough = new DateOnly(2026, 12, 31) });
            return EInvoice.SDK.France.FrenchExchangeSchemaValidator.Load(root, bytes, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)));
        }
        var boundedInvoiceSchema = Bounded(boundDefinition);
        var ciiProfile = Encoding.UTF8.GetBytes("""<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>urn:cen.eu:en16931:2017</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext></r:CrossIndustryInvoice>""");
        var wrongProfile = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(ciiProfile).Replace("urn:cen.eu:en16931:2017", "urn:other"));
        CheckFrench(boundValidator.CheckInvoice(ciiProfile, new XmlInputLimits()).Complete &&
              !boundValidator.CheckInvoice(wrongProfile, new XmlInputLimits()).Complete &&
              !boundValidator.CheckCdar(ciiProfile, new XmlInputLimits()).Complete &&
              !boundValidator.CheckReporting(ciiProfile, new XmlInputLimits()).Complete,
              "French selected schemas bind exact profile and document syntax");
        var noBinding = EInvoice.SDK.France.FrenchExchangeSchemaValidator.Load(root,
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(boundDefinition with { DocumentIdentifiers = null }),
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(boundDefinition with { DocumentIdentifiers = null }))));
        CheckFrench(!noBinding.CheckInvoice(ciiProfile, new XmlInputLimits()).Complete,
              "French invoice schema without a profile binding remains incomplete");
        var invertedPeriod = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(boundDefinition with { ValidFrom = new DateOnly(2027, 1, 1), ValidThrough = new DateOnly(2026, 12, 31) });
        var invertedRejected = false;
        try { _ = EInvoice.SDK.France.FrenchExchangeSchemaValidator.Load(root, invertedPeriod, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(invertedPeriod))); }
        catch (InvalidDataException) { invertedRejected = true; }
        CheckFrench(invertedRejected, "French schema descriptors reject an inverted applicability interval");
        const string cdar = """
            <r:CrossDomainAcknowledgementAndResponse xmlns:r="urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100" xmlns:u="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100">
              <r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>urn.cpro.gouv.fr:1p0:CDV:einvoicingF2</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext>
              <r:ExchangedDocument><a:ID>message-1</a:ID><a:IssueDateTime><u:DateTimeString format="204">20261210123000</u:DateTimeString></a:IssueDateTime><a:SenderTradeParty><a:GlobalID schemeID="0238">1234</a:GlobalID><a:RoleCode>WK</a:RoleCode></a:SenderTradeParty><a:IssuerTradeParty><a:GlobalID>issuer-1</a:GlobalID><a:RoleCode>SE</a:RoleCode><a:Name>Issuer</a:Name></a:IssuerTradeParty><a:RecipientTradeParty><a:GlobalID schemeID="0238">0000</a:GlobalID><a:RoleCode>DFH</a:RoleCode></a:RecipientTradeParty></r:ExchangedDocument>
              <r:AcknowledgementDocument><a:TypeCode>23</a:TypeCode><a:IssueDateTime><u:DateTimeString format="204">20261210123000</u:DateTimeString></a:IssueDateTime>
                <a:ReferenceReferencedDocument><a:TypeCode>380</a:TypeCode><a:ProcessConditionCode>212</a:ProcessConditionCode>
                  <a:FormattedIssueDateTime><q:DateTimeString xmlns:q="urn:un:unece:uncefact:data:standard:QualifiedDataType:100" format="102">20261201</q:DateTimeString></a:FormattedIssueDateTime><a:IssuerTradeParty><a:GlobalID>123456789</a:GlobalID></a:IssuerTradeParty>
                  <a:SpecifiedDocumentStatus><a:SequenceNumeric>1</a:SequenceNumeric><a:SpecifiedDocumentCharacteristic><a:TypeCode>MEN</a:TypeCode>
                    <a:ValueAmount currencyID="EUR">12.50</a:ValueAmount><a:ValueDateTime><u:DateTimeString>20261210</u:DateTimeString></a:ValueDateTime><a:ValuePercent>20</a:ValuePercent>
                  </a:SpecifiedDocumentCharacteristic></a:SpecifiedDocumentStatus>
                </a:ReferenceReferencedDocument></r:AcknowledgementDocument>
            </r:CrossDomainAcknowledgementAndResponse>
            """;
        const string cdarNs = "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100";
        var cdarSchemaBytes = Encoding.UTF8.GetBytes($"<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\" targetNamespace=\"{cdarNs}\"><xs:element name=\"CrossDomainAcknowledgementAndResponse\" type=\"xs:anyType\"/></xs:schema>");
        File.WriteAllBytes(Path.Combine(root, "cdar.xsd"), cdarSchemaBytes);
        var cdarManifest = new RuleAssetManifest("fixture-cdar", "https://example.org", "fixture", [new RuleAsset("cdar.xsd", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(cdarSchemaBytes)))]);
        var cdarDefinition = new EInvoice.SDK.France.FrenchSchemaPackageDefinition(cdarManifest, "cdar.xsd", "CrossDomainAcknowledgementAndResponse", cdarNs, [], []) { DocumentIdentifiers = ["urn.cpro.gouv.fr:1p0:CDV:einvoicingF2"] };
        var cdarDescriptor = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(cdarDefinition);
        var cdarSchema = EInvoice.SDK.France.FrenchExchangeSchemaValidator.Load(root, cdarDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(cdarDescriptor)));
        CheckFrench(cdarSchema.CheckCdar(Encoding.UTF8.GetBytes(cdar), new XmlInputLimits()).Complete &&
              !cdarSchema.CheckCdar(Encoding.UTF8.GetBytes(cdar.Replace("urn.cpro.gouv.fr:1p0:CDV:einvoicingF2", "urn:other")), new XmlInputLimits()).Complete,
              "French CDAR schema binds the exact declared message profile");
        var duplicateBinding = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(cdarDefinition with { DocumentIdentifiers = ["same", "same"] });
        var duplicateBindingRejected = false;
        try { _ = EInvoice.SDK.France.FrenchExchangeSchemaValidator.Load(root, duplicateBinding, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(duplicateBinding))); }
        catch (InvalidDataException) { duplicateBindingRejected = true; }
        CheckFrench(duplicateBindingRejected, "French schema descriptors reject duplicate profile bindings");
        EInvoice.SDK.France.FrenchCdar15SupplementResult Supplement(string input, bool ppf = true) =>
            EInvoice.SDK.France.FrenchCdar15Supplement.Check(Encoding.UTF8.GetBytes(input), ppf);
        var emptyCdarPackage = SmokeCases.France.FrenchTestPackage.Create(cdar: true, check: CheckFrench);
        var cdarComposite = new EInvoice.SDK.France.French15CompositeValidator(emptyCdarPackage);
        SmokeCases.France.FrenchCdarPartialRuleCases.Run(CheckFrench, cdarComposite);
        SmokeCases.France.FrenchCdarStatusTimeEvidenceCases.Run(CheckFrench);
        SmokeCases.France.FrenchReportingExternalFactsCases.Run(CheckFrench);
        SmokeCases.France.FrenchExternalEvidenceCompositeCases.Run(CheckFrench, cdarComposite, cdar);
        var boundedCdarSchema = Bounded(cdarDefinition);
        var cdarDateMissing = cdarComposite.CheckCdarWithSchema(Encoding.UTF8.GetBytes(cdar), true, boundedCdarSchema);
        var cdarDateGood = cdarComposite.CheckCdarWithSchemaAndAllEvidence(Encoding.UTF8.GetBytes(cdar), true, boundedCdarSchema.WithAssessmentDate(new DateOnly(2026, 12, 31)));
        var cdarDateWrong = cdarComposite.CheckCdarWithSchemaAndEvidence(Encoding.UTF8.GetBytes(cdar), true, boundedCdarSchema.WithAssessmentDate(new DateOnly(2027, 1, 1)));
        CheckFrench(!cdarDateMissing.SelectedSchemaChecked && cdarDateGood.SelectedSchemaChecked && !cdarDateWrong.SelectedSchemaChecked,
            "French CDAR composite applies the explicit schema date without fallback");
        var cdarWrongSchema = cdarComposite.CheckCdarWithSchema(Encoding.UTF8.GetBytes(cdar), true, validator);
        CheckFrench(!cdarWrongSchema.SelectedSchemaChecked && cdarWrongSchema.Issues.Any(i => i.Stage == "schema-selection") && cdarWrongSchema.InputSha256?.Length == 64,
              "French CDAR composite leaves a wrong schema selection incomplete");
        var forgedPartial = new LoadedRulePackage(new ProfileRuleRegistry([]), "france-invoice", "1.5-partial-facturx-1.10.0",
            "f52ade3468797e2d0fc7a75ae25850e5bb8fc2a46037d4133ce0e55ece8c450e");
        var forgedPartialRejected = false;
        try { _ = new EInvoice.SDK.France.French15CompositeValidator(forgedPartial); }
        catch (ArgumentException) { forgedPartialRejected = true; }
        CheckFrench(forgedPartialRejected, "French partial composite rejects a forged in-memory package");
        var forgedHistoricalRejected = false;
        try { _ = new EInvoice.SDK.France.French15CompositeValidator(new LoadedRulePackage(new ProfileRuleRegistry([]), "france-invoice", "1.4.0.04", new string('0', 64))); }
        catch (ArgumentException) { forgedHistoricalRejected = true; }
        CheckFrench(forgedHistoricalRejected, "French composite rejects fabricated historical packages");
        var emptyInvoicePackage = SmokeCases.France.FrenchTestPackage.Create();
        var invoiceDateGood = new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage, null, new XmlInputLimits(), boundedInvoiceSchema.WithAssessmentDate(new DateOnly(2026, 1, 1))).CheckInvoice(ciiProfile, false, null);
        var invoiceDateMissing = new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage, null, new XmlInputLimits(), boundedInvoiceSchema).CheckInvoice(ciiProfile, false, null);
        CheckFrench(invoiceDateGood.SelectedSchemaChecked && !invoiceDateMissing.SelectedSchemaChecked &&
              !boundedInvoiceSchema.CheckInvoice(ciiProfile, new XmlInputLimits()).Complete &&
              !boundedInvoiceSchema.WithAssessmentDate(new DateOnly(2026, 1, 1)).CheckInvoice(ciiProfile, new XmlInputLimits(), null).Complete,
              "French invoice composite uses an isolated schema date and explicit null never falls back");
        SmokeCases.France.FrenchDeliveryAddressCases.Run(CheckFrench, emptyInvoicePackage);
        SmokeCases.France.FrenchIdentifierCases.Run(CheckFrench);
        SmokeCases.France.FrenchDeliveryDateCases.Run(CheckFrench, emptyInvoicePackage);
        SmokeCases.France.FrenchDepositPaymentCases.Run(CheckFrench, emptyInvoicePackage);
        SmokeCases.France.FrenchPaidPaymentCases.Run(CheckFrench, emptyInvoicePackage);
        SmokeCases.France.FrenchAccountingVatPresenceCases.Run(CheckFrench, emptyInvoicePackage);
        SmokeCases.France.FrenchAccountingVatEvidenceCases.Run(CheckFrench, emptyInvoicePackage);
        var invoiceSchemaComposite = new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage, null, new XmlInputLimits(), validator);
        var invoiceWrongSchema = invoiceSchemaComposite.CheckInvoice(Encoding.UTF8.GetBytes(cdar), false, null);
        CheckFrench(!invoiceWrongSchema.SelectedSchemaChecked && invoiceWrongSchema.Issues.Any(i => i.Stage == "schema-selection") && invoiceWrongSchema.InputSha256?.Length == 64,
              "French invoice composite leaves a wrong schema selection incomplete");
        bool HasRule(string input, string id, bool ppf = true) => Supplement(input, ppf).Issues.Any(i => i.Rule == id && i.Severity == "error");
        var ambiguousSenderRole = Supplement(cdar.Replace("<a:RoleCode>WK</a:RoleCode></a:SenderTradeParty>", "<a:RoleCode>WK</a:RoleCode><a:RoleCode>BY</a:RoleCode></a:SenderTradeParty>"));
        CheckFrench(!ambiguousSenderRole.Complete && !ambiguousSenderRole.Issues.Any(i => i.Rule is "FR-PPF-G7-51" or "BR-FR-CDV-06"),
              "French CDAR leaves ambiguous sender roles incomplete instead of selecting the first");
        var nestedRefusal = cdar.Replace("<a:ProcessConditionCode>212</a:ProcessConditionCode>", "").Replace("<a:SpecifiedDocumentStatus>", "<a:SpecifiedDocumentStatus><a:ProcessConditionCode>210</a:ProcessConditionCode>");
        var historicalRefusal = cdar.Replace("</a:ReferenceReferencedDocument>", "<a:SpecifiedDocumentStatus><a:SequenceNumeric>2</a:SequenceNumeric><a:ProcessConditionCode>210</a:ProcessConditionCode><a:ReasonCode>OLD</a:ReasonCode></a:SpecifiedDocumentStatus></a:ReferenceReferencedDocument>");
        var nestedCollected = cdar.Replace("<a:ProcessConditionCode>212</a:ProcessConditionCode>", "").Replace("<a:SpecifiedDocumentStatus>", "<a:SpecifiedDocumentStatus><a:ProcessConditionCode>212</a:ProcessConditionCode>");
        var noCollectionDate = cdar.Replace("<a:ValueDateTime><u:DateTimeString>20261210</u:DateTimeString></a:ValueDateTime>", "");
        var noCollectionRate = cdar.Replace("<a:ValuePercent>20</a:ValuePercent>", "");
        CheckFrench(HasRule(noCollectionDate, "FR-PPF-G7-36") && HasRule(noCollectionRate, "FR-PPF-G7-45") && !HasRule(noCollectionDate, "FR-PPF-G7-36", false),
              "French public-platform collection statuses require a collection date and VAT allocation");
        CheckFrench(!HasRule(nestedCollected.Replace("<a:TypeCode>MEN</a:TypeCode>", "<a:TypeCode>MPA</a:TypeCode>"), "BR-FR-CDV-14") &&
              !HasRule(nestedCollected.Replace(">12.50</a:ValueAmount>", ">-12.50</a:ValueAmount>"), "FR-PPF-P1-17") && HasRule(nestedCollected, "BR-FR-CDV-12"),
              "French CDAR does not treat an unbound detail-only payment as the current status");
        var ambiguousReferenceStatus = Supplement(cdar.Replace("<a:ProcessConditionCode>212</a:ProcessConditionCode>", "<a:ProcessConditionCode>212</a:ProcessConditionCode><a:ProcessConditionCode>501</a:ProcessConditionCode>"));
        CheckFrench(!ambiguousReferenceStatus.Complete && !ambiguousReferenceStatus.Issues.Any(i => i.Rule is "BR-FR-CDV-12" or "FR-PPF-G7-44"),
              "French CDAR leaves duplicate reference statuses incomplete without inferring one");
        CheckFrench(!HasRule(nestedRefusal, "FR-PPF-G7-25") && HasRule(nestedRefusal, "BR-FR-CDV-12") &&
              !HasRule(historicalRefusal, "FR-PPF-G7-25"),
              "French CDAR does not infer a current refusal from a historical or unbound detail");
        var nestedMixed = nestedRefusal.Replace("<a:SequenceNumeric>1</a:SequenceNumeric>", "<a:ReasonCode><a:Value>OTHER</a:Value></a:ReasonCode><a:IncludedNote><a:Content><a:Value>Explanation</a:Value></a:Content></a:IncludedNote><a:SequenceNumeric>1</a:SequenceNumeric>");
        var nestedMixedResult = Supplement(nestedMixed);
        CheckFrench(!nestedMixedResult.Complete && !nestedMixedResult.Issues.Any(i => i.Rule is "BR-FR-CDV-15" or "FR-PPF-G7-25"),
              "French CDAR does not infer missing detail-only reasons or comments from mixed content");
        var onlyHistoricalPayment = cdar.Replace("<a:SpecifiedDocumentStatus>", "<a:SpecifiedDocumentStatus><a:ProcessConditionCode>211</a:ProcessConditionCode>");
        var historicalPaymentResult = Supplement(onlyHistoricalPayment, false);
        CheckFrench(!historicalPaymentResult.Issues.Any(i => i.Rule is "BR-FR-CDV-14" or "BR-FR-CDV-19"),
              "French CDAR counts historical MEN groups under the all-groups collection requirements");
        var historicalMenMissingRate = Supplement(onlyHistoricalPayment.Replace("<a:ValuePercent>20</a:ValuePercent>", ""), false);
        CheckFrench(historicalMenMissingRate.Issues.Any(i => i.Rule == "BR-FR-CDV-14" && i.Severity == "error") &&
              historicalMenMissingRate.Issues.Any(i => i.Rule == "BR-FR-CDV-20" && i.Severity == "error"),
              "French CDAR checks every historical MEN amount and rate independently");
        var ambiguousMenAmount = Supplement(cdar.Replace("<a:ValueAmount currencyID=\"EUR\">12.50</a:ValueAmount>", "<a:ValueAmount><a:Value>12.50</a:Value></a:ValueAmount>"), false);
        var duplicateMenRate = Supplement(cdar.Replace("<a:ValuePercent>20</a:ValuePercent>", "<a:ValuePercent>20</a:ValuePercent><a:ValuePercent>5</a:ValuePercent>"), false);
        CheckFrench(!ambiguousMenAmount.Complete && !duplicateMenRate.Complete &&
              ambiguousMenAmount.Issues.Any(i => i.Rule == "BR-FR-CDV-14" && i.Severity == "information") &&
              duplicateMenRate.Issues.Any(i => i.Rule == "BR-FR-CDV-14" && i.Severity == "information") &&
              !ambiguousMenAmount.Issues.Any(i => i.Rule == "BR-FR-CDV-14" && i.Severity == "error"),
              "French CDAR leaves malformed or duplicate MEN fields incomplete");
        var samePaymentXml = cdar.Replace("<a:ReferenceReferencedDocument>", "<a:ReferenceReferencedDocument><a:IssuerAssignedID>invoice-current</a:IssuerAssignedID>")
            .Replace("<a:SpecifiedDocumentStatus>", "<a:SpecifiedDocumentStatus><a:ProcessConditionCode>212</a:ProcessConditionCode>")
            .Replace(">12.50</a:ValueAmount>", ">-12.50</a:ValueAmount>");
        var samePaymentBytes = Encoding.UTF8.GetBytes(samePaymentXml);
        var samePaymentEvidence = new EInvoice.SDK.France.FrenchCdar15ReasonEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(samePaymentBytes)),
            [new EInvoice.SDK.France.FrenchCdar15ReasonEventEvidence("invoice-current", "1", "") { IsCurrentStatus = true }]);
        var samePaymentUnknown = EInvoice.SDK.France.FrenchCdar15Supplement.Check(samePaymentBytes, true);
        var samePaymentCurrent = EInvoice.SDK.France.FrenchCdar15Supplement.Check(samePaymentBytes, true, samePaymentEvidence);
        var samePaymentHistory = EInvoice.SDK.France.FrenchCdar15Supplement.Check(samePaymentBytes, true,
            samePaymentEvidence with { Events = [samePaymentEvidence.Events[0] with { IsCurrentStatus = false }] });
        CheckFrench(!samePaymentUnknown.Complete && !samePaymentUnknown.Issues.Any(i => i.Rule == "FR-PPF-P1-17" && i.Severity == "error") &&
              samePaymentCurrent.Issues.Any(i => i.Rule == "FR-PPF-P1-17" && i.Severity == "error") &&
              !samePaymentHistory.Issues.Any(i => i.Rule == "FR-PPF-P1-17" && i.Severity == "error"),
              "French CDAR binds current payment details independently of repeated status codes");
        var sameRefusalXml = samePaymentXml.Replace("<a:ProcessConditionCode>212</a:ProcessConditionCode>", "<a:ProcessConditionCode>210</a:ProcessConditionCode>");
        var sameRefusalBytes = Encoding.UTF8.GetBytes(sameRefusalXml);
        var sameRefusalEvidence = samePaymentEvidence with { InputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(sameRefusalBytes)) };
        var sameRefusalUnknown = EInvoice.SDK.France.FrenchCdar15Supplement.Check(sameRefusalBytes, true);
        var sameRefusalCurrent = EInvoice.SDK.France.FrenchCdar15Supplement.Check(sameRefusalBytes, true, sameRefusalEvidence);
        CheckFrench(!sameRefusalUnknown.Complete && !sameRefusalUnknown.Issues.Any(i => i.Severity == "error" && i.Rule is ("BR-FR-CDV-15" or "FR-PPF-G7-25")) &&
              sameRefusalCurrent.Issues.Any(i => i.Rule == "BR-FR-CDV-15" && i.Severity == "error") &&
              sameRefusalCurrent.Issues.Any(i => i.Rule == "FR-PPF-G7-25" && i.Severity == "error"),
              "French CDAR applies current refusal fields only after the same-status detail is bound");
        var oldReasonOnly = cdar.Replace("<a:ProcessConditionCode>212</a:ProcessConditionCode>", "<a:ProcessConditionCode>210</a:ProcessConditionCode>")
            .Replace("<a:SpecifiedDocumentStatus>", "<a:SpecifiedDocumentStatus><a:ProcessConditionCode>207</a:ProcessConditionCode><a:ReasonCode>OLD</a:ReasonCode><a:IncludedNote><a:Content>Old reason</a:Content></a:IncludedNote>");
        CheckFrench(HasRule(oldReasonOnly, "BR-FR-CDV-15") && HasRule(oldReasonOnly, "FR-PPF-G7-25"),
              "French CDAR does not use a historical reason or comment for a current refusal");
        var ambiguousDetail = cdar.Replace("</a:ReferenceReferencedDocument>", "<a:SpecifiedDocumentStatus><a:SequenceNumeric>2</a:SequenceNumeric><a:ProcessConditionCode>212</a:ProcessConditionCode><a:ProcessConditionCode>210</a:ProcessConditionCode></a:SpecifiedDocumentStatus></a:ReferenceReferencedDocument>")
            .Replace("<a:ValuePercent>20</a:ValuePercent>", "");
        var ambiguousDetailResult = Supplement(ambiguousDetail);
        CheckFrench(!ambiguousDetailResult.Complete && ambiguousDetailResult.Issues.Any(i => i.Rule == "BR-FR-CDV-14"),
              "French CDAR retains a known incomplete payment detail when another detail status is ambiguous");
        var ambiguousCharacteristic = Supplement(cdar.Replace("<a:TypeCode>MEN</a:TypeCode>", "<a:TypeCode>MEN</a:TypeCode><a:TypeCode>MPA</a:TypeCode>"));
        CheckFrench(!ambiguousCharacteristic.Complete && !ambiguousCharacteristic.Issues.Any(i =>
              i.Severity == "error" && i.Rule is ("BR-FR-CDV-14" or "BR-FR-CDV-19" or "FR-PPF-G7-36" or "FR-PPF-G7-45")),
              "French CDAR does not infer a missing MEN group from an ambiguous characteristic type");
        var mixedReason = cdar.Replace("<a:ProcessConditionCode>212</a:ProcessConditionCode>", "<a:ProcessConditionCode>210</a:ProcessConditionCode>")
            .Replace("<a:SpecifiedDocumentStatus>", "<a:SpecifiedDocumentStatus><a:ReasonCode><a:Value>OTHER</a:Value></a:ReasonCode>");
        CheckFrench(!Supplement(mixedReason).Complete && !HasRule(mixedReason, "BR-FR-CDV-15"),
              "French CDAR does not infer a missing reason from mixed content");
        var timezoneUnknown = EInvoice.SDK.France.FrenchCdar15Supplement.CheckStatusTimestampContext(Encoding.UTF8.GetBytes(cdar), null);
        var timezoneCet = EInvoice.SDK.France.FrenchCdar15Supplement.CheckStatusTimestampContext(Encoding.UTF8.GetBytes(cdar), true);
        var timezoneOther = EInvoice.SDK.France.FrenchCdar15Supplement.CheckStatusTimestampContext(Encoding.UTF8.GetBytes(cdar), false);
        var timezoneAmbiguous = EInvoice.SDK.France.FrenchCdar15Supplement.CheckStatusTimestampContext(Encoding.UTF8.GetBytes(cdar.Replace("<a:IssueDateTime><u:DateTimeString format=\"204\">20261210123000</u:DateTimeString></a:IssueDateTime>", "<a:IssueDateTime><u:DateTimeString format=\"204\">20261210123000</u:DateTimeString><u:DateTimeString format=\"204\">20261210123000</u:DateTimeString></a:IssueDateTime>")), true);
        CheckFrench(!timezoneUnknown.Complete && timezoneCet.Complete && timezoneCet.Issues.Count == 0 &&
              timezoneOther.Issues.Any(i => i.Rule == "BR-FR-CDV-18" && i.Severity == "error") && !timezoneAmbiguous.Complete,
              "French CDAR status timezone requires independently supplied evidence and an unambiguous timestamp");
        var compositeTimeUnknown = cdarComposite.CheckCdar(Encoding.UTF8.GetBytes(cdar), true);
        var compositeTimeCet = cdarComposite.CheckCdarWithTimestampEvidence(Encoding.UTF8.GetBytes(cdar), true, true);
        var compositeTimeOther = cdarComposite.CheckCdarWithTimestampEvidence(Encoding.UTF8.GetBytes(cdar), true, false);
        var schemaTimeOther = cdarComposite.CheckCdarWithSchemaAndTimestampEvidence(Encoding.UTF8.GetBytes(cdar), true, validator, false);
        CheckFrench(compositeTimeUnknown.Issues.Any(i => i.Rule == "BR-FR-CDV-18" && i.Severity == "information") &&
              compositeTimeCet.Issues.Any(i => i.Rule == "BR-FR-CDV-18" && i.Severity == "information") &&
              compositeTimeOther.Issues.Any(i => i.Rule == "BR-FR-CDV-18" && i.Severity == "information") &&
              schemaTimeOther.Issues.Any(i => i.Rule == "BR-FR-CDV-18" && i.Severity == "information") &&
              !compositeTimeOther.Issues.Any(i => i.Rule == "BR-FR-CDV-18" && i.Severity == "error"),
              "French CDAR composites require both time-basis interpretations for public exchanges");
        var parisXml = cdar.Replace("<a:TypeCode>380</a:TypeCode>", "<a:TypeCode>380</a:TypeCode><a:ReceiptDateTime><u:DateTimeString format=\"204\">20261210120000</u:DateTimeString></a:ReceiptDateTime>")
            .Replace("<a:SpecifiedDocumentStatus>", "<a:SpecifiedDocumentStatus><a:ReferenceDateTime><u:DateTimeString format=\"204\">20261210110000</u:DateTimeString></a:ReferenceDateTime>");
        var parisFacts = new Dictionary<string, bool> { ["message"] = true, ["status"] = true, ["reference:1:receipt"] = true, ["reference:1:detail:1"] = true };
        var parisOk = EInvoice.SDK.France.FrenchCdar15TimestampContext.Check(Encoding.UTF8.GetBytes(parisXml), true, parisFacts);
        var parisMissing = EInvoice.SDK.France.FrenchCdar15TimestampContext.Check(Encoding.UTF8.GetBytes(parisXml), true, new Dictionary<string, bool> { ["message"] = true });
        var parisWrong = EInvoice.SDK.France.FrenchCdar15TimestampContext.Check(Encoding.UTF8.GetBytes(parisXml), true, new Dictionary<string, bool> { ["message"] = false });
        var parisComposite = cdarComposite.CheckCdarWithTimestampEvidence(Encoding.UTF8.GetBytes(parisXml), true, true, parisTimestampEvidence: parisFacts);
        CheckFrench(parisOk.Complete && parisOk.Issues.Count == 0 && !parisMissing.Complete && !parisWrong.Complete &&
              parisWrong.Issues.Any(i => i.Rule == "FR-PPF-G7-06" && i.Severity == "error") &&
              !parisComposite.Issues.Any(i => i.Rule == "FR-PPF-G7-06"),
              "French public-platform timestamps use evidence for every mapped Paris-local time basis");
        CheckFrench(!Supplement(cdar).Complete && !Supplement(cdar).Issues.Any(i => i.Severity == "error") &&
              Supplement(cdar).Issues.Any(i => i.Rule == "BR-FR-CDV-CL-04" && i.Severity == "information"),
              "French CDAR identifies the conflicting public-platform recipient role descriptions");
        var unboundDfhRecipient = Supplement(cdar.Replace(">0000</a:GlobalID>", ">0001</a:GlobalID>"), false);
        CheckFrench(!unboundDfhRecipient.Complete && unboundDfhRecipient.Issues.Any(i => i.Rule == "BR-FR-CDV-CL-04" && i.Severity == "information") &&
              !unboundDfhRecipient.Issues.Any(i => i.Rule == "BR-FR-CDV-CL-04" && i.Severity == "error"),
              "French CDAR does not silently accept DFH when recipient identity is inconsistent");
        var noCdarReference = cdar.Replace("<a:ReferenceReferencedDocument>", "<a:OtherDocument>").Replace("</a:ReferenceReferencedDocument>", "</a:OtherDocument>");
        CheckFrench(!Supplement(noCdarReference).Complete, "French CDAR status checks are incomplete without a referenced document");
        var cdarAttachment = cdar.Replace("</a:ReferenceReferencedDocument>", "<a:AttachmentBinaryObject>AQ==</a:AttachmentBinaryObject></a:ReferenceReferencedDocument>");
        CheckFrench(HasRule(cdarAttachment, "FR-PPF-G7-49") && !HasRule(cdarAttachment, "FR-PPF-G7-49", false),
              "French public-platform lifecycle messages do not allow attachments");
        CheckFrench(HasRule(cdar.Replace("<a:ProcessConditionCode>212</a:ProcessConditionCode>", "<a:ProcessConditionCode>999</a:ProcessConditionCode>"), "BR-FR-CDV-CL-06") &&
              HasRule(cdar.Replace("<a:SequenceNumeric>1</a:SequenceNumeric>", "<a:SequenceNumeric>1</a:SequenceNumeric><a:ProcessConditionCode>999</a:ProcessConditionCode>"), "BR-FR-CDV-CL-06"),
              "French CDAR checks both invoice and detail status codes against the invoice list");
        var nestedDetailCode = Supplement(cdar.Replace("<a:SequenceNumeric>1</a:SequenceNumeric>", "<a:SequenceNumeric>1</a:SequenceNumeric><a:ProcessConditionCode><a:Value>999</a:Value></a:ProcessConditionCode>"));
        CheckFrench(!nestedDetailCode.Complete && !nestedDetailCode.Issues.Any(i => i.Rule == "BR-FR-CDV-CL-06"),
              "French CDAR does not treat nested detail status content as a scalar status");
        var otherReason = cdar.Replace("<a:ProcessConditionCode>212</a:ProcessConditionCode>", "<a:ProcessConditionCode>207</a:ProcessConditionCode>")
            .Replace("<a:SequenceNumeric>1</a:SequenceNumeric>", "<a:ReasonCode>AUTRE</a:ReasonCode><a:SequenceNumeric>1</a:SequenceNumeric>");
        var otherWithNote = otherReason.Replace("<a:ReasonCode>AUTRE</a:ReasonCode>", "<a:ReasonCode>AUTRE</a:ReasonCode><a:IncludedNote><a:Content>Explanation</a:Content></a:IncludedNote>");
        var otherMixedNote = otherWithNote.Replace("<a:Content>Explanation</a:Content>", "<a:Content><a:Value>Explanation</a:Value></a:Content>");
        var historicalOther = otherReason.Replace("<a:ProcessConditionCode>207</a:ProcessConditionCode>", "<a:ProcessConditionCode>212</a:ProcessConditionCode>")
            .Replace("<a:ReasonCode>AUTRE</a:ReasonCode>", "<a:ProcessConditionCode>207</a:ProcessConditionCode><a:ReasonCode>AUTRE</a:ReasonCode>");
        CheckFrench(HasRule(otherReason, "AFNOR-1.5-CDAR-REASON-NOTE", false) && !HasRule(otherWithNote, "AFNOR-1.5-CDAR-REASON-NOTE", false) &&
              HasRule(historicalOther, "AFNOR-1.5-CDAR-REASON-NOTE", false) && !Supplement(otherMixedNote, false).Complete &&
              !HasRule(otherMixedNote, "AFNOR-1.5-CDAR-REASON-NOTE", false),
              "French CDAR AUTRE reasons require an unambiguous explanatory note, including in historical details");
        var missingReasonContext = new[] { "REF_CT_ABSENT", "REF_ERR", "NON_TRANSMISE" }
            .Select(code => Supplement(otherReason.Replace("AUTRE", code), false)).ToArray();
        var orderDispute = Supplement(otherReason.Replace("AUTRE", "CMD_ERR"), false);
        var orderRefusal = Supplement(otherReason.Replace("AUTRE", "CMD_ERR").Replace(">207</a:ProcessConditionCode>", ">210</a:ProcessConditionCode>"), false);
        CheckFrench(missingReasonContext.All(r => !r.Complete && r.Issues.Any(i => i.Rule == "AFNOR-1.5-CDAR-REASON-CONTEXT")) &&
              !orderDispute.Issues.Any(i => i.Rule == "AFNOR-1.5-CDAR-REASON-CONTEXT") &&
              !orderRefusal.Complete && orderRefusal.Issues.Any(i => i.Rule == "AFNOR-1.5-CDAR-REASON-CONTEXT"),
              "French CDAR reports unassessed reason-specific context, including order-number refusals");
        var contextXml = otherReason.Replace("AUTRE", "CMD_ERR").Replace(">207</a:ProcessConditionCode>", ">210</a:ProcessConditionCode>")
            .Replace("<a:ReferenceReferencedDocument>", "<a:ReferenceReferencedDocument><a:IssuerAssignedID>invoice-1</a:IssuerAssignedID>");
        var contextBytes = Encoding.UTF8.GetBytes(contextXml);
        var contextHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(contextBytes));
        var contextEvent = new EInvoice.SDK.France.FrenchCdar15ReasonEventEvidence("invoice-1", "1", "CMD_ERR", OrderProvidedBeforeInvoicing: true);
        var contextEvidence = new EInvoice.SDK.France.FrenchCdar15ReasonEvidence(contextHash, [contextEvent]);
        var contextValid = EInvoice.SDK.France.FrenchCdar15ReasonContext.Check(contextBytes, contextEvidence);
        var contextFalse = EInvoice.SDK.France.FrenchCdar15ReasonContext.Check(contextBytes, contextEvidence with { Events = [contextEvent with { OrderProvidedBeforeInvoicing = false }] });
        var contextUnknown = EInvoice.SDK.France.FrenchCdar15ReasonContext.Check(contextBytes, contextEvidence with { Events = [contextEvent with { OrderProvidedBeforeInvoicing = null }] });
        var contextWrongHash = EInvoice.SDK.France.FrenchCdar15ReasonContext.Check(contextBytes, contextEvidence with { InputSha256 = new string('0', 64) });
        var contextDuplicate = EInvoice.SDK.France.FrenchCdar15ReasonContext.Check(contextBytes, contextEvidence with { Events = [contextEvent, contextEvent] });
        var contextWrongSequence = EInvoice.SDK.France.FrenchCdar15ReasonContext.Check(contextBytes, contextEvidence with { Events = [contextEvent with { Sequence = "2" }] });
        var contextMixed = EInvoice.SDK.France.FrenchCdar15ReasonContext.Check(contextBytes, contextEvidence with
        {
            Events = [contextEvent with { OrderProvidedBeforeInvoicing = false }, contextEvent with { Sequence = "2" }]
        });
        CheckFrench(!contextMixed.Complete && contextMixed.Issues.Any(issue => issue.Severity == "information") &&
              contextMixed.Issues.Any(issue => issue.Severity == "error"),
              "French CDAR unmatched evidence leaves the check incomplete without hiding a bound refusal error");
        var duplicateDetailBytes = Encoding.UTF8.GetBytes(contextXml.Replace("</a:ReferenceReferencedDocument>", "<a:SpecifiedDocumentStatus><a:SequenceNumeric>1</a:SequenceNumeric></a:SpecifiedDocumentStatus></a:ReferenceReferencedDocument>"));
        var duplicateDetailEvidence = contextEvidence with { InputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(duplicateDetailBytes)) };
        var contextDuplicateDetail = EInvoice.SDK.France.FrenchCdar15ReasonContext.Check(duplicateDetailBytes, duplicateDetailEvidence);
        CheckFrench(contextValid.Complete && contextValid.Issues.Count == 0 && contextFalse.Issues.Any(i => i.Severity == "error") &&
              !contextUnknown.Complete && !contextWrongHash.Complete && !contextDuplicate.Complete && !contextWrongSequence.Complete && !contextDuplicateDetail.Complete,
              "French CDAR reason evidence is bound to the exact document, reference and unique detail");
        foreach (var code in new[] { "REF_CT_ABSENT", "REF_ERR", "NON_TRANSMISE" })
        {
            var bytes = Encoding.UTF8.GetBytes(contextXml.Replace("CMD_ERR", code));
            var fact = new EInvoice.SDK.France.FrenchCdar15ReasonEventEvidence("invoice-1", "1", code,
                ReferenceIdentified: true, ReferenceContractuallyRequiredAndAbsent: true, ReferenceIncorrect: true,
                RecipientListedWithoutActivePlatform: true, TransmissionPrevented: true);
            var evidence = new EInvoice.SDK.France.FrenchCdar15ReasonEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)), [fact]);
            var valid = EInvoice.SDK.France.FrenchCdar15ReasonContext.Check(bytes, evidence);
            var bad = EInvoice.SDK.France.FrenchCdar15ReasonContext.Check(bytes, evidence with { Events = [fact with { ReferenceIdentified = false, TransmissionPrevented = false }] });
            CheckFrench(valid.Complete && valid.Issues.Count == 0 && bad.Issues.Any(i => i.Severity == "error"), "French CDAR reason evidence checks " + code);
        }
        var compositeWithReason = cdarComposite.CheckCdarWithEvidence(contextBytes, true, contextEvidence, timestampIsCet: true);
        var compositeWrongTimezone = cdarComposite.CheckCdarWithEvidence(contextBytes, true, contextEvidence, timestampIsCet: false);
        CheckFrench(!compositeWithReason.Issues.Any(i => i.Rule == "AFNOR-1.5-CDAR-REASON-CONTEXT") &&
              compositeWrongTimezone.Issues.Any(i => i.Rule == "BR-FR-CDV-18" && i.Severity == "information") &&
              !compositeWrongTimezone.Issues.Any(i => i.Rule == "BR-FR-CDV-18" && i.Severity == "error"),
              "French CDAR composite applies reason evidence and preserves missing Paris-time context");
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
        CheckFrench(HasRule(cdar.Replace("format=\"204\"", "format=\"102\""), "AFNOR-1.5-TIMESTAMP-MDT-8", false) &&
              HasRule(cdar.Replace("format=\"204\"", "format=\"102\""), "AFNOR-1.5-TIMESTAMP-MDT-78", false) &&
              !EInvoice.SDK.France.FrenchCdar15Supplement.CheckStatusTimestampContext(Encoding.UTF8.GetBytes(cdar.Replace("format=\"204\"", "format=\"102\"")), true).Complete,
              "French CDAR mapped message and status timestamps require format 204 for every recipient");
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
        var mixedIssuer = cdar.Replace("<a:GlobalID>issuer-1</a:GlobalID>", "<a:GlobalID><a:Value>issuer-1</a:Value></a:GlobalID>");
        var mixedEndpoint = recipientWithEndpoint.Replace("<a:URIID>buyer</a:URIID>", "<a:URIID><a:Value>buyer</a:Value></a:URIID>");
        var mixedIssuerResult = Supplement(mixedIssuer, false);
        var mixedEndpointResult = Supplement(mixedEndpoint, false);
        CheckFrench(!mixedIssuerResult.Complete && !mixedEndpointResult.Complete &&
              !mixedIssuerResult.Issues.Any(i => i.Rule == "BR-FR-CDV-07" && i.Severity == "error") &&
              !mixedEndpointResult.Issues.Any(i => i.Rule == "BR-FR-CDV-08" && i.Severity == "error"),
              "French CDAR leaves mixed-content issuer and endpoint identifiers incomplete");
        var extraRecipient = cdar.Replace("</r:ExchangedDocument>", "<a:RecipientTradeParty><a:RoleCode>BY</a:RoleCode></a:RecipientTradeParty></r:ExchangedDocument>");
        var mixedAndMissingEndpoint = extraRecipient.Replace("<a:RoleCode>DFH</a:RoleCode>", "<a:RoleCode>BY</a:RoleCode><a:URIUniversalCommunication><a:URIID><a:Value>ambiguous</a:Value></a:URIID></a:URIUniversalCommunication>");
        var mixedAndMissingResult = Supplement(mixedAndMissingEndpoint, false);
        CheckFrench(!mixedAndMissingResult.Complete && mixedAndMissingResult.Issues.Any(i => i.Rule == "BR-FR-CDV-08" && i.Severity == "error"),
              "French CDAR retains a separate missing-recipient endpoint when another is ambiguous");
        var extraEndpoint = extraRecipient.Replace("<a:RoleCode>BY</a:RoleCode></a:RecipientTradeParty>", "<a:RoleCode>BY</a:RoleCode><a:URIUniversalCommunication><a:URIID>buyer</a:URIID></a:URIUniversalCommunication></a:RecipientTradeParty>");
        CheckFrench(HasRule(extraRecipient, "BR-FR-CDV-08", false) && !HasRule(extraEndpoint, "BR-FR-CDV-08", false) &&
              HasRule(extraRecipient, "FR-PPF-G7-32") && !HasRule(extraRecipient, "FR-PPF-G7-32", false) &&
              HasRule(extraRecipient.Replace("<a:RoleCode>BY</a:RoleCode>", "<a:RoleCode>UNKNOWN</a:RoleCode>"), "BR-FR-CDV-CL-04", false) &&
              !HasRule(extraRecipient.Replace("<a:TypeCode>23</a:TypeCode>", "<a:TypeCode>305</a:TypeCode>"), "BR-FR-CDV-07", false),
              "French CDAR checks every recipient and recognizes a platform recipient anywhere in the list");
        var manyRecipients = cdar.Replace("</r:ExchangedDocument>", string.Concat(Enumerable.Repeat("<a:RecipientTradeParty><a:RoleCode>UNKNOWN</a:RoleCode></a:RecipientTradeParty>", 1005)) + "</r:ExchangedDocument>");
        var manyRecipientResult = Supplement(manyRecipients, false);
        CheckFrench(!manyRecipientResult.Complete && manyRecipientResult.Issues.Count <= 1000 &&
              manyRecipientResult.Issues.Any(i => i.Rule == "BR-FR-CDV-CL-04" && i.Severity == "error"),
              "French CDAR retains a definite recipient error when diagnostics are truncated");
        var length50 = string.Concat(Enumerable.Repeat("😀", 50));
        CheckFrench(!HasRule(cdar.Replace("message-1", length50), "AFNOR-1.5-LENGTH-MDT-4") &&
              HasRule(cdar.Replace("message-1", length50 + "x"), "AFNOR-1.5-LENGTH-MDT-4") &&
              !HasRule(cdar.Replace("message-1", length50 + "x"), "AFNOR-1.5-LENGTH-MDT-4", false) &&
              HasRule(cdar.Replace("issuer-1", new string('x', 101)), "AFNOR-1.5-LENGTH-MDT-38") &&
              HasRule(cdar.Replace("123456789", new string('x', 101)), "AFNOR-1.5-LENGTH-MDT-129") &&
              HasRule(cdar.Replace("<a:TypeCode>380</a:TypeCode>", "<a:IssuerAssignedID>" + new string('x', 101) + "</a:IssuerAssignedID><a:TypeCode>380</a:TypeCode>"), "AFNOR-1.5-LENGTH-MDT-87"),
              "French public-platform CDAR identifier limits count Unicode characters at the mapped boundaries");
        CheckFrench(HasRule(cdar.Replace("<a:Name>Issuer</a:Name>", "<a:Name>" + new string('x', 151) + "</a:Name>"), "AFNOR-1.5-LENGTH-MDT-39") &&
              !HasRule(cdar.Replace("<a:Name>Issuer</a:Name>", "<a:Name>" + new string('x', 151) + "</a:Name>"), "AFNOR-1.5-LENGTH-MDT-39", false),
              "French public-platform party names observe the mapped text length");
        CheckFrench(HasRule(cdar.Replace("<a:GlobalID>issuer-1</a:GlobalID><a:RoleCode>SE", "<a:GlobalID>issuer-1</a:GlobalID><a:RoleCode>WK"), "BR-FR-CDV-CL-03") &&
              HasRule(recipient.Replace("<a:RoleCode>BY</a:RoleCode>", "<a:RoleCode>UNKNOWN</a:RoleCode>"), "BR-FR-CDV-CL-04") &&
              HasRule(cdar.Replace("<a:GlobalID>123456789</a:GlobalID>", "<a:GlobalID>123456789</a:GlobalID><a:RoleCode>BY</a:RoleCode>"), "BR-FR-CDV-CL-07"),
              "French CDAR issuer and recipient roles use the applicable lists");
        var repeatedReferenceRecipients = cdar.Replace("</a:ReferenceReferencedDocument>", "<a:RecipientTradeParty><a:RoleCode>BY</a:RoleCode></a:RecipientTradeParty><a:RecipientTradeParty><a:RoleCode>UNKNOWN</a:RoleCode></a:RecipientTradeParty></a:ReferenceReferencedDocument>");
        var mixedReferenceRole = cdar.Replace("<a:GlobalID>123456789</a:GlobalID>", "<a:GlobalID>123456789</a:GlobalID><a:RoleCode><a:Value>SE</a:Value></a:RoleCode>");
        CheckFrench(HasRule(repeatedReferenceRecipients, "BR-FR-CDV-CL-08") && !Supplement(mixedReferenceRole).Complete &&
              !Supplement(mixedReferenceRole).Issues.Any(i => i.Rule == "BR-FR-CDV-CL-07" && i.Severity == "error"),
              "French CDAR checks every referenced recipient and leaves mixed seller roles incomplete");
        var platformRecipient = cdar;
        CheckFrench(!HasRule(platformRecipient, "FR-PPF-G7-55") && HasRule(platformRecipient.Replace(">0000<", ">0001<"), "FR-PPF-G7-55") &&
              HasRule(platformRecipient.Replace("<a:RoleCode>DFH</a:RoleCode>", "<a:RoleCode>WK</a:RoleCode>"), "FR-PPF-G7-55"), "French CDAR platform role and identifier agree");
        var missingPlatformRecipient = cdar.Replace("<a:RecipientTradeParty><a:GlobalID schemeID=\"0238\">0000</a:GlobalID><a:RoleCode>DFH</a:RoleCode></a:RecipientTradeParty>", "");
        CheckFrench(HasRule(missingPlatformRecipient, "FR-PPF-G7-32") && HasRule(missingPlatformRecipient, "FR-PPF-G7-55") &&
              !HasRule(missingPlatformRecipient.Replace("<a:ProcessConditionCode>212", "<a:ProcessConditionCode>501"), "FR-PPF-G7-32"),
              "French public-platform invoice statuses identify the recipient, with the irreceivable-flow exception");
        var platformSender = cdar.Replace("<a:GlobalID schemeID=\"0238\">1234</a:GlobalID><a:RoleCode>WK</a:RoleCode>", "<a:GlobalID schemeID=\"0238\">0000</a:GlobalID><a:RoleCode>DFH</a:RoleCode>");
        CheckFrench(Supplement(platformSender).Issues.Any(i => i.Rule == "BR-FR-CDV-CL-02" && i.Severity == "information") &&
              !Supplement(platformSender).Issues.Any(i => i.Rule == "BR-FR-CDV-CL-02" && i.Severity == "error") && !HasRule(platformSender, "FR-PPF-G7-55") &&
              HasRule(platformSender.Replace(">0000<", ">0001<"), "FR-PPF-G7-55"), "French CDAR accepts a correctly identified public-platform sender");
        var cdarProcess = cdar.Replace("<r:ExchangedDocumentContext>", "<r:ExchangedDocumentContext><a:BusinessProcessSpecifiedDocumentContextParameter><a:ID>B2CINT</a:ID></a:BusinessProcessSpecifiedDocumentContextParameter>");
        CheckFrench(!HasRule(cdarProcess, "BR-FR-CDV-CL-01", false) && HasRule(cdarProcess, "BR-FR-CDV-CL-01") &&
              HasRule(cdarProcess.Replace(">B2CINT<", ">UNKNOWN<"), "BR-FR-CDV-CL-01", false), "French CDAR process uses the 1.5 list and is omitted for the public platform");
        CheckFrench(!HasRule(cdar, "BR-FR-04") && HasRule(cdar.Replace("<a:TypeCode>380</a:TypeCode>", "<a:TypeCode>382</a:TypeCode>"), "BR-FR-04") &&
              HasRule(cdar.Replace("<a:TypeCode>380</a:TypeCode>", "<a:TypeCode>382</a:TypeCode>"), "BR-FR-04", false) &&
              !HasRule(cdar.Replace("<a:TypeCode>380</a:TypeCode>", "<a:TypeCode>382</a:TypeCode>").Replace("<a:ProcessConditionCode>212", "<a:ProcessConditionCode>501"), "BR-FR-04"),
              "French CDAR invoice type uses the restricted French list rather than all UNTDID 1001 codes");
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
              HasRule(cdar.Replace("<a:FormattedIssueDateTime><q:DateTimeString xmlns:q=\"urn:un:unece:uncefact:data:standard:QualifiedDataType:100\" format=\"102\">20261201</q:DateTimeString></a:FormattedIssueDateTime>", ""), "BR-FR-CDV-11"),
              "French CDAR requires referenced invoice date and compares seller against supplied evidence");
        CheckFrench(HasRule(cdar.Replace("<a:TypeCode>380</a:TypeCode>", ""), "BR-FR-CDV-17") &&
              !HasRule(cdar.Replace("<a:TypeCode>380</a:TypeCode>", ""), "BR-FR-CDV-17", false), "French CDAR invoice type respects PPF context");
        CheckFrench(HasRule(cdar.Replace("<a:TypeCode>380</a:TypeCode>", "<a:TypeCode>382</a:TypeCode>"), "BR-FR-04") &&
              !HasRule(cdar.Replace("<a:TypeCode>380</a:TypeCode>", "<a:TypeCode>381</a:TypeCode>"), "BR-FR-04") &&
              !HasRule(cdar.Replace("<a:TypeCode>380</a:TypeCode>", "<a:TypeCode>382</a:TypeCode>").Replace("<a:ProcessConditionCode>212</a:ProcessConditionCode>", "<a:ProcessConditionCode>501</a:ProcessConditionCode>"), "BR-FR-04"),
              "French CDAR limits the invoice type to BR-FR-04 rather than the complete UNTDID list");
        CheckFrench(!HasRule(cdar.Replace("<a:TypeCode>380</a:TypeCode>", "").Replace("<a:ProcessConditionCode>212", "<a:ProcessConditionCode>501"), "BR-FR-CDV-17"),
            "French CDAR irreceivable status does not require the invoice type");
        CheckFrench(HasRule(cdar.Replace("20261210123000", "20261310123000"), "BR-FR-CDV-18"), "French CDAR rejects invalid status dates");
        CheckFrench(HasRule(cdar.Replace("20261201</q:DateTimeString>", "20260230</q:DateTimeString>"), "AFNOR-1.5-DATETIME-MDT-100") &&
              HasRule(cdar.Replace("format=\"102\">20261201", "format=\"204\">20261201"), "AFNOR-1.5-DATETIME-MDT-100") &&
              !HasRule(cdar.Replace("format=\"102\">20261201", "format=\"204\">20261201120000"), "AFNOR-1.5-DATETIME-MDT-100"),
              "French CDAR referenced issue dates require a valid value and matching format");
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
        CheckFrench(HasRule(cdar.Replace("<a:ValueDateTime><u:DateTimeString>", "<a:ValueDateTime><u:DateTimeString format=\"203\">"), "BR-FR-CDV-20"), "French CDAR MEN rejects an inconsistent collection-date format code");
        CheckFrench(HasRule(cdar.Replace("12.50", "12.501"), "BR-FR-DEC-01"), "French CDAR amount rejects excess decimal places");
        CheckFrench(!HasRule(cdar.Replace("12.50", "12345678901234567.89"), "BR-FR-DEC-01") &&
              HasRule(cdar.Replace("12.50", "-12345678901234567.89"), "BR-FR-DEC-01"), "French CDAR amount limit counts the sign and excludes the decimal point");
        var irreceivable = cdar.Replace("<a:ProcessConditionCode>212", "<a:IssuerAssignedID>SBDHDI_abc</a:IssuerAssignedID><a:ProcessConditionCode>501");
        var referenceOk = EInvoice.SDK.France.FrenchCdar15Supplement.CheckIrreceivableReference(Encoding.UTF8.GetBytes(irreceivable), "invoice.xml", "abc");
        var referenceBad = EInvoice.SDK.France.FrenchCdar15Supplement.CheckIrreceivableReference(Encoding.UTF8.GetBytes(irreceivable), "invoice.xml", "other");
        var referenceUnknown = EInvoice.SDK.France.FrenchCdar15Supplement.CheckIrreceivableReference(Encoding.UTF8.GetBytes(irreceivable), null, null);
        var datedInvoiceReference = cdar.Replace("<a:TypeCode>380</a:TypeCode>", "<a:IssuerAssignedID>invoice-1</a:IssuerAssignedID><a:TypeCode>380</a:TypeCode>");
        var cardinalityOther = EInvoice.SDK.France.FrenchCdar15Cardinality.Check(Encoding.UTF8.GetBytes(datedInvoiceReference), false);
        var cardinalityPublic = EInvoice.SDK.France.FrenchCdar15Cardinality.Check(Encoding.UTF8.GetBytes(datedInvoiceReference), true);
        var cardinalityMulti = EInvoice.SDK.France.FrenchCdar15Cardinality.Check(Encoding.UTF8.GetBytes(datedInvoiceReference.Replace("</r:AcknowledgementDocument>", "<a:ReferenceReferencedDocument><a:IssuerAssignedID>two</a:IssuerAssignedID></a:ReferenceReferencedDocument></r:AcknowledgementDocument>")), true);
        var cardinalityNoRecipient = EInvoice.SDK.France.FrenchCdar15Cardinality.Check(Encoding.UTF8.GetBytes(datedInvoiceReference.Replace("<a:RecipientTradeParty><a:GlobalID schemeID=\"0238\">0000</a:GlobalID><a:RoleCode>DFH</a:RoleCode></a:RecipientTradeParty>", "")), false);
        var cardinalityDuplicateName = EInvoice.SDK.France.FrenchCdar15Cardinality.Check(Encoding.UTF8.GetBytes(datedInvoiceReference.Replace("<a:Name>Issuer</a:Name>", "<a:Name>Issuer</a:Name><a:Name>Other</a:Name>")), false);
        CheckFrench(cardinalityOther.Complete && cardinalityOther.Issues.Count == 0 &&
              cardinalityPublic.Issues.Any(i => i.Rule == "AFNOR-1.5-CARDINALITY-MDG-34") &&
              cardinalityMulti.Issues.Any(i => i.Rule == "AFNOR-1.5-CARDINALITY-MDG-32") &&
              cardinalityNoRecipient.Issues.Any(i => i.Rule == "AFNOR-1.5-CARDINALITY-MDG-23") &&
              cardinalityDuplicateName.Issues.Any(i => i.Rule == "AFNOR-1.5-CARDINALITY-MDT-39"),
              "French CDAR applies recipient, public receipt and public reference cardinalities");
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
        var repeatedAcknowledgement = datedInvoiceReference.Replace("</r:CrossDomainAcknowledgementAndResponse>", "<r:AcknowledgementDocument/></r:CrossDomainAcknowledgementAndResponse>");
        var repeatedSellerGroup = datedInvoiceReference.Replace("<a:IssuerTradeParty><a:GlobalID>123456789</a:GlobalID></a:IssuerTradeParty>", "<a:IssuerTradeParty><a:GlobalID>123456789</a:GlobalID></a:IssuerTradeParty><a:IssuerTradeParty><a:GlobalID>other</a:GlobalID></a:IssuerTradeParty>");
        var repeatedDateGroup = datedInvoiceReference.Replace("</a:FormattedIssueDateTime>", "</a:FormattedIssueDateTime><a:FormattedIssueDateTime/>");
        var multipleInvoices = datedInvoiceReference.Replace("</r:AcknowledgementDocument>", "<a:ReferenceReferencedDocument><a:IssuerAssignedID>invoice-2</a:IssuerAssignedID><a:ProcessConditionCode>200</a:ProcessConditionCode><a:IssuerTradeParty><a:GlobalID>other</a:GlobalID></a:IssuerTradeParty></a:ReferenceReferencedDocument></r:AcknowledgementDocument>");
        CheckFrench(!Supplement(repeatedAcknowledgement).Complete &&
              !EInvoice.SDK.France.FrenchCdar15Supplement.CheckInvoiceDates(Encoding.UTF8.GetBytes(repeatedAcknowledgement), knownInvoiceDate).Complete &&
              !EInvoice.SDK.France.FrenchCdar15Supplement.CheckInvoiceDates(Encoding.UTF8.GetBytes(repeatedDateGroup), knownInvoiceDate).Complete &&
              !EInvoice.SDK.France.FrenchCdar15Supplement.CheckSellerReferences(Encoding.UTF8.GetBytes(repeatedSellerGroup), sellerByInvoice).Complete &&
              !EInvoice.SDK.France.FrenchCdar15Supplement.CheckSellerReference(Encoding.UTF8.GetBytes(multipleInvoices), "123456789").Complete,
              "French CDAR context checks do not select ambiguous groups or bind one seller to multiple invoices");
        var duplicateInvoiceIds = datedInvoiceReference.Replace("</r:AcknowledgementDocument>", "<a:ReferenceReferencedDocument><a:IssuerAssignedID>invoice-1</a:IssuerAssignedID><a:ProcessConditionCode>200</a:ProcessConditionCode></a:ReferenceReferencedDocument></r:AcknowledgementDocument>");
        var duplicateDateResult = EInvoice.SDK.France.FrenchCdar15Supplement.CheckInvoiceDates(Encoding.UTF8.GetBytes(duplicateInvoiceIds), new Dictionary<string, DateOnly> { ["invoice-1"] = new DateOnly(2026, 1, 1) });
        var duplicateSellerResult = EInvoice.SDK.France.FrenchCdar15Supplement.CheckSellerReferences(Encoding.UTF8.GetBytes(duplicateInvoiceIds), new Dictionary<string, string> { ["invoice-1"] = "other" });
        CheckFrench(!duplicateDateResult.Complete && !duplicateDateResult.Issues.Any(i => i.Severity == "error") &&
              !duplicateSellerResult.Complete && !duplicateSellerResult.Issues.Any(i => i.Severity == "error"),
              "French CDAR does not associate invoice-keyed evidence with either of two identical reference identifiers");
        var duplicateInvoicesWithFacts = duplicateInvoiceIds.Replace("<a:IssuerAssignedID>invoice-1</a:IssuerAssignedID><a:ProcessConditionCode>200</a:ProcessConditionCode></a:ReferenceReferencedDocument>",
            "<a:IssuerAssignedID>invoice-1</a:IssuerAssignedID><a:ProcessConditionCode>200</a:ProcessConditionCode><a:FormattedIssueDateTime><q:DateTimeString xmlns:q=\"urn:un:unece:uncefact:data:standard:QualifiedDataType:100\" format=\"102\">20261130</q:DateTimeString></a:FormattedIssueDateTime><a:IssuerTradeParty><a:GlobalID>other</a:GlobalID></a:IssuerTradeParty></a:ReferenceReferencedDocument>");
        var invoiceFacts = new Dictionary<int, EInvoice.SDK.France.FrenchCdarInvoiceEvidence15>
        {
            [1] = new(new DateOnly(2026, 12, 1), "123456789"), [2] = new(new DateOnly(2026, 11, 30), "other")
        };
        var positionInvoices = EInvoice.SDK.France.FrenchCdar15Supplement.CheckInvoiceReferences(Encoding.UTF8.GetBytes(duplicateInvoicesWithFacts), invoiceFacts);
        var positionInvoicesMismatch = EInvoice.SDK.France.FrenchCdar15Supplement.CheckInvoiceReferences(Encoding.UTF8.GetBytes(duplicateInvoicesWithFacts), new Dictionary<int, EInvoice.SDK.France.FrenchCdarInvoiceEvidence15>
        {
            [1] = new(new DateOnly(2026, 1, 1), "wrong")
        });
        CheckFrench(positionInvoices.Complete && positionInvoices.Issues.Count == 0 && !positionInvoicesMismatch.Complete &&
              positionInvoicesMismatch.Issues.Any(i => i.Rule == "FR-PPF-G7-31" && i.Severity == "error") &&
              positionInvoicesMismatch.Issues.Any(i => i.Rule == "BR-FR-CDV-13" && i.Severity == "error"),
              "French CDAR position-bound invoice facts resolve colliding identifiers and retain independent mismatches");
        var duplicateContextStatus = datedInvoiceReference.Replace("<a:ProcessConditionCode>212</a:ProcessConditionCode>", "<a:ProcessConditionCode>501</a:ProcessConditionCode><a:ProcessConditionCode>212</a:ProcessConditionCode>");
        var ambiguousDateContext = EInvoice.SDK.France.FrenchCdar15Supplement.CheckInvoiceDates(Encoding.UTF8.GetBytes(duplicateContextStatus), knownInvoiceDate);
        var ambiguousSellerContext = EInvoice.SDK.France.FrenchCdar15Supplement.CheckSellerReferences(Encoding.UTF8.GetBytes(duplicateContextStatus), sellerByInvoice);
        var ambiguousTransportContext = EInvoice.SDK.France.FrenchCdar15Supplement.CheckIrreceivableReference(Encoding.UTF8.GetBytes(duplicateContextStatus), "other.xml", null);
        CheckFrench(!ambiguousDateContext.Complete && !ambiguousSellerContext.Complete && !ambiguousTransportContext.Complete &&
              !ambiguousTransportContext.Issues.Any(i => i.Severity == "error"),
              "French CDAR external context checks do not select an ambiguous reference status");
        var irreceivableWithSeller = datedInvoiceReference.Replace("<a:ProcessConditionCode>212</a:ProcessConditionCode>", "<a:ProcessConditionCode>501</a:ProcessConditionCode>");
        var irreceivableSellerBad = EInvoice.SDK.France.FrenchCdar15Supplement.CheckSellerReferences(Encoding.UTF8.GetBytes(irreceivableWithSeller), new Dictionary<string, string> { ["invoice-1"] = "987654321" });
        CheckFrench(irreceivableSellerBad.Issues.Any(i => i.Rule == "BR-FR-CDV-13" && i.Severity == "error"),
              "French CDAR compares an optional seller when present on an irreceivable reference");
        var directIrreceivable = irreceivable.Replace("SBDHDI_abc", "invoice.xml");
        var directReferenceOk = EInvoice.SDK.France.FrenchCdar15Supplement.CheckIrreceivableReference(Encoding.UTF8.GetBytes(directIrreceivable), "invoice.xml", null);
        var directReferenceBad = EInvoice.SDK.France.FrenchCdar15Supplement.CheckIrreceivableReference(Encoding.UTF8.GetBytes(directIrreceivable), "other.xml", null);
        CheckFrench(!directReferenceOk.Complete && !directReferenceBad.Complete &&
              !directReferenceOk.Issues.Any(i => i.Severity == "error") && !directReferenceBad.Issues.Any(i => i.Severity == "error"),
              "French irreceivable CDAR leaves legacy filename-only transport context incomplete");
        var directWithEnvelope = EInvoice.SDK.France.FrenchCdar15Supplement.CheckIrreceivableReference(Encoding.UTF8.GetBytes(directIrreceivable), "invoice.xml", "abc");
        CheckFrench(!directWithEnvelope.Complete && !directWithEnvelope.Issues.Any(i => i.Severity == "error"),
              "French irreceivable CDAR requires explicit envelope evidence even with a supplied SBDH identifier");
        var twoIrreceivable = directIrreceivable.Replace("</r:AcknowledgementDocument>", "<a:ReferenceReferencedDocument><a:IssuerAssignedID>other.xml</a:IssuerAssignedID><a:ProcessConditionCode>501</a:ProcessConditionCode></a:ReferenceReferencedDocument></r:AcknowledgementDocument>");
        var unboundTransport = EInvoice.SDK.France.FrenchCdar15Supplement.CheckIrreceivableReference(Encoding.UTF8.GetBytes(twoIrreceivable), "invoice.xml", null);
        CheckFrench(!unboundTransport.Complete && !unboundTransport.Issues.Any(i => i.Severity == "error"),
              "French CDAR does not apply one transport context to multiple irreceivable references");
        var transportFacts = new Dictionary<int, EInvoice.SDK.France.FrenchCdarTransportEvidence15>
        {
            [1] = new(false, "invoice.xml", null), [2] = new(false, "other.xml", null)
        };
        var boundTransport = EInvoice.SDK.France.FrenchCdar15Supplement.CheckIrreceivableReferences(Encoding.UTF8.GetBytes(twoIrreceivable), transportFacts);
        var wrongTransport = EInvoice.SDK.France.FrenchCdar15Supplement.CheckIrreceivableReferences(Encoding.UTF8.GetBytes(twoIrreceivable), new Dictionary<int, EInvoice.SDK.France.FrenchCdarTransportEvidence15>
        {
            [1] = new(true, "invoice.xml", "abc"), [2] = new(null, "other.xml", null)
        });
        var compositeTransport = cdarComposite.CheckCdarWithTimestampEvidence(Encoding.UTF8.GetBytes(twoIrreceivable), true, true, transportEvidence: transportFacts);
        CheckFrench(boundTransport.Complete && boundTransport.Issues.Count == 0 && !wrongTransport.Complete &&
              wrongTransport.Issues.Any(i => i.Rule == "BR-FR-CDV-10" && i.Severity == "error") &&
              !compositeTransport.Issues.Any(i => i.Rule == "BR-FR-CDV-10"),
              "French CDAR binds independent transport facts to each reference and preserves definite mismatches");
        var reportingCdar = cdar.Replace("<a:TypeCode>380</a:TypeCode>", "<a:IssuerAssignedID>flow-1</a:IssuerAssignedID><a:TypeCode>380</a:TypeCode><a:ValiditySpecifiedPeriod><a:StartDateTime><u:DateTimeString>20261201</u:DateTimeString></a:StartDateTime><a:EndDateTime><u:DateTimeString>20261231</u:DateTimeString></a:EndDateTime></a:ValiditySpecifiedPeriod>");
        // MDT-97 identifies the referenced object's profile independently of
        // the message guideline. Keep both synchronized in derived fixtures.
        var reportingStatusXml = cdar.Replace("<a:TypeCode>380</a:TypeCode>", "<a:TypeCode>304</a:TypeCode><a:ReferenceTypeCode>urn.cpro.gouv.fr:1p0:CDV:ereportingF10</a:ReferenceTypeCode>")
            .Replace("<a:ProcessConditionCode>212</a:ProcessConditionCode>", "<a:ProcessConditionCode>300</a:ProcessConditionCode>")
            .Replace("CDV:einvoicingF2", "CDV:ereportingF10");
        var reportingStatusBytes = Encoding.UTF8.GetBytes(reportingStatusXml);
        var reportingProfile = EInvoice.SDK.France.FrenchCdarPublicProfile.Check(reportingStatusBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn);
        var reportingProfileMissing = EInvoice.SDK.France.FrenchCdarPublicProfile.Check(Encoding.UTF8.GetBytes(reportingStatusXml.Replace(
            "<a:ReferenceTypeCode>urn.cpro.gouv.fr:1p0:CDV:ereportingF10</a:ReferenceTypeCode>", "")), EInvoice.SDK.France.FrenchStatusSubject.EReportingIn);
        CheckFrench(reportingProfile.Complete && !reportingProfileMissing.Complete && !reportingProfileMissing.Issues.Any(i => i.Severity == "error"),
            "French reporting CDAR identifies its referenced-object profile independently of its message profile");
        var contextualReporting = reportingStatusXml.Replace("<a:TypeCode>304</a:TypeCode>", "<a:IssuerAssignedID>transmission-1</a:IssuerAssignedID><a:TypeCode>304</a:TypeCode><a:ValiditySpecifiedPeriod><a:StartDateTime><u:DateTimeString format=\"102\">20261101</u:DateTimeString></a:StartDateTime><a:EndDateTime><u:DateTimeString format=\"102\">20261130</u:DateTimeString></a:EndDateTime></a:ValiditySpecifiedPeriod>")
            .Replace("<a:GlobalID>issuer-1</a:GlobalID>", "<a:GlobalID schemeID=\"0002\">123456789</a:GlobalID>")
            .Replace("<a:GlobalID>123456789</a:GlobalID>", "<a:GlobalID schemeID=\"0002\">123456789</a:GlobalID>");
        var contextualReportingBytes = Encoding.UTF8.GetBytes(contextualReporting);
        var referenceFacts = new EInvoice.SDK.France.FrenchCdarReferenceEvidence15(
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(contextualReportingBytes)), EInvoice.SDK.France.FrenchStatusSubject.EReportingIn,
            new Dictionary<int, EInvoice.SDK.France.FrenchCdarReferenceFacts15> { [1] = new("transmission-1", new DateOnly(2026, 12, 1), new(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30))) });
        var referenceGood = EInvoice.SDK.France.FrenchCdar15ReferenceContext.Check(contextualReportingBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, referenceFacts);
        var referenceWrongHash = EInvoice.SDK.France.FrenchCdar15ReferenceContext.Check(contextualReportingBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, referenceFacts with { InputSha256 = new string('0', 64) });
        var referenceWrongSubject = EInvoice.SDK.France.FrenchCdar15ReferenceContext.Check(contextualReportingBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingRe, referenceFacts);
        var referenceBadFacts = referenceFacts with { References = new Dictionary<int, EInvoice.SDK.France.FrenchCdarReferenceFacts15> { [1] = new("transmission-1", new DateOnly(2026, 12, 2), new(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 29))) } };
        var referenceBadLater = EInvoice.SDK.France.FrenchCdar15ReferenceContext.Check(contextualReportingBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, referenceBadFacts);
        var referenceWrongId = EInvoice.SDK.France.FrenchCdar15ReferenceContext.Check(contextualReportingBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn,
            referenceFacts with { References = new Dictionary<int, EInvoice.SDK.France.FrenchCdarReferenceFacts15> { [1] = new("other", new DateOnly(2026, 12, 2), new(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 29))) } });
        var senderFacts = new EInvoice.SDK.France.FrenchCdarPlatformEvidence15(referenceFacts.InputSha256, "1234", true);
        var senderGood = EInvoice.SDK.France.FrenchCdar15PublicPartyContext.Check(contextualReportingBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, true, false, senderFacts, referenceFacts);
        var senderWrong = EInvoice.SDK.France.FrenchCdar15PublicPartyContext.Check(contextualReportingBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, true, false, senderFacts with { IsAccredited = false }, referenceFacts);
        var senderUnbound = EInvoice.SDK.France.FrenchCdar15PublicPartyContext.Check(contextualReportingBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, true, false, senderFacts with { SenderPlatformId = "9876" }, referenceFacts);
        var senderBadPartyId = EInvoice.SDK.France.FrenchCdar15PublicPartyContext.Check(Encoding.UTF8.GetBytes(contextualReporting.Replace("schemeID=\"0002\">123456789", "schemeID=\"0009\">123456789")), EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, true, false, null, null);
        var contextualComposite = cdarComposite.CheckCdarWithReferenceContext(contextualReportingBytes, true, referenceBadFacts, senderFacts,
            statusSubject: EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, emittedByPublicPlatform: false);
        CheckFrench(referenceGood.Complete && referenceGood.Issues.Count == 0 && !referenceWrongHash.Complete && !referenceWrongSubject.Complete &&
              referenceWrongId.Issues.Any(i => i.Rule == "FR-PPF-G7-23" && i.Severity == "error") &&
              !referenceWrongId.Issues.Any(i => (i.Rule is "FR-PPF-G7-31" or "FR-PPF-G7-35") && i.Severity == "error") &&
              referenceBadLater.Issues.Any(i => i.Rule == "FR-PPF-G7-31" && i.Severity == "error") &&
              referenceBadLater.Issues.Any(i => i.Rule == "FR-PPF-G7-35" && i.Severity == "error") && contextualComposite.Outcome == "rejected" &&
              senderGood.Complete && senderWrong.Issues.Any(i => i.Rule == "FR-PPF-G7-51" && i.Severity == "error") && !senderUnbound.Complete &&
              senderBadPartyId.Issues.Any(i => i.Rule == "FR-PPF-G1-73" && i.Severity == "error"),
              "French CDAR binds reporting references, dates, periods and platform accreditation to the captured message");
        var firstReferenceStart = contextualReporting.IndexOf("<a:ReferenceReferencedDocument>", StringComparison.Ordinal);
        var firstReferenceEnd = contextualReporting.IndexOf("</a:ReferenceReferencedDocument>", firstReferenceStart, StringComparison.Ordinal) + "</a:ReferenceReferencedDocument>".Length;
        var repeatedReportingXml = contextualReporting.Insert(firstReferenceEnd, contextualReporting[firstReferenceStart..firstReferenceEnd]);
        var repeatedReportingBytes = Encoding.UTF8.GetBytes(repeatedReportingXml);
        var repeatedReportingFacts = new EInvoice.SDK.France.FrenchCdarReferenceEvidence15(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(repeatedReportingBytes)), EInvoice.SDK.France.FrenchStatusSubject.EReportingIn,
            new Dictionary<int, EInvoice.SDK.France.FrenchCdarReferenceFacts15> { [1] = referenceFacts.References[1], [2] = referenceFacts.References[1] });
        var repeatedReporting = EInvoice.SDK.France.FrenchCdar15ReferenceContext.Check(repeatedReportingBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, repeatedReportingFacts);
        var missingReportingEvidence = EInvoice.SDK.France.FrenchCdar15ReferenceContext.Check(repeatedReportingBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn,
            repeatedReportingFacts with { References = new Dictionary<int, EInvoice.SDK.France.FrenchCdarReferenceFacts15> { [1] = referenceFacts.References[1] } });
        CheckFrench(repeatedReporting.Complete && repeatedReporting.Issues.Count == 0 && !missingReportingEvidence.Complete,
              "French CDAR binds repeated reporting identifiers by reference position and requires evidence for each occurrence");
        var timedReferenceXml = contextualReporting.Replace("format=\"102\">20261201</q:DateTimeString>", "format=\"204\">20261201120000</q:DateTimeString>");
        var timedReferenceBytes = Encoding.UTF8.GetBytes(timedReferenceXml);
        var timedReferenceFacts = referenceFacts with
        {
            InputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(timedReferenceBytes)),
            References = new Dictionary<int, EInvoice.SDK.France.FrenchCdarReferenceFacts15>
            {
                [1] = referenceFacts.References[1] with { ReferencedTimestamp = "20261201120000" }
            }
        };
        var timedReferenceGood = EInvoice.SDK.France.FrenchCdar15ReferenceContext.Check(timedReferenceBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, timedReferenceFacts);
        var timedReferenceMissing = EInvoice.SDK.France.FrenchCdar15ReferenceContext.Check(timedReferenceBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn,
            timedReferenceFacts with { References = new Dictionary<int, EInvoice.SDK.France.FrenchCdarReferenceFacts15> { [1] = referenceFacts.References[1] } });
        var timedReferenceBad = EInvoice.SDK.France.FrenchCdar15ReferenceContext.Check(timedReferenceBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn,
            timedReferenceFacts with { References = new Dictionary<int, EInvoice.SDK.France.FrenchCdarReferenceFacts15> { [1] = referenceFacts.References[1] with { ReferencedTimestamp = "20261201120100" } } });
        CheckFrench(timedReferenceGood.Complete && !timedReferenceMissing.Complete &&
              timedReferenceBad.Issues.Any(i => i.Rule == "FR-PPF-G7-31" && i.Severity == "error"),
              "French CDAR compares reporting transmission timestamps at the precision carried in the reference");
        var fromPlatformXml = contextualReporting.Replace("<a:GlobalID schemeID=\"0238\">1234</a:GlobalID><a:RoleCode>WK</a:RoleCode>", "<a:GlobalID schemeID=\"0238\">0000</a:GlobalID><a:RoleCode>DFH</a:RoleCode>")
            .Replace("20261210123000", "20261310123000");
        var fromPlatform = cdarComposite.CheckCdarWithReferenceContext(Encoding.UTF8.GetBytes(fromPlatformXml), false, null, null,
            statusSubject: EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, emittedByPublicPlatform: true);
        CheckFrench(fromPlatform.Issues.Any(i => i.Rule == "FR-PPF-G7-06" && i.Severity == "error"),
            "French CDAR applies public-platform timestamp checks to outgoing non-invoice messages");
        var flowName = "ABCDEFGH_PARTNR_SENDR10123456789012345678";
        var flowContextXml = contextualReporting.Replace("CDV:ereportingF10", "CDV:flux").Replace("<a:TypeCode>304</a:TypeCode>", "<a:TypeCode>303</a:TypeCode>")
            .Replace("<a:ProcessConditionCode>300</a:ProcessConditionCode>", "<a:ProcessConditionCode>500</a:ProcessConditionCode>").Replace("transmission-1", flowName);
        var flowContextBytes = Encoding.UTF8.GetBytes(flowContextXml);
        var flowParts = new EInvoice.SDK.France.FrenchCdarFlowNameFacts15("ABCDEFGH", "PARTNR", "SENDR1", "0123456789012345678", "_", "_");
        var flowFacts = new EInvoice.SDK.France.FrenchCdarReferenceEvidence15(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(flowContextBytes)), EInvoice.SDK.France.FrenchStatusSubject.TransportFlow,
            new Dictionary<int, EInvoice.SDK.France.FrenchCdarReferenceFacts15> { [1] = new(flowName, FlowName: flowParts) });
        var flowContext = EInvoice.SDK.France.FrenchCdar15ReferenceContext.Check(flowContextBytes, EInvoice.SDK.France.FrenchStatusSubject.TransportFlow, flowFacts);
        var attestedFlowParts = flowParts with { InterfaceMatchesFlow = true, PartnerApplicationMatchesTransport = true, SenderApplicationMatchesTransport = true, SeparatorsMatchConvention = true };
        var attestedFlowFacts = flowFacts with { References = new Dictionary<int, EInvoice.SDK.France.FrenchCdarReferenceFacts15> { [1] = new(flowName, FlowName: attestedFlowParts) } };
        var attestedFlow = EInvoice.SDK.France.FrenchCdar15ReferenceContext.Check(flowContextBytes, EInvoice.SDK.France.FrenchStatusSubject.TransportFlow, attestedFlowFacts);
        var rejectedFlow = EInvoice.SDK.France.FrenchCdar15ReferenceContext.Check(flowContextBytes, EInvoice.SDK.France.FrenchStatusSubject.TransportFlow,
            attestedFlowFacts with { References = new Dictionary<int, EInvoice.SDK.France.FrenchCdarReferenceFacts15> { [1] = new(flowName, FlowName: attestedFlowParts with { InterfaceMatchesFlow = false }) } });
        var malformedFlowName = flowName.Replace("0123456789012345678", "012345678901234567a");
        var malformedFlowBytes = Encoding.UTF8.GetBytes(flowContextXml.Replace(flowName, malformedFlowName));
        var malformedFlowFacts = flowFacts with { InputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(malformedFlowBytes)), References = new Dictionary<int, EInvoice.SDK.France.FrenchCdarReferenceFacts15> { [1] = new(malformedFlowName, FlowName: flowParts with { Sequence = "012345678901234567a" }) } };
        var malformedFlow = EInvoice.SDK.France.FrenchCdar15ReferenceContext.Check(malformedFlowBytes, EInvoice.SDK.France.FrenchStatusSubject.TransportFlow, malformedFlowFacts);
        CheckFrench(!flowContext.Complete && !flowContext.Issues.Any(i => i.Severity == "error") && attestedFlow.Complete && attestedFlow.Issues.Count == 0 &&
              rejectedFlow.Issues.Any(i => i.Rule == "FR-PPF-G7-33" && i.Severity == "error") && malformedFlow.Issues.Any(i => i.Rule == "FR-PPF-G7-33" && i.Severity == "error"),
              "French CDAR validates established flow-name components without inferring an interface registry or separator convention");
        foreach (var (profileName, typeCode, subject) in new[]
        {
            ("einvoicingF1", "304", EInvoice.SDK.France.FrenchStatusSubject.MandatoryInvoiceData),
            ("messageCDV", "305", EInvoice.SDK.France.FrenchStatusSubject.LifecycleMessage),
            ("annuaire", "306", EInvoice.SDK.France.FrenchStatusSubject.DirectoryData)
        })
        {
            var objectXml = contextualReporting.Replace("CDV:ereportingF10", "CDV:" + profileName).Replace("<a:TypeCode>304</a:TypeCode>", "<a:TypeCode>" + typeCode + "</a:TypeCode>");
            var objectBytes = Encoding.UTF8.GetBytes(objectXml);
            var objectFacts = new EInvoice.SDK.France.FrenchCdarReferenceEvidence15(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(objectBytes)), subject,
                new Dictionary<int, EInvoice.SDK.France.FrenchCdarReferenceFacts15> { [1] = new("transmission-1", new DateOnly(2026, 12, 1)) });
            var validObject = EInvoice.SDK.France.FrenchCdar15ReferenceContext.Check(objectBytes, subject, objectFacts);
            var wrongId = EInvoice.SDK.France.FrenchCdar15ReferenceContext.Check(objectBytes, subject,
                objectFacts with { References = new Dictionary<int, EInvoice.SDK.France.FrenchCdarReferenceFacts15> { [1] = new("wrong", new DateOnly(2026, 12, 1)) } });
            CheckFrench(validObject.Complete && validObject.Issues.Count == 0 && wrongId.Issues.Any(i => i.Rule == "FR-PPF-G7-23" && i.Severity == "error"),
                "French CDAR binds the referenced object identifier and applicable date for " + profileName);
        }
        var unreadableFlowBytes = Encoding.UTF8.GetBytes(flowContextXml.Replace(">500</a:ProcessConditionCode>", ">501</a:ProcessConditionCode>"));
        var unreadableFacts = flowFacts with { InputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(unreadableFlowBytes)) };
        var unreadableFlow = EInvoice.SDK.France.FrenchCdar15ReferenceContext.Check(unreadableFlowBytes, EInvoice.SDK.France.FrenchStatusSubject.TransportFlow, unreadableFacts);
        var publicFlowBytes = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(unreadableFlowBytes).Replace("<a:GlobalID schemeID=\"0238\">1234</a:GlobalID><a:RoleCode>WK</a:RoleCode>", "<a:GlobalID schemeID=\"0238\">0000</a:GlobalID><a:RoleCode>DFH</a:RoleCode>"));
        var publicFlowRecipient = EInvoice.SDK.France.FrenchCdar15PublicPartyContext.Check(publicFlowBytes, EInvoice.SDK.France.FrenchStatusSubject.TransportFlow, false, true, null, null);
        var contradictoryEmitter = EInvoice.SDK.France.FrenchCdar15PublicPartyContext.Check(unreadableFlowBytes, EInvoice.SDK.France.FrenchStatusSubject.TransportFlow, false, true, null, unreadableFacts);
        CheckFrench(!unreadableFlow.Complete && !unreadableFlow.Issues.Any(i => i.Rule == "FR-PPF-G7-33" && i.Severity == "error") &&
              publicFlowRecipient.Issues.Any(i => i.Rule == "FR-PPF-G7-32" && i.Severity == "error") && !contradictoryEmitter.Complete &&
              !contradictoryEmitter.Issues.Any(i => i.Rule == "FR-PPF-G7-32" && i.Severity == "error"),
              "French CDAR distinguishes unreadable flow names and public-platform flow recipient fields");
        var f1PartyXml = contextualReporting.Replace("CDV:ereportingF10", "CDV:einvoicingF1")
            .Replace("<a:GlobalID>123456789</a:GlobalID>", "<a:GlobalID schemeID=\"0002\">123456789</a:GlobalID>");
        var f1PartyBytes = Encoding.UTF8.GetBytes(f1PartyXml);
        var f1Hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(f1PartyBytes));
        var f1Platform = new EInvoice.SDK.France.FrenchCdarPlatformEvidence15(f1Hash, "1234", true);
        var f1Facts = new EInvoice.SDK.France.FrenchCdarReferenceEvidence15(f1Hash, EInvoice.SDK.France.FrenchStatusSubject.MandatoryInvoiceData,
            new Dictionary<int, EInvoice.SDK.France.FrenchCdarReferenceFacts15> { [1] = new("transmission-1", SupplierSiren: "123456789") });
        var f1PartyGood = EInvoice.SDK.France.FrenchCdar15PublicPartyContext.Check(f1PartyBytes, EInvoice.SDK.France.FrenchStatusSubject.MandatoryInvoiceData, true, false, f1Platform, f1Facts);
        var f1BadBytes = Encoding.UTF8.GetBytes(f1PartyXml.Replace("schemeID=\"0002\">123456789", "schemeID=\"0009\">123456789"));
        var f1Bad = EInvoice.SDK.France.FrenchCdar15PublicPartyContext.Check(f1BadBytes, EInvoice.SDK.France.FrenchStatusSubject.MandatoryInvoiceData, true, false, null, null);
        var f1WrongSupplier = EInvoice.SDK.France.FrenchCdar15PublicPartyContext.Check(f1PartyBytes, EInvoice.SDK.France.FrenchStatusSubject.MandatoryInvoiceData, true, false, f1Platform,
            f1Facts with { References = new Dictionary<int, EInvoice.SDK.France.FrenchCdarReferenceFacts15> { [1] = new("transmission-1", SupplierSiren: "987654321") } });
        var lifecyclePartyXml = f1PartyXml.Replace("CDV:einvoicingF1", "CDV:messageCDV").Replace("<a:TypeCode>304</a:TypeCode>", "<a:TypeCode>305</a:TypeCode>");
        var lifecyclePartyBytes = Encoding.UTF8.GetBytes(lifecyclePartyXml);
        var lifecyclePartyHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(lifecyclePartyBytes));
        var lifecycleFacts = new EInvoice.SDK.France.FrenchCdarReferenceEvidence15(lifecyclePartyHash, EInvoice.SDK.France.FrenchStatusSubject.LifecycleMessage,
            new Dictionary<int, EInvoice.SDK.France.FrenchCdarReferenceFacts15> { [1] = new("transmission-1", LifecycleRefersToInvoice: true, SupplierSiren: "123456789") });
        var lifecycleParty = EInvoice.SDK.France.FrenchCdar15PublicPartyContext.Check(lifecyclePartyBytes, EInvoice.SDK.France.FrenchStatusSubject.LifecycleMessage, true, false,
            new(lifecyclePartyHash, "1234", true), lifecycleFacts);
        var lifecycleUnknown = EInvoice.SDK.France.FrenchCdar15PublicPartyContext.Check(lifecyclePartyBytes, EInvoice.SDK.France.FrenchStatusSubject.LifecycleMessage, true, false,
            new(lifecyclePartyHash, "1234", true), null);
        CheckFrench(f1PartyGood.Complete && f1PartyGood.Issues.Count == 0 && f1Bad.Issues.Any(i => i.Rule == "FR-PPF-G7-17" && i.Severity == "error") &&
              f1WrongSupplier.Issues.Any(i => i.Rule == "FR-PPF-G7-17" && i.Severity == "error") &&
              lifecycleParty.Complete && !lifecycleUnknown.Complete,
              "French CDAR requires the supplier SIREN for F1 and invoice-lifecycle references with authenticated subject evidence");
        var reportingStatus = EInvoice.SDK.France.FrenchCdarPublicStatuses.Check(reportingStatusBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn);
        var badReportingStatus = EInvoice.SDK.France.FrenchCdarPublicStatuses.Check(Encoding.UTF8.GetBytes(reportingStatusXml.Replace(">300</a:ProcessConditionCode>", ">210</a:ProcessConditionCode>")), EInvoice.SDK.France.FrenchStatusSubject.EReportingIn);
        var wrongReportingSubject = EInvoice.SDK.France.FrenchCdarPublicStatuses.Check(reportingStatusBytes, EInvoice.SDK.France.FrenchStatusSubject.TransportFlow);
        var reportingComposite = cdarComposite.CheckCdarWithEvidence(reportingStatusBytes, true, statusSubject: EInvoice.SDK.France.FrenchStatusSubject.EReportingIn);
        var unknownSubjectComposite = cdarComposite.CheckCdarWithEvidence(reportingStatusBytes, true);
        CheckFrench(!reportingStatus.Complete && !reportingStatus.Issues.Any(i => i.Severity == "error") && !badReportingStatus.Complete && !badReportingStatus.Issues.Any(i => i.Rule == "FR-PPF-G7-09" && i.Severity == "error") &&
              !wrongReportingSubject.Complete && (reportingComposite.Outcome is "incomplete" or "rejected") && unknownSubjectComposite.Outcome == "incomplete" &&
              !reportingComposite.Issues.Any(i => i.Rule is "BR-FR-CDV-CL-06" or "BR-FR-04") &&
              !EInvoice.SDK.France.FrenchCdar15Supplement.Check(reportingStatusBytes, true).Complete,
              "French CDAR leaves status membership incomplete when the AFNOR status table is unavailable");
        var unknownHistoricalStatusXml = reportingStatusXml.Replace("<a:SpecifiedDocumentStatus>", "<a:SpecifiedDocumentStatus><a:ProcessConditionCode>999</a:ProcessConditionCode>");
        var unknownHistoricalStatus = EInvoice.SDK.France.FrenchCdarPublicStatuses.Check(Encoding.UTF8.GetBytes(unknownHistoricalStatusXml), EInvoice.SDK.France.FrenchStatusSubject.EReportingIn);
        var mixedStatusFindings = EInvoice.SDK.France.FrenchCdarPublicStatuses.Check(Encoding.UTF8.GetBytes(unknownHistoricalStatusXml.Replace(">300</a:ProcessConditionCode>", ">210</a:ProcessConditionCode>")), EInvoice.SDK.France.FrenchStatusSubject.EReportingIn);
        CheckFrench(!unknownHistoricalStatus.Complete && !unknownHistoricalStatus.Issues.Any(i => i.Rule == "FR-PPF-G7-09" && i.Severity == "error") &&
              !mixedStatusFindings.Complete && !mixedStatusFindings.Issues.Any(i => i.Rule == "FR-PPF-G7-09" && i.Severity == "error"),
              "French CDAR leaves current and historical membership incomplete without the AFNOR status table");
        var reportingRejected = reportingStatusXml.Replace(">300</a:ProcessConditionCode>", ">301</a:ProcessConditionCode>")
            .Replace("<a:SequenceNumeric>1</a:SequenceNumeric>", "<a:SequenceNumeric>1</a:SequenceNumeric><a:ReasonCode>REJ_PER</a:ReasonCode>")
            .Replace("<a:GlobalID schemeID=\"0238\">1234</a:GlobalID><a:RoleCode>WK</a:RoleCode>", "<a:GlobalID schemeID=\"0238\">0000</a:GlobalID><a:RoleCode>DFH</a:RoleCode>");
        var reportingReasonValid = EInvoice.SDK.France.FrenchCdarPublicStatuses.Check(Encoding.UTF8.GetBytes(reportingRejected), EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, true);
        var reportingReasonInvalid = EInvoice.SDK.France.FrenchCdarPublicStatuses.Check(Encoding.UTF8.GetBytes(reportingRejected.Replace("REJ_PER", "REJ_INC")), EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, true);
        var reportingSenderUnknown = EInvoice.SDK.France.FrenchCdarPublicStatuses.Check(Encoding.UTF8.GetBytes(reportingRejected), EInvoice.SDK.France.FrenchStatusSubject.EReportingIn);
        var reportingSenderConflict = EInvoice.SDK.France.FrenchCdarPublicStatuses.Check(Encoding.UTF8.GetBytes(reportingRejected.Replace(">0000</a:GlobalID><a:RoleCode>DFH", ">1234</a:GlobalID><a:RoleCode>WK")), EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, true);
        var flowRejected = reportingRejected.Replace("<a:TypeCode>304</a:TypeCode>", "<a:TypeCode>303</a:TypeCode>").Replace("CDV:ereportingF10", "CDV:flux")
            .Replace(">301</a:ProcessConditionCode>", ">501</a:ProcessConditionCode>").Replace("REJ_PER", "IRR_EXTRAC");
        var flowReasonValid = EInvoice.SDK.France.FrenchCdarPublicStatuses.CheckWithEvidence(Encoding.UTF8.GetBytes(flowRejected), EInvoice.SDK.France.FrenchStatusSubject.TransportFlow, true, true, null);
        var flowReasonInvalid = EInvoice.SDK.France.FrenchCdarPublicStatuses.CheckWithEvidence(Encoding.UTF8.GetBytes(flowRejected.Replace("IRR_EXTRAC", "REJ_PER")), EInvoice.SDK.France.FrenchStatusSubject.TransportFlow, true, true, null);
        CheckFrench(!reportingReasonValid.Complete && !reportingReasonValid.Issues.Any(i => i.Severity == "error") && reportingReasonInvalid.Issues.Any(i => i.Rule == "FR-PPF-G7-19") &&
              !reportingSenderUnknown.Complete && !reportingSenderConflict.Complete && !flowReasonValid.Complete && !flowReasonValid.Issues.Any(i => i.Severity == "error") && flowReasonInvalid.Issues.Any(i => i.Rule == "FR-PPF-G7-18"),
              "French CDAR applies object-specific public-platform rejection reasons only with sender evidence");
        var nonPlatformFlow = flowRejected.Replace(">0000</a:GlobalID><a:RoleCode>DFH", ">1234</a:GlobalID><a:RoleCode>WK");
        var nonPlatformFlowValid = EInvoice.SDK.France.FrenchCdarPublicStatuses.CheckWithEvidence(Encoding.UTF8.GetBytes(nonPlatformFlow), EInvoice.SDK.France.FrenchStatusSubject.TransportFlow, false, true, null);
        var nonPlatformFlowBad = EInvoice.SDK.France.FrenchCdarPublicStatuses.CheckWithEvidence(Encoding.UTF8.GetBytes(nonPlatformFlow.Replace("IRR_EXTRAC", "REJ_PER")), EInvoice.SDK.France.FrenchStatusSubject.TransportFlow, false, true, null);
        var unknownFlowDestination = EInvoice.SDK.France.FrenchCdarPublicStatuses.CheckWithEvidence(Encoding.UTF8.GetBytes(nonPlatformFlow), EInvoice.SDK.France.FrenchStatusSubject.TransportFlow, false, null, null);
        CheckFrench(!nonPlatformFlowValid.Complete && !nonPlatformFlowValid.Issues.Any(i => i.Severity == "error") && nonPlatformFlowBad.Issues.Any(i => i.Rule == "FR-PPF-G7-18" && i.Severity == "error") && !unknownFlowDestination.Complete,
              "French CDAR checks G7.18 for non-platform senders when the recipient is the public platform");
        var historicalFlow = nonPlatformFlow.Replace("<a:ReferenceReferencedDocument>", "<a:ReferenceReferencedDocument><a:IssuerAssignedID>flow-history</a:IssuerAssignedID>")
            .Replace(">501</a:ProcessConditionCode>", ">500</a:ProcessConditionCode>")
            .Replace("<a:ReasonCode>IRR_EXTRAC</a:ReasonCode>", "<a:ProcessConditionCode>501</a:ProcessConditionCode><a:ReasonCode>REJ_PER</a:ReasonCode>");
        var historicalFlowBytes = Encoding.UTF8.GetBytes(historicalFlow);
        var historicalFlowEvent = new EInvoice.SDK.France.FrenchCdar15ReasonEventEvidence("flow-history", "1", "REJ_PER") { AddressedToPublicPlatform = true };
        var historicalFlowEvidence = new EInvoice.SDK.France.FrenchCdar15ReasonEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(historicalFlowBytes)), [historicalFlowEvent]);
        var historicalFlowBad = EInvoice.SDK.France.FrenchCdarPublicStatuses.CheckWithEvidence(historicalFlowBytes, EInvoice.SDK.France.FrenchStatusSubject.TransportFlow, false, false, historicalFlowEvidence);
        var historicalFlowUnknown = EInvoice.SDK.France.FrenchCdarPublicStatuses.CheckWithEvidence(historicalFlowBytes, EInvoice.SDK.France.FrenchStatusSubject.TransportFlow, false, true, null);
        CheckFrench(historicalFlowBad.Issues.Any(i => i.Rule == "FR-PPF-G7-18" && i.Severity == "error") && !historicalFlowUnknown.Complete &&
              !historicalFlowUnknown.Issues.Any(i => i.Rule == "FR-PPF-G7-18" && i.Severity == "error"),
              "French CDAR uses the historical flow event recipient rather than the current message recipient");
        var explicitCurrentFlow = nonPlatformFlow.Replace("<a:ReferenceReferencedDocument>", "<a:ReferenceReferencedDocument><a:IssuerAssignedID>flow-current</a:IssuerAssignedID>")
            .Replace("<a:ReasonCode>IRR_EXTRAC</a:ReasonCode>", "<a:ProcessConditionCode>501</a:ProcessConditionCode><a:ReasonCode>IRR_EXTRAC</a:ReasonCode>");
        var explicitCurrentBytes = Encoding.UTF8.GetBytes(explicitCurrentFlow);
        var currentEvent = new EInvoice.SDK.France.FrenchCdar15ReasonEventEvidence("flow-current", "1", "IRR_EXTRAC") { IsCurrentStatus = true };
        var currentEvidence = new EInvoice.SDK.France.FrenchCdar15ReasonEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(explicitCurrentBytes)), [currentEvent]);
        var explicitCurrentGood = EInvoice.SDK.France.FrenchCdarPublicStatuses.CheckWithEvidence(explicitCurrentBytes, EInvoice.SDK.France.FrenchStatusSubject.TransportFlow, false, true, currentEvidence);
        var explicitCurrentUnknown = EInvoice.SDK.France.FrenchCdarPublicStatuses.CheckWithEvidence(explicitCurrentBytes, EInvoice.SDK.France.FrenchStatusSubject.TransportFlow, false, true, null);
        var currentContradictionBytes = Encoding.UTF8.GetBytes(explicitCurrentFlow.Replace(
            "<a:ReferenceTypeCode>urn.cpro.gouv.fr:1p0:CDV:flux</a:ReferenceTypeCode><a:ProcessConditionCode>501</a:ProcessConditionCode>",
            "<a:ReferenceTypeCode>urn.cpro.gouv.fr:1p0:CDV:flux</a:ReferenceTypeCode><a:ProcessConditionCode>500</a:ProcessConditionCode>"));
        var currentContradictionEvidence = currentEvidence with { InputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(currentContradictionBytes)) };
        var currentContradiction = EInvoice.SDK.France.FrenchCdarPublicStatuses.CheckWithEvidence(currentContradictionBytes, EInvoice.SDK.France.FrenchStatusSubject.TransportFlow, false, true, currentContradictionEvidence);
        CheckFrench(!Encoding.UTF8.GetString(currentContradictionBytes).Equals(explicitCurrentFlow, StringComparison.Ordinal) &&
              !explicitCurrentGood.Complete && !explicitCurrentGood.Issues.Any(i => i.Severity == "error") && !explicitCurrentUnknown.Complete && !currentContradiction.Complete,
              "French CDAR binds explicitly coded current events and rejects conflicting current-event evidence");
        var nonPlatformRejection = reportingRejected.Replace(">0000</a:GlobalID><a:RoleCode>DFH", ">1234</a:GlobalID><a:RoleCode>WK");
        var nonPlatformRejectionResult = EInvoice.SDK.France.FrenchCdarPublicStatuses.CheckWithEvidence(Encoding.UTF8.GetBytes(nonPlatformRejection), EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, false, true, null);
        CheckFrench(!nonPlatformRejectionResult.Complete && !nonPlatformRejectionResult.Issues.Any(i => i.Rule == "FR-PPF-G7-19" && i.Severity == "error"),
              "French CDAR does not apply the public platform's emitted-reason list to another sender");
        var senderPolicyXml = nonPlatformRejection.Replace("<a:ReferenceReferencedDocument>", "<a:ReferenceReferencedDocument><a:IssuerAssignedID>policy-invoice</a:IssuerAssignedID>");
        var senderPolicyBytes = Encoding.UTF8.GetBytes(senderPolicyXml);
        var senderPolicyEvent = new EInvoice.SDK.France.FrenchCdar15ReasonEventEvidence("policy-invoice", "1", "REJ_PER")
        { SenderReasonPolicyId = "sender-policy-1", SenderReasonListComplete = true, SenderAllowedReasonCodes = ["REJ_PER", "LOCAL"] };
        var senderPolicyEvidence = new EInvoice.SDK.France.FrenchCdar15ReasonEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(senderPolicyBytes)), [senderPolicyEvent]);
        var senderPolicyGood = EInvoice.SDK.France.FrenchCdarPublicStatuses.CheckWithEvidence(senderPolicyBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, false, true, senderPolicyEvidence);
        var senderPolicyBadEvidence = senderPolicyEvidence with { Events = [senderPolicyEvent with { SenderAllowedReasonCodes = ["LOCAL"] }] };
        var senderPolicyBad = EInvoice.SDK.France.FrenchCdarPublicStatuses.CheckWithEvidence(senderPolicyBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, false, true, senderPolicyBadEvidence);
        var senderPolicyUnknown = EInvoice.SDK.France.FrenchCdarPublicStatuses.CheckWithEvidence(senderPolicyBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, false, true,
            senderPolicyEvidence with { Events = [senderPolicyEvent with { SenderReasonListComplete = false }] });
        var senderPolicyWrongHash = EInvoice.SDK.France.FrenchCdarPublicStatuses.CheckWithEvidence(senderPolicyBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, false, true,
            senderPolicyBadEvidence with { InputSha256 = new string('0', 64) });
        var senderPolicyComposite = cdarComposite.CheckCdarWithEvidence(senderPolicyBytes, true, senderPolicyBadEvidence,
            statusSubject: EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, emittedByPublicPlatform: false);
        CheckFrench(!senderPolicyGood.Complete && !senderPolicyGood.Issues.Any(i => i.Severity == "error") &&
              senderPolicyBad.Issues.Any(i => i.Rule == "CDAR-SENDER-REASON-POLICY" && i.Severity == "error") &&
              !senderPolicyBad.Issues.Any(i => i.Rule == "FR-PPF-G7-19" && i.Severity == "error") &&
              !senderPolicyUnknown.Complete && !senderPolicyUnknown.Issues.Any(i => i.Severity == "error") &&
              !senderPolicyWrongHash.Complete && !senderPolicyWrongHash.Issues.Any(i => i.Severity == "error") &&
              senderPolicyComposite.Outcome == "rejected" && senderPolicyComposite.Issues.Any(i => i.Rule == "CDAR-SENDER-REASON-POLICY"),
              "French CDAR separately checks a complete authenticated non-platform sender policy");
        var contradictorySenderBytes = Encoding.UTF8.GetBytes(senderPolicyXml.Replace("REJ_PER", "REJ_INC"));
        var contradictorySenderEvent = new EInvoice.SDK.France.FrenchCdar15ReasonEventEvidence("policy-invoice", "1", "REJ_INC") { EmittedByPublicPlatform = true };
        var contradictorySenderEvidence = new EInvoice.SDK.France.FrenchCdar15ReasonEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(contradictorySenderBytes)), [contradictorySenderEvent]);
        var contradictorySender = EInvoice.SDK.France.FrenchCdarPublicStatuses.CheckWithEvidence(contradictorySenderBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, null, true, contradictorySenderEvidence);
        CheckFrench(!contradictorySender.Complete && !contradictorySender.Issues.Any(i => i.Rule == "FR-PPF-G7-19" && i.Severity == "error"),
              "French CDAR does not apply public-platform reason lists when event sender evidence contradicts the message");
        var historicalReporting = reportingStatusXml.Replace("<a:ReferenceReferencedDocument>", "<a:ReferenceReferencedDocument><a:IssuerAssignedID>history-1</a:IssuerAssignedID>")
            .Replace("<a:SequenceNumeric>1</a:SequenceNumeric>", "<a:SequenceNumeric>1</a:SequenceNumeric><a:ProcessConditionCode>301</a:ProcessConditionCode><a:ReasonCode>REJ_INC</a:ReasonCode>");
        var historicalReportingBytes = Encoding.UTF8.GetBytes(historicalReporting);
        var historicalReportingEvent = new EInvoice.SDK.France.FrenchCdar15ReasonEventEvidence("history-1", "1", "REJ_INC") { EmittedByPublicPlatform = true };
        var historicalReportingEvidence = new EInvoice.SDK.France.FrenchCdar15ReasonEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(historicalReportingBytes)), [historicalReportingEvent]);
        var historicalReportingBad = EInvoice.SDK.France.FrenchCdarPublicStatuses.CheckWithEvidence(historicalReportingBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, false, true, historicalReportingEvidence);
        var historicalReportingUnknown = EInvoice.SDK.France.FrenchCdarPublicStatuses.CheckWithEvidence(historicalReportingBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, true, true, null);
        var historicalReportingWrongHash = EInvoice.SDK.France.FrenchCdarPublicStatuses.CheckWithEvidence(historicalReportingBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, false, true, historicalReportingEvidence with { InputSha256 = new string('0', 64) });
        CheckFrench(historicalReportingBad.Issues.Any(i => i.Rule == "FR-PPF-G7-19" && i.Severity == "error") &&
              !historicalReportingUnknown.Complete && !historicalReportingUnknown.Issues.Any(i => i.Rule == "FR-PPF-G7-19" && i.Severity == "error") && !historicalReportingWrongHash.Complete,
              "French CDAR uses message-bound event sender evidence for historical non-invoice rejection reasons");
        var publicProfiles = new[]
        {
            ("einvoicingF2", "380", EInvoice.SDK.France.FrenchStatusSubject.Invoice),
            ("einvoicingF1", "304", EInvoice.SDK.France.FrenchStatusSubject.MandatoryInvoiceData),
            ("ereportingF10", "304", EInvoice.SDK.France.FrenchStatusSubject.EReportingIn),
            ("flux", "303", EInvoice.SDK.France.FrenchStatusSubject.TransportFlow),
            ("messageCDV", "305", EInvoice.SDK.France.FrenchStatusSubject.LifecycleMessage),
            ("annuaire", "306", EInvoice.SDK.France.FrenchStatusSubject.DirectoryData)
        };
        foreach (var (profile, objectType, subject) in publicProfiles)
        {
            var profileXml = cdar.Replace("CDV:einvoicingF2", "CDV:" + profile).Replace("<a:TypeCode>380</a:TypeCode>", "<a:TypeCode>" + objectType + "</a:TypeCode><a:ReferenceTypeCode>urn.cpro.gouv.fr:1p0:CDV:" + profile + "</a:ReferenceTypeCode>");
            var profileGood = EInvoice.SDK.France.FrenchCdarPublicProfile.Check(Encoding.UTF8.GetBytes(profileXml), subject);
            var profileBadType = EInvoice.SDK.France.FrenchCdarPublicProfile.Check(Encoding.UTF8.GetBytes(profileXml.Replace("<a:TypeCode>" + objectType + "</a:TypeCode>", "<a:TypeCode>999</a:TypeCode>")), subject);
            CheckFrench(profileGood.Complete && profileGood.Issues.Count == 0 && profileBadType.Issues.Any(i => i.Rule == "FR-PPF-G7-15" && i.Severity == "error"),
                  "French CDAR profile and object type combination " + profile);
        }
        var conflictingPublicSubject = EInvoice.SDK.France.FrenchCdarPublicProfile.Check(reportingStatusBytes, EInvoice.SDK.France.FrenchStatusSubject.MandatoryInvoiceData);
        var invalidPublicProfile = EInvoice.SDK.France.FrenchCdarPublicProfile.Check(Encoding.UTF8.GetBytes(reportingStatusXml.Replace("CDV:ereportingF10", "CDV:unknown")));
        var duplicatePublicProfile = EInvoice.SDK.France.FrenchCdarPublicProfile.Check(Encoding.UTF8.GetBytes(reportingStatusXml.Replace("<a:ID>urn.cpro.gouv.fr:1p0:CDV:ereportingF10</a:ID>", "<a:ID>urn.cpro.gouv.fr:1p0:CDV:ereportingF10</a:ID><a:ID>urn.cpro.gouv.fr:1p0:CDV:einvoicingF1</a:ID>")));
        var platformInvoice262 = EInvoice.SDK.France.FrenchCdarPublicProfile.Check(Encoding.UTF8.GetBytes(cdar.Replace("<a:TypeCode>380</a:TypeCode>", "<a:TypeCode>262</a:TypeCode>")), EInvoice.SDK.France.FrenchStatusSubject.Invoice);
        var unreadableProfileType = EInvoice.SDK.France.FrenchCdarPublicProfile.Check(Encoding.UTF8.GetBytes(cdar.Replace("<a:TypeCode>380</a:TypeCode>", "<a:TypeCode>382</a:TypeCode>")
            .Replace("<a:ProcessConditionCode>212</a:ProcessConditionCode>", "<a:ProcessConditionCode>501</a:ProcessConditionCode>")), EInvoice.SDK.France.FrenchStatusSubject.Invoice);
        CheckFrench(!conflictingPublicSubject.Complete && !conflictingPublicSubject.Issues.Any(i => i.Severity == "error") &&
              !invalidPublicProfile.Complete && !invalidPublicProfile.Issues.Any(i => i.Severity == "error") && !duplicatePublicProfile.Complete &&
              !platformInvoice262.Complete && !platformInvoice262.Issues.Any(i => i.Rule == "FR-PPF-G7-15" && i.Severity == "error") && !unreadableProfileType.Complete &&
              !unreadableProfileType.Issues.Any(i => i.Rule == "FR-PPF-G7-15" && i.Severity == "error"),
              "French CDAR distinguishes profile errors, invoice type restrictions and conflicting caller subjects");
        var referenceProfileXml = cdar.Replace("<a:TypeCode>380</a:TypeCode>", "<a:TypeCode>380</a:TypeCode><a:ReferenceTypeCode>urn.cpro.gouv.fr:1p0:CDV:einvoicingF2</a:ReferenceTypeCode>");
        var referenceProfileGood = EInvoice.SDK.France.FrenchCdarPublicProfile.Check(Encoding.UTF8.GetBytes(referenceProfileXml), EInvoice.SDK.France.FrenchStatusSubject.Invoice);
        var referenceProfileMissing = EInvoice.SDK.France.FrenchCdarPublicProfile.Check(Encoding.UTF8.GetBytes(cdar), EInvoice.SDK.France.FrenchStatusSubject.Invoice);
        var referenceProfileConflict = EInvoice.SDK.France.FrenchCdarPublicProfile.Check(Encoding.UTF8.GetBytes(referenceProfileXml.Replace("<a:ReferenceTypeCode>urn.cpro.gouv.fr:1p0:CDV:einvoicingF2", "<a:ReferenceTypeCode>urn.cpro.gouv.fr:1p0:CDV:flux").Replace("<a:TypeCode>380</a:TypeCode>", "<a:TypeCode>999</a:TypeCode>")), EInvoice.SDK.France.FrenchStatusSubject.Invoice);
        var referenceProfileDuplicate = EInvoice.SDK.France.FrenchCdarPublicProfile.Check(Encoding.UTF8.GetBytes(referenceProfileXml.Replace("</a:ReferenceTypeCode>", "</a:ReferenceTypeCode><a:ReferenceTypeCode>urn.cpro.gouv.fr:1p0:CDV:flux</a:ReferenceTypeCode>")), EInvoice.SDK.France.FrenchStatusSubject.Invoice);
        CheckFrench(referenceProfileGood.Complete && !referenceProfileMissing.Complete && !referenceProfileConflict.Complete &&
              !referenceProfileConflict.Issues.Any(i => i.Rule == "FR-PPF-G7-15" && i.Severity == "error") && !referenceProfileDuplicate.Complete,
              "French CDAR binds G7.14 to each referenced object's type and preserves conflicting context");
        var anomalyXml = reportingRejected.Replace("<a:ReferenceReferencedDocument>", "<a:ReferenceReferencedDocument><a:IssuerAssignedID>report-1</a:IssuerAssignedID>")
            .Replace("<a:ReasonCode>REJ_PER</a:ReasonCode>", "<a:ReasonCode>REJ_PER</a:ReasonCode><a:IncludedNote><a:ContentCode>G1.01</a:ContentCode><a:Content>Incorrect field</a:Content><a:SubjectCode>Invoice/TypeCode</a:SubjectCode></a:IncludedNote>");
        var anomalyBytes = Encoding.UTF8.GetBytes(anomalyXml);
        var anomalyEvent = new EInvoice.SDK.France.FrenchCdar15ReasonEventEvidence("report-1", "1", "REJ_PER")
        { AnomalyKind = EInvoice.SDK.France.FrenchCdarAnomalyKind.Functional, AnomalySource = EInvoice.SDK.France.FrenchCdarAnomalySource.Flow10, ErrorMessageMatchesSubject = true };
        var anomalyEvidence = new EInvoice.SDK.France.FrenchCdar15ReasonEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(anomalyBytes)), [anomalyEvent]);
        var anomalyGood = EInvoice.SDK.France.FrenchCdarPublicErrorNotes.Check(anomalyBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, anomalyEvidence);
        var anomalyBadSemantics = EInvoice.SDK.France.FrenchCdarPublicErrorNotes.Check(anomalyBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, anomalyEvidence with { Events = [anomalyEvent with { ErrorMessageMatchesSubject = false }] });
        var anomalyUnknown = EInvoice.SDK.France.FrenchCdarPublicErrorNotes.Check(anomalyBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, anomalyEvidence with { Events = [anomalyEvent with { ErrorMessageMatchesSubject = null }] });
        var anomalyContradictoryCurrent = EInvoice.SDK.France.FrenchCdarPublicErrorNotes.Check(anomalyBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn,
            anomalyEvidence with { Events = [anomalyEvent with { IsCurrentStatus = false, ErrorMessageMatchesSubject = false }] });
        var anomalyWrongSubject = EInvoice.SDK.France.FrenchCdarPublicErrorNotes.Check(anomalyBytes, EInvoice.SDK.France.FrenchStatusSubject.TransportFlow,
            anomalyEvidence with { Events = [anomalyEvent with { ErrorMessageMatchesSubject = false }] });
        var anomalyMissingCodeBytes = Encoding.UTF8.GetBytes(anomalyXml.Replace("<a:ContentCode>G1.01</a:ContentCode>", ""));
        var anomalyMissingCodeEvidence = anomalyEvidence with { InputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(anomalyMissingCodeBytes)) };
        var anomalyMissingCode = EInvoice.SDK.France.FrenchCdarPublicErrorNotes.Check(anomalyMissingCodeBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, anomalyMissingCodeEvidence);
        var anomalyWrongHash = EInvoice.SDK.France.FrenchCdarPublicErrorNotes.Check(anomalyBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, anomalyEvidence with { InputSha256 = new string('0', 64) });
        var anomalyComposite = cdarComposite.CheckCdarWithEvidence(anomalyMissingCodeBytes, false, anomalyMissingCodeEvidence,
            statusSubject: EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, emittedByPublicPlatform: true);
        CheckFrench(anomalyGood.Complete && anomalyGood.Issues.Count == 0 && anomalyBadSemantics.Issues.Any(i => i.Rule == "FR-PPF-G7-29" && i.Severity == "error") &&
              !anomalyUnknown.Complete && !anomalyContradictoryCurrent.Complete && !anomalyContradictoryCurrent.Issues.Any(i => i.Rule == "FR-PPF-G7-29" && i.Severity == "error") &&
              !anomalyWrongSubject.Complete && !anomalyWrongSubject.Issues.Any(i => i.Rule == "FR-PPF-G7-29" && i.Severity == "error") && !anomalyWrongHash.Complete && anomalyMissingCode.Issues.Any(i => i.Rule == "FR-PPF-G7-29" && i.Severity == "error") &&
              anomalyComposite.Outcome == "rejected" && anomalyComposite.Issues.Any(i => i.Rule == "FR-PPF-G7-29" && i.Severity == "error"),
              "French CDAR checks functional anomaly note fields and message-bound semantic evidence");
        var appXml = flowRejected.Replace("<a:ReferenceReferencedDocument>", "<a:ReferenceReferencedDocument><a:IssuerAssignedID>flow-note</a:IssuerAssignedID>")
            .Replace("<a:ReasonCode>IRR_EXTRAC</a:ReasonCode>", "<a:ReasonCode>IRR_EXTRAC</a:ReasonCode><a:IncludedNote><a:SubjectCode>invoice.xml</a:SubjectCode></a:IncludedNote>");
        var appBytes = Encoding.UTF8.GetBytes(appXml);
        var appEvent = new EInvoice.SDK.France.FrenchCdar15ReasonEventEvidence("flow-note", "1", "IRR_EXTRAC")
        { AnomalyKind = EInvoice.SDK.France.FrenchCdarAnomalyKind.Application, SubjectIdentifiesInvalidFiles = true };
        var appEvidence = new EInvoice.SDK.France.FrenchCdar15ReasonEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(appBytes)), [appEvent]);
        var appGood = EInvoice.SDK.France.FrenchCdarPublicErrorNotes.Check(appBytes, EInvoice.SDK.France.FrenchStatusSubject.TransportFlow, appEvidence);
        var appBad = EInvoice.SDK.France.FrenchCdarPublicErrorNotes.Check(appBytes, EInvoice.SDK.France.FrenchStatusSubject.TransportFlow, appEvidence with { Events = [appEvent with { SubjectIdentifiesInvalidFiles = false }] });
        CheckFrench(appGood.Complete && appGood.Issues.Count == 0 && appBad.Issues.Any(i => i.Rule == "FR-PPF-G7-29" && i.Severity == "error"),
              "French CDAR checks application anomaly filenames against event evidence");
        var directoryXml = anomalyXml.Replace("CDV:ereportingF10", "CDV:annuaire").Replace("<a:TypeCode>304</a:TypeCode>", "<a:TypeCode>306</a:TypeCode>")
            .Replace(">301</a:ProcessConditionCode>", ">401</a:ProcessConditionCode>").Replace("REJ_PER", "REJ_RG");
        var directoryBytes = Encoding.UTF8.GetBytes(directoryXml);
        var directoryEvent = new EInvoice.SDK.France.FrenchCdar15ReasonEventEvidence("report-1", "1", "REJ_RG")
        { AnomalyKind = EInvoice.SDK.France.FrenchCdarAnomalyKind.Functional, AnomalySource = EInvoice.SDK.France.FrenchCdarAnomalySource.DirectoryFlow13, DirectorySubjectIdentifiesIteration = true, DirectoryContentIdentifiesFieldAndRule = true, DirectoryMessageIncludedWhenAvailable = true };
        var directoryEvidence = new EInvoice.SDK.France.FrenchCdar15ReasonEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(directoryBytes)), [directoryEvent]);
        var directoryGood = EInvoice.SDK.France.FrenchCdarPublicErrorNotes.Check(directoryBytes, EInvoice.SDK.France.FrenchStatusSubject.DirectoryData, directoryEvidence);
        var directoryMissingEvidence = EInvoice.SDK.France.FrenchCdarPublicErrorNotes.Check(directoryBytes, EInvoice.SDK.France.FrenchStatusSubject.DirectoryData, directoryEvidence with { Events = [directoryEvent with { DirectorySubjectIdentifiesIteration = null }] });
        CheckFrench(directoryGood.Complete && directoryGood.Issues.Count == 0 && !directoryMissingEvidence.Complete,
              "French CDAR checks directory anomaly note meaning with independently supplied evidence");
        var unreasonedXml = anomalyXml.Replace("<a:ReasonCode>REJ_PER</a:ReasonCode>", "");
        var unreasonedBytes = Encoding.UTF8.GetBytes(unreasonedXml);
        var unreasonedEvent = new EInvoice.SDK.France.FrenchCdar15ReasonEventEvidence("report-1", "1", "")
        { AnomalyKind = EInvoice.SDK.France.FrenchCdarAnomalyKind.Functional, AnomalySource = EInvoice.SDK.France.FrenchCdarAnomalySource.Flow10, ErrorMessageMatchesSubject = true };
        var unreasonedEvidence = new EInvoice.SDK.France.FrenchCdar15ReasonEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(unreasonedBytes)), [unreasonedEvent]);
        var unreasonedGood = EInvoice.SDK.France.FrenchCdarPublicErrorNotes.Check(unreasonedBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, unreasonedEvidence);
        var unreasonedWrongHash = EInvoice.SDK.France.FrenchCdarPublicErrorNotes.Check(unreasonedBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, unreasonedEvidence with { InputSha256 = new string('0', 64) });
        var unreasonedDuplicate = EInvoice.SDK.France.FrenchCdarPublicErrorNotes.Check(unreasonedBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, unreasonedEvidence with { Events = [unreasonedEvent, unreasonedEvent] });
        var unreasonedMissingBytes = Encoding.UTF8.GetBytes(unreasonedXml.Replace("<a:ContentCode>G1.01</a:ContentCode>", ""));
        var unreasonedMissing = EInvoice.SDK.France.FrenchCdarPublicErrorNotes.Check(unreasonedMissingBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn,
            unreasonedEvidence with { InputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(unreasonedMissingBytes)) });
        CheckFrench(unreasonedGood.Complete && unreasonedGood.Issues.Count == 0 && !unreasonedWrongHash.Complete && !unreasonedDuplicate.Complete &&
              unreasonedMissing.Issues.Any(i => i.Rule == "FR-PPF-G7-29" && i.Severity == "error"),
              "French CDAR binds anomaly evidence to a unique status detail even without a reason code");
        var detailStart = anomalyXml.IndexOf("<a:SpecifiedDocumentStatus>", StringComparison.Ordinal);
        var detailEnd = anomalyXml.IndexOf("</a:SpecifiedDocumentStatus>", detailStart, StringComparison.Ordinal) + "</a:SpecifiedDocumentStatus>".Length;
        var absentDetailBytes = Encoding.UTF8.GetBytes(anomalyXml.Remove(detailStart, detailEnd - detailStart));
        var referenceAnomaly = new EInvoice.SDK.France.FrenchCdar15ReasonEventEvidence("report-1", "", "")
        { AnomalyKind = EInvoice.SDK.France.FrenchCdarAnomalyKind.Functional, AnomalySource = EInvoice.SDK.France.FrenchCdarAnomalySource.Flow10 };
        var referenceAnomalyEvidence = new EInvoice.SDK.France.FrenchCdar15ReasonEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(absentDetailBytes)), [referenceAnomaly]);
        var referenceAnomalyBad = EInvoice.SDK.France.FrenchCdarPublicErrorNotes.Check(absentDetailBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, referenceAnomalyEvidence);
        var referenceAnomalyUnknown = EInvoice.SDK.France.FrenchCdarPublicErrorNotes.Check(absentDetailBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn, null);
        var referenceOther = EInvoice.SDK.France.FrenchCdarPublicErrorNotes.Check(absentDetailBytes, EInvoice.SDK.France.FrenchStatusSubject.EReportingIn,
            referenceAnomalyEvidence with { Events = [referenceAnomaly with { AnomalySource = EInvoice.SDK.France.FrenchCdarAnomalySource.Other }] });
        CheckFrench(referenceAnomalyBad.Issues.Any(i => i.Rule == "FR-PPF-G7-29" && i.Severity == "error") && !referenceAnomalyUnknown.Complete &&
              referenceOther.Complete && referenceOther.Issues.Count == 0,
              "French CDAR checks reference-bound anomalies even when the status detail is absent");
        var functionalFlowXml = appXml.Replace("<a:SubjectCode>invoice.xml</a:SubjectCode>", "<a:ContentCode>G1.01</a:ContentCode><a:Content>Invalid</a:Content><a:SubjectCode>invoice.xml</a:SubjectCode>");
        var functionalFlowBytes = Encoding.UTF8.GetBytes(functionalFlowXml);
        var functionalFlowEvent = appEvent with { AnomalyKind = EInvoice.SDK.France.FrenchCdarAnomalyKind.Functional,
            AnomalySource = EInvoice.SDK.France.FrenchCdarAnomalySource.Flow1, ErrorMessageMatchesSubject = true };
        var functionalFlowEvidence = new EInvoice.SDK.France.FrenchCdar15ReasonEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(functionalFlowBytes)), [functionalFlowEvent]);
        var functionalFlowGood = EInvoice.SDK.France.FrenchCdarPublicErrorNotes.Check(functionalFlowBytes, EInvoice.SDK.France.FrenchStatusSubject.TransportFlow, functionalFlowEvidence);
        var functionalFlowUnknown = EInvoice.SDK.France.FrenchCdarPublicErrorNotes.Check(functionalFlowBytes, EInvoice.SDK.France.FrenchStatusSubject.TransportFlow,
            functionalFlowEvidence with { Events = [functionalFlowEvent with { AnomalySource = null }] });
        var functionalDirectoryConflict = EInvoice.SDK.France.FrenchCdarPublicErrorNotes.Check(directoryBytes, EInvoice.SDK.France.FrenchStatusSubject.DirectoryData,
            directoryEvidence with { Events = [directoryEvent with { AnomalySource = EInvoice.SDK.France.FrenchCdarAnomalySource.Flow10 }] });
        CheckFrench(functionalFlowGood.Complete && functionalFlowGood.Issues.Count == 0 && !functionalFlowUnknown.Complete && !functionalDirectoryConflict.Complete &&
              !functionalDirectoryConflict.Issues.Any(i => i.Severity == "error"),
              "French CDAR checks functional flow anomalies only when their underlying flow is established");
        var reportingPeriods = new Dictionary<string, EInvoice.SDK.France.FrenchReportingPeriod15> { ["flow-1"] = new(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)) };
        var reportingPeriodOk = EInvoice.SDK.France.FrenchCdar15Supplement.CheckReportingPeriods(Encoding.UTF8.GetBytes(reportingCdar), reportingPeriods);
        var reportingPeriodBad = EInvoice.SDK.France.FrenchCdar15Supplement.CheckReportingPeriods(Encoding.UTF8.GetBytes(reportingCdar.Replace("20261231", "20261230")), reportingPeriods);
        var reportingInvalidFormatWithoutEvidence = EInvoice.SDK.France.FrenchCdar15Supplement.CheckReportingPeriods(Encoding.UTF8.GetBytes(reportingCdar.Replace("20261231", "20261331")), new Dictionary<string, EInvoice.SDK.France.FrenchReportingPeriod15>());
        CheckFrench(!reportingInvalidFormatWithoutEvidence.Complete && reportingInvalidFormatWithoutEvidence.Issues.Any(i => i.Rule == "FR-PPF-G7-35" && i.Severity == "error"), "French CDAR preserves invalid reporting dates even without external period evidence");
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
        CheckFrench(!referenceOk.Complete && !referenceBad.Complete && !referenceUnknown.Complete &&
              !referenceOk.Issues.Any(i => i.Severity == "error") && !referenceBad.Issues.Any(i => i.Severity == "error"),
            "French CDAR legacy arguments do not establish whether an SBDH envelope was used");
        const string ublAmount = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cac:LegalMonetaryTotal><cbc:PayableAmount>12.50</cbc:PayableAmount></cac:LegalMonetaryTotal></Invoice>""";
        var amountOk = EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(ublAmount));
        var amountBad = EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(ublAmount.Replace("12.50", "12.501")));
        CheckFrench(amountOk.Complete && amountOk.Issues.Count == 0 && amountBad.Issues.Any(i => i.Rule == "BR-FR-DEC-01"), "French invoice amount supplement checks UBL payable amount");
        var mixedAmount = ublAmount.Replace("<cbc:PayableAmount>12.50</cbc:PayableAmount>", "<cbc:PayableAmount><cbc:Value>12.50</cbc:Value></cbc:PayableAmount><cbc:TaxInclusiveAmount>1.001</cbc:TaxInclusiveAmount>");
        var mixedAmountResult = EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(mixedAmount));
        CheckFrench(!mixedAmountResult.Complete && mixedAmountResult.Issues.Count(i => i.Rule == "BR-FR-DEC-01" && i.Severity == "error") == 1,
              "French amount checks retain independent precision errors when another mapped amount has mixed XML content");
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
        var manyInvalidAmounts = "<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\">" +
            string.Concat(Enumerable.Repeat("<cac:InvoiceLine><cbc:InvoicedQuantity>1.12345</cbc:InvoicedQuantity></cac:InvoiceLine>", 1001)) + "</Invoice>";
        var truncatedAmounts = EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(manyInvalidAmounts));
        CheckFrench(!truncatedAmounts.Complete && truncatedAmounts.Issues.Count == 1000 && truncatedAmounts.Issues.All(i => i.Rule == "BR-FR-DEC-02"),
            "French amount diagnostics retain established violations when the limit is reached");
        const string exemption = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cac:TaxTotal><cac:TaxSubtotal><cac:TaxCategory><cbc:TaxExemptionReasonCode>VATEX-FR-CNWVAT</cbc:TaxExemptionReasonCode></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal></Invoice>""";
        var exemptionBad = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(exemption));
        var longVatReason = exemption.Replace("<cac:TaxCategory>", "<cac:TaxCategory><cbc:TaxExemptionReason>" + new string('A', 1025) + "</cbc:TaxExemptionReason><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15TextLimits.Check(Encoding.UTF8.GetBytes(longVatReason)).Issues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-BT-120") &&
                    !EInvoice.SDK.France.FrenchInvoice15TextLimits.Check(Encoding.UTF8.GetBytes(longVatReason.Replace(">VAT<", ">OTH<"))).Issues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-BT-120"),
            "French VAT exemption text limit excludes explicitly non-VAT taxes");
        var exemptionAllowed = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(exemption.Replace(">380<", ">381<")));
        CheckFrench(exemptionBad.Complete && exemptionBad.Issues.Any(i => i.Rule == "BR-FR-CO-18") && exemptionAllowed.Issues.Count == 0, "French VAT credit-note exemption is restricted by document type");
        var ublExemptionFields = new[]
        {
            "<cac:TaxTotal><cac:TaxSubtotal><cac:TaxCategory><cbc:TaxExemptionReasonCode>VATEX-FR-CNWVAT</cbc:TaxExemptionReasonCode></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal>",
            "<cac:AllowanceCharge><cac:TaxCategory><cbc:TaxExemptionReasonCode>VATEX-FR-CNWVAT</cbc:TaxExemptionReasonCode></cac:TaxCategory></cac:AllowanceCharge>",
            "<cac:InvoiceLine><cac:Item><cac:ClassifiedTaxCategory><cbc:TaxExemptionReasonCode>VATEX-FR-CNWVAT</cbc:TaxExemptionReasonCode></cac:ClassifiedTaxCategory></cac:Item></cac:InvoiceLine>"
        };
        var ciiExemptionFields = new[]
        {
            "<a:ApplicableHeaderTradeSettlement><a:ApplicableTradeTax><a:ExemptionReasonCode>VATEX-FR-CNWVAT</a:ExemptionReasonCode></a:ApplicableTradeTax></a:ApplicableHeaderTradeSettlement>",
            "<a:ApplicableHeaderTradeSettlement><a:SpecifiedTradeAllowanceCharge><a:CategoryTradeTax><a:ExemptionReasonCode>VATEX-FR-CNWVAT</a:ExemptionReasonCode></a:CategoryTradeTax></a:SpecifiedTradeAllowanceCharge></a:ApplicableHeaderTradeSettlement>",
            "<a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeSettlement><a:ApplicableTradeTax><a:ExemptionReasonCode>VATEX-FR-CNWVAT</a:ExemptionReasonCode></a:ApplicableTradeTax></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem>"
        };
        foreach (var field in ublExemptionFields)
        {
            var document = "<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode>" + field + "</Invoice>";
            CheckFrench(EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(document)).Issues.Any(i => i.Rule == "BR-FR-CO-18") &&
                !EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(document.Replace(">380<", ">262<"))).Issues.Any(i => i.Rule == "BR-FR-CO-18"),
                "The UBL credit exemption restriction covers each mapped tax context");
        }
        foreach (var field in ciiExemptionFields)
        {
            var document = "<r:CrossIndustryInvoice xmlns:r=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:a=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\"><r:ExchangedDocument><a:TypeCode>380</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction>" + field + "</r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>";
            CheckFrench(EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(document)).Issues.Any(i => i.Rule == "BR-FR-CO-18") &&
                !EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(document.Replace(">380<", ">503<"))).Issues.Any(i => i.Rule == "BR-FR-CO-18"),
                "The CII credit exemption restriction covers each mapped tax context");
        }
        var ambiguousExemptionType = exemption.Replace("<cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode>", "<cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cbc:InvoiceTypeCode>381</cbc:InvoiceTypeCode>");
        CheckFrench(!EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(ambiguousExemptionType)).Complete &&
            !EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(ambiguousExemptionType)).Issues.Any(i => i.Rule == "BR-FR-CO-18"),
            "An ambiguous document type cannot establish the credit exemption restriction");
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
                    EInvoice.SDK.France.FrenchInvoice15NotesSupplement.Check(Encoding.UTF8.GetBytes(excessiveFrenchNote)).Issues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-BT-22" && i.Severity == "information"),
            "French reporting note mapping counts Unicode characters without the UBL subject prefix");
        var excessiveLineNote = routingAndNote.Replace("</Invoice>", "<cac:InvoiceLine><cbc:Note>" + new string('A', 1025) + "</cbc:Note></cac:InvoiceLine></Invoice>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15NotesSupplement.Check(Encoding.UTF8.GetBytes(excessiveLineNote)).Issues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-BT-127"),
            "French invoice line notes have their own length limit");
        var maximumItemName = routingAndNote.Replace("</Invoice>", "<cac:InvoiceLine><cac:Item><cbc:Name>" + new string('A', 255) + "</cbc:Name></cac:Item></cac:InvoiceLine></Invoice>");
        var excessiveItemName = maximumItemName.Replace(new string('A', 255), new string('A', 256));
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15TextLimits.Check(Encoding.UTF8.GetBytes(maximumItemName)).Issues.Count == 0 &&
                    EInvoice.SDK.France.FrenchInvoice15TextLimits.Check(Encoding.UTF8.GetBytes(excessiveItemName)).Issues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-BT-153"),
            "French reporting item name mapping identifies text beyond 255 characters");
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
        const string ciiUnmarkedLegalSiren = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocument><a:TypeCode>380</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeAgreement><a:SellerTradeParty><a:GlobalID schemeID="0009">12345678900001</a:GlobalID><a:SpecifiedLegalOrganization><a:ID>123456789</a:ID></a:SpecifiedLegalOrganization></a:SellerTradeParty></a:ApplicableHeaderTradeAgreement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var unclassifiedSiren = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(ciiUnmarkedLegalSiren));
        var classifiedSiren = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(ciiUnmarkedLegalSiren), sellerLegalSiren: "123456789");
        var mismatchedSiret = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(ciiUnmarkedLegalSiren.Replace("12345678900001", "98765432100001")), sellerLegalSiren: "123456789");
        CheckFrench(!unclassifiedSiren.Complete && !unclassifiedSiren.Issues.Any(i => i.Rule == "BR-FR-09" && i.Severity == "error") &&
              classifiedSiren.Complete && mismatchedSiret.Issues.Any(i => i.Rule == "BR-FR-09" && i.Severity == "error"),
              "French CII SIRET comparison binds unmarked legal SIREN evidence without guessing");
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
        var offsetDate = oldDate.Replace("1999-12-31", "2000-01-01+14:00");
        var invalidOffsetDate = oldDate.Replace("1999-12-31", "2000-01-01+15:00");
        CheckFrench(!EInvoice.SDK.France.FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(offsetDate)).Issues.Any(i => i.Rule == "BR-FR-03") &&
              EInvoice.SDK.France.FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(offsetDate)).Complete &&
              !EInvoice.SDK.France.FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(invalidOffsetDate)).Complete,
              "French UBL date checks retain the expressed year and reject invalid offsets");
        var mixedDates = oldDelivery.Replace("</Invoice>", "<cbc:DueDate>invalid</cbc:DueDate></Invoice>");
        var mixedDateResult = EInvoice.SDK.France.FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(mixedDates));
        CheckFrench(!mixedDateResult.Complete && mixedDateResult.Issues.Any(i => i.Rule == "BR-FR-03"),
              "French date checks retain independent findings when another date cannot be interpreted");
        var oldOrderDate = frenchIdentity.Replace("</Invoice>", "<cac:OrderReference><cbc:IssueDate>1999-12-31</cbc:IssueDate></cac:OrderReference></Invoice>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(oldOrderDate), false).Issues.Any(i => i.Rule == "BR-FR-03"),
              "French date checks include dates outside the previously selected fields");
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
        var repeatedReadableAttachments = routingAndNote.Replace("</Invoice>", "<cac:AdditionalDocumentReference><cbc:DocumentTypeCode>916</cbc:DocumentTypeCode><cbc:DocumentDescription>LISIBLE</cbc:DocumentDescription></cac:AdditionalDocumentReference><cac:AdditionalDocumentReference><cbc:DocumentTypeCode>916</cbc:DocumentTypeCode><cbc:DocumentDescription>LISIBLE</cbc:DocumentDescription></cac:AdditionalDocumentReference></Invoice>");
        var partialBusiness = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(repeatedReadableAttachments),
            deliverySirens: new Dictionary<string, string> { ["12345678900001"] = "123456789" });
        CheckFrench(!partialBusiness.Complete && partialBusiness.Issues.Any(i => i.Rule == "BR-FR-18" && i.Severity == "error"),
              "French business checks preserve established violations when later context is invalid");
        const string vatCategory = "<cac:TaxTotal><cac:TaxSubtotal><cac:TaxCategory><cbc:ID>S</cbc:ID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal>";
        var vatCategoryInvoice = routingAndNote.Replace("</Invoice>", vatCategory + "</Invoice>");
        var vatCategoryGood = EInvoice.SDK.France.FrenchVatCategory15Supplement.Check(Encoding.UTF8.GetBytes(vatCategoryInvoice));
        var vatCategoryBad = EInvoice.SDK.France.FrenchVatCategory15Supplement.Check(Encoding.UTF8.GetBytes(vatCategoryInvoice.Replace("<cbc:ID>S</cbc:ID>", "<cbc:ID>L</cbc:ID>")));
        var otherTax = EInvoice.SDK.France.FrenchVatCategory15Supplement.Check(Encoding.UTF8.GetBytes(vatCategoryInvoice.Replace("<cbc:ID>S</cbc:ID>", "<cbc:ID>L</cbc:ID>").Replace("<cbc:ID>VAT</cbc:ID>", "<cbc:ID>OTHER</cbc:ID>")));
        var unknownTax = EInvoice.SDK.France.FrenchVatCategory15Supplement.Check(Encoding.UTF8.GetBytes(vatCategoryInvoice.Replace("<cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme>", "")));
        var ambiguousTax = EInvoice.SDK.France.FrenchVatCategory15Supplement.Check(Encoding.UTF8.GetBytes(vatCategoryInvoice.Replace("<cbc:ID>VAT</cbc:ID>", "<cbc:ID>VAT</cbc:ID><cbc:ID>OTHER</cbc:ID>")));
        CheckFrench(vatCategoryGood.Complete && vatCategoryGood.Issues.Count == 0 && vatCategoryBad.Issues.Any(i => i.Rule == "BR-FR-15") && otherTax.Issues.Count == 0,
              "French VAT categories are restricted without treating other taxes as VAT");
        CheckFrench(!unknownTax.Complete && !ambiguousTax.Complete, "French VAT category checks leave missing or ambiguous tax schemes incomplete");
        var coreUnknownTax = vatCategoryInvoice.Replace("<cbc:InvoiceTypeCode>", "<cbc:CustomizationID>urn:cen.eu:en16931:2017</cbc:CustomizationID><cbc:InvoiceTypeCode>")
            .Replace("<cbc:ID>S</cbc:ID>", "<cbc:ID>L</cbc:ID>").Replace("<cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme>", "");
        var coreUnknownResult = EInvoice.SDK.France.FrenchVatCategory15Supplement.Check(Encoding.UTF8.GetBytes(coreUnknownTax));
        var extendedUnknownResult = EInvoice.SDK.France.FrenchVatCategory15Supplement.Check(Encoding.UTF8.GetBytes(coreUnknownTax.Replace("urn:cen.eu:en16931:2017", "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr")));
        var coreCreditResult = EInvoice.SDK.France.FrenchVatCategory15Supplement.Check(Encoding.UTF8.GetBytes(coreUnknownTax.Replace("urn:oasis:names:specification:ubl:schema:xsd:Invoice-2", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2").Replace("<Invoice ", "<CreditNote ").Replace("</Invoice>", "</CreditNote>")));
        CheckFrench(!coreUnknownResult.Complete && coreUnknownResult.Issues.Any(i => i.Rule == "BR-FR-15" && i.Severity == "error") &&
              !coreCreditResult.Complete && coreCreditResult.Issues.Any(i => i.Rule == "BR-FR-15" && i.Severity == "error") &&
              !extendedUnknownResult.Complete && !extendedUnknownResult.Issues.Any(i => i.Rule == "BR-FR-15" && i.Severity == "error"),
              "French core UBL invoice and credit-note VAT categories remain decidable when the tax scheme is missing");
        const string ciiCoreMissingTax = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:ApplicableTradeTax><a:CategoryCode>L</a:CategoryCode></a:ApplicableTradeTax></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var ciiCoreResult = EInvoice.SDK.France.FrenchVatCategory15Supplement.Check(Encoding.UTF8.GetBytes(ciiCoreMissingTax));
        CheckFrench(!ciiCoreResult.Complete && ciiCoreResult.Issues.Any(i => i.Rule == "BR-FR-15" && i.Severity == "error"),
              "French Factur-X BASIC mapped VAT category remains decidable when its type is missing");
        var coreOtherScheme = coreUnknownTax.Replace("</cac:TaxCategory>", "<cac:TaxScheme><cbc:ID>OTHER</cbc:ID></cac:TaxScheme></cac:TaxCategory>");
        var coreOtherResult = EInvoice.SDK.France.FrenchVatCategory15Supplement.Check(Encoding.UTF8.GetBytes(coreOtherScheme));
        var extendedOtherResult = EInvoice.SDK.France.FrenchVatCategory15Supplement.Check(Encoding.UTF8.GetBytes(coreOtherScheme.Replace("urn:cen.eu:en16931:2017", "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr")));
        var ciiCoreOther = EInvoice.SDK.France.FrenchVatCategory15Supplement.Check(Encoding.UTF8.GetBytes(ciiCoreMissingTax.Replace("<a:CategoryCode>", "<a:TypeCode>OTHER</a:TypeCode><a:CategoryCode>")));
        CheckFrench(coreOtherResult.Issues.Any(i => i.Rule == "BR-FR-15" && i.Severity == "error") &&
              ciiCoreOther.Issues.Any(i => i.Rule == "BR-FR-15" && i.Severity == "error") &&
              extendedOtherResult.Complete && !extendedOtherResult.Issues.Any(i => i.Rule == "BR-FR-15"),
              "French core VAT business-term categories are checked independently of an invalid non-VAT scheme");
        var lineAdjustmentTax = routingAndNote.Replace("</Invoice>", "<cac:InvoiceLine><cac:AllowanceCharge><cac:TaxCategory><cbc:ID>L</cbc:ID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:AllowanceCharge></cac:InvoiceLine></Invoice>");
        CheckFrench(EInvoice.SDK.France.FrenchVatCategory15Supplement.Check(Encoding.UTF8.GetBytes(lineAdjustmentTax)).Issues.Any(i => i.Rule == "BR-FR-15"),
              "French VAT category checks include line-level adjustment taxes");
        var vatDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"invoiceType":["380"],"taxType":["VAT","OTHER"],"vatCategory":["S"]}}""");
        var vatLists = EInvoice.SDK.France.French15CodeLists.Load(vatDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(vatDescriptor)));
        var otherTaxCodes = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(vatCategoryInvoice.Replace("<cbc:ID>S</cbc:ID>", "<cbc:ID>L</cbc:ID>").Replace("<cbc:ID>VAT</cbc:ID>", "<cbc:ID>OTHER</cbc:ID>")), vatLists);
        CheckFrench(!otherTaxCodes.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-vatCategory"), "French VAT code lists do not classify a different explicit tax type as VAT");
        var typeDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"invoiceType":["380"],"taxType":["VAT"]}}""");
        var typeLists = EInvoice.SDK.France.French15CodeLists.Load(typeDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(typeDescriptor)));
        var lineTaxTypeInvoice = routingAndNote.Replace("</Invoice>", "<cac:InvoiceLine><cac:Item><cac:ClassifiedTaxCategory><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:ClassifiedTaxCategory></cac:Item></cac:InvoiceLine></Invoice>");
        var lineTaxTypeBad = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(lineTaxTypeInvoice.Replace("<cbc:ID>VAT</cbc:ID>", "<cbc:ID>OTHER</cbc:ID>")), typeLists);
        CheckFrench(lineTaxTypeBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-taxType"), "French VAT type code lists apply to line tax categories");
        var lineGroupType = routingAndNote.Replace("<cbc:InvoiceTypeCode>", "<cbc:ID>INV</cbc:ID><cbc:InvoiceTypeCode>")
            .Replace("</Invoice>", "<cac:InvoiceLine><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>INV</cbc:ID><cbc:DocumentStatusCode>GROUP</cbc:DocumentStatusCode><cbc:DocumentTypeCode>999</cbc:DocumentTypeCode></cac:InvoiceDocumentReference></cac:BillingReference></cac:InvoiceLine></Invoice>");
        var groupTypeResult = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(lineGroupType), typeLists);
        var previousTypeResult = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(lineGroupType.Replace("<cbc:ID>INV</cbc:ID><cbc:DocumentStatusCode>", "<cbc:ID>OLD</cbc:ID><cbc:DocumentStatusCode>")), typeLists);
        CheckFrench(!groupTypeResult.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-invoiceType") && previousTypeResult.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-invoiceType"),
            "French prior invoice type lists exclude current-invoice group metadata");
        const string readableAttachment = "<cac:AdditionalDocumentReference><cbc:DocumentDescription>LISIBLE</cbc:DocumentDescription></cac:AdditionalDocumentReference>";
        var duplicateReadable = routingAndNote.Replace("</Invoice>", readableAttachment + readableAttachment + "</Invoice>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(duplicateReadable)).Issues.Any(i => i.Rule == "BR-FR-18") &&
              !EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(routingAndNote.Replace("</Invoice>", readableAttachment + "</Invoice>"))).Issues.Any(i => i.Rule == "BR-FR-18"),
              "French invoice has at most one readable supporting document");
        var objectWithReadableDescription = readableAttachment.Replace("<cbc:DocumentDescription>", "<cbc:DocumentTypeCode>130</cbc:DocumentTypeCode><cbc:DocumentDescription>");
        var readableAndObject = routingAndNote.Replace("</Invoice>", readableAttachment + objectWithReadableDescription + "</Invoice>");
        CheckFrench(!EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(readableAndObject)).Issues.Any(i => i.Rule == "BR-FR-18"),
              "French readable-document count excludes invoiced-object references");
        var businessBad = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(routingAndNote.Replace("#BAR#B2B", "#BAR#OTHER").Replace("ROUTE_1.test", "ROUTE/1")));
        var invalidPriorType = routingAndNote.Replace("</Invoice>", "<cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>OLD</cbc:ID><cbc:DocumentTypeCode>999</cbc:DocumentTypeCode></cac:InvoiceDocumentReference></cac:BillingReference></Invoice>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(invalidPriorType)).Issues.Any(i => i.Rule == "BR-FR-04"),
              "French document-type restrictions also apply to prior invoice references");
        var invalidPriorId = invalidPriorType.Replace("<cbc:ID>OLD</cbc:ID>", "<cbc:ID>OLD.INVALID</cbc:ID>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(invalidPriorId)).Issues.Any(i => i.Rule == "BR-FR-02"),
              "French invoice identifier character restrictions also apply to prior invoice references");
        var conflictingNotes = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(routingAndNote.Replace("<cbc:Note>#BAR#B2B</cbc:Note>", "<cbc:Note>#BAR#B2B</cbc:Note><cbc:Note>#BAR#B2CINT</cbc:Note>")));
        CheckFrench(conflictingNotes.Issues.Any(i => i.Rule == "BR-FR-31"), "French BAR processing notes cannot conflict");
        var duplicateObjects = routingAndNote.Replace("</Invoice>", "<cac:AdditionalDocumentReference><cbc:ID schemeID=\"AFL\">1</cbc:ID><cbc:DocumentTypeCode>130</cbc:DocumentTypeCode></cac:AdditionalDocumentReference><cac:AdditionalDocumentReference><cbc:ID schemeID=\"AFL\">2</cbc:ID><cbc:DocumentTypeCode>130</cbc:DocumentTypeCode></cac:AdditionalDocumentReference><cac:InvoiceLine><cac:DocumentReference><cbc:ID schemeID=\"AVV\">3</cbc:ID><cbc:DocumentTypeCode>130</cbc:DocumentTypeCode></cac:DocumentReference><cac:DocumentReference><cbc:ID schemeID=\"AVV\">4</cbc:ID><cbc:DocumentTypeCode>130</cbc:DocumentTypeCode></cac:DocumentReference></cac:InvoiceLine></Invoice>");
        var duplicateObjectResult = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(duplicateObjects));
        CheckFrench(duplicateObjectResult.Issues.Any(i => i.Rule == "BR-FR-29") && duplicateObjectResult.Issues.Any(i => i.Rule == "BR-FR-30") &&
              !businessOk.Issues.Any(i => i.Rule is "BR-FR-29" or "BR-FR-30"), "French invoiced-object identifiers are unique per header and line");
        var duplicateSupporting = EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(duplicateObjects.Replace("<cbc:DocumentTypeCode>130</cbc:DocumentTypeCode>", "<cbc:DocumentTypeCode>916</cbc:DocumentTypeCode>")));
        CheckFrench(!duplicateSupporting.Issues.Any(i => i.Rule is "BR-FR-29" or "BR-FR-30"),
              "French invoiced-object uniqueness excludes supporting-document references");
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
        var directoryGoodLater = EInvoice.SDK.France.FrenchInvoice15DirectorySupplement.Check(Encoding.UTF8.GetBytes(buyerRoute), true, true, true);
        var directoryBad = EInvoice.SDK.France.FrenchInvoice15DirectorySupplement.Check(Encoding.UTF8.GetBytes(buyerRoute), true, false, true);
        var directoryUnknown = EInvoice.SDK.France.FrenchInvoice15DirectorySupplement.Check(Encoding.UTF8.GetBytes(buyerRoute), null, true, true);
        CheckFrench(directoryGoodLater.Complete && directoryGoodLater.Issues.Count == 0 && directoryBad.Issues.Any(i => i.Rule == "BR-FR-11") && !directoryUnknown.Complete,
              "French directory checks distinguish active, inactive and unavailable party evidence");
        var unmarkedDirectoryId = EInvoice.SDK.France.FrenchInvoice15DirectorySupplement.Check(
            Encoding.UTF8.GetBytes(buyerRoute.Replace("<cbc:CompanyID schemeID=\"0002\">987654321", "<cbc:CompanyID>987654321")), true, true, true);
        CheckFrench(!unmarkedDirectoryId.Complete && !unmarkedDirectoryId.Issues.Any(i => i.Rule == "BR-FR-11" && i.Severity == "error"),
              "French directory checks do not reject an unmarked legal identifier as a different scheme");
        var classifiedBuyer = EInvoice.SDK.France.FrenchInvoice15DirectorySupplement.CheckWithSirenClassification(
            Encoding.UTF8.GetBytes(buyerRoute.Replace("<cbc:CompanyID schemeID=\"0002\">987654321", "<cbc:CompanyID>987654321")),
            true, true, true, buyerSiren: "987654321");
        var conflictingBuyer = EInvoice.SDK.France.FrenchInvoice15DirectorySupplement.CheckWithSirenClassification(
            Encoding.UTF8.GetBytes(buyerRoute.Replace("<cbc:CompanyID schemeID=\"0002\">987654321", "<cbc:CompanyID>987654321")),
            true, true, true, buyerSiren: "111111111");
        CheckFrench(classifiedBuyer.Complete && classifiedBuyer.Issues.Count == 0 && !conflictingBuyer.Complete,
              "French directory checks bind supplied SIREN classifications to the exact buyer identifier");
        var routeOk = EInvoice.SDK.France.FrenchInvoice15RoutingSupplement.Check(Encoding.UTF8.GetBytes(buyerRoute), true);
        var unmarkedRoute = buyerRoute.Replace("<cbc:CompanyID schemeID=\"0002\">987654321", "<cbc:CompanyID>987654321");
        var classifiedRoute = EInvoice.SDK.France.FrenchInvoice15RoutingSupplement.CheckWithSirenClassification(Encoding.UTF8.GetBytes(unmarkedRoute), true, buyerSiren: "987654321");
        var wrongClassifiedRoute = EInvoice.SDK.France.FrenchInvoice15RoutingSupplement.CheckWithSirenClassification(Encoding.UTF8.GetBytes(unmarkedRoute), true, buyerSiren: "111111111");
        CheckFrench(classifiedRoute.Complete && classifiedRoute.Issues.Count == 0 && !wrongClassifiedRoute.Complete,
              "French routing binds an authenticated unmarked SIREN to the invoice");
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
        var duplicateCiiDueDate = ciiDueDate.Replace("19991231</u:DateTimeString>", "19991231</u:DateTimeString><u:DateTimeString xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\" format=\"102\">20000101</u:DateTimeString>");
        var nestedCiiDueDate = ciiDueDate.Replace("19991231</u:DateTimeString>", "<u:Inner>19991231</u:Inner></u:DateTimeString>");
        var emptyCiiDueDate = ciiDueDate.Replace("<u:DateTimeString xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\" format=\"102\">19991231</u:DateTimeString>", "");
        var duplicateCiiDueWrapper = ciiDueDate.Replace("</a:DueDateDateTime>", "</a:DueDateDateTime><a:DueDateDateTime/>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoiceContext15.HasPaymentDueDate(Encoding.UTF8.GetBytes(ciiDueDate)) == true &&
              EInvoice.SDK.France.FrenchInvoiceContext15.HasPaymentDueDate(Encoding.UTF8.GetBytes(duplicateCiiDueDate)) is null &&
              EInvoice.SDK.France.FrenchInvoiceContext15.HasPaymentDueDate(Encoding.UTF8.GetBytes(nestedCiiDueDate)) is null &&
              EInvoice.SDK.France.FrenchInvoiceContext15.HasPaymentDueDate(Encoding.UTF8.GetBytes(emptyCiiDueDate)) is null &&
              EInvoice.SDK.France.FrenchInvoiceContext15.HasPaymentDueDate(Encoding.UTF8.GetBytes(duplicateCiiDueWrapper)) is null,
              "French CII due-date presence leaves duplicate or mixed fields incomplete");
        var ciiOrderDate = ciiHeaderSeller.Replace("</r:SupplyChainTradeTransaction>", "<a:ApplicableHeaderTradeAgreement><a:BuyerOrderReferencedDocument><a:FormattedIssueDateTime><q:DateTimeString xmlns:q=\"urn:un:unece:uncefact:data:standard:QualifiedDataType:100\" format=\"204\">21000101120000</q:DateTimeString></a:FormattedIssueDateTime></a:BuyerOrderReferencedDocument></a:ApplicableHeaderTradeAgreement></r:SupplyChainTradeTransaction>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(ciiOrderDate), false).Issues.Any(i => i.Rule == "BR-FR-03"),
              "French CII date checks include dated references and timestamps");
        var ciiTaxPointDate = ciiHeaderSeller.Replace("</r:SupplyChainTradeTransaction>", "<a:ApplicableHeaderTradeSettlement><a:ApplicableTradeTax><a:TaxPointDate><u:DateString xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\" format=\"102\">19991231</u:DateString></a:TaxPointDate></a:ApplicableTradeTax></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(ciiTaxPointDate), false).Issues.Any(i => i.Rule == "BR-FR-03"),
              "French CII tax point DateString observes the minimum year");
        var ciiNativeDate = ciiTaxPointDate.Replace("<u:DateString xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\" format=\"102\">19991231</u:DateString>", "<u:Date xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\">1999-12-31Z</u:Date>");
        var ciiNativeTimestamp = ciiDueDate.Replace("<u:DateTimeString xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\" format=\"102\">19991231</u:DateTimeString>", "<u:DateTime xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\">2100-01-01T00:00:00+14:00</u:DateTime>");
        var ciiNativeIssue = ciiHeaderSeller.Replace("<r:ExchangedDocument>", "<r:ExchangedDocument><a:IssueDateTime><u:DateTime xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\">1999-12-31T23:59:59Z</u:DateTime></a:IssueDateTime>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(ciiNativeDate), false).Issues.Any(i => i.Rule == "BR-FR-03") &&
              EInvoice.SDK.France.FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(ciiNativeTimestamp), false).Issues.Any(i => i.Rule == "BR-FR-03") &&
              EInvoice.SDK.France.FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(ciiNativeIssue)).Issues.Any(i => i.Rule == "BR-FR-03"),
              "French CII native date and date-time forms observe the expressed year");
        var ciiOffsetDate = ciiDueDate.Replace("format=\"102\">19991231", "format=\"205\">199912312359-1200");
        var ciiOffsetBadYear = EInvoice.SDK.France.FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(ciiOffsetDate), false);
        var ciiOffsetBoundary = EInvoice.SDK.France.FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(ciiOffsetDate.Replace("199912312359-1200", "200001010000+1400")), false);
        var ciiOffsetInvalid = EInvoice.SDK.France.FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(ciiOffsetDate.Replace("199912312359-1200", "200001010000+1500")), false);
        CheckFrench(ciiOffsetBadYear.Issues.Any(i => i.Rule == "BR-FR-03" && i.Severity == "error") && ciiOffsetBoundary.Complete &&
              !ciiOffsetBoundary.Issues.Any(i => i.Rule == "BR-FR-03") && !ciiOffsetInvalid.Complete,
              "French CII format 205 validates the stated year and timezone offset");
        var ciiSelfBillingRoute = ciiHeaderSeller.Replace(">380</a:TypeCode>", ">389</a:TypeCode>").Replace("</a:SellerTradeParty>",
            "<a:SpecifiedLegalOrganization><a:ID schemeID=\"0002\">123456789</a:ID></a:SpecifiedLegalOrganization><a:URIUniversalCommunication><a:URIID schemeID=\"0225\">123456789_DEP</a:URIID></a:URIUniversalCommunication></a:SellerTradeParty>");
        var ciiRoutingOk = EInvoice.SDK.France.FrenchInvoice15RoutingSupplement.Check(Encoding.UTF8.GetBytes(ciiSelfBillingRoute), true);
        var ciiRoutingBad = EInvoice.SDK.France.FrenchInvoice15RoutingSupplement.Check(Encoding.UTF8.GetBytes(ciiSelfBillingRoute.Replace("123456789_DEP", "000000000_DEP")), true);
        CheckFrench(ciiRoutingOk.Complete && ciiRoutingOk.Issues.Count == 0 && ciiRoutingBad.Issues.Any(i => i.Rule == "BR-FR-22"),
              "French CII self-billing routing uses the seller's SIREN");
        var ciiInvalidEndpoint = ciiHeaderSeller.Replace("</a:SellerTradeParty>", "<a:URIUniversalCommunication><a:URIID schemeID=\"0225\">BAD/ENDPOINT</a:URIID></a:URIUniversalCommunication></a:SellerTradeParty>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15BusinessSupplement.Check(Encoding.UTF8.GetBytes(ciiInvalidEndpoint)).Issues.Any(i => i.Rule == "BR-FR-23"),
            "French CII electronic addresses enforce scheme characters");
        const string ciiObject = "<a:AdditionalReferencedDocument><a:IssuerAssignedID>1</a:IssuerAssignedID><a:TypeCode>130</a:TypeCode><a:ReferenceTypeCode>AFL</a:ReferenceTypeCode></a:AdditionalReferencedDocument>";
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
        var incorrectDeliveryEvidence = false;
        try { EInvoice.SDK.France.FrenchBusinessContext15.BindInvoice(Encoding.UTF8.GetBytes(partialSellerXml), sellerFacts with { DeliveryAddressLine1 = "not in invoice" }); }
        catch (InvalidDataException) { incorrectDeliveryEvidence = true; }
        CheckFrench(incorrectDeliveryEvidence, "French delivery-address evidence cannot supply a field absent from the invoice");
        var lineDeliveryXml = partialSellerXml.Replace("<a:LineID>2</a:LineID><a:ParentLineID>1</a:ParentLineID></a:AssociatedDocumentLineDocument>",
            "<a:LineID>2</a:LineID><a:ParentLineID>1</a:ParentLineID></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeDelivery><a:ShipToTradeParty><a:PostalTradeAddress><a:LineOne>Line street</a:LineOne><a:CityName>Paris</a:CityName><a:PostcodeCode>75001</a:PostcodeCode><a:CountryID>FR</a:CountryID></a:PostalTradeAddress></a:ShipToTradeParty></a:SpecifiedLineTradeDelivery>");
        var lineBound = EInvoice.SDK.France.FrenchBusinessContext15.BindInvoice(Encoding.UTF8.GetBytes(lineDeliveryXml), sellerFacts with { DeliveryLineId = "2" });
        CheckFrench(lineBound.DeliveryAddressLine1 == "Line street" && lineBound.DeliveryCity == "Paris" && lineBound.DeliveryCountry == "FR",
            "French business context binds a delivery address to the selected invoice line");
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
        foreach (var typeCode in new[] { "384", "471", "472", "473" })
        {
            var document = corrective.Replace(">384<", ">" + typeCode + "<");
            var reference = "<cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>OLD</cbc:ID><cbc:IssueDate>2026-01-01</cbc:IssueDate></cac:InvoiceDocumentReference></cac:BillingReference>";
            var multiple = document.Replace(reference, reference + reference);
            CheckFrench(EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(document)).Complete &&
                EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(multiple)).Issues.Any(i => i.Rule == "BR-FR-CO-04"),
                "Each corrective type requires exactly one header reference");
            var ciiDocument = ciiCorrection.Replace(">384<", ">" + typeCode + "<");
            var ciiReference = "<a:InvoiceReferencedDocument><a:IssuerAssignedID>OLD</a:IssuerAssignedID><a:FormattedIssueDateTime><q:DateTimeString format=\"102\">20260101</q:DateTimeString></a:FormattedIssueDateTime></a:InvoiceReferencedDocument>";
            CheckFrench(!EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(ciiDocument)).Issues.Any(i => i.Rule == "BR-FR-CO-04") &&
                EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(ciiDocument.Replace(ciiReference, ciiReference + ciiReference))).Issues.Any(i => i.Rule == "BR-FR-CO-04"),
                "Each CII corrective type requires exactly one header reference");
        }
        foreach (var typeCode in new[] { "261", "381", "396", "502", "503" })
        {
            var ubl = creditWithLineReference.Replace(">381<", ">" + typeCode + "<");
            var cii = ciiCreditWithLineReference.Replace(">381<", ">" + typeCode + "<");
            CheckFrench(EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(ubl)).Complete &&
                EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(ubl.Replace("<cbc:IssueDate>2026-01-01</cbc:IssueDate>", ""))).Issues.Any(i => i.Rule == "BR-FR-CO-05") &&
                EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(cii)).Complete &&
                EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(cii.Replace("<a:IssuerAssignedID>OLD</a:IssuerAssignedID>", ""))).Issues.Any(i => i.Rule == "BR-FR-CO-05"),
                "Each credit type requires a dated reference in both syntaxes");
        }
        var missingSecondDetail = creditWithLineReference.Replace("<cbc:DocumentStatusCode>GROUP</cbc:DocumentStatusCode>", "<cbc:DocumentStatusCode>DETAIL</cbc:DocumentStatusCode>");
        var informationLine = creditWithLineReference.Replace("<cbc:DocumentStatusCode>GROUP</cbc:DocumentStatusCode>", "<cbc:DocumentStatusCode>INFORMATION</cbc:DocumentStatusCode>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(missingSecondDetail)).Issues.Any(i => i.Rule == "BR-FR-CO-05") &&
            EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(informationLine)).Complete,
            "Credit references cover every detail line but exclude information lines");
        var ambiguousType = corrective.Replace("<cbc:InvoiceTypeCode>384</cbc:InvoiceTypeCode>", "<cbc:InvoiceTypeCode>384</cbc:InvoiceTypeCode><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode>");
        var ambiguousLine = creditWithLineReference.Replace("<cbc:DocumentStatusCode>GROUP</cbc:DocumentStatusCode>", "<cbc:DocumentStatusCode>GROUP</cbc:DocumentStatusCode><cbc:DocumentStatusCode>DETAIL</cbc:DocumentStatusCode>");
        var headerWithAmbiguousLine = creditHeader.Replace("<cbc:DocumentStatusCode>GROUP</cbc:DocumentStatusCode>", "<cbc:DocumentStatusCode>GROUP</cbc:DocumentStatusCode><cbc:DocumentStatusCode>DETAIL</cbc:DocumentStatusCode>");
        var ciiAmbiguousSubtype = ciiCreditWithLineReference.Replace("<a:LineStatusReasonCode>GROUP</a:LineStatusReasonCode>", "<a:LineStatusReasonCode>GROUP</a:LineStatusReasonCode><a:LineStatusReasonCode>DETAIL</a:LineStatusReasonCode>");
        var ciiHeaderCredit = ciiCorrection.Replace(">384<", ">381<").Replace("</r:SupplyChainTradeTransaction>",
            "<a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineStatusReasonCode>DETAIL</a:LineStatusReasonCode></a:AssociatedDocumentLineDocument></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction>");
        CheckFrench(!EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(ambiguousType)).Complete &&
            !EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(ambiguousLine)).Complete &&
            !EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(ciiAmbiguousSubtype)).Complete &&
            EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(headerWithAmbiguousLine)).Complete &&
            EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(ciiHeaderCredit)).Complete,
            "Ambiguous dependent fields remain incomplete while a dated header independently satisfies the reference rule");
        var creditAsInvoice = creditWithLineReference.Replace("CreditNote-2", "Invoice-2").Replace("CreditNote", "Invoice");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(creditAsInvoice)).Complete &&
            EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(creditAsInvoice.Replace("<cbc:IssueDate>2026-01-01</cbc:IssueDate>", ""))).Issues.Any(i => i.Rule == "BR-FR-CO-05"),
            "UBL invoice and credit-note roots both apply credit reference rules by document type");
        var nestedPeriod = ciiRebate.Replace("<u:DateTimeString xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\" format=\"102\">20260101</u:DateTimeString>", "<a:Unrelated>20260101</a:Unrelated>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15CreditReference.Check(Encoding.UTF8.GetBytes(nestedPeriod)).Issues.Any(i => i.Rule == "BR-FR-CO-03"),
            "Unmapped CII content does not satisfy the global rebate billing period");
        var sellerBad = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(multiSeller.Replace("<a:ID>123456789</a:ID></a:SpecifiedLegalOrganization></a:ItemSellerTradeParty></a:SpecifiedLineTradeAgreement></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction>", "<a:ID>999999999</a:ID></a:SpecifiedLegalOrganization></a:ItemSellerTradeParty></a:SpecifiedLineTradeAgreement></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction>")));
        CheckFrench(sellerOk.Complete && !sellerOk.Issues.Any(i => i.Rule == "BR-FR-MV-06") && sellerBad.Issues.Any(i => i.Rule == "BR-FR-MV-06"), "French multi-seller lines inherit their parent seller identity");
        var grouped = multiSeller.Replace("<a:LineID>1</a:LineID>", "<a:LineID>1</a:LineID><a:LineStatusReasonCode>GROUP</a:LineStatusReasonCode>")
            .Replace("</a:SpecifiedLineTradeAgreement>", "</a:SpecifiedLineTradeAgreement><a:SpecifiedLineTradeSettlement><a:SpecifiedTradeSettlementLineMonetarySummation><a:LineTotalAmount>12.50</a:LineTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement>");
        var groupedOk = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(grouped));
        var amountIndex = grouped.LastIndexOf("12.50", StringComparison.Ordinal);
        var groupedMismatch = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(grouped.Remove(amountIndex, 5).Insert(amountIndex, "12.49")));
        var groupedBad = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(grouped.Replace("12.50", "12.501")));
        CheckFrench(groupedOk.Complete && !groupedOk.Issues.Any(i => i.Rule == "BR-FR-MV-05") && groupedMismatch.Issues.Any(i => i.Rule == "BR-FR-MV-05") && !groupedBad.Complete, "French multi-seller totals are compared exactly");
        var groupedCycle = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(grouped.Replace("<a:LineID>1</a:LineID><a:LineStatusReasonCode>GROUP", "<a:LineID>1</a:LineID><a:ParentLineID>2</a:ParentLineID><a:LineStatusReasonCode>GROUP")));
        var groupedDuplicateNet = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(grouped.Replace("<a:LineTotalAmount>12.50</a:LineTotalAmount>", "<a:LineTotalAmount>12.50</a:LineTotalAmount><a:LineTotalAmount>99.00</a:LineTotalAmount>")));
        var groupedDuplicateSettlement = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(grouped.Replace("</a:SpecifiedLineTradeSettlement>", "</a:SpecifiedLineTradeSettlement><a:SpecifiedLineTradeSettlement/>")));
        CheckFrench(!groupedCycle.Complete && !groupedCycle.Issues.Any(i => i.Rule is "BR-FR-MV-05" or "BR-FR-MV-10") &&
              !groupedDuplicateNet.Complete && !groupedDuplicateNet.Issues.Any(i => i.Rule == "BR-FR-MV-05") && !groupedDuplicateSettlement.Complete,
              "French group calculations reject cycles and duplicate CII amount wrappers");
        var detailed = grouped.Replace("<a:ParentLineID>1</a:ParentLineID>", "<a:ParentLineID>1</a:ParentLineID><a:LineStatusReasonCode>DETAIL</a:LineStatusReasonCode>");
        var groupEnd = detailed.IndexOf("</a:SpecifiedTradeSettlementLineMonetarySummation>", StringComparison.Ordinal);
        var grossGroup = detailed.Insert(groupEnd, "<a:TaxTotalAmount>2.50</a:TaxTotalAmount><a:GrandTotalAmount>15.01</a:GrandTotalAmount>");
        var grossOk = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(grossGroup));
        var grossBad = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(grossGroup.Replace("15.01", "15.02")));
        CheckFrench(grossOk.Complete && !grossOk.Issues.Any(i => i.Rule == "BR-FR-MV-10") && grossBad.Issues.Any(i => i.Rule == "BR-FR-MV-10"), "French grouped gross totals respect the detail-line tolerance");
        var referenced = grouped.Replace("</a:SpecifiedTradeSettlementLineMonetarySummation>", "</a:SpecifiedTradeSettlementLineMonetarySummation><a:AdditionalReferencedDocument><a:IssuerAssignedID>F123</a:IssuerAssignedID><a:TypeCode>130</a:TypeCode><a:ReferenceTypeCode>AFL</a:ReferenceTypeCode></a:AdditionalReferencedDocument><a:ApplicableTradeTax><a:ExemptionReason>#F123#</a:ExemptionReason></a:ApplicableTradeTax>");
        var referencesOk = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(referenced));
        var referencesBad = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(referenced.Replace("F123", "F.123").Replace("#F.123#", "other")));
        CheckFrench(referencesOk.Complete && !referencesOk.Issues.Any(i => i.Rule is "BR-FR-MV-07" or "BR-FR-MV-08" or "BR-FR-MV-12") && referencesBad.Issues.Any(i => i.Rule == "BR-FR-MV-08") && referencesBad.Issues.Any(i => i.Rule == "BR-FR-MV-12"), "French multi-seller invoice references and exemption notes are checked");
        var referencedGroupEnd = referenced.IndexOf("</a:SpecifiedTradeSettlementLineMonetarySummation>", StringComparison.Ordinal);
        var taxGroup = referenced.Insert(referencedGroupEnd, "<a:TaxTotalAmount>2.50</a:TaxTotalAmount>")
            .Replace("</r:SupplyChainTradeTransaction>", "<a:ApplicableHeaderTradeSettlement><a:ApplicableTradeTax><a:TypeCode>VAT</a:TypeCode><a:CalculatedAmount>2.50</a:CalculatedAmount><a:ExemptionReason>#F123#</a:ExemptionReason></a:ApplicableTradeTax></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction>");
        var taxOk = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(taxGroup));
        var taxBad = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(taxGroup.Replace("<a:CalculatedAmount>2.50", "<a:CalculatedAmount>2.49")));
        CheckFrench(taxOk.Complete && !taxOk.Issues.Any(i => i.Rule == "BR-FR-MV-09") && taxBad.Issues.Any(i => i.Rule == "BR-FR-MV-09"), "French grouped tax amounts match the linked tax breakdowns");
        var unknownGroupTax = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(taxGroup.Replace("<a:TypeCode>VAT</a:TypeCode>", "").Replace("<a:CalculatedAmount>2.50", "<a:CalculatedAmount>9.99")));
        var nonVatGroupTax = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(taxGroup.Replace("</a:ApplicableHeaderTradeSettlement>", "<a:ApplicableTradeTax><a:TypeCode>OTH</a:TypeCode><a:CalculatedAmount>9.99</a:CalculatedAmount><a:ExemptionReason>#F123#</a:ExemptionReason></a:ApplicableTradeTax></a:ApplicableHeaderTradeSettlement>")));
        var duplicateTaxReason = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(taxGroup.Replace("<a:ExemptionReason>#F123#</a:ExemptionReason></a:ApplicableTradeTax></a:ApplicableHeaderTradeSettlement>", "<a:ExemptionReason>#F123#</a:ExemptionReason><a:ExemptionReason>#F999#</a:ExemptionReason></a:ApplicableTradeTax></a:ApplicableHeaderTradeSettlement>")));
        CheckFrench(!unknownGroupTax.Complete && !unknownGroupTax.Issues.Any(i => i.Rule == "BR-FR-MV-09" && i.Severity == "error") &&
              nonVatGroupTax.Complete && !nonVatGroupTax.Issues.Any(i => i.Rule == "BR-FR-MV-09") &&
              !duplicateTaxReason.Complete && !duplicateTaxReason.Issues.Any(i => i.Rule == "BR-FR-MV-09" && i.Severity == "error"),
              "French group VAT totals exclude other taxes and retain ambiguous breakdowns as incomplete");
        var sellerDetails = taxGroup.Replace("<a:ItemSellerTradeParty>", "<a:ItemSellerTradeParty><a:Name>Seller</a:Name><a:PostalTradeAddress><a:CountryID>FR</a:CountryID></a:PostalTradeAddress>")
            .Replace("</a:ReferenceTypeCode></a:AdditionalReferencedDocument>", "</a:ReferenceTypeCode></a:AdditionalReferencedDocument><a:AdditionalReferencedDocument><a:IssuerAssignedID>S1</a:IssuerAssignedID><a:TypeCode>130</a:TypeCode><a:ReferenceTypeCode>AVV</a:ReferenceTypeCode></a:AdditionalReferencedDocument>")
            .Replace("<a:TaxTotalAmount>2.50</a:TaxTotalAmount>", "<a:TaxTotalAmount>2.50</a:TaxTotalAmount><a:GrandTotalAmount>15.00</a:GrandTotalAmount>");
        var detailsOk = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(sellerDetails));
        var detailsBad = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(sellerDetails.Replace("<a:ReferenceTypeCode>AVV", "<a:ReferenceTypeCode>OTHER")));
        CheckFrench(!detailsOk.Issues.Any(i => i.Rule == "BR-FR-MV-03") && detailsBad.Issues.Any(i => i.Rule == "BR-FR-MV-03"), "French grouped lines include seller details and seller process");
        var groupCurrency = sellerDetails.Replace("<a:ApplicableHeaderTradeSettlement>", "<a:ApplicableHeaderTradeSettlement><a:InvoiceCurrencyCode>EUR</a:InvoiceCurrencyCode>")
            .Replace("<a:GrandTotalAmount>15.00", "<a:GrandTotalAmount currencyID=\"EUR\">15.00");
        var groupCurrencyOk = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(groupCurrency));
        var groupCurrencyBad = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(groupCurrency.Replace("currencyID=\"EUR\"", "currencyID=\"USD\"")));
        var groupCurrencyBadGross = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(groupCurrency.Replace("currencyID=\"EUR\">15.00", "currencyID=\"USD\">99.00")));
        CheckFrench(!groupCurrencyOk.Issues.Any(i => i.Rule == "BR-FR-MV-03") && groupCurrencyBad.Issues.Any(i => i.Rule == "BR-FR-MV-03"), "French grouped gross amounts use the invoice currency");
        CheckFrench(!groupCurrencyBadGross.Complete && groupCurrencyBadGross.Issues.Any(i => i.Rule == "BR-FR-MV-03") &&
              !groupCurrencyBadGross.Issues.Any(i => i.Rule == "BR-FR-MV-10" && i.Severity == "error"),
              "A foreign-currency group gross amount is not used for net and VAT arithmetic");
        var ciiForeignGroupNet = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(groupCurrency.Replace("<a:LineTotalAmount>12.50", "<a:LineTotalAmount currencyID=\"USD\">12.50")));
        var ciiDuplicateGross = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(groupCurrency.Replace("</a:GrandTotalAmount>", "</a:GrandTotalAmount><a:GrandTotalAmount>999.00</a:GrandTotalAmount>")));
        CheckFrench(!ciiForeignGroupNet.Complete && !ciiForeignGroupNet.Issues.Any(i => i.Rule is "BR-FR-MV-05" or "BR-FR-MV-10") &&
              !ciiDuplicateGross.Complete && !ciiDuplicateGross.Issues.Any(i => i.Rule == "BR-FR-MV-10"),
              "French CII group calculations reject foreign-currency net amounts and duplicate gross amounts");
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
        var ublQualified = ublMulti.Replace("</cbc:ID></cac:DocumentReference>", "</cbc:ID><cbc:DocumentTypeCode>130</cbc:DocumentTypeCode></cac:DocumentReference>");
        var ublMultiResult = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublQualified));
        var ublMultiBad = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublQualified.Replace("<cbc:LineExtensionAmount>10.00</cbc:LineExtensionAmount>", "<cbc:LineExtensionAmount>11.00</cbc:LineExtensionAmount>").Replace("<cbc:ID>2</cbc:ID><cbc:LineExtensionAmount>11.00", "<cbc:ID>2</cbc:ID><cbc:LineExtensionAmount>10.00")));
        CheckFrench(!ublMultiResult.Complete && !ublMultiResult.Issues.Any(i => i.Rule == "BR-FR-MV-05") && ublMultiBad.Issues.Any(i => i.Rule == "BR-FR-MV-05"), "French UBL groups compare child amounts and report unmapped gross field as incomplete");
        var ublBdConflict = ublQualified.Replace("<cbc:ProfileID>S8</cbc:ProfileID>", "<cbc:ProfileID>S8</cbc:ProfileID><cbc:InvoiceTypeCode>261</cbc:InvoiceTypeCode>");
        foreach (var framework in new[] { "S8", "B8", "M8", "S9", "B9", "M9" })
        {
            var bd14Result = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublBdConflict.Replace(">S8<", ">" + framework + "<")));
            CheckFrench(!bd14Result.Complete && bd14Result.Issues.Any(i => i.Rule == "BR-FR-BD-14" && i.Severity == "information") &&
                !bd14Result.Issues.Any(i => i.Rule == "BR-FR-BD-14" && i.Severity == "error"),
                "UBL grouped self-billed corrections preserve the BD-14 source conflict");
        }
        var ublWithGross = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublQualified), new Dictionary<string, string> { ["1"] = "10.00" });
        var ublWithBadGross = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublQualified), new Dictionary<string, string> { ["1"] = "10.02" });
        var ublWithUnknownGross = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublQualified), new Dictionary<string, string> { ["unknown"] = "10.00" });
        CheckFrench(ublWithGross.Complete && !ublWithGross.Issues.Any(i => i.Rule == "BR-FR-MV-10") &&
              ublWithBadGross.Issues.Any(i => i.Rule == "BR-FR-MV-10") && !ublWithUnknownGross.Complete, "French UBL group gross context is explicit and matched to line IDs");
        var ublForeignChild = ublQualified.Replace("<cbc:ProfileID>S8</cbc:ProfileID>", "<cbc:ProfileID>S8</cbc:ProfileID><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode>")
            .Replace("<cbc:ID>2</cbc:ID><cbc:LineExtensionAmount>10.00", "<cbc:ID>2</cbc:ID><cbc:LineExtensionAmount currencyID=\"USD\">99.00");
        var ublForeignChildResult = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublForeignChild), new Dictionary<string, string> { ["1"] = "10.00" });
        var ublForeignChildBadGross = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublForeignChild), new Dictionary<string, string> { ["1"] = "10.02" });
        var ublDuplicateProfile = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublQualified.Replace("<cbc:ProfileID>S8</cbc:ProfileID>", "<cbc:ProfileID>S1</cbc:ProfileID><cbc:ProfileID>S8</cbc:ProfileID>")));
        var ublOtherProfile = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublQualified.Replace("<cbc:ProfileID>S8</cbc:ProfileID>", "<cbc:ProfileID>S1</cbc:ProfileID>")));
        var ublUnknownProfile = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublQualified.Replace("<cbc:ProfileID>S8</cbc:ProfileID>", "<cbc:ProfileID>unknown</cbc:ProfileID>")));
        var ublAbsentProfile = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublQualified.Replace("<cbc:ProfileID>S8</cbc:ProfileID>", "")));
        CheckFrench(!ublForeignChildResult.Complete && !ublForeignChildResult.Issues.Any(i => i.Severity == "error" && (i.Rule is "BR-FR-MV-05" or "BR-FR-MV-10")) &&
              !ublForeignChildBadGross.Complete && ublForeignChildBadGross.Issues.Any(i => i.Rule == "BR-FR-MV-10" && i.Severity == "error") && !ublDuplicateProfile.Complete &&
              ublOtherProfile.Complete && !ublUnknownProfile.Complete && !ublAbsentProfile.Complete,
              "French UBL group checks reject foreign-currency net amounts and ambiguous billing frameworks");
        var ublGroupTaxes = ublQualified.Replace("<cbc:ProfileID>S8</cbc:ProfileID>", "<cbc:ProfileID>S8</cbc:ProfileID><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode>")
            .Replace("<cbc:TaxAmount>0.00</cbc:TaxAmount>", "<cbc:TaxAmount>2.50</cbc:TaxAmount>")
            .Replace("</Invoice>", """<cac:TaxTotal><cac:TaxSubtotal><cbc:TaxAmount currencyID="EUR">2.50</cbc:TaxAmount><cac:TaxCategory><cbc:TaxExemptionReason>#F1#</cbc:TaxExemptionReason><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal><cac:TaxSubtotal><cbc:TaxAmount currencyID="EUR">7.00</cbc:TaxAmount><cac:TaxCategory><cbc:TaxExemptionReason>#F1#</cbc:TaxExemptionReason><cac:TaxScheme><cbc:ID>OTH</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal></Invoice>""");
        var ublGroupTaxOk = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublGroupTaxes), new Dictionary<string, string> { ["1"] = "12.50" });
        var ublGroupTaxUnknown = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublGroupTaxes.Replace("<cbc:ID>OTH</cbc:ID>", "")), new Dictionary<string, string> { ["1"] = "12.52" });
        var ublGroupTaxWrongCurrency = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublGroupTaxes.Replace("currencyID=\"EUR\">2.50", "currencyID=\"USD\">2.50")), new Dictionary<string, string> { ["1"] = "12.52" });
        var ublGroupTaxMissingCurrency = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublGroupTaxes.Replace(" currencyID=\"EUR\">2.50", ">2.50")), new Dictionary<string, string> { ["1"] = "12.50" });
        CheckFrench(ublGroupTaxOk.Complete && !ublGroupTaxOk.Issues.Any(i => i.Rule == "BR-FR-MV-09") &&
              !ublGroupTaxUnknown.Complete && !ublGroupTaxUnknown.Issues.Any(i => i.Rule == "BR-FR-MV-09" && i.Severity == "error") && ublGroupTaxUnknown.Issues.Any(i => i.Rule == "BR-FR-MV-10" && i.Severity == "error") &&
              !ublGroupTaxWrongCurrency.Complete && !ublGroupTaxWrongCurrency.Issues.Any(i => i.Rule == "BR-FR-MV-09" && i.Severity == "error") && ublGroupTaxWrongCurrency.Issues.Any(i => i.Rule == "BR-FR-MV-10" && i.Severity == "error") &&
              !ublGroupTaxMissingCurrency.Complete && !ublGroupTaxMissingCurrency.Issues.Any(i => i.Rule == "BR-FR-MV-09" && i.Severity == "error"),
              "French UBL group VAT compares only classified invoice-currency VAT while retaining independent gross findings");
        var longGroupGross = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublQualified), new Dictionary<string, string> { ["1"] = "123456789012345678.00" });
        var preciseGroupGross = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(ublQualified), new Dictionary<string, string> { ["1"] = "10.001" });
        CheckFrench(longGroupGross.Issues.Any(i => i.Rule == "BR-FR-DEC-01") && preciseGroupGross.Issues.Any(i => i.Rule == "BR-FR-DEC-01"),
              "French externally supplied UBL group gross amounts obey the monetary length and precision rule");
        var nestedSeller = ublQualified.Replace("</Invoice>", """<cac:InvoiceLine><cbc:ID>3</cbc:ID><cbc:LineExtensionAmount>10.00</cbc:LineExtensionAmount><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>INV</cbc:ID><cbc:DocumentStatusCode>DETAIL</cbc:DocumentStatusCode></cac:InvoiceDocumentReference><cac:BillingReferenceLine><cbc:ID>2</cbc:ID></cac:BillingReferenceLine></cac:BillingReference><cac:DocumentReference><cbc:ID schemeID="AFL">F1</cbc:ID><cbc:DocumentTypeCode>130</cbc:DocumentTypeCode></cac:DocumentReference><cac:Item><cac:ManufacturerParty><cac:PartyLegalEntity><cbc:CompanyID>123456789</cbc:CompanyID></cac:PartyLegalEntity></cac:ManufacturerParty><cac:ClassifiedTaxCategory><cbc:TaxExemptionReason>#F1#</cbc:TaxExemptionReason></cac:ClassifiedTaxCategory></cac:Item></cac:InvoiceLine></Invoice>""");
        var nestedAtBoundary = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(nestedSeller), new Dictionary<string, string> { ["1"] = "10.02" });
        var nestedOutsideBoundary = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(nestedSeller), new Dictionary<string, string> { ["1"] = "10.03" });
        CheckFrench(!nestedAtBoundary.Complete && !nestedAtBoundary.Issues.Any(i => i.Rule == "BR-FR-MV-10" && i.Severity == "error") &&
              nestedOutsideBoundary.Issues.Any(i => i.Rule == "BR-FR-MV-10" && i.Severity == "error"),
              "French nested group gross tolerance retains ambiguity until the descendant-count interpretation is resolved");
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
        var multiViews = EInvoice.SDK.France.FrenchMultiSeller15Mapping.Split("B8", "380", buyerView,
            new Dictionary<string, EInvoice.SDK.France.FrenchReportingParty15> { ["seller"] = sellerView, ["buyer"] = buyerView }, groupedViews, detailViews, reportingTaxes);
        CheckFrench(multiViews.Count == 2 && multiViews[0].Seller.Id == "seller" && multiViews[1].Seller.Id == "buyer" && multiViews[1].Details[0].UnitPrice == -20m && multiViews[1].TaxBreakdowns.Count == 1 &&
              multiViews.All(v => v.UnitInvoicePrepaidAmount == v.GrossAmount && v.UnitInvoicePayableAmount == 0m),
              "French multi-seller reporting splits each invoice without reversing values and maps paid and payable totals");
        var singleGroupViews = EInvoice.SDK.France.FrenchMultiSeller15Mapping.Split("B8", "380", buyerView,
            new Dictionary<string, EInvoice.SDK.France.FrenchReportingParty15> { ["seller"] = sellerView }, [groupedViews[0]], [detailViews[0]], [reportingTaxes[0]]);
        CheckFrench(singleGroupViews.Count == 1 && singleGroupViews[0].InvoiceId == "INV-1", "French multi-seller reporting accepts the permitted single group");
        var crossSellerParentRejected = false;
        try { EInvoice.SDK.France.FrenchMultiSeller15Mapping.Split("B8", "380", buyerView, new Dictionary<string, EInvoice.SDK.France.FrenchReportingParty15> { ["seller"] = sellerView, ["buyer"] = buyerView }, groupedViews, [detailViews[0], detailViews[1] with { ParentId = "G1" }], reportingTaxes); }
        catch (InvalidDataException) { crossSellerParentRejected = true; }
        CheckFrench(crossSellerParentRejected, "French multi-seller reporting rejects parent links crossing seller groups");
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
            Seller = splitViews.Inverse.Seller with { Id = "987654321", IdScheme = "0002", VatId = "FR987" }, Buyer = splitViews.Inverse.Buyer with { Id = "123456789", IdScheme = "0002", VatId = "FR123", Country = "FR" },
            Details = [splitViews.Inverse.Details[0] with { PriceBaseQuantity = 1m, LineCharges = [], LineAllowances = [] }]
        };
        SmokeCases.France.FrenchVatExemptionMappingCases.Run(CheckFrench, fragmentView);
        SmokeCases.France.FrenchPackageEvidenceCases.Run(CheckFrench);
        SmokeCases.France.FrenchVatCategoryEvidenceCases.Run(CheckFrench);
        SmokeCases.France.FrenchInvoiceDateFormatCases.Run(CheckFrench);
        SmokeCases.France.FrenchInvoicePartialInputCases.Run(CheckFrench, emptyInvoicePackage);
        SmokeCases.France.FrenchMultiSellerGrossCases.Run(CheckFrench, emptyInvoicePackage);
        SmokeCases.France.FrenchReportingSignedZeroCases.Run(CheckFrench);
        SmokeCases.France.FrenchCdarRefusalListCases.Run(CheckFrench);
        var reportingFragment = EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView);
        var lineNotesFragment = EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView with
        {
            Details = [fragmentView.Details[0] with { Notes = [new("BLU", "Eco contribution"), new(null, "Additional line note")] }]
        });
        var lineNotes = lineNotesFragment.Descendants("Line").Single().Elements("Note").ToArray();
        CheckFrench(lineNotes.Length == 2 && (string?)lineNotes[0].Element("Code") == "BLU" &&
            (string?)lineNotes[0].Element("Comment") == "Eco contribution" &&
            lineNotes[1].Element("Code") is null && (string?)lineNotes[1].Element("Comment") == "Additional line note",
            "French reporting retains individual line notes and subject codes");
        var lineReferenceFragment = EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView with
        {
            Details = [fragmentView.Details[0] with { PreviousInvoiceId = "OLD-1", PreviousInvoiceDate = new DateOnly(2026, 11, 1) }]
        });
        CheckFrench((string?)lineReferenceFragment.Element("Line")?.Element("ReferencedDocument")?.Element("ID") == "OLD-1" &&
              (string?)lineReferenceFragment.Element("Line")?.Element("ReferencedDocument")?.Element("IssueDate") == "20261101",
              "French reporting retains detail-line prior invoice references and dates");
        var quantityPrecisionRejected = false;
        try { EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView with { Details = [fragmentView.Details[0] with { Quantity = 0.00001m }] }); }
        catch (InvalidDataException) { quantityPrecisionRejected = true; }
        var negativePriceRejected = false;
        try { EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView with { Details = [fragmentView.Details[0] with { UnitPrice = -1m }] }); }
        catch (InvalidDataException) { negativePriceRejected = true; }
        CheckFrench(quantityPrecisionRejected && negativePriceRejected, "French reporting enforces quantity precision and non-negative unit prices");
        var noPartyVatRejected = false;
        try { EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView with { Buyer = fragmentView.Buyer with { VatId = null } }); }
        catch (InvalidDataException) { noPartyVatRejected = true; }
        CheckFrench(noPartyVatRejected, "French reporting builder requires VAT identification for SIREN parties");
        var noExemptionRejected = false;
        try { EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView with { TaxBreakdowns = [fragmentView.TaxBreakdowns[0] with { CategoryCode = "E", ExemptionCode = null, ExemptionReason = "" }] }); }
        catch (InvalidDataException) { noExemptionRejected = true; }
        CheckFrench(noExemptionRejected, "French reporting builder rejects an exempt category without a reason and code");
        var badTaxBreakdownRejected = false;
        try { EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView with { TaxBreakdowns = [fragmentView.TaxBreakdowns[0] with { TaxableAmount = 19m }] }); }
        catch (InvalidDataException) { badTaxBreakdownRejected = true; }
        var badTaxAmountRejected = false;
        try { EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView with { TaxBreakdowns = [fragmentView.TaxBreakdowns[0] with { TaxAmount = 3m }] }); }
        catch (InvalidDataException) { badTaxAmountRejected = true; }
        var withinTaxTolerance = EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView with { TaxBreakdowns = [fragmentView.TaxBreakdowns[0] with { TaxableAmount = 19.99m, TaxAmount = 3.99m }] });
        CheckFrench(badTaxBreakdownRejected && badTaxAmountRejected && withinTaxTolerance is not null,
              "French reporting checks taxable and EUR tax totals against their breakdowns with a one-cent tolerance");
        var scaledRateFragment = EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView with { TaxBreakdowns = [fragmentView.TaxBreakdowns[0] with { Rate = 20.000000m }] });
        CheckFrench((string?)scaledRateFragment.Element("TaxSubTotal")?.Element("TaxCategory")?.Element("Percent") == "20",
              "French reporting normalizes VAT rate scale to the permitted field length");
        var lineChargeFragment = EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView with { Details = [fragmentView.Details[0] with { LineAllowances = [0.25m], LineCharges = [1.50m, 2m] }] });
        var reportingAdjustments = lineChargeFragment.Element("Line")?.Elements("AllowanceCharge").ToArray() ?? [];
        CheckFrench(reportingAdjustments.Select(e => ((string?)e.Attribute("ChargeIndicator"), decimal.Parse(e.Element("Amount")!.Value, System.Globalization.CultureInfo.InvariantCulture)))
            .SequenceEqual(new (string?, decimal)[] { ("false", 0.25m), ("true", 1.50m), ("true", 2m) }),
            "French reporting distinguishes line allowances and charges");
        var noGrossPriceFragment = EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView with { Details = [fragmentView.Details[0] with { GrossUnitPrice = null, Charges = [], Allowances = [] }] });
        CheckFrench((string?)noGrossPriceFragment.Element("Line")?.Element("Price")?.Element("AllowanceChargeBaseAmount") == fragmentView.Details[0].UnitPrice.ToString(System.Globalization.CultureInfo.InvariantCulture), "French reporting falls back to the net unit price when gross price is absent");
        var basedPriceFragment = EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView with { Details = [fragmentView.Details[0] with { UnitPrice = 200m, GrossUnitPrice = 250m, PriceBaseQuantity = 100m, PriceBaseUnit = fragmentView.Details[0].QuantityUnit, Charges = [], Allowances = [] }] });
        CheckFrench((string?)basedPriceFragment.Element("Line")?.Element("Price")?.Element("PriceAmount") == "2" && (string?)basedPriceFragment.Element("Line")?.Element("Price")?.Element("AllowanceChargeBaseAmount") == "2.5", "French reporting normalizes prices per base quantity without losing precision");
        var inconsistentPriceRejected = false;
        try { EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView with { Details = [fragmentView.Details[0] with { GrossUnitPrice = 30m }] }); }
        catch (InvalidDataException) { inconsistentPriceRejected = true; }
        CheckFrench(inconsistentPriceRejected && basedPriceFragment.Element("Line")?.Element("Price")?.Element("AllowanceChargeAmount") is null,
              "French reporting rejects inconsistent price adjustments and omits absent adjustments");
        var rebateFragment = EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView with { InvoiceType = "262", PreviousInvoiceId = null, PreviousInvoiceDate = null, ContractReference = "CONTRACT-1", BillingPeriodStart = new DateOnly(2026, 11, 1) });
        CheckFrench((string?)rebateFragment.Element("TypeCode") == "381" && (string?)rebateFragment.Element("ReferencedDocument")?.Element("ID") == "CONTRACT-1" && (string?)rebateFragment.Element("ReferencedDocument")?.Element("IssueDate") == "20261101", "French reporting maps global rebate credit notes to the contract and billing period");
        var rebateWithExistingReference = EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView with { InvoiceType = "262", PreviousInvoiceId = "OLD", PreviousInvoiceDate = new DateOnly(2026, 10, 1), ContractReference = "CONTRACT-1", BillingPeriodStart = new DateOnly(2026, 11, 1) });
        CheckFrench(rebateWithExistingReference.Elements("ReferencedDocument").Select(x => (string?)x.Element("ID")).SequenceEqual(new[] { "CONTRACT-1", "OLD" }),
              "French reporting retains existing prior references beside a global rebate contract reference");
        var periodFragment = EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView with { BillingPeriodStart = new DateOnly(2026, 11, 1), BillingPeriodEnd = new DateOnly(2026, 11, 30) });
        CheckFrench((string?)periodFragment.Element("InvoicePeriod")?.Element("StartDate") == "20261101" &&
              (string?)periodFragment.Element("InvoicePeriod")?.Element("EndDate") == "20261130",
              "French reporting preserves the invoice billing period");
        var linePeriodFragment = EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView with { Details = [fragmentView.Details[0] with { BillingPeriodStart = new DateOnly(2026, 11, 2), BillingPeriodEnd = new DateOnly(2026, 11, 29) }] });
        CheckFrench((string?)linePeriodFragment.Element("Line")?.Element("InvoicePeriod")?.Element("StartDate") == "20261102" &&
              (string?)linePeriodFragment.Element("Line")?.Element("InvoicePeriod")?.Element("EndDate") == "20261129",
              "French reporting preserves the line billing period");
        var lineDeliveryFragment = EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView with { Details = [fragmentView.Details[0] with { Delivery = new EInvoice.SDK.France.FrenchReportingDelivery15("Site", null, null, null, null, null, null, "97300", "FR") }] });
        var lineLocation = lineDeliveryFragment.Element("Line")?.Element("Delivery")?.Element("Location");
        CheckFrench((string?)lineLocation?.Element("LineOne") == "-" && (string?)lineLocation?.Element("CityName") == "-" &&
              (string?)lineLocation?.Element("CountryId") == "GF", "French reporting maps line delivery addresses and required placeholders");
        var lineWithLocationId = EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView with { Details = [fragmentView.Details[0] with { Delivery = new EInvoice.SDK.France.FrenchReportingDelivery15("Site", "1234567890123", "0088", null, "Street", null, "Paris", "75001", "FR") }] });
        CheckFrench((string?)lineWithLocationId.Element("Line")?.Element("Delivery")?.Element("Location")?.Element("LineOne") == "Street" &&
              !lineWithLocationId.Descendants("Location").Elements("ID").Any(), "French reporting excludes the line delivery global location identifier");
        var extraLineRejected = false;
        try
        {
            EInvoice.SDK.France.FrenchReporting15InvoiceFragment.Create(fragmentView with { Details = [fragmentView.Details[0] with { Delivery = new EInvoice.SDK.France.FrenchReportingDelivery15("Site", null, null, null, "Street", "Building B", "Paris", "75001", "FR") }] });
        }
        catch (InvalidDataException) { extraLineRejected = true; }
        CheckFrench(extraLineRejected, "French reporting does not silently discard a second line delivery street");
        CheckFrench((string?)reportingFragment.Element("ID") == "INV-2" && (string?)reportingFragment.Element("MonetaryTotal")?.Element("TaxAmount") == "4" &&
              (string?)reportingFragment.Element("Delivery")?.Element("Date") == "20261209" &&
              (string?)reportingFragment.Element("Delivery")?.Element("Location")?.Element("CountryId") == "FR" &&
              (string?)reportingFragment.Element("TaxSubTotal")?.Element("TaxCategory")?.Element("Percent") == "20",
              "French reporting invoice fragment maps selected inverse amounts and tax rate");
        var reportingEnvelope = new EInvoice.SDK.France.FrenchReporting15Envelope("REPORT-1", "IN", new DateTime(2026, 12, 9),
            "123456789", "0002", "Sender", "SE", "123456789", "Issuer", "SE",
            new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 8), new DateOnly(2026, 12, 10));
        var paymentReportDocument = EInvoice.SDK.France.FrenchPaymentReporting15DocumentBuilder.Create(reportingEnvelope,
            [new EInvoice.SDK.France.FrenchInvoicePayment15("INV-1", new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 5), [new(20.000000m, 12.345600m)])],
            [new EInvoice.SDK.France.FrenchTransactionPayment15(new DateOnly(2026, 12, 6), [new(5.5m, 4m)])]);
        var paymentReportRoot = System.Xml.Linq.XDocument.Parse(Encoding.UTF8.GetString(paymentReportDocument.Xml)).Root;
        CheckFrench(!paymentReportDocument.FullCoverageEstablished &&
              (string?)paymentReportRoot?.Element("PaymentsReport")?.Element("Invoice")?.Element("Payment")?.Element("SubTotals")?.Element("TaxPercent") == "20" &&
              (string?)paymentReportRoot?.Element("PaymentsReport")?.Element("Transactions")?.Element("Payment")?.Element("SubTotals")?.Element("Amount") == "4",
              "French payment reporting builds selected invoice and transaction payment fields");
        var reportSchemaBytes = Encoding.UTF8.GetBytes("""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="Report" type="xs:anyType"/></xs:schema>""");
        File.WriteAllBytes(Path.Combine(root, "report.xsd"), reportSchemaBytes);
        var reportManifest = new RuleAssetManifest("fixture", "https://example.org", "fixture", [new RuleAsset("report.xsd", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(reportSchemaBytes)))]);
        var unboundReportSchema = new EInvoice.SDK.France.FrenchExchangeSchemaValidator(root, reportManifest, "report.xsd", "Report", "");
        var reportDefinition = new EInvoice.SDK.France.FrenchSchemaPackageDefinition(reportManifest, "report.xsd", "Report", "", [], []);
        var reportDescriptorBytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(reportDefinition);
        var reportDescriptorHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(reportDescriptorBytes)).ToLowerInvariant();
        var identifiedReportSchema = EInvoice.SDK.France.FrenchExchangeSchemaValidator.Load(root, reportDescriptorBytes, reportDescriptorHash);
        var reportSchema = identifiedReportSchema;
        SmokeCases.France.FrenchOrdinaryReportingCases.Run(CheckFrench, reportingEnvelope, validator, reportSchema);
        SmokeCases.France.FrenchGroupedReportingCases.Run(CheckFrench, fragmentView, reportingEnvelope, validator, reportSchema);
        var boundedReportSchema = Bounded(reportDefinition);
        CheckFrench(identifiedReportSchema.DescriptorSha256 == reportDescriptorHash && unboundReportSchema.DescriptorSha256 is null,
              "French schema validation retains the authenticated descriptor identity");
        var unboundReportCheck = unboundReportSchema.CheckReporting(paymentReportDocument.Xml, new XmlInputLimits());
        CheckFrench(!unboundReportCheck.Complete && unboundReportCheck.Issues.Any(i => i.Stage == "schema-selection"),
              "A report schema without an authenticated descriptor cannot be selected");
        var duplicateSchemaDescriptor = Encoding.UTF8.GetBytes("""{"Entry":"a.xsd","Entry":"b.xsd"}""");
        var duplicateSchemaRejected = false;
        try { EInvoice.SDK.France.FrenchExchangeSchemaValidator.Load(root, duplicateSchemaDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(duplicateSchemaDescriptor))); }
        catch (InvalidDataException) { duplicateSchemaRejected = true; }
        CheckFrench(duplicateSchemaRejected, "French schema descriptors reject duplicate properties even with a matching digest");
        var schemaCheckedPayment = EInvoice.SDK.France.FrenchPaymentReporting15DocumentBuilder.Create(reportingEnvelope,
            [new EInvoice.SDK.France.FrenchInvoicePayment15("INV-1", new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 5), [new(20m, 12m)])], [], schema: reportSchema);
        var wrongPaymentSchemaRejected = false;
        try { EInvoice.SDK.France.FrenchPaymentReporting15DocumentBuilder.Create(reportingEnvelope,
            [new EInvoice.SDK.France.FrenchInvoicePayment15("INV-1", new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 5), [new(20m, 12m)])], [], schema: validator); }
        catch (InvalidDataException) { wrongPaymentSchemaRejected = true; }
        CheckFrench(schemaCheckedPayment.SelectedSchemaChecked && !schemaCheckedPayment.FullCoverageEstablished && wrongPaymentSchemaRejected,
              "French payment report output uses the explicitly selected schema without claiming full coverage");
        var checkedPaymentDigest = schemaCheckedPayment.OutputSha256;
        schemaCheckedPayment.Xml[0] ^= 1;
        CheckFrench(checkedPaymentDigest == schemaCheckedPayment.OutputSha256 &&
              checkedPaymentDigest != Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(schemaCheckedPayment.Xml)).ToLowerInvariant(),
              "French reporting retains the digest of the bytes checked before caller changes");
        var report = EInvoice.SDK.France.FrenchReporting15DocumentBuilder.Create(reportingEnvelope, [fragmentView]);
        var duplicateReportingIdentityRejected = false;
        try { EInvoice.SDK.France.FrenchReporting15DocumentBuilder.Create(reportingEnvelope, [fragmentView, fragmentView]); }
        catch (InvalidDataException) { duplicateReportingIdentityRejected = true; }
        var otherYearReport = EInvoice.SDK.France.FrenchReporting15DocumentBuilder.Create(reportingEnvelope, [fragmentView, fragmentView with { IssueDate = new DateOnly(2025, 12, 10) }]);
        CheckFrench(duplicateReportingIdentityRejected && otherYearReport.Xml.Length > 0,
              "French reporting distinguishes invoice identities by seller, mapped identifier and issue year");
        var schemaCheckedTransaction = EInvoice.SDK.France.FrenchReporting15DocumentBuilder.Create(reportingEnvelope, [fragmentView], new XmlInputLimits(), reportSchema);
        var identifiedTransaction = EInvoice.SDK.France.FrenchReporting15DocumentBuilder.Create(reportingEnvelope, [fragmentView], new XmlInputLimits(), identifiedReportSchema);
        CheckFrench(identifiedTransaction.SelectedSchemaChecked && identifiedTransaction.SchemaDescriptorSha256 == reportDescriptorHash,
              "French reporting retains the selected schema descriptor identity");
        var datedBuiltReport = EInvoice.SDK.France.FrenchReporting15DocumentBuilder.Create(reportingEnvelope, [fragmentView], new XmlInputLimits(), boundedReportSchema.WithAssessmentDate(new DateOnly(2026, 12, 31)));
        var undatedBuilderRejected = false;
        try { _ = EInvoice.SDK.France.FrenchReporting15DocumentBuilder.Create(reportingEnvelope, [fragmentView], new XmlInputLimits(), boundedReportSchema); }
        catch (InvalidDataException) { undatedBuilderRejected = true; }
        CheckFrench(datedBuiltReport.SelectedSchemaChecked && undatedBuilderRejected,
              "French reporting builder accepts only the dated selection for a bounded schema");
        var wrongTransactionSchemaRejected = false;
        try { EInvoice.SDK.France.FrenchReporting15DocumentBuilder.Create(reportingEnvelope, [fragmentView], new XmlInputLimits(), validator); }
        catch (InvalidDataException) { wrongTransactionSchemaRejected = true; }
        CheckFrench(schemaCheckedTransaction.SelectedSchemaChecked && !schemaCheckedTransaction.FullCoverageEstablished && wrongTransactionSchemaRejected,
              "French transaction reporting applies the selected schema without claiming full coverage");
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
        var conflictingBd14 = EInvoice.SDK.France.FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(groupedCorrection.Replace(">381<", ">261<")));
        CheckFrench(correctionMissing.Issues.Any(i => i.Rule == "BR-FR-MV-14") && !groupedCorrectionOk.Issues.Any(i => i.Rule == "BR-FR-MV-14") &&
            !selfBilledMissing.Complete && selfBilledMissing.Issues.Any(i => i.Rule == "BR-FR-BD-14" && i.Severity == "information"), "French grouped corrections check prior references and surface the BD-14 source conflict");
        CheckFrench(!conflictingBd14.Complete && conflictingBd14.Issues.Any(i => i.Rule == "BR-FR-BD-14" && i.Severity == "information") &&
            !conflictingBd14.Issues.Any(i => i.Rule == "BR-FR-BD-14" && i.Severity == "error"),
            "The conflicting workbook-only BD-14 framework is surfaced without an unsupported rejection");
        const string chorus = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cac:AccountingSupplierParty><cac:Party><cac:PartyIdentification><cbc:ID schemeID="0009">12345678900012</cbc:ID></cac:PartyIdentification></cac:Party></cac:AccountingSupplierParty><cac:AccountingCustomerParty><cac:Party><cbc:EndpointID>123456789_12345678900012_ROUTE</cbc:EndpointID><cac:PartyIdentification><cbc:ID schemeID="0009">12345678900012</cbc:ID></cac:PartyIdentification><cac:PartyIdentification><cbc:ID schemeID="0224">ROUTE</cbc:ID></cac:PartyIdentification><cac:PartyLegalEntity><cbc:CompanyID schemeID="0002">123456789</cbc:CompanyID></cac:PartyLegalEntity></cac:Party></cac:AccountingCustomerParty></Invoice>""";
        var chorusDirectory = new EInvoice.SDK.France.FrenchChorusDirectoryEvidence("12345678900012", false, false, false, new HashSet<string>(StringComparer.Ordinal) { "ROUTE" });
        var chorusOk = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorus), true, null, chorusDirectory);
        var emptyOrder = chorus.Replace("<cbc:InvoiceTypeCode>", "<cac:OrderReference/><cbc:InvoiceTypeCode>");
        var noOptionalOrder = EInvoice.SDK.France.FrenchInvoice15CardinalitySupplement.Check(Encoding.UTF8.GetBytes(chorus));
        var noVatDebitCode = EInvoice.SDK.France.FrenchVatDebitOption15Supplement.Check(Encoding.UTF8.GetBytes(chorus), true, true);
        var withVatDebitCode = EInvoice.SDK.France.FrenchVatDebitOption15Supplement.Check(Encoding.UTF8.GetBytes(chorus.Replace("<cbc:InvoiceTypeCode>", "<cac:InvoicePeriod><cbc:DescriptionCode>3</cbc:DescriptionCode></cac:InvoicePeriod><cbc:InvoiceTypeCode>")), true, true);
        var unknownVatOption = EInvoice.SDK.France.FrenchVatDebitOption15Supplement.Check(Encoding.UTF8.GetBytes(chorus), true, null);
        CheckFrench(noVatDebitCode.Issues.Any(i => i.Rule == "BR-FR-MAP-03" && i.Severity == "error") && withVatDebitCode.Complete && withVatDebitCode.Issues.Count == 0 && !unknownVatOption.Complete, "French service invoices check VAT-on-debits context and due-date code");
        var invalidOrder = EInvoice.SDK.France.FrenchInvoice15CardinalitySupplement.Check(Encoding.UTF8.GetBytes(emptyOrder));
        var invalidTaxRate = EInvoice.SDK.France.FrenchInvoice15CardinalitySupplement.Check(Encoding.UTF8.GetBytes(chorus.Replace("<cbc:InvoiceTypeCode>", "<cac:TaxExchangeRate/><cbc:InvoiceTypeCode>")));
        CheckFrench(noOptionalOrder.Complete && !noOptionalOrder.Issues.Any(i => i.Rule is "AFNOR-CARDINALITY-BT-13" or "AFNOR-CARDINALITY-BT-167") && invalidOrder.Issues.Any(i => i.Rule == "AFNOR-CARDINALITY-BT-13") && invalidTaxRate.Issues.Any(i => i.Rule == "AFNOR-CARDINALITY-BT-167"), "French field cardinality applies only when optional UBL groups are present");
        CheckFrench(new[] { "BT-106", "BT-109", "BT-112", "BT-115" }.All(field =>
              noOptionalOrder.Issues.Any(i => i.Rule == "AFNOR-CARDINALITY-" + field)),
              "French document totals are required even when their parent group is absent");
        var noRequiredLines = chorus.Replace("<cbc:InvoiceTypeCode>", "<cbc:CustomizationID>urn:cen.eu:en16931:2017</cbc:CustomizationID><cbc:InvoiceTypeCode>");
        var noBasicLines = noRequiredLines.Replace("urn:cen.eu:en16931:2017", "urn:factur-x.eu:1p0:basicwl");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15CardinalitySupplement.Check(Encoding.UTF8.GetBytes(noRequiredLines)).Issues.Any(i => i.Rule == "AFNOR-CARDINALITY-BG-25") &&
              !EInvoice.SDK.France.FrenchInvoice15CardinalitySupplement.Check(Encoding.UTF8.GetBytes(noBasicLines)).Issues.Any(i => i.Rule == "AFNOR-CARDINALITY-BG-25"),
              "French line-based profiles require invoice lines while BASIC-WL does not");
        var basicBefore = EInvoice.SDK.France.FrenchInvoice15ProfilePeriod.Check(Encoding.UTF8.GetBytes(noBasicLines), new DateOnly(2027, 8, 31));
        var basicBoundary = EInvoice.SDK.France.FrenchInvoice15ProfilePeriod.Check(Encoding.UTF8.GetBytes(noBasicLines), new DateOnly(2027, 9, 1));
        var basicAfter = EInvoice.SDK.France.FrenchInvoice15ProfilePeriod.Check(Encoding.UTF8.GetBytes(noBasicLines), new DateOnly(2027, 9, 2));
        CheckFrench(basicBefore.Complete && basicBefore.Issues.Count == 0 && !basicBoundary.Complete && basicAfter.Issues.Any(i => i.Rule == "AFNOR-BASICWL-PERIOD"),
              "French BASIC-WL transition uses the supplied processing date and leaves the boundary explicit");
        var payableInvoice = chorus.Replace("</Invoice>", "<cac:LegalMonetaryTotal><cbc:TaxInclusiveAmount>120.00</cbc:TaxInclusiveAmount><cbc:PrepaidAmount>10.00</cbc:PrepaidAmount><cbc:PayableRoundingAmount>0.01</cbc:PayableRoundingAmount><cbc:PayableAmount>110.01</cbc:PayableAmount></cac:LegalMonetaryTotal></Invoice>");
        var payableOk = EInvoice.SDK.France.FrenchInvoice15PayableSupplement.Check(Encoding.UTF8.GetBytes(payableInvoice));
        var payableBad = EInvoice.SDK.France.FrenchInvoice15PayableSupplement.Check(Encoding.UTF8.GetBytes(payableInvoice.Replace("110.01", "110.00")));
        CheckFrench(payableOk.Complete && payableOk.Issues.Count == 0 && payableBad.Issues.Any(i => i.Rule == "BR-CO-16"),
              "French payable total accounts for prepayments and rounding");
        var payableWrongCurrency = payableInvoice.Replace("<cac:LegalMonetaryTotal>", "<cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode><cac:LegalMonetaryTotal>")
            .Replace("<cbc:PayableAmount>", "<cbc:PayableAmount currencyID=\"USD\">");
        CheckFrench(!EInvoice.SDK.France.FrenchInvoice15PayableSupplement.Check(Encoding.UTF8.GetBytes(payableWrongCurrency)).Complete,
              "French payable calculation does not mix currencies");
        const string ciiPayable = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:SpecifiedTradeSettlementHeaderMonetarySummation><a:GrandTotalAmount>120.00</a:GrandTotalAmount><a:TotalPrepaidAmount>150.00</a:TotalPrepaidAmount><a:RoundingAmount>-0.01</a:RoundingAmount><a:DuePayableAmount>-30.01</a:DuePayableAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var ciiPayableOk = EInvoice.SDK.France.FrenchInvoice15PayableSupplement.Check(Encoding.UTF8.GetBytes(ciiPayable));
        var ciiPayableBad = EInvoice.SDK.France.FrenchInvoice15PayableSupplement.Check(Encoding.UTF8.GetBytes(ciiPayable.Replace("-30.01", "-30.00")));
        var ciiPayableAmbiguous = EInvoice.SDK.France.FrenchInvoice15PayableSupplement.Check(Encoding.UTF8.GetBytes(ciiPayable.Replace("</a:DuePayableAmount>", "</a:DuePayableAmount><a:DuePayableAmount>0</a:DuePayableAmount>")));
        CheckFrench(ciiPayableOk.Complete && ciiPayableOk.Issues.Count == 0 && ciiPayableBad.Issues.Any(i => i.Rule == "BR-CO-16") && !ciiPayableAmbiguous.Complete,
              "French CII payable amount supports overpayments and rejects ambiguous totals");
        var ciiPayableDuplicateTransaction = EInvoice.SDK.France.FrenchInvoice15PayableSupplement.Check(Encoding.UTF8.GetBytes(ciiPayable.Replace("</r:SupplyChainTradeTransaction>", "</r:SupplyChainTradeTransaction><r:SupplyChainTradeTransaction/>")));
        var ciiPayableDuplicateSettlement = EInvoice.SDK.France.FrenchInvoice15PayableSupplement.Check(Encoding.UTF8.GetBytes(ciiPayable.Replace("</a:ApplicableHeaderTradeSettlement>", "</a:ApplicableHeaderTradeSettlement><a:ApplicableHeaderTradeSettlement/>")));
        var ciiPayableDuplicateContext = EInvoice.SDK.France.FrenchInvoice15PayableSupplement.Check(Encoding.UTF8.GetBytes(ciiPayable.Replace("<r:SupplyChainTradeTransaction>", "<r:ExchangedDocumentContext/><r:ExchangedDocumentContext/><r:SupplyChainTradeTransaction>")));
        var ublPayableDuplicateCurrency = EInvoice.SDK.France.FrenchInvoice15PayableSupplement.Check(Encoding.UTF8.GetBytes(payableInvoice.Replace("<cac:LegalMonetaryTotal>", "<cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode><cbc:DocumentCurrencyCode>USD</cbc:DocumentCurrencyCode><cac:LegalMonetaryTotal>")));
        CheckFrench(!ciiPayableDuplicateTransaction.Complete && !ciiPayableDuplicateSettlement.Complete && !ciiPayableDuplicateContext.Complete && !ublPayableDuplicateCurrency.Complete,
              "French payable checks reject ambiguous transaction, settlement, context and currency wrappers");
        var fxPayable = ciiPayable.Replace("<r:SupplyChainTradeTransaction>", "<r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:SupplyChainTradeTransaction>")
            .Replace("<a:SpecifiedTradeSettlementHeaderMonetarySummation>", "<a:SpecifiedFinancialAdjustment><a:ActualAmount>7.00</a:ActualAmount></a:SpecifiedFinancialAdjustment><a:SpecifiedTradeSettlementHeaderMonetarySummation>").Replace("-30.01", "-23.01");
        var fxPayableOk = EInvoice.SDK.France.FrenchInvoice15PayableSupplement.Check(Encoding.UTF8.GetBytes(fxPayable));
        var fxPayableBad = EInvoice.SDK.France.FrenchInvoice15PayableSupplement.Check(Encoding.UTF8.GetBytes(fxPayable.Replace("-23.01", "-30.01")));
        var fxPayableUnknown = EInvoice.SDK.France.FrenchInvoice15PayableSupplement.Check(Encoding.UTF8.GetBytes(fxPayable.Replace("</a:ActualAmount>", "</a:ActualAmount><a:ActualAmount>7.00</a:ActualAmount>")));
        var fxUnknownProfile = EInvoice.SDK.France.FrenchInvoice15PayableSupplement.Check(Encoding.UTF8.GetBytes(fxPayable.Replace("urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended", "unknown-profile")));
        CheckFrench(fxPayableOk.Complete && fxPayableOk.Issues.Count == 0 && fxPayableBad.Issues.Any(i => i.Rule == "BR-FXEXT-CO-16") && !fxPayableUnknown.Complete && !fxUnknownProfile.Complete,
              "Factur-X extended payable amounts include unambiguous third-party financial adjustments");
        var paymentMissing = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(payableInvoice.Replace("<cac:LegalMonetaryTotal>", "<cac:PaymentMeans/><cac:LegalMonetaryTotal>")));
        var paymentTerms = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(payableInvoice.Replace("<cac:LegalMonetaryTotal>", "<cac:PaymentMeans><cbc:PaymentMeansCode>30</cbc:PaymentMeansCode><cac:PayeeFinancialAccount><cbc:ID>ACCOUNT-1</cbc:ID></cac:PayeeFinancialAccount></cac:PaymentMeans><cac:PaymentTerms><cbc:Note>Thirty days</cbc:Note></cac:PaymentTerms><cac:LegalMonetaryTotal>")));
        var paymentZero = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(payableInvoice.Replace("110.01", "0.00")));
        var paymentUnknownAmount = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(payableInvoice.Replace("<cac:LegalMonetaryTotal>", "<cac:PaymentMeans/><cac:LegalMonetaryTotal>").Replace("110.01", "invalid")));
        var paymentDuplicateTotals = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(payableInvoice.Replace("<cac:LegalMonetaryTotal>", "<cac:PaymentMeans/><cac:LegalMonetaryTotal/><cac:LegalMonetaryTotal>")));
        var ciiPositive = ciiPayable.Replace("-30.01", "30.01");
        var ciiNoTerms = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(ciiPositive));
        var ciiWithTerms = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(ciiPositive.Replace("<a:SpecifiedTradeSettlementHeaderMonetarySummation>", "<a:SpecifiedTradePaymentTerms><a:Description>Thirty days</a:Description></a:SpecifiedTradePaymentTerms><a:SpecifiedTradeSettlementHeaderMonetarySummation>")));
        CheckFrench(paymentMissing.Issues.Any(i => i.Rule == "BR-49") && paymentMissing.Issues.Any(i => i.Rule == "BR-CO-25") &&
              paymentTerms.Complete && paymentTerms.Issues.Count == 0 && paymentZero.Complete && paymentZero.Issues.Count == 0 &&
              !paymentUnknownAmount.Complete && paymentUnknownAmount.Issues.Any(i => i.Rule == "BR-49") && !paymentDuplicateTotals.Complete &&
              paymentDuplicateTotals.Issues.Any(i => i.Rule == "BR-49") && !paymentDuplicateTotals.Issues.Any(i => i.Rule == "BR-CO-25") &&
              ciiNoTerms.Issues.Any(i => i.Rule == "BR-CO-25") && ciiWithTerms.Complete && ciiWithTerms.Issues.Count == 0,
              "French payment checks require instruction codes and terms for positive payable amounts");
        var ublDuplicateDueDate = payableInvoice.Replace("<cac:LegalMonetaryTotal>", "<cbc:DueDate>2026-12-10</cbc:DueDate><cbc:DueDate>2026-12-11</cbc:DueDate><cac:PaymentTerms><cbc:Note>Thirty days</cbc:Note></cac:PaymentTerms><cac:PaymentMeans/><cac:LegalMonetaryTotal>");
        var ublInvalidTerms = payableInvoice.Replace("<cac:LegalMonetaryTotal>", "<cbc:DueDate>2026-12-10</cbc:DueDate><cac:PaymentTerms><cbc:Note><cbc:ID>nested</cbc:ID></cbc:Note></cac:PaymentTerms><cac:LegalMonetaryTotal>");
        var ciiDuplicateDueDate = ciiPositive.Replace("<a:SpecifiedTradeSettlementHeaderMonetarySummation>", "<a:SpecifiedTradePaymentTerms><a:Description>Thirty days</a:Description><a:DueDateDateTime><u:DateTimeString xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\">20261210</u:DateTimeString></a:DueDateDateTime><a:DueDateDateTime><u:DateTimeString xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\">20261211</u:DateTimeString></a:DueDateDateTime></a:SpecifiedTradePaymentTerms><a:SpecifiedTradeSettlementHeaderMonetarySummation>");
        var ciiEmptyDueDate = ciiPositive.Replace("<a:SpecifiedTradeSettlementHeaderMonetarySummation>", "<a:SpecifiedTradePaymentTerms><a:Description>Thirty days</a:Description><a:DueDateDateTime/></a:SpecifiedTradePaymentTerms><a:SpecifiedTradeSettlementHeaderMonetarySummation>");
        var duplicatedDueResult = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(ublDuplicateDueDate));
        var invalidTermsResult = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(ublInvalidTerms));
        var ciiDuplicateDueResult = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(ciiDuplicateDueDate));
        var ciiEmptyDueResult = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(ciiEmptyDueDate));
        CheckFrench(!duplicatedDueResult.Complete && duplicatedDueResult.Issues.Any(i => i.Rule == "BR-49") &&
              !duplicatedDueResult.Issues.Any(i => i.Rule == "BR-CO-25") && !invalidTermsResult.Complete &&
              !ciiDuplicateDueResult.Complete && !ciiEmptyDueResult.Complete,
              "French payment terms retain independent violations and leave duplicate or malformed dates incomplete");
        var paymentDueOnly = payableInvoice.Replace("<cac:LegalMonetaryTotal>", "<cac:PaymentMeans><cbc:PaymentMeansCode>48</cbc:PaymentMeansCode><cbc:PaymentDueDate>2026-12-10</cbc:PaymentDueDate></cac:PaymentMeans><cac:LegalMonetaryTotal>");
        var invoicePaymentDueOnly = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(paymentDueOnly));
        var invoiceMappedDue = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(paymentDueOnly.Replace("<cac:LegalMonetaryTotal>", "<cbc:DueDate>2026-12-11</cbc:DueDate><cac:LegalMonetaryTotal>")));
        var creditPaymentDue = paymentDueOnly.Replace("<Invoice ", "<CreditNote ").Replace("</Invoice>", "</CreditNote>").Replace("schema:xsd:Invoice-2", "schema:xsd:CreditNote-2");
        var creditMappedDue = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(creditPaymentDue));
        var creditWrongDue = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(creditPaymentDue.Replace("<cbc:PaymentDueDate>2026-12-10</cbc:PaymentDueDate>", "").Replace("<cac:LegalMonetaryTotal>", "<cbc:DueDate>2026-12-10</cbc:DueDate><cac:LegalMonetaryTotal>")));
        CheckFrench(invoicePaymentDueOnly.Issues.Any(i => i.Rule == "BR-CO-25") && invoiceMappedDue.Complete &&
              !invoiceMappedDue.Issues.Any(i => i.Rule == "BR-CO-25") && creditMappedDue.Complete &&
              !creditMappedDue.Issues.Any(i => i.Rule == "BR-CO-25") && creditWrongDue.Issues.Any(i => i.Rule == "BR-CO-25"),
              "French payment terms use the AFNOR BT-9 location for each UBL document syntax");
        var invoicePresenceWrong = EInvoice.SDK.France.FrenchInvoiceContext15.HasPaymentDueDate(Encoding.UTF8.GetBytes(paymentDueOnly));
        var creditPresenceRight = EInvoice.SDK.France.FrenchInvoiceContext15.HasPaymentDueDate(Encoding.UTF8.GetBytes(creditPaymentDue));
        var creditPresenceWrong = EInvoice.SDK.France.FrenchInvoiceContext15.HasPaymentDueDate(Encoding.UTF8.GetBytes(creditPaymentDue.Replace("<cbc:PaymentDueDate>2026-12-10</cbc:PaymentDueDate>", "").Replace("<cac:LegalMonetaryTotal>", "<cbc:DueDate>2026-12-10</cbc:DueDate><cac:LegalMonetaryTotal>")));
        var invoiceDueDuplicate = EInvoice.SDK.France.FrenchInvoiceContext15.HasPaymentDueDate(Encoding.UTF8.GetBytes(payableInvoice.Replace("<cac:LegalMonetaryTotal>", "<cbc:DueDate>2026-12-10</cbc:DueDate><cbc:DueDate>2026-12-10</cbc:DueDate><cac:LegalMonetaryTotal>")));
        var invoiceDueNested = EInvoice.SDK.France.FrenchInvoiceContext15.HasPaymentDueDate(Encoding.UTF8.GetBytes(payableInvoice.Replace("<cac:LegalMonetaryTotal>", "<cbc:DueDate><cbc:ID>2026-12-10</cbc:ID></cbc:DueDate><cac:LegalMonetaryTotal>")));
        CheckFrench(invoicePresenceWrong == false && creditPresenceRight == true && creditPresenceWrong == false && invoiceDueDuplicate is null && invoiceDueNested is null,
              "French due-date context binds the UBL syntax and rejects duplicate or mixed fields");
        var missingAccount = payableInvoice.Replace("<cac:LegalMonetaryTotal>", "<cac:PaymentMeans><cbc:PaymentMeansCode>30</cbc:PaymentMeansCode></cac:PaymentMeans><cac:LegalMonetaryTotal>");
        var emptyAccount = missingAccount.Replace("</cac:PaymentMeans>", "<cac:PayeeFinancialAccount/></cac:PaymentMeans>");
        var ciiAccount = ciiPayable.Replace("<a:SpecifiedTradeSettlementHeaderMonetarySummation>", "<a:SpecifiedTradeSettlementPaymentMeans><a:TypeCode>58</a:TypeCode><a:PayeePartyCreditorFinancialAccount><a:ProprietaryID>ACCOUNT-1</a:ProprietaryID></a:PayeePartyCreditorFinancialAccount></a:SpecifiedTradeSettlementPaymentMeans><a:SpecifiedTradeSettlementHeaderMonetarySummation>");
        var cardPayment = payableInvoice.Replace("<cac:LegalMonetaryTotal>", "<cac:PaymentMeans><cbc:PaymentMeansCode>48</cbc:PaymentMeansCode><cac:CardAccount><cbc:PrimaryAccountNumberID>12345678901</cbc:PrimaryAccountNumberID></cac:CardAccount></cac:PaymentMeans><cac:PaymentTerms><cbc:Note>Paid by card</cbc:Note></cac:PaymentTerms><cac:LegalMonetaryTotal>");
        var missingAccountResult = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(missingAccount));
        var emptyAccountResult = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(emptyAccount));
        var manyAccounts = string.Concat(Enumerable.Repeat("<cac:PayeeFinancialAccount/>", 1000)) + "<cac:PayeeFinancialAccount><cbc:ID>ACCOUNT-1</cbc:ID></cac:PayeeFinancialAccount>";
        var truncatedAccounts = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(missingAccount.Replace("</cac:PaymentMeans>", manyAccounts + "</cac:PaymentMeans>")));
        var ciiAccountResult = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(ciiAccount));
        var cardPaymentResult = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(cardPayment));
        CheckFrench(missingAccountResult.Issues.Any(i => i.Rule == "BR-61") && emptyAccountResult.Issues.Any(i => i.Rule == "BR-50") &&
              ciiAccountResult.Complete && !ciiAccountResult.Issues.Any(i => i.Rule is "BR-50" or "BR-61") && !truncatedAccounts.Complete && !truncatedAccounts.Issues.Any(i => i.Rule == "BR-61") && cardPaymentResult.Issues.Any(i => i.Rule == "BR-51" && i.Severity == "warning") &&
              !cardPaymentResult.Issues.Any(i => i.Message.Contains("12345678901", StringComparison.Ordinal)),
              "French payment checks cover transfer accounts and avoid exposing card numbers in diagnostics");
        var paddedTransfer = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(missingAccount.Replace(">30<", "> \t30\n<")));
        var paddedSepa = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(missingAccount.Replace(">30<", "> 58 <")));
        var paddedCii = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(ciiAccount.Replace(">58<", "> 58 <")));
        var invalidInnerWhitespace = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(missingAccount.Replace(">30<", ">3 0<")));
        CheckFrench(paddedTransfer.Issues.Any(i => i.Rule == "BR-61") && paddedSepa.Issues.Any(i => i.Rule == "BR-61") &&
              !paddedCii.Complete && !paddedCii.Issues.Any(i => i.Rule is "BR-50" or "BR-61") &&
              !invalidInnerWhitespace.Issues.Any(i => i.Rule is "BR-50" or "BR-61"),
              "French transfer checks normalize UBL whitespace and leave padded CII codes incomplete");
        var cardFour = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(cardPayment.Replace("12345678901", "****1234")));
        var cardSix = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(cardPayment.Replace("12345678901", "123456")));
        var cardShort = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(cardPayment.Replace("12345678901", "***123")));
        var cardNoSuffix = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(cardPayment.Replace("12345678901", "1234****")));
        var cardSeven = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(cardPayment.Replace("12345678901", "1234567")));
        var cardNetworkPrefix = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(cardPayment.Replace("12345678901", "1234").Replace("</cac:CardAccount>", "<cbc:NetworkID>4</cbc:NetworkID></cac:CardAccount>")));
        var cardMissing = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(cardPayment.Replace("<cbc:PrimaryAccountNumberID>12345678901</cbc:PrimaryAccountNumberID>", "<cbc:NetworkID>4</cbc:NetworkID>").Replace("110.01", "invalid")));
        var ciiCardMissing = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(ciiPayable.Replace("<a:SpecifiedTradeSettlementHeaderMonetarySummation>", "<a:SpecifiedTradeSettlementPaymentMeans><a:TypeCode>48</a:TypeCode><a:ApplicableTradeSettlementFinancialCard><a:CardholderName>Example</a:CardholderName></a:ApplicableTradeSettlementFinancialCard></a:SpecifiedTradeSettlementPaymentMeans><a:SpecifiedTradeSettlementHeaderMonetarySummation>")));
        var ciiCardFour = EInvoice.SDK.France.FrenchInvoice15PaymentSupplement.Check(Encoding.UTF8.GetBytes(ciiPayable.Replace("<a:SpecifiedTradeSettlementHeaderMonetarySummation>", "<a:SpecifiedTradeSettlementPaymentMeans><a:TypeCode>48</a:TypeCode><a:ApplicableTradeSettlementFinancialCard><a:ID>****1234</a:ID></a:ApplicableTradeSettlementFinancialCard></a:SpecifiedTradeSettlementPaymentMeans><a:SpecifiedTradeSettlementHeaderMonetarySummation>")));
        CheckFrench(cardFour.Complete && !cardFour.Issues.Any(i => i.Rule == "BR-51") && cardSix.Complete &&
              cardShort.Issues.Any(i => i.Rule == "BR-51" && i.Severity == "error") && !cardNoSuffix.Complete && !cardSeven.Complete && !cardNetworkPrefix.Complete &&
              !cardMissing.Complete && cardMissing.Issues.Any(i => i.Rule == "BR-51" && i.Severity == "error") &&
              ciiCardMissing.Issues.Any(i => i.Rule == "BR-51" && i.Severity == "error") && ciiCardFour.Complete && !ciiCardFour.Issues.Any(i => i.Rule == "BR-51"),
              "French card checks require visible last digits and retain missing-card findings with incomplete totals");
        const string advanceInvoice = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:InvoiceTypeCode>386</cbc:InvoiceTypeCode><cbc:IssueDate>2026-12-10</cbc:IssueDate><cbc:DueDate>2026-12-12</cbc:DueDate></Invoice>""";
        var advanceOk = EInvoice.SDK.France.FrenchInvoice15DepositPaymentSupplement.Check(Encoding.UTF8.GetBytes(advanceInvoice), true, new DateOnly(2026, 12, 12));
        var advanceWrong = EInvoice.SDK.France.FrenchInvoice15DepositPaymentSupplement.Check(Encoding.UTF8.GetBytes(advanceInvoice), true, new DateOnly(2026, 12, 13));
        var advanceUnknown = EInvoice.SDK.France.FrenchInvoice15DepositPaymentSupplement.Check(Encoding.UTF8.GetBytes(advanceInvoice), true, null);
        var advanceConflict = EInvoice.SDK.France.FrenchInvoice15DepositPaymentSupplement.Check(Encoding.UTF8.GetBytes(advanceInvoice), false, new DateOnly(2026, 12, 12));
        var advanceMissing = EInvoice.SDK.France.FrenchInvoice15DepositPaymentSupplement.Check(Encoding.UTF8.GetBytes(advanceInvoice.Replace("<cbc:DueDate>2026-12-12</cbc:DueDate>", "")), true, null);
        CheckFrench(advanceOk.Complete && advanceOk.Issues.Count == 0 && advanceWrong.Issues.Any(i => i.Rule == "BR-FR-CO-06" && i.Severity == "error") &&
              !advanceUnknown.Complete && !advanceConflict.Complete && advanceMissing.Issues.Any(i => i.Rule == "BR-FR-CO-06" && i.Severity == "error"),
              "French advance-payment checks bind the external date and preserve missing-date findings");
        var advanceWrongLocation = advanceInvoice.Replace("<cbc:DueDate>2026-12-12</cbc:DueDate>", "<cac:PaymentMeans><cbc:PaymentDueDate>2026-12-12</cbc:PaymentDueDate></cac:PaymentMeans>");
        var advanceWrongMapping = EInvoice.SDK.France.FrenchInvoice15DepositPaymentSupplement.Check(Encoding.UTF8.GetBytes(advanceWrongLocation), true, new DateOnly(2026, 12, 12));
        var advanceCreditXml = advanceWrongLocation.Replace("<Invoice ", "<CreditNote ").Replace("</Invoice>", "</CreditNote>").Replace("schema:xsd:Invoice-2", "schema:xsd:CreditNote-2").Replace("InvoiceTypeCode", "CreditNoteTypeCode");
        var advanceCreditMapping = EInvoice.SDK.France.FrenchInvoice15DepositPaymentSupplement.Check(Encoding.UTF8.GetBytes(advanceCreditXml), true, new DateOnly(2026, 12, 12));
        CheckFrench(advanceWrongMapping.Issues.Any(i => i.Rule == "BR-FR-CO-06" && i.Severity == "error") && advanceCreditMapping.Complete && advanceCreditMapping.Issues.Count == 0,
              "Advance-payment checks use the syntax-specific UBL due-date location");
        const string ciiAdvance = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100" xmlns:u="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100"><r:ExchangedDocument><a:TypeCode>503</a:TypeCode><a:IssueDateTime><u:DateTimeString format="102">20261210</u:DateTimeString></a:IssueDateTime></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:SpecifiedTradePaymentTerms><a:DueDateDateTime><u:DateTimeString format="102">20261212</u:DateTimeString></a:DueDateDateTime></a:SpecifiedTradePaymentTerms></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var ciiAdvanceOk = EInvoice.SDK.France.FrenchInvoice15DepositPaymentSupplement.Check(Encoding.UTF8.GetBytes(ciiAdvance), null, new DateOnly(2026, 12, 12));
        var ciiAdvanceBad = EInvoice.SDK.France.FrenchInvoice15DepositPaymentSupplement.Check(Encoding.UTF8.GetBytes(ciiAdvance), null, new DateOnly(2026, 12, 13));
        var ciiAdvanceAmbiguous = EInvoice.SDK.France.FrenchInvoice15DepositPaymentSupplement.Check(Encoding.UTF8.GetBytes(ciiAdvance.Replace("format=\"102\">20261212", "format=\"999\">20261212")), true, new DateOnly(2026, 12, 12));
        var ciiAdvanceDuplicate = EInvoice.SDK.France.FrenchInvoice15DepositPaymentSupplement.Check(Encoding.UTF8.GetBytes(ciiAdvance.Replace("</a:DueDateDateTime>", "</a:DueDateDateTime><a:DueDateDateTime/>")), true, new DateOnly(2026, 12, 12));
        CheckFrench(ciiAdvanceOk.Complete && ciiAdvanceOk.Issues.Count == 0 && ciiAdvanceBad.Issues.Any(i => i.Rule == "BR-FR-CO-06" && i.Severity == "error") && !ciiAdvanceAmbiguous.Complete && !ciiAdvanceDuplicate.Complete,
              "French CII advance dates use the supplied payment date and reject ambiguous date formats");
        const string extendedLineTotals = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:CustomizationID>urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr</cbc:CustomizationID><cbc:ID>INV-1</cbc:ID><cac:LegalMonetaryTotal><cbc:LineExtensionAmount>20.02</cbc:LineExtensionAmount></cac:LegalMonetaryTotal><cac:InvoiceLine><cbc:LineExtensionAmount>10.00</cbc:LineExtensionAmount></cac:InvoiceLine><cac:InvoiceLine><cbc:LineExtensionAmount>10.00</cbc:LineExtensionAmount></cac:InvoiceLine><cac:InvoiceLine><cbc:LineExtensionAmount>20.00</cbc:LineExtensionAmount><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>INV-1</cbc:ID><cbc:DocumentStatusCode>GROUP</cbc:DocumentStatusCode></cac:InvoiceDocumentReference></cac:BillingReference></cac:InvoiceLine></Invoice>""";
        var extendedTotalsWithNet = extendedLineTotals.Replace("</cac:LegalMonetaryTotal>", "<cbc:TaxExclusiveAmount>20.00</cbc:TaxExclusiveAmount></cac:LegalMonetaryTotal>");
        var extendedSumOk = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedTotalsWithNet));
        var extendedSumBad = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedTotalsWithNet.Replace("20.02", "20.04")));
        var extendedSumBeyondDetail = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedTotalsWithNet.Replace("20.02", "20.03")));
        CheckFrench(!extendedSumOk.Complete && !extendedSumOk.Issues.Any(i => i.Severity == "error") && extendedSumBad.Issues.Any(i => i.Rule == "BR-FREXT-CO-10"),
              "French extended totals exclude group lines and apply a bounded rounding tolerance");
        CheckFrench(extendedSumBeyondDetail.Issues.Any(i => i.Rule == "BR-FREXT-CO-10"),
              "French extended totals count only detail lines for the AFNOR tolerance");
        var extendedDiscount = extendedTotalsWithNet.Replace("<cac:LegalMonetaryTotal>", "<cac:AllowanceCharge><cbc:ChargeIndicator>false</cbc:ChargeIndicator><cbc:Amount>2.00</cbc:Amount></cac:AllowanceCharge><cac:LegalMonetaryTotal>")
            .Replace("<cbc:TaxExclusiveAmount>20.00", "<cbc:TaxExclusiveAmount>18.00");
        var extendedDiscountOk = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedDiscount));
        var extendedDiscountBad = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedDiscount.Replace("<cbc:TaxExclusiveAmount>18.00", "<cbc:TaxExclusiveAmount>18.05")));
        var extendedDiscountBeyondDetail = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedDiscount.Replace("<cbc:TaxExclusiveAmount>18.00", "<cbc:TaxExclusiveAmount>18.04")));
        CheckFrench(!extendedDiscountOk.Complete && !extendedDiscountOk.Issues.Any(i => i.Severity == "error") && extendedDiscountBad.Issues.Any(i => i.Rule == "BR-FREXT-CO-13"),
              "French extended invoice net total accounts for document allowances");
        CheckFrench(extendedDiscountBeyondDetail.Issues.Any(i => i.Rule == "BR-FREXT-CO-13"), "French extended net tolerance excludes GROUP lines");
        var extendedGross = extendedTotalsWithNet.Replace("<cac:LegalMonetaryTotal>", "<cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode><cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">4.00</cbc:TaxAmount></cac:TaxTotal><cac:LegalMonetaryTotal>")
            .Replace("</cac:LegalMonetaryTotal>", "<cbc:TaxInclusiveAmount>24.00</cbc:TaxInclusiveAmount></cac:LegalMonetaryTotal>");
        var extendedGrossOk = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedGross));
        var extendedGrossBad = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedGross.Replace("<cbc:TaxInclusiveAmount>24.00", "<cbc:TaxInclusiveAmount>24.04")));
        var extendedGrossBeyondDetail = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedGross.Replace("<cbc:TaxInclusiveAmount>24.00", "<cbc:TaxInclusiveAmount>24.03")));
        var extendedMissingLineTotal = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedGross.Replace("<cbc:LineExtensionAmount>20.02</cbc:LineExtensionAmount>", "").Replace("<cbc:TaxInclusiveAmount>24.00", "<cbc:TaxInclusiveAmount>24.03")));
        var extendedDuplicateMonetary = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedGross.Replace("<cac:LegalMonetaryTotal>", "<cac:LegalMonetaryTotal/><cac:LegalMonetaryTotal>").Replace("<cbc:TaxInclusiveAmount>24.00", "<cbc:TaxInclusiveAmount>24.03")));
        CheckFrench(extendedGrossOk.Complete && extendedGrossOk.Issues.Count == 0 && extendedGrossBad.Issues.Any(i => i.Rule == "BR-FREXT-CO-15"),
              "French extended gross total includes invoice-currency VAT within tolerance");
        CheckFrench(extendedGrossBeyondDetail.Issues.Any(i => i.Rule == "BR-FREXT-CO-15") && !extendedMissingLineTotal.Complete && extendedMissingLineTotal.Issues.Any(i => i.Rule == "BR-FREXT-CO-15"),
              "French extended gross tolerance excludes GROUP lines and survives an unrelated missing line total");
        CheckFrench(!extendedDuplicateMonetary.Complete && !extendedDuplicateMonetary.Issues.Any(i => i.Rule == "BR-FREXT-CO-15"),
              "French extended totals do not combine values from duplicate monetary groups");
        var extendedNoVat = extendedGross.Replace("<cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">4.00</cbc:TaxAmount></cac:TaxTotal>", "")
            .Replace("<cbc:TaxInclusiveAmount>24.00", "<cbc:TaxInclusiveAmount>20.00");
        var extendedNoVatOk = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedNoVat));
        var extendedNoVatBad = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedNoVat.Replace("<cbc:TaxInclusiveAmount>20.00", "<cbc:TaxInclusiveAmount>20.01")));
        var extendedNoVatUnknownCurrency = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedNoVat.Replace("<cac:LegalMonetaryTotal>", "<cac:TaxTotal><cbc:TaxAmount>4.00</cbc:TaxAmount></cac:TaxTotal><cac:LegalMonetaryTotal>")));
        var extendedMissingLineInputs = extendedNoVat.Replace("<cbc:LineExtensionAmount>10.00</cbc:LineExtensionAmount>", "");
        var extendedFallbackWithMissingLines = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedMissingLineInputs.Replace("<cbc:TaxInclusiveAmount>20.00", "<cbc:TaxInclusiveAmount>20.01")));
        var extendedVatWithMissingLines = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedGross.Replace("<cbc:LineExtensionAmount>10.00</cbc:LineExtensionAmount>", "").Replace("<cbc:TaxInclusiveAmount>24.00", "<cbc:TaxInclusiveAmount>24.04")));
        var duplicateSubtypeReference = extendedGross.Replace("<cbc:ID>INV-1</cbc:ID><cbc:DocumentStatusCode>GROUP", "<cbc:ID>INV-1</cbc:ID><cbc:ID>OTHER</cbc:ID><cbc:DocumentStatusCode>GROUP");
        var ambiguousSubtypeTotals = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(duplicateSubtypeReference.Replace("<cbc:LineExtensionAmount>20.02", "<cbc:LineExtensionAmount>20.50").Replace("<cbc:TaxInclusiveAmount>24.00", "<cbc:TaxInclusiveAmount>24.50")));
        CheckFrench(extendedNoVatOk.Complete && extendedNoVatOk.Issues.Count == 0 && extendedNoVatBad.Issues.Any(i => i.Rule == "BR-FREXT-CO-15") && !extendedNoVatUnknownCurrency.Complete,
              "French extended gross totals follow the exact no-VAT fallback without assuming an undeclared currency");
        CheckFrench(!extendedFallbackWithMissingLines.Complete && extendedFallbackWithMissingLines.Issues.Any(i => i.Rule == "BR-FREXT-CO-15") &&
              !extendedVatWithMissingLines.Complete && !extendedVatWithMissingLines.Issues.Any(i => i.Rule == "BR-FREXT-CO-15") &&
              !ambiguousSubtypeTotals.Complete && !ambiguousSubtypeTotals.Issues.Any(i => i.Rule is "BR-FREXT-CO-10" or "BR-FREXT-CO-15"),
              "French no-VAT gross equality remains independently assessable when line amounts are missing");
        const string groupTree = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>1</a:LineID><a:LineStatusReasonCode>GROUP</a:LineStatusReasonCode></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeSettlement><a:SpecifiedTradeSettlementLineMonetarySummation><a:LineTotalAmount>100.00</a:LineTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem><a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>2</a:LineID><a:ParentLineID>1</a:ParentLineID><a:LineStatusReasonCode>GROUP</a:LineStatusReasonCode></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeSettlement><a:SpecifiedTradeSettlementLineMonetarySummation><a:LineTotalAmount>100.00</a:LineTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem><a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>3</a:LineID><a:ParentLineID>2</a:ParentLineID><a:LineStatusReasonCode>DETAIL</a:LineStatusReasonCode></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeSettlement><a:SpecifiedTradeSettlementLineMonetarySummation><a:LineTotalAmount>100.00</a:LineTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem><a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>4</a:LineID><a:ParentLineID>1</a:ParentLineID><a:LineStatusReasonCode>INFORMATION</a:LineStatusReasonCode></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeSettlement><a:SpecifiedTradeSettlementLineMonetarySummation><a:LineTotalAmount>999.00</a:LineTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var groupTreeOk = EInvoice.SDK.France.FrenchExtendedGroupTotals15Supplement.Check(Encoding.UTF8.GetBytes(groupTree));
        var groupTreeMismatch = EInvoice.SDK.France.FrenchExtendedGroupTotals15Supplement.Check(Encoding.UTF8.GetBytes(groupTree.Replace("<a:LineID>3</a:LineID><a:ParentLineID>2</a:ParentLineID><a:LineStatusReasonCode>DETAIL", "<a:LineID>3</a:LineID><a:ParentLineID>1</a:ParentLineID><a:LineStatusReasonCode>DETAIL")));
        var groupTreeCycle = EInvoice.SDK.France.FrenchExtendedGroupTotals15Supplement.Check(Encoding.UTF8.GetBytes(groupTree.Replace("<a:LineID>1</a:LineID><a:LineStatusReasonCode>GROUP", "<a:LineID>1</a:LineID><a:ParentLineID>2</a:ParentLineID><a:LineStatusReasonCode>GROUP")));
        var groupTreeDuplicate = EInvoice.SDK.France.FrenchExtendedGroupTotals15Supplement.Check(Encoding.UTF8.GetBytes(groupTree.Replace("<a:LineID>3</a:LineID>", "<a:LineID>2</a:LineID>")));
        var groupTreeDuplicateContext = EInvoice.SDK.France.FrenchExtendedGroupTotals15Supplement.Check(Encoding.UTF8.GetBytes(groupTree.Replace("</r:ExchangedDocumentContext>", "</r:ExchangedDocumentContext><r:ExchangedDocumentContext/>")));
        var groupTreeDuplicateSettlement = EInvoice.SDK.France.FrenchExtendedGroupTotals15Supplement.Check(Encoding.UTF8.GetBytes(groupTree.Replace("</r:SupplyChainTradeTransaction>", "<a:ApplicableHeaderTradeSettlement><a:InvoiceCurrencyCode>EUR</a:InvoiceCurrencyCode></a:ApplicableHeaderTradeSettlement><a:ApplicableHeaderTradeSettlement/></r:SupplyChainTradeTransaction>")));
        var groupTreeMissingChild = EInvoice.SDK.France.FrenchExtendedGroupTotals15Supplement.Check(Encoding.UTF8.GetBytes(groupTree.Replace("<a:LineID>2</a:LineID><a:ParentLineID>1</a:ParentLineID><a:LineStatusReasonCode>GROUP</a:LineStatusReasonCode></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeSettlement><a:SpecifiedTradeSettlementLineMonetarySummation><a:LineTotalAmount>100.00</a:LineTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement>", "<a:LineID>2</a:LineID><a:ParentLineID>1</a:ParentLineID><a:LineStatusReasonCode>GROUP</a:LineStatusReasonCode></a:AssociatedDocumentLineDocument>")));
        var fxGroupMismatch = EInvoice.SDK.France.FrenchExtendedGroupTotals15Supplement.Check(Encoding.UTF8.GetBytes(groupTree.Replace("urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr", "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended").Replace("<a:LineID>3</a:LineID><a:ParentLineID>2</a:ParentLineID>", "<a:LineID>3</a:LineID><a:ParentLineID>1</a:ParentLineID>")));
        CheckFrench(groupTreeOk.Complete && groupTreeOk.Issues.Count == 0 && groupTreeMismatch.Issues.Any(i => i.Rule == "BR-FREXT-08") &&
              groupTreeMissingChild.Issues.Any(i => i.Rule == "BR-FREXT-08") && !groupTreeCycle.Complete && !groupTreeDuplicate.Complete && !groupTreeDuplicateContext.Complete && !groupTreeDuplicateSettlement.Complete && fxGroupMismatch.Issues.Any(i => i.Rule == "BR-FXEXT-08"),
              "French extended group totals reconcile each nested level and exclude information lines");
        var ublGroupTotals = ublQualified.Replace("<cbc:ProfileID>S8</cbc:ProfileID>", "<cbc:CustomizationID>urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr</cbc:CustomizationID><cbc:ProfileID>S8</cbc:ProfileID>");
        var ublGroupOk = EInvoice.SDK.France.FrenchExtendedGroupTotals15Supplement.Check(Encoding.UTF8.GetBytes(ublGroupTotals));
        var ublGroupBad = EInvoice.SDK.France.FrenchExtendedGroupTotals15Supplement.Check(Encoding.UTF8.GetBytes(ublGroupTotals.Replace("<cbc:ID>2</cbc:ID><cbc:LineExtensionAmount>10.00", "<cbc:ID>2</cbc:ID><cbc:LineExtensionAmount>9.99")));
        var ublCreditGroups = ublGroupTotals.Replace("<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\"", "<CreditNote xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2\"")
            .Replace("</Invoice>", "</CreditNote>").Replace("cac:InvoiceLine", "cac:CreditNoteLine");
        var ublCreditGroupOk = EInvoice.SDK.France.FrenchExtendedGroupTotals15Supplement.Check(Encoding.UTF8.GetBytes(ublCreditGroups));
        CheckFrench(ublGroupOk.Complete && ublGroupOk.Issues.Count == 0 && ublGroupBad.Issues.Any(i => i.Rule == "BR-FREXT-08") && ublCreditGroupOk.Complete && ublCreditGroupOk.Issues.Count == 0,
              "French UBL invoice and credit-note group sums use current-document line references");
        const string extendedAdjustments = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:CustomizationID>urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr</cbc:CustomizationID><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode><cac:AllowanceCharge><cbc:ChargeIndicator>false</cbc:ChargeIndicator><cbc:Amount>2.00</cbc:Amount></cac:AllowanceCharge><cac:AllowanceCharge><cbc:ChargeIndicator>true</cbc:ChargeIndicator><cbc:Amount>3.00</cbc:Amount></cac:AllowanceCharge><cac:LegalMonetaryTotal><cbc:AllowanceTotalAmount>2.01</cbc:AllowanceTotalAmount><cbc:ChargeTotalAmount>2.99</cbc:ChargeTotalAmount></cac:LegalMonetaryTotal></Invoice>""";
        var adjustmentBoundary = EInvoice.SDK.France.FrenchExtendedAdjustmentTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedAdjustments));
        var adjustmentBad = EInvoice.SDK.France.FrenchExtendedAdjustmentTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedAdjustments.Replace("2.01", "2.02").Replace("2.99", "2.98")));
        var adjustmentMixed = EInvoice.SDK.France.FrenchExtendedAdjustmentTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedAdjustments.Replace("2.01", "2.02").Replace("<cbc:ChargeTotalAmount>2.99</cbc:ChargeTotalAmount>", "")));
        var adjustmentCurrency = EInvoice.SDK.France.FrenchExtendedAdjustmentTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedAdjustments.Replace("<cbc:Amount>2.00", "<cbc:Amount currencyID=\"USD\">2.00")));
        var adjustmentMissingTotalPartial = EInvoice.SDK.France.FrenchExtendedAdjustmentTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedAdjustments
            .Replace("<cbc:ChargeTotalAmount>2.99</cbc:ChargeTotalAmount>", "")
            .Replace("</cac:LegalMonetaryTotal>", "</cac:LegalMonetaryTotal><cac:AllowanceCharge><cbc:ChargeIndicator>true</cbc:ChargeIndicator><cbc:Amount>invalid</cbc:Amount></cac:AllowanceCharge>")));
        var adjustmentMissingTotalUnknown = EInvoice.SDK.France.FrenchExtendedAdjustmentTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedAdjustments
            .Replace("<cbc:ChargeTotalAmount>2.99</cbc:ChargeTotalAmount>", "").Replace("<cbc:Amount>3.00</cbc:Amount>", "<cbc:Amount>invalid</cbc:Amount>")));
        CheckFrench(adjustmentBoundary.Complete && adjustmentBoundary.Issues.Count == 0 &&
              adjustmentBad.Issues.Any(i => i.Rule == "BR-FREXT-CO-11") && adjustmentBad.Issues.Any(i => i.Rule == "BR-FREXT-CO-12") &&
              adjustmentMixed.Issues.Any(i => i.Rule == "BR-FREXT-CO-11") && adjustmentMixed.Issues.Any(i => i.Rule == "BR-FREXT-CO-12") && !adjustmentCurrency.Complete,
              "French extended UBL adjustment totals check tolerance, currency and independent findings");
        CheckFrench(!adjustmentMissingTotalPartial.Complete && adjustmentMissingTotalPartial.Issues.Any(i => i.Rule == "BR-FREXT-CO-12") &&
              !adjustmentMissingTotalUnknown.Complete && !adjustmentMissingTotalUnknown.Issues.Any(i => i.Rule == "BR-FREXT-CO-12"),
              "An independently known charge preserves the missing-total finding when another charge is invalid");
        const string ciiAdjustments = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100" xmlns:u="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:InvoiceCurrencyCode>EUR</a:InvoiceCurrencyCode><a:SpecifiedTradeAllowanceCharge><a:ChargeIndicator><u:Indicator>1</u:Indicator></a:ChargeIndicator><a:ActualAmount>3.00</a:ActualAmount></a:SpecifiedTradeAllowanceCharge><a:SpecifiedLogisticsServiceCharge><a:AppliedAmount>2.00</a:AppliedAmount></a:SpecifiedLogisticsServiceCharge><a:SpecifiedTradeSettlementHeaderMonetarySummation><a:ChargeTotalAmount>5.02</a:ChargeTotalAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var logisticsBoundary = EInvoice.SDK.France.FrenchExtendedAdjustmentTotals15Supplement.Check(Encoding.UTF8.GetBytes(ciiAdjustments.Replace("5.02", "3.01")));
        var logisticsBad = EInvoice.SDK.France.FrenchExtendedAdjustmentTotals15Supplement.Check(Encoding.UTF8.GetBytes(ciiAdjustments.Replace("5.02", "3.02")));
        var duplicateAdjustment = EInvoice.SDK.France.FrenchExtendedAdjustmentTotals15Supplement.Check(Encoding.UTF8.GetBytes(ciiAdjustments.Replace("</a:ActualAmount>", "</a:ActualAmount><a:ActualAmount>3.00</a:ActualAmount>")));
        var duplicateAdjustmentIndicator = EInvoice.SDK.France.FrenchExtendedAdjustmentTotals15Supplement.Check(Encoding.UTF8.GetBytes(ciiAdjustments.Replace("</a:ChargeIndicator>", "</a:ChargeIndicator><a:ChargeIndicator/>")));
        CheckFrench(logisticsBoundary.Complete && logisticsBoundary.Issues.Count == 0 && logisticsBad.Issues.Any(i => i.Rule == "BR-FREXT-CO-12") && !duplicateAdjustment.Complete &&
              !duplicateAdjustmentIndicator.Complete && !duplicateAdjustmentIndicator.Issues.Any(i => i.Rule is "BR-FREXT-CO-11" or "BR-FREXT-CO-12"),
              "French extended CII charge totals follow the AFNOR BT-99 formula and reject ambiguous components");
        var logisticsOnly = ciiAdjustments.Replace("<a:SpecifiedTradeAllowanceCharge><a:ChargeIndicator><u:Indicator>1</u:Indicator></a:ChargeIndicator><a:ActualAmount>3.00</a:ActualAmount></a:SpecifiedTradeAllowanceCharge>", "")
            .Replace("<a:ChargeTotalAmount>5.02</a:ChargeTotalAmount>", "");
        var frLogisticsOnly = EInvoice.SDK.France.FrenchExtendedAdjustmentTotals15Supplement.Check(Encoding.UTF8.GetBytes(logisticsOnly));
        var fxLogisticsOnly = logisticsOnly.Replace("urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr", "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended");
        var fxLogisticsMissing = EInvoice.SDK.France.FrenchExtendedAdjustmentTotals15Supplement.Check(Encoding.UTF8.GetBytes(fxLogisticsOnly));
        var fxLogisticsDeclared = EInvoice.SDK.France.FrenchExtendedAdjustmentTotals15Supplement.Check(Encoding.UTF8.GetBytes(fxLogisticsOnly.Replace("</a:SpecifiedTradeSettlementHeaderMonetarySummation>", "<a:ChargeTotalAmount>2.00</a:ChargeTotalAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation>")));
        CheckFrench(frLogisticsOnly.Complete && frLogisticsOnly.Issues.Count == 0 && !fxLogisticsMissing.Complete && fxLogisticsDeclared.Complete && fxLogisticsDeclared.Issues.Count == 0,
              "French and Factur-X extended profiles distinguish logistics-only missing charge totals");
        var creditAdjustments = extendedAdjustments.Replace("<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\"", "<CreditNote xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2\"").Replace("</Invoice>", "</CreditNote>");
        var creditAdjustmentResult = EInvoice.SDK.France.FrenchExtendedAdjustmentTotals15Supplement.Check(Encoding.UTF8.GetBytes(creditAdjustments));
        var adjustmentDuplicateTotal = EInvoice.SDK.France.FrenchExtendedAdjustmentTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedAdjustments.Replace("</cbc:AllowanceTotalAmount>", "</cbc:AllowanceTotalAmount><cbc:AllowanceTotalAmount>2.01</cbc:AllowanceTotalAmount>")));
        var adjustmentFraction = EInvoice.SDK.France.FrenchExtendedAdjustmentTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedAdjustments.Replace("2.00</cbc:Amount>", "2.001</cbc:Amount>")));
        var adjustmentEmpty = EInvoice.SDK.France.FrenchExtendedAdjustmentTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedAdjustments.Replace("<cac:AllowanceCharge><cbc:ChargeIndicator>false</cbc:ChargeIndicator><cbc:Amount>2.00</cbc:Amount></cac:AllowanceCharge>", "").Replace("<cac:AllowanceCharge><cbc:ChargeIndicator>true</cbc:ChargeIndicator><cbc:Amount>3.00</cbc:Amount></cac:AllowanceCharge>", "").Replace("2.01", "0.00").Replace("2.99", "0.00")));
        CheckFrench(creditAdjustmentResult.Complete && creditAdjustmentResult.Issues.Count == 0 && !adjustmentDuplicateTotal.Complete && !adjustmentFraction.Complete && adjustmentEmpty.Complete && adjustmentEmpty.Issues.Count == 0,
              "French extended adjustment totals handle credit notes, zero totals and ambiguous amounts");
        const string standardTotals = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:CustomizationID>urn:cen.eu:en16931:2017</cbc:CustomizationID><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode><cac:AllowanceCharge><cbc:ChargeIndicator>false</cbc:ChargeIndicator><cbc:Amount>5.00</cbc:Amount></cac:AllowanceCharge><cac:AllowanceCharge><cbc:ChargeIndicator>true</cbc:ChargeIndicator><cbc:Amount>3.00</cbc:Amount></cac:AllowanceCharge><cac:TaxTotal><cbc:TaxAmount currencyID="EUR">29.60</cbc:TaxAmount><cac:TaxSubtotal><cbc:TaxAmount currencyID="EUR">29.60</cbc:TaxAmount><cac:TaxCategory><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal><cac:LegalMonetaryTotal><cbc:LineExtensionAmount>150.00</cbc:LineExtensionAmount><cbc:AllowanceTotalAmount>5.00</cbc:AllowanceTotalAmount><cbc:ChargeTotalAmount>3.00</cbc:ChargeTotalAmount><cbc:TaxExclusiveAmount>148.00</cbc:TaxExclusiveAmount><cbc:TaxInclusiveAmount>177.60</cbc:TaxInclusiveAmount></cac:LegalMonetaryTotal><cac:InvoiceLine><cbc:LineExtensionAmount>100.00</cbc:LineExtensionAmount></cac:InvoiceLine><cac:InvoiceLine><cbc:LineExtensionAmount>50.00</cbc:LineExtensionAmount></cac:InvoiceLine></Invoice>""";
        var standardOk = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(standardTotals));
        var standardErrors = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(standardTotals.Replace(">150.00<", ">149.00<").Replace("<cbc:AllowanceTotalAmount>5.00", "<cbc:AllowanceTotalAmount>6.00").Replace("<cbc:ChargeTotalAmount>3.00", "<cbc:ChargeTotalAmount>4.00").Replace(">177.60<", ">177.61<").Replace("currencyID=\"EUR\">29.60</cbc:TaxAmount><cac:TaxCategory>", "currencyID=\"EUR\">29.59</cbc:TaxAmount><cac:TaxCategory>")));
        var standardUnknownVat = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(standardTotals.Replace("<cbc:ID>VAT</cbc:ID>", "")));
        var standardMissingTotalPartial = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(standardTotals
            .Replace("<cbc:ChargeTotalAmount>3.00</cbc:ChargeTotalAmount>", "")
            .Replace("<cac:TaxTotal>", "<cac:AllowanceCharge><cbc:ChargeIndicator>true</cbc:ChargeIndicator><cbc:Amount>invalid</cbc:Amount></cac:AllowanceCharge><cac:TaxTotal>")));
        var standardMissingTotalUnknown = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(standardTotals
            .Replace("<cbc:ChargeTotalAmount>3.00</cbc:ChargeTotalAmount>", "").Replace("<cbc:Amount>3.00</cbc:Amount>", "<cbc:Amount>invalid</cbc:Amount>")));
        var standardDuplicateTaxCategory = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(standardTotals.Replace("<cac:TaxCategory>", "<cac:TaxCategory/><cac:TaxCategory>").Replace(">150.00<", ">151.00<")));
        var standardDuplicateMonetary = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(standardTotals.Replace("<cac:LegalMonetaryTotal>", "<cac:LegalMonetaryTotal/><cac:LegalMonetaryTotal>")
            .Replace("currencyID=\"EUR\">29.60</cbc:TaxAmount><cac:TaxCategory>", "currencyID=\"EUR\">29.59</cbc:TaxAmount><cac:TaxCategory>")));
        var standardPartial = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(standardTotals.Replace("<cbc:ID>VAT</cbc:ID>", "").Replace(">150.00<", ">151.00<")));
        var standardTwoCurrencies = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(standardTotals.Replace("<cac:LegalMonetaryTotal>", "<cac:TaxTotal><cbc:TaxAmount currencyID=\"USD\">30.00</cbc:TaxAmount></cac:TaxTotal><cac:LegalMonetaryTotal>")));
        var standardUnknownCurrency = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(standardTotals.Replace("<cac:LegalMonetaryTotal>", "<cac:TaxTotal><cbc:TaxAmount>30.00</cbc:TaxAmount></cac:TaxTotal><cac:LegalMonetaryTotal>")));
        const string nonVatTax = """<cac:TaxTotal><cbc:TaxAmount currencyID="EUR">5.00</cbc:TaxAmount><cac:TaxSubtotal><cbc:TaxAmount currencyID="EUR">5.00</cbc:TaxAmount><cac:TaxCategory><cac:TaxScheme><cbc:ID>OTH</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal>""";
        const string nonVatZeroSubtotal = """<cac:TaxSubtotal><cbc:TaxAmount currencyID="EUR">0.00</cbc:TaxAmount><cac:TaxCategory><cac:TaxScheme><cbc:ID>OTH</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal>""";
        var separateOtherTax = standardTotals.Replace("<cac:LegalMonetaryTotal>", nonVatTax + "<cac:LegalMonetaryTotal>");
        var mixedZeroTax = standardTotals.Replace("</cac:TaxSubtotal></cac:TaxTotal>", "</cac:TaxSubtotal>" + nonVatZeroSubtotal + "</cac:TaxTotal>");
        var mixedPositiveTax = mixedZeroTax.Replace("currencyID=\"EUR\">0.00</cbc:TaxAmount>", "currencyID=\"EUR\">5.00</cbc:TaxAmount>")
            .Replace("<cbc:TaxInclusiveAmount>177.60", "<cbc:TaxInclusiveAmount>177.61");
        var separateOtherResult = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(separateOtherTax));
        var mixedZeroResult = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(mixedZeroTax));
        var mixedPositiveResult = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(mixedPositiveTax));
        var duplicateVatTotal = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(standardTotals.Replace("<cac:LegalMonetaryTotal>", "<cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">29.60</cbc:TaxAmount></cac:TaxTotal><cac:LegalMonetaryTotal>")));
        var extendedOtherTax = separateOtherTax.Replace("urn:cen.eu:en16931:2017</cbc:CustomizationID>", "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr</cbc:CustomizationID>");
        var extendedOtherResultLater = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(extendedOtherTax));
        var extendedMixedPositive = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(mixedPositiveTax.Replace("urn:cen.eu:en16931:2017</cbc:CustomizationID>", "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr</cbc:CustomizationID>")));
        CheckFrench(separateOtherResult.Complete && separateOtherResult.Issues.Count == 0 && mixedZeroResult.Complete && mixedZeroResult.Issues.Count == 0 &&
              !mixedPositiveResult.Complete && !mixedPositiveResult.Issues.Any(i => i.Rule == "BR-CO-14" || i.Rule == "BR-CO-15") && !duplicateVatTotal.Complete &&
              extendedOtherResultLater.Complete && extendedOtherResultLater.Issues.Count == 0 && !extendedMixedPositive.Complete && !extendedMixedPositive.Issues.Any(i => i.Rule == "BR-FREXT-CO-15"),
              "French UBL totals distinguish separate non-VAT totals, zero mixed tax, and ambiguous positive mixed tax");
        var creditTotals = standardTotals.Replace("<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\"", "<CreditNote xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2\"")
            .Replace("</Invoice>", "</CreditNote>").Replace("cac:InvoiceLine", "cac:CreditNoteLine")
            .Replace(">100.00<", ">-100.00<").Replace(">50.00<", ">-50.00<").Replace(">150.00<", ">-150.00<")
            .Replace(">5.00<", ">-5.00<").Replace(">3.00<", ">-3.00<").Replace(">148.00<", ">-148.00<")
            .Replace(">29.60<", ">-29.60<").Replace(">177.60<", ">-177.60<");
        var creditTotalsResult = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(creditTotals));
        var extendedVatBad = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(standardTotals.Replace("urn:cen.eu:en16931:2017</cbc:CustomizationID>", "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr</cbc:CustomizationID>").Replace("currencyID=\"EUR\">29.60</cbc:TaxAmount><cac:TaxCategory>", "currencyID=\"EUR\">29.59</cbc:TaxAmount><cac:TaxCategory>")));
        CheckFrench(standardOk.Complete && standardOk.Issues.Count == 0 && new[] { "BR-CO-10", "BR-CO-11", "BR-CO-12", "BR-CO-13", "BR-CO-14", "BR-CO-15" }.All(rule => standardErrors.Issues.Any(i => i.Rule == rule)) &&
              !standardUnknownVat.Complete && !standardPartial.Complete && standardPartial.Issues.Any(i => i.Rule == "BR-CO-10") && extendedVatBad.Issues.Any(i => i.Rule == "BR-CO-14"),
              "French standard totals and extended VAT totals reconcile their independently mapped components");
        CheckFrench(!standardDuplicateTaxCategory.Complete && standardDuplicateTaxCategory.Issues.Any(i => i.Rule == "BR-CO-10") &&
              !standardDuplicateTaxCategory.Issues.Any(i => i.Rule is "BR-CO-14" or "BR-CO-15"),
              "French UBL tax selection rejects duplicate category wrappers without losing independent totals errors");
        CheckFrench(!standardMissingTotalPartial.Complete && standardMissingTotalPartial.Issues.Any(i => i.Rule == "BR-CO-12") &&
              !standardMissingTotalUnknown.Complete && !standardMissingTotalUnknown.Issues.Any(i => i.Rule == "BR-CO-12"),
              "Standard missing charge totals distinguish known charges from invalid components");
        CheckFrench(!standardDuplicateMonetary.Complete && standardDuplicateMonetary.Issues.Any(i => i.Rule == "BR-CO-14") &&
              !standardDuplicateMonetary.Issues.Any(i => i.Rule is "BR-CO-10" or "BR-CO-11" or "BR-CO-12" or "BR-CO-13" or "BR-CO-15"),
              "French UBL VAT reconciliation remains independent of duplicate monetary total groups");
        CheckFrench(standardTwoCurrencies.Complete && standardTwoCurrencies.Issues.Count == 0 && !standardUnknownCurrency.Complete && creditTotalsResult.Complete && creditTotalsResult.Issues.Count == 0,
              "French totals select invoice-currency VAT and preserve signed credit-note arithmetic");
        const string ciiStandardTotals = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100" xmlns:u="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>urn:cen.eu:en16931:2017</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeSettlement><a:SpecifiedTradeSettlementLineMonetarySummation><a:LineTotalAmount>100.00</a:LineTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem><a:ApplicableHeaderTradeSettlement><a:InvoiceCurrencyCode>EUR</a:InvoiceCurrencyCode><a:SpecifiedLogisticsServiceCharge><a:AppliedAmount>2.00</a:AppliedAmount></a:SpecifiedLogisticsServiceCharge><a:ApplicableTradeTax><a:TypeCode>VAT</a:TypeCode><a:CalculatedAmount>20.40</a:CalculatedAmount></a:ApplicableTradeTax><a:SpecifiedTradeSettlementHeaderMonetarySummation><a:LineTotalAmount>100.00</a:LineTotalAmount><a:ChargeTotalAmount>2.00</a:ChargeTotalAmount><a:TaxBasisTotalAmount>102.00</a:TaxBasisTotalAmount><a:TaxTotalAmount currencyID="EUR">20.40</a:TaxTotalAmount><a:GrandTotalAmount>122.40</a:GrandTotalAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var ciiTotalsOk = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(ciiStandardTotals));
        var ciiTotalsBad = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(ciiStandardTotals.Replace("<a:ChargeTotalAmount>2.00", "<a:ChargeTotalAmount>2.01")));
        var ciiAmbiguousTax = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(ciiStandardTotals.Replace("currencyID=\"EUR\"", "currencyID=\"USD\"")));
        var ciiOtherTax = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(ciiStandardTotals.Replace("<a:SpecifiedTradeSettlementHeaderMonetarySummation>", "<a:ApplicableTradeTax><a:TypeCode>OTH</a:TypeCode><a:CalculatedAmount>50.00</a:CalculatedAmount></a:ApplicableTradeTax><a:SpecifiedTradeSettlementHeaderMonetarySummation>")));
        var ciiUnknownTax = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(ciiStandardTotals.Replace("<a:TypeCode>VAT</a:TypeCode>", "")));
        var ciiDuplicateLineSettlement = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(ciiStandardTotals.Replace("</a:IncludedSupplyChainTradeLineItem>", "<a:SpecifiedLineTradeSettlement/></a:IncludedSupplyChainTradeLineItem>").Replace("<a:GrandTotalAmount>122.40", "<a:GrandTotalAmount>122.41")));
        var ciiDuplicateIndicator = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(ciiStandardTotals.Replace("<a:ApplicableTradeTax>", "<a:SpecifiedTradeAllowanceCharge><a:ChargeIndicator><u:Indicator>false</u:Indicator></a:ChargeIndicator><a:ChargeIndicator/><a:ActualAmount>1.00</a:ActualAmount></a:SpecifiedTradeAllowanceCharge><a:ApplicableTradeTax>")));
        var ciiDuplicateProfileWrapper = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(ciiStandardTotals.Replace("</a:GuidelineSpecifiedDocumentContextParameter>", "</a:GuidelineSpecifiedDocumentContextParameter><a:GuidelineSpecifiedDocumentContextParameter/>")));
        var basicWithoutDetails = ciiStandardTotals.Replace("urn:cen.eu:en16931:2017</a:ID>", "urn:factur-x.eu:1p0:basicwl</a:ID>")
            .Replace("<a:SpecifiedLogisticsServiceCharge><a:AppliedAmount>2.00</a:AppliedAmount></a:SpecifiedLogisticsServiceCharge>", "");
        var basicTotals = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(basicWithoutDetails));
        CheckFrench(ciiTotalsOk.Complete && ciiTotalsOk.Issues.Count == 0 && ciiTotalsBad.Issues.Any(i => i.Rule == "BR-CO-12") && !ciiAmbiguousTax.Complete && ciiOtherTax.Complete && !ciiUnknownTax.Complete,
              "French CII totals include logistics charges and distinguish invoice-currency VAT");
        CheckFrench(!ciiDuplicateLineSettlement.Complete && !ciiDuplicateLineSettlement.Issues.Any(i => i.Rule == "BR-CO-10") && ciiDuplicateLineSettlement.Issues.Any(i => i.Rule == "BR-CO-15") &&
              !ciiDuplicateIndicator.Complete && !ciiDuplicateIndicator.Issues.Any(i => i.Rule == "BR-CO-11") && !ciiDuplicateProfileWrapper.Complete,
              "French CII total checks treat duplicate settlement and indicator wrappers as ambiguous");
        CheckFrench(basicTotals.Complete && !basicTotals.Issues.Any(i => i.Rule is "BR-CO-10" or "BR-CO-11" or "BR-CO-12" or "BR-CO-13"),
              "BASIC-WL totals do not require reconciliation against omitted line or adjustment details");
        var fxExtendedTotals = ciiStandardTotals.Replace("urn:cen.eu:en16931:2017</a:ID>", "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended</a:ID>")
            .Replace("<a:TaxBasisTotalAmount>102.00", "<a:TaxBasisTotalAmount>100.00").Replace("<a:GrandTotalAmount>122.40", "<a:GrandTotalAmount>120.40");
        var fxLineOk = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(fxExtendedTotals));
        var fxLineBad = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(fxExtendedTotals.Replace("<a:LineTotalAmount>100.00</a:LineTotalAmount><a:ChargeTotalAmount>", "<a:LineTotalAmount>100.03</a:LineTotalAmount><a:ChargeTotalAmount>")));
        var fxGrossBoundary = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(fxExtendedTotals.Replace("<a:GrandTotalAmount>120.40", "<a:GrandTotalAmount>120.42")));
        var fxGrossBad = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(fxExtendedTotals.Replace("<a:GrandTotalAmount>120.40", "<a:GrandTotalAmount>120.43")));
        var frGrossLogistics = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(fxExtendedTotals.Replace("urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended", "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr").Replace("<a:GrandTotalAmount>120.40", "<a:GrandTotalAmount>120.42")));
        var fxNoVat = fxExtendedTotals.Replace("<a:TaxTotalAmount currencyID=\"EUR\">20.40</a:TaxTotalAmount>", "").Replace("<a:GrandTotalAmount>120.40", "<a:GrandTotalAmount>100.00");
        var fxNoVatOk = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(fxNoVat));
        var fxNoVatBad = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(fxNoVat.Replace("<a:GrandTotalAmount>100.00", "<a:GrandTotalAmount>100.01")));
        var fxAmbiguousLine = fxNoVat.Replace("</a:IncludedSupplyChainTradeLineItem>", "<a:SpecifiedLineTradeSettlement/></a:IncludedSupplyChainTradeLineItem>");
        var fxNoVatBadWithAmbiguousLine = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(fxAmbiguousLine.Replace("<a:GrandTotalAmount>100.00", "<a:GrandTotalAmount>100.01")));
        var fxVatBadWithAmbiguousLine = EInvoice.SDK.France.FrenchExtendedLineTotals15Supplement.Check(Encoding.UTF8.GetBytes(fxExtendedTotals.Replace("</a:IncludedSupplyChainTradeLineItem>", "<a:SpecifiedLineTradeSettlement/></a:IncludedSupplyChainTradeLineItem>").Replace("<a:GrandTotalAmount>120.40", "<a:GrandTotalAmount>120.43")));
        var fxAdjustment = ciiAdjustments.Replace("urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr", "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended");
        var fxAdjustmentBad = EInvoice.SDK.France.FrenchExtendedAdjustmentTotals15Supplement.Check(Encoding.UTF8.GetBytes(fxAdjustment.Replace("5.02", "5.03")));
        var fxVatOk = EInvoice.SDK.France.FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(fxExtendedTotals));
        CheckFrench(fxLineOk.Complete && fxLineOk.Issues.Count == 0 && fxLineBad.Issues.Any(i => i.Rule == "BR-FXEXT-CO-10") && fxAdjustmentBad.Issues.Any(i => i.Rule == "BR-FXEXT-CO-12") && fxVatOk.Complete && fxVatOk.Issues.Count == 0,
              "Factur-X extended totals use their profile-specific rules and invoice-currency VAT");
        CheckFrench(fxGrossBoundary.Complete && !fxGrossBoundary.Issues.Any(i => i.Rule == "BR-FXEXT-CO-15") && fxGrossBad.Issues.Any(i => i.Rule == "BR-FXEXT-CO-15") && frGrossLogistics.Issues.Any(i => i.Rule == "BR-FREXT-CO-15"),
              "French and Factur-X extended gross tolerance count logistics according to the applicable AFNOR rule");
        CheckFrench(fxNoVatOk.Complete && fxNoVatOk.Issues.Count == 0 && fxNoVatBad.Issues.Any(i => i.Rule == "BR-FXEXT-CO-15") &&
              !fxNoVatBadWithAmbiguousLine.Complete && fxNoVatBadWithAmbiguousLine.Issues.Any(i => i.Rule == "BR-FXEXT-CO-15") &&
              !fxVatBadWithAmbiguousLine.Complete && !fxVatBadWithAmbiguousLine.Issues.Any(i => i.Rule == "BR-FXEXT-CO-15"),
              "Factur-X extended no-VAT fallback requires exact gross and net equality");
        var noVatAmounts = chorus.Replace("</Invoice>", "<cac:TaxTotal><cac:TaxSubtotal><cac:TaxCategory><cbc:ID>S</cbc:ID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal></Invoice>");
        var missingVatAmounts = EInvoice.SDK.France.FrenchInvoice15CardinalitySupplement.Check(Encoding.UTF8.GetBytes(noVatAmounts));
        CheckFrench(noOptionalOrder.Issues.Any(i => i.Rule == "AFNOR-CARDINALITY-BG-23") &&
              missingVatAmounts.Issues.Any(i => i.Rule == "AFNOR-CARDINALITY-BT-116") &&
              missingVatAmounts.Issues.Any(i => i.Rule == "AFNOR-CARDINALITY-BT-117"),
              "French VAT breakdown and its taxable and tax amounts are required");
        var otherTaxOnly = EInvoice.SDK.France.FrenchInvoice15CardinalitySupplement.Check(Encoding.UTF8.GetBytes(noVatAmounts.Replace(">VAT<", ">OTH<")));
        var unknownTaxLater = EInvoice.SDK.France.FrenchInvoice15CardinalitySupplement.Check(Encoding.UTF8.GetBytes(noVatAmounts.Replace("<cbc:ID>VAT</cbc:ID>", "")));
        CheckFrench(otherTaxOnly.Issues.Any(i => i.Rule == "AFNOR-CARDINALITY-BG-23") &&
              !unknownTaxLater.Complete && !unknownTaxLater.Issues.Any(i => i.Rule == "AFNOR-CARDINALITY-BG-23") &&
              unknownTaxLater.Issues.Any(i => i.Rule == "AFNOR-CARDINALITY-BT-116") == false,
              "French VAT breakdown requires VAT while an unidentified tax stays inconclusive");
        var noLineAmounts = chorus.Replace("<cbc:InvoiceTypeCode>", "<cbc:CustomizationID>urn:cen.eu:en16931:2017</cbc:CustomizationID><cbc:InvoiceTypeCode>")
            .Replace("</Invoice>", "<cac:InvoiceLine><cbc:ID>1</cbc:ID></cac:InvoiceLine></Invoice>");
        var missingLineAmounts = EInvoice.SDK.France.FrenchInvoice15CardinalitySupplement.Check(Encoding.UTF8.GetBytes(noLineAmounts));
        CheckFrench(missingLineAmounts.Issues.Any(i => i.Rule == "AFNOR-CARDINALITY-BT-129") &&
              missingLineAmounts.Issues.Any(i => i.Rule == "AFNOR-CARDINALITY-BT-131"),
              "French invoice detail lines require quantity and net amount");
        var requiredChorusDirectory = chorusDirectory with { RequiresServiceCode = true, RequiresPurchaseOrder = true, AllowedServiceCodes = new HashSet<string>(StringComparer.Ordinal) { "OTHER" } };
        var chorusRequiredDirectory = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorus), true, null, requiredChorusDirectory);
        var chorusWrongDirectory = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorus), true, null, chorusDirectory with { BuyerSiret = "00000000000000" });
        CheckFrench(chorusRequiredDirectory.Issues.Any(i => i.Rule == "BR-FR-CPRO-11") && chorusRequiredDirectory.Issues.Any(i => i.Rule == "BR-FR-CPRO-12") && !chorusWrongDirectory.Complete && !chorusWrongDirectory.Issues.Any(i => i.Rule == "BR-FR-CPRO-11"), "French Chorus Pro binds directory requirements to the buyer SIRET");
        var chorusPublicRoute = Encoding.UTF8.GetBytes(chorus.Replace("ROUTE", "FACTURES_PUBLIQUES"));
        var chorusPrivateSeller = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(chorusPublicRoute, true, null, chorusDirectory with { SellerSiretPrivacy = new Dictionary<string, bool> { ["12345678900012"] = true } });
        var chorusUnknownSeller = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(chorusPublicRoute, true, null, chorusDirectory);
        CheckFrench(chorusPrivateSeller.Issues.Any(i => i.Rule == "BR-FR-CPRO-50" && i.Severity == "error") && !chorusUnknownSeller.Complete && chorusUnknownSeller.Issues.Any(i => i.Rule == "BR-FR-CPRO-50" && i.Severity == "information"), "French Chorus Pro binds private seller evidence to the seller SIRET");
        // A streaming fallback assesses CPRO-19 even when the DOM node bound is exceeded.
        var linePrefix = "<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:c=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\">";
        var manyLines = string.Concat(Enumerable.Repeat("<c:InvoiceLine/>", 999999));
        var belowLineLimit = Encoding.UTF8.GetBytes(linePrefix + manyLines + "</Invoice>");
        var atLineLimit = Encoding.UTF8.GetBytes(linePrefix + manyLines + "<c:InvoiceLine/></Invoice>");
        var belowStream = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(belowLineLimit, true);
        var atStream = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(atLineLimit, true);
        var malformedStream = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(linePrefix + manyLines + "<c:InvoiceLine/>"), true);
        CheckFrench(!belowStream.Complete && !belowStream.Issues.Any(i => i.Rule == "BR-FR-CPRO-19") && !atStream.Complete && atStream.Issues.Any(i => i.Rule == "BR-FR-CPRO-19" && i.Severity == "error") &&
            !malformedStream.Complete && !malformedStream.Issues.Any(i => i.Rule == "BR-FR-CPRO-19"), "Streaming Chorus line count detects the boundary only on a complete XML document");
        var chorusLargeComposite = new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage).CheckInvoice(atLineLimit, false, null, addressedToChorusPro: true);
        CheckFrench(chorusLargeComposite.Outcome == "rejected" && chorusLargeComposite.Issues.Any(i => i.Rule == "BR-FR-CPRO-19"), "Composite preserves the independently established Chorus line-count error");
        var ciiLines = Encoding.UTF8.GetBytes("<r:CrossIndustryInvoice xmlns:r=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:a=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\"><r:SupplyChainTradeTransaction>" + string.Concat(Enumerable.Repeat("<a:IncludedSupplyChainTradeLineItem/>", 1000000)) + "</r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>");
        var ciiStream = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(ciiLines, true, null, null, new XmlInputLimits(100_000_000, 100_000_000));
        CheckFrench(!ciiStream.Complete && ciiStream.Issues.Any(i => i.Rule == "BR-FR-CPRO-19"), "Streaming Chorus line count supports CII within explicit large input limits");
        var chorusBillingS5 = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorus.Replace("<cbc:InvoiceTypeCode>", "<cbc:ProfileID>S5</cbc:ProfileID><cbc:InvoiceTypeCode>")), true);
        var chorusBillingS8 = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorus.Replace("<cbc:InvoiceTypeCode>", "<cbc:ProfileID>S8</cbc:ProfileID><cbc:InvoiceTypeCode>")), true);
        var chorusBillingS3 = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorus.Replace("<cbc:InvoiceTypeCode>", "<cbc:ProfileID>S3</cbc:ProfileID><cbc:InvoiceTypeCode>")), true);
        var chorusS3Xml = chorus.Replace("<cbc:InvoiceTypeCode>", "<cbc:ProfileID>S3</cbc:ProfileID><cbc:InvoiceTypeCode>")
            .Replace("<cac:AccountingSupplierParty><cac:Party>", "<cac:AccountingSupplierParty><cac:Party><cac:AgentParty><cac:PartyIdentification><cbc:ID schemeID=\"0009\">98765432100012</cbc:ID></cac:PartyIdentification><cac:PartyLegalEntity><cbc:CompanyID schemeID=\"0002\">987654321</cbc:CompanyID></cac:PartyLegalEntity></cac:AgentParty>");
        var chorusS3Evidence = chorusDirectory with { BuyerIsPublic = false, AgentSiretActivity = new Dictionary<string, bool> { ["98765432100012"] = false } };
        var chorusS3Result = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorusS3Xml), true, null, chorusS3Evidence);
        var chorusS3Unknown = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorusS3Xml), true, null, chorusDirectory);
        CheckFrench(chorusS3Result.Issues.Any(i => i.Rule == "BR-FR-CPRO-22" && i.Severity == "error") && chorusS3Result.Issues.Any(i => i.Rule == "BR-FR-CPRO-23" && i.Severity == "error") && !chorusS3Unknown.Complete && chorusS3Unknown.Issues.Any(i => i.Rule == "BR-FR-CPRO-22" && i.Severity == "information"), "French Chorus Pro uses bound public buyer and seller-agent activity evidence");
        var chorusMissingPayeeId = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorus.Replace("<cbc:InvoiceTypeCode>", "<cac:PayeeParty><cac:PartyLegalEntity><cbc:CompanyID schemeID=\"0002\">987654321</cbc:CompanyID></cac:PartyLegalEntity></cac:PayeeParty><cbc:InvoiceTypeCode>")), true);
        CheckFrench(chorusBillingS3.Issues.Any(i => i.Rule == "BR-FR-CPRO-21") && chorusMissingPayeeId.Issues.Any(i => i.Rule == "BR-FR-CPRO-17"), "French Chorus Pro requires the seller agent and a matching payee identifier when applicable");
        var chorusPaymentXml = chorus.Replace("<cbc:InvoiceTypeCode>", $"<cac:PaymentTerms><cbc:Note>{new string('x', 1025)}</cbc:Note><cbc:Note>second</cbc:Note></cac:PaymentTerms><cbc:InvoiceTypeCode>");
        var chorusPayment = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorusPaymentXml), true);
        CheckFrench(chorusPayment.Issues.Any(i => i.Rule == "BR-FR-CPRO-25") && chorusPayment.Issues.Any(i => i.Rule == "BR-FR-CPRO-35"), "French Chorus Pro checks payment condition count and length");
        var chorusBankXml = chorus.Replace("<cbc:InvoiceTypeCode>", "<cac:PaymentMeans><cac:PayeeFinancialAccount><cbc:ID schemeID=\"IBAN\">FR123</cbc:ID><cac:FinancialInstitutionBranch><cbc:ID>BIC WITH SPACE</cbc:ID></cac:FinancialInstitutionBranch></cac:PayeeFinancialAccount></cac:PaymentMeans><cbc:InvoiceTypeCode>");
        var chorusBank = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorusBankXml), true, null, chorusDirectory);
        var chorusBankUnmarked = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorusBankXml.Replace(" schemeID=\"IBAN\"", "")), true, null, chorusDirectory);
        CheckFrench(chorusBank.Issues.Any(i => i.Rule == "BR-FR-CPRO-48") && chorusBank.Issues.Any(i => i.Rule == "BR-FR-CPRO-49") && !chorusBankUnmarked.Complete && !chorusBankUnmarked.Issues.Any(i => i.Rule == "BR-FR-CPRO-48"), "French Chorus Pro checks explicitly identified IBANs without guessing unmarked accounts");
        var shortBranchBic = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorusBankXml.Replace("BIC WITH SPACE", "ABCDDEFF9")), true, null, chorusDirectory);
        var bicEvidence = chorusDirectory with { BicCountryCodes = new HashSet<string>(StringComparer.Ordinal) { "DE" }, BicDirectoryMembership = new Dictionary<string, bool> { ["ABCDDEFF123"] = true, ["ABCDZZFF"] = true, ["ABCDDEFF"] = false } };
        var validBic = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorusBankXml.Replace("BIC WITH SPACE", "ABCDDEFF123")), true, null, bicEvidence);
        CheckFrench(shortBranchBic.Issues.Any(i => i.Rule == "BR-FR-CPRO-49") && !validBic.Issues.Any(i => i.Rule == "BR-FR-CPRO-49"),
            "French Chorus Pro checks the BIC business-party and optional branch structure");
        var unknownBic = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorusBankXml.Replace("BIC WITH SPACE", "ABCDDEFF123")), true, null, chorusDirectory);
        var invalidCountryBic = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorusBankXml.Replace("BIC WITH SPACE", "ABCDZZFF")), true, null, bicEvidence);
        var unregisteredBic = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorusBankXml.Replace("BIC WITH SPACE", "ABCDDEFF")), true, null, bicEvidence);
        CheckFrench(!unknownBic.Complete && unknownBic.Issues.Any(i => i.Rule == "BR-FR-CPRO-49" && i.Severity == "information") &&
            invalidCountryBic.Issues.Any(i => i.Rule == "BR-FR-CPRO-49" && i.Severity == "error") &&
            unregisteredBic.Issues.Any(i => i.Rule == "BR-FR-CPRO-49" && i.Severity == "error"), "BIC country and exact directory membership require authenticated evidence");
        const string ciiProprietaryAccount = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocument><a:TypeCode>380</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:SpecifiedTradeSettlementPaymentMeans><a:PayeePartyCreditorFinancialAccount><a:ProprietaryID>1234567890123456789012345678</a:ProprietaryID></a:PayeePartyCreditorFinancialAccount></a:SpecifiedTradeSettlementPaymentMeans></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var proprietaryAccountFinding = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(ciiProprietaryAccount), true);
        CheckFrench(!proprietaryAccountFinding.Issues.Any(i => i.Rule == "BR-FR-CPRO-39") && EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(ciiProprietaryAccount.Replace("ProprietaryID", "IBANID")), true).Issues.Any(i => i.Rule == "BR-FR-CPRO-39"),
            "French Chorus Pro applies the CII account length to the mapped IBAN field");
        var longReference = new string('A', 51);
        var objectReference = chorus.Replace("</Invoice>", "<cac:AdditionalDocumentReference><cbc:ID>" + longReference + "</cbc:ID><cbc:DocumentTypeCode>130</cbc:DocumentTypeCode></cac:AdditionalDocumentReference></Invoice>");
        var supportingReference = objectReference.Replace("<cbc:DocumentTypeCode>130</cbc:DocumentTypeCode>", "<cbc:DocumentTypeCode>916</cbc:DocumentTypeCode>");
        var objectResult = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(objectReference), true);
        var supportingResult = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(supportingReference), true);
        CheckFrench(!objectResult.Issues.Any(i => i.Rule == "BR-FR-CPRO-30") && supportingResult.Issues.Any(i => i.Rule == "BR-FR-CPRO-30"),
            "French Chorus Pro applies supporting-document length only to supporting references");
        var classifiedAccount = chorusDirectory with { AccountIsIban = new Dictionary<string, bool> { ["FR123"] = true } };
        var chorusClassified = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorusBankXml.Replace(" schemeID=\"IBAN\"", "")), true, null, classifiedAccount);
        var unrelatedAccount = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorusBankXml.Replace(" schemeID=\"IBAN\"", "")), true, null, chorusDirectory with { AccountIsIban = new Dictionary<string, bool> { ["FR999"] = true } });
        CheckFrench(chorusClassified.Issues.Any(i => i.Rule == "BR-FR-CPRO-48") && !unrelatedAccount.Complete && !unrelatedAccount.Issues.Any(i => i.Rule == "BR-FR-CPRO-48"), "French Chorus Pro binds IBAN classification to the exact account identifier");
        var chorusSupportingXml = chorus.Replace("<cbc:InvoiceTypeCode>", $"<cac:AdditionalDocumentReference><cbc:ID>{new string('x', 51)}</cbc:ID><cac:Attachment><cbc:EmbeddedDocumentBinaryObject filename=\"{new string('x', 51)}\">AA==</cbc:EmbeddedDocumentBinaryObject></cac:Attachment></cac:AdditionalDocumentReference><cbc:InvoiceTypeCode>");
        var chorusSupporting = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorusSupportingXml), true);
        CheckFrench(chorusSupporting.Issues.Any(i => i.Rule == "BR-FR-CPRO-30") && chorusSupporting.Issues.Any(i => i.Rule == "BR-FR-CPRO-41"), "French Chorus Pro checks supporting document reference and filename lengths");
        var chorusLongSellerName = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorus.Replace("<cac:AccountingSupplierParty><cac:Party>", $"<cac:AccountingSupplierParty><cac:Party><cac:PartyLegalEntity><cbc:RegistrationName>{new string('x', 100)}</cbc:RegistrationName></cac:PartyLegalEntity>")), true);
        CheckFrench(chorusBillingS5.Issues.Any(i => i.Rule == "BR-FR-CPRO-24") && chorusBillingS8.Issues.Any(i => i.Rule == "BR-FR-CPRO-47") && chorusLongSellerName.Issues.Any(i => i.Rule == "BR-FR-CPRO-43"), "French Chorus Pro checks billing modes and seller name length");
        var noSellerId = chorus.Replace("<cac:AccountingSupplierParty><cac:Party><cac:PartyIdentification><cbc:ID schemeID=\"0009\">12345678900012</cbc:ID></cac:PartyIdentification>", "<cac:AccountingSupplierParty><cac:Party><cac:PartyLegalEntity><cbc:CompanyID schemeID=\"0002\">123456789</cbc:CompanyID></cac:PartyLegalEntity>");
        var noSellerResult = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(noSellerId), true);
        CheckFrench(noSellerResult.Issues.Any(i => i.Rule == "BR-FR-CPRO-03") && noSellerResult.Issues.Any(i => i.Rule == "BR-FR-CPRO-09"), "French Chorus Pro requires an accepted seller identifier and a SIRET for a seller with SIREN");
        var sellerRidetInvalid = chorus.Replace("<cac:AccountingSupplierParty><cac:Party><cac:PartyIdentification><cbc:ID schemeID=\"0009\">12345678900012", "<cac:AccountingSupplierParty><cac:Party><cac:PartyIdentification><cbc:ID schemeID=\"0228\">12345678");
        var sellerRidetValid = sellerRidetInvalid.Replace("schemeID=\"0228\">12345678<", "schemeID=\"0228\">123456789<");
        CheckFrench(EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(sellerRidetInvalid), true).Issues.Any(i => i.Rule == "BR-FR-CPRO-06" && i.Severity == "error") && !EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(sellerRidetValid), true).Issues.Any(i => i.Rule == "BR-FR-CPRO-06" && i.Severity == "error"), "French Chorus Pro checks RIDET identifier length");
        var ridetConfirmed = chorusDirectory with { SellerIdentifierRegistryMatches = new Dictionary<string, bool> { ["0228:123456789"] = true } };
        var ridetRefuted = chorusDirectory with { SellerIdentifierRegistryMatches = new Dictionary<string, bool> { ["0228:123456789"] = false } };
        CheckFrench(EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(sellerRidetValid), true, null, ridetConfirmed).Complete &&
            EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(sellerRidetValid), true, null, ridetRefuted).Issues.Any(i => i.Rule == "BR-FR-CPRO-06" && i.Severity == "error"), "French Chorus Pro binds registry evidence to the exact seller identifier");
        var chorusLongId = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorus.Replace("<cbc:InvoiceTypeCode>", "<cbc:ID>123456789012345678901</cbc:ID><cbc:InvoiceTypeCode>")), true);
        var chorusLongReference = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorus.Replace("<cbc:InvoiceTypeCode>", "<cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>123456789012345678901</cbc:ID></cac:InvoiceDocumentReference></cac:BillingReference><cbc:InvoiceTypeCode>")), true);
        CheckFrench(chorusLongId.Issues.Any(i => i.Rule == "BR-FR-CPRO-02") && chorusLongReference.Issues.Any(i => i.Rule == "BR-FR-CPRO-02"), "French Chorus Pro rejects invoice and prior invoice identifiers over 20 characters");
        const string chorusCii = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocument><a:TypeCode>380</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:InvoiceReferencedDocument><a:IssuerAssignedID>123456789012345678901</a:IssuerAssignedID></a:InvoiceReferencedDocument></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var emptyCiiNote = chorusCii.Replace("<a:TypeCode>380</a:TypeCode>", "<a:TypeCode>380</a:TypeCode><a:IncludedNote/>");
        CheckFrench(EInvoice.SDK.France.FrenchInvoice15CardinalitySupplement.Check(Encoding.UTF8.GetBytes(emptyCiiNote)).Issues.Any(i => i.Rule == "AFNOR-CARDINALITY-BT-22"), "French CII notes require their content when the note group is present");
        CheckFrench(EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorusCii), null).Issues.Any(i => i.Rule == "BR-FR-CPRO-02"), "French Chorus Pro checks prior-invoice identifiers in CII");
        var chorusLongRefsXml = chorus.Replace("<cbc:InvoiceTypeCode>", $"<cac:OrderReference><cbc:ID>{new string('a', 51)}</cbc:ID></cac:OrderReference><cac:ContractDocumentReference><cbc:ID>{new string('b', 51)}</cbc:ID></cac:ContractDocumentReference><cbc:InvoiceTypeCode>");
        var chorusLongRefs = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorusLongRefsXml), true);
        var chorusContractXml = chorus.Replace("<cbc:InvoiceTypeCode>", "<cac:ContractDocumentReference><cbc:DocumentType>BC</cbc:DocumentType></cac:ContractDocumentReference><cbc:InvoiceTypeCode>");
        var chorusAmbiguousContract = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorusContractXml), true);
        var chorusInvalidContract = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorusContractXml.Replace(">BC<", ">XX<")), true);
        CheckFrench(chorusAmbiguousContract.Issues.Any(i => i.Rule == "BR-FR-CPRO-01" && i.Severity == "error") && chorusInvalidContract.Issues.Any(i => i.Rule == "BR-FR-CPRO-01" && i.Severity == "error"), "French Chorus Pro rejects contract codes outside CT and GC");
        var bicBadBank = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorusBankXml.Replace("BIC WITH SPACE", "ABC1DEFF")), true, null, chorusDirectory);
        CheckFrench(bicBadBank.Issues.Any(i => i.Rule == "BR-FR-CPRO-49" && i.Severity == "error"), "A BIC bank code must contain letters");
        var sellerWithSiren = chorus.Replace("<cac:AccountingSupplierParty><cac:Party>", "<cac:AccountingSupplierParty><cac:Party><cac:PartyLegalEntity><cbc:CompanyID schemeID=\"0002\">123456789</cbc:CompanyID></cac:PartyLegalEntity>");
        var inactiveSeller = chorusDirectory with { SellerSiretActivity = new Dictionary<string, bool> { ["12345678900012"] = false } };
        CheckFrench(EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(sellerWithSiren), true, null, inactiveSeller).Issues.Any(i => i.Rule == "BR-FR-CPRO-09" && i.Severity == "error") &&
            !EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(sellerWithSiren), true, null, chorusDirectory).Complete,
            "Seller SIRET activity must be supplied for the exact identifier");
        var alternativePublic = sellerRidetValid.Replace(">ROUTE<", ">FACTURES_PUBLIQUES<");
        var alternativePrivate = chorusDirectory with { SellerIdentifierPrivacy = new Dictionary<string, bool> { ["0228:123456789"] = true } };
        CheckFrench(EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(alternativePublic), true, null, alternativePrivate).Issues.Any(i => i.Rule == "BR-FR-CPRO-50" && i.Severity == "error"), "Private status applies to alternative seller identifiers");
        var individualSeller = chorus.Replace("schemeID=\"0009\">12345678900012", "schemeID=\"0226\">1234567890Name");
        var individualEvidence = chorusDirectory with { SellerIdentifierRegistryMatches = new Dictionary<string, bool> { ["0226:1234567890Name"] = true } };
        CheckFrench(!EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(individualSeller), true, null, chorusDirectory).Complete &&
            !EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(individualSeller), true, null, individualEvidence).Issues.Any(i => i.Rule == "BR-FR-CPRO-08") &&
            EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(individualSeller.Replace("1234567890Name", "1234567890Name1")), true).Issues.Any(i => i.Rule == "BR-FR-CPRO-08" && i.Severity == "error"),
            "Individual seller identifiers require letters after the numeric prefix and exact registry evidence");
        var ciiLocalThirdParty = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocument><a:TypeCode>380</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:PayeeTradeParty><a:ID schemeID="0009">12345678900012</a:ID><a:SpecifiedLegalOrganization><a:ID schemeID="0002">123456789</a:ID></a:SpecifiedLegalOrganization></a:PayeeTradeParty></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        CheckFrench(EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(ciiLocalThirdParty), true).Issues.Any(i => i.Rule == "BR-FR-CPRO-17" && i.Severity == "error") &&
            !EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(ciiLocalThirdParty.Replace("<a:ID schemeID=\"0009\">", "<a:GlobalID schemeID=\"0009\"> ").Replace("00012</a:ID>", "00012</a:GlobalID>").Replace("> 12345678900012", ">12345678900012")), true).Issues.Any(i => i.Rule == "BR-FR-CPRO-17" && i.Severity == "error"),
            "CII third-party identifiers use GlobalID rather than local ID");
        foreach (var scheme in new[] { "0223", "0227" })
        {
            var longSeller = chorus.Replace("schemeID=\"0009\">12345678900012", $"schemeID=\"{scheme}\">123456789012345678");
            var expectedRule = scheme == "0223" ? "BR-FR-CPRO-04" : "BR-FR-CPRO-05";
            CheckFrench(EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(longSeller), true).Issues.Any(i => i.Rule == expectedRule && i.Severity == "error"), "Seller identifier length 18 is rejected");
        }
        var sellerVatAmbiguous = chorus.Replace("<cac:AccountingSupplierParty><cac:Party><cac:PartyIdentification><cbc:ID schemeID=\"0009\">12345678900012", "<cac:AccountingSupplierParty><cac:Party><cac:PartyTaxScheme><cbc:CompanyID>FR123</cbc:CompanyID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:PartyTaxScheme><cac:PartyTaxScheme><cbc:CompanyID>FR999</cbc:CompanyID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:PartyTaxScheme><cac:PartyIdentification><cbc:ID schemeID=\"0223\">FR123");
        var vatMatch = chorusDirectory with { SellerVatIdentifierSelection = new Dictionary<string, string> { ["FR123"] = "FR123" } };
        var vatMismatch = chorusDirectory with { SellerVatIdentifierSelection = new Dictionary<string, string> { ["FR123"] = "FR999" } };
        CheckFrench(!EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(sellerVatAmbiguous), true, null, chorusDirectory).Complete &&
            !EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(sellerVatAmbiguous), true, null, vatMatch).Issues.Any(i => i.Rule == "BR-FR-CPRO-04") &&
            EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(sellerVatAmbiguous), true, null, vatMismatch).Issues.Any(i => i.Rule == "BR-FR-CPRO-04" && i.Severity == "error"), "Multiple seller VAT values need selection tied to an invoice value");
        var chorusMissingBuyerSiret = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorus.Replace("schemeID=\"0009\"", "schemeID=\"9999\"")), true);
        CheckFrench(chorusLongRefs.Issues.Any(i => i.Rule == "BR-FR-CPRO-14") && chorusLongRefs.Issues.Any(i => i.Rule == "BR-FR-CPRO-15") && chorusMissingBuyerSiret.Issues.Any(i => i.Rule == "BR-FR-CPRO-10"), "French Chorus Pro checks buyer SIRET and B2G reference limits");
        var chorusUnknown = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorus), null);
        var chorusUnknownSiren = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(Encoding.UTF8.GetBytes(chorus.Replace("schemeID=\"0002\"", "schemeID=\"9999\"")), true);
        CheckFrench(!chorusUnknownSiren.Complete && !chorusUnknownSiren.Issues.Any(i => i.Rule == "BR-FR-CPRO-55"), "French Chorus Pro does not treat an unrelated legal identifier as a SIREN");
        var chorusUnmarkedSiren = Encoding.UTF8.GetBytes(chorus.Replace(" schemeID=\"0002\"", ""));
        var chorusBoundSiren = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(chorusUnmarkedSiren, true, "123456789", chorusDirectory);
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
        var chorusBadSeparators = EInvoice.SDK.France.FrenchChorusPro15Supplement.Check(
            Encoding.UTF8.GetBytes(chorus.Replace("123456789_12345678900012_ROUTE", "123456789-12345678900012-ROUTE")), true);
        CheckFrench(chorusBadSeparators.Issues.Any(i => i.Rule == "BR-FR-CPRO-53"),
            "French public buyer routing requires the specified address separators");
        const string taxable = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:Note>#TXD#MEMBRE_ASSUJETTI_UNIQUE</cbc:Note><cac:AccountingSupplierParty><cac:Party><cac:PartyIdentification><cbc:ID schemeID="0231">123456789</cbc:ID></cac:PartyIdentification></cac:Party></cac:AccountingSupplierParty><cac:TaxRepresentativeParty><cac:PartyTaxScheme><cbc:CompanyID>FR00123456789</cbc:CompanyID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:PartyTaxScheme></cac:TaxRepresentativeParty></Invoice>""";
        var taxableBytes = Encoding.UTF8.GetBytes(taxable);
        var taxableAssociation = new EInvoice.SDK.France.FrenchSingleTaxableEntity15Association(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(taxableBytes)), "123456789", "FR00123456789", true);
        var taxableOk = EInvoice.SDK.France.FrenchSingleTaxableEntity15Supplement.CheckWithAssociation(taxableBytes, true, taxableAssociation);
        var taxableNoAssociation = EInvoice.SDK.France.FrenchSingleTaxableEntity15Supplement.Check(taxableBytes, true);
        var taxableWrongHash = EInvoice.SDK.France.FrenchSingleTaxableEntity15Supplement.CheckWithAssociation(taxableBytes, true, taxableAssociation with { InputSha256 = new string('0', 64) });
        var taxableWrongEntity = EInvoice.SDK.France.FrenchSingleTaxableEntity15Supplement.CheckWithAssociation(taxableBytes, true, taxableAssociation with { EntitySiren = "987654321" });
        var taxableWrongAssociation = EInvoice.SDK.France.FrenchSingleTaxableEntity15Supplement.CheckWithAssociation(taxableBytes, true, taxableAssociation with { RepresentsEntity = false });
        CheckFrench(!taxableNoAssociation.Complete && !taxableWrongHash.Complete && !taxableWrongEntity.Complete &&
              taxableWrongAssociation.Issues.Any(i => i.Rule == "BR-FR-CO-15" && i.Severity == "error"),
              "French single taxable entity association requires authenticated source-bound matching evidence");
        var taxableUnknown = EInvoice.SDK.France.FrenchSingleTaxableEntity15Supplement.Check(Encoding.UTF8.GetBytes(taxable), null);
        var taxableMissing = EInvoice.SDK.France.FrenchSingleTaxableEntity15Supplement.Check(Encoding.UTF8.GetBytes(taxable.Replace("#TXD#MEMBRE_ASSUJETTI_UNIQUE", "other")), true);
        CheckFrench(taxableOk.Complete && taxableOk.Issues.Count == 0 && !taxableUnknown.Complete && taxableMissing.Issues.Any(i => i.Rule == "BR-FR-CO-14"), "French single taxable entity checks require note and explicit directory evidence");
        var invalidEntitySiren = EInvoice.SDK.France.FrenchSingleTaxableEntity15Supplement.Check(Encoding.UTF8.GetBytes(taxable.Replace("123456789", "invalid")), true);
        var invalidRepresentativeVat = EInvoice.SDK.France.FrenchSingleTaxableEntity15Supplement.Check(Encoding.UTF8.GetBytes(taxable.Replace("FR00123456789", "123")), true);
        CheckFrench(invalidEntitySiren.Issues.Any(i => i.Rule == "BR-FR-CO-13") && invalidRepresentativeVat.Issues.Any(i => i.Rule == "BR-FR-CO-15"),
              "French single taxable entity checks require a SIREN and a country-prefixed VAT identifier");
        var otherTaxRepresentative = EInvoice.SDK.France.FrenchSingleTaxableEntity15Supplement.Check(Encoding.UTF8.GetBytes(taxable.Replace(">VAT<", ">OTH<")), true);
        var unknownTaxRepresentative = EInvoice.SDK.France.FrenchSingleTaxableEntity15Supplement.Check(Encoding.UTF8.GetBytes(taxable.Replace("<cbc:ID>VAT</cbc:ID>", "")), true);
        CheckFrench(otherTaxRepresentative.Issues.Any(i => i.Rule == "BR-FR-CO-15") && !unknownTaxRepresentative.Complete,
              "French single taxable entity does not mistake another or unidentified tax registration for VAT");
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
        const string reportingXml = """<Report><ReportDocument><Id>PAPPF_123</Id><TypeCode>IN</TypeCode><Sender><Id schemeId="0238">1234</Id><RoleCode>WK</RoleCode></Sender><Issuer><RoleCode>SE</RoleCode></Issuer><References><ReportId schemeId="IN">ref</ReportId></References></ReportDocument></Report>""";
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
        var partialTimingXml = timedReport.Replace("20261201", "20261209").Replace("</Report>", "<PaymentsReport><ReportPeriod><StartDate>invalid</StartDate></ReportPeriod></PaymentsReport></Report>");
        var partialTiming = EInvoice.SDK.France.FrenchReporting15Supplement.CheckXmlTiming(Encoding.UTF8.GetBytes(partialTimingXml), new DateOnly(2026, 12, 11));
        CheckFrench(!partialTiming.Complete && partialTiming.Issues.Any(i => i.Rule == "FR-PPF-G6-25"),
              "French reporting retains established timing violations when another period is invalid");
        var paymentPeriod = EInvoice.SDK.France.FrenchReporting15Supplement.CheckXmlTiming(Encoding.UTF8.GetBytes(timedReport.Replace("TransactionsReport", "PaymentsReport").Replace("20261201", "20261209")), new DateOnly(2026, 12, 11));
        CheckFrench(paymentPeriod.Issues.Any(i => i.Rule == "FR-PPF-G6-25"), "French G6.25 also checks payment reporting period ordering");
        var invalidTiming = EInvoice.SDK.France.FrenchReporting15Supplement.CheckXmlTiming(Encoding.UTF8.GetBytes(timedReport.Replace("20261210120000", "bad").Replace("20261201", "20261301")), new DateOnly(2026, 12, 11));
        CheckFrench(!invalidTiming.Complete && invalidTiming.Issues.Any(i => i.Rule == "FR-PPF-G1-09") && invalidTiming.Issues.Any(i => i.Rule == "FR-PPF-G7-53"),
              "French reporting independently checks malformed creation and reporting period dates");
        var wrongIssuer = EInvoice.SDK.France.FrenchReporting15Supplement.CheckXml(Encoding.UTF8.GetBytes(reportingXml.Replace("<Issuer><RoleCode>SE</RoleCode></Issuer>", "<Issuer><RoleCode>WK</RoleCode></Issuer>")));
        CheckFrench(wrongIssuer.Issues.Any(i => i.Rule == "FR-PPF-G7-52"), "French public-platform declarant role is BY or SE");
        const string paymentCompositeXml = """<Report><ReportDocument><Id>REPORT-1</Id><IssueDateTime><DateTimeString>20261210120000</DateTimeString></IssueDateTime><TypeCode>IN</TypeCode><Sender><Id schemeId="0002">123456789</Id><RoleCode>SE</RoleCode></Sender><Issuer><Id schemeId="0002">987654321</Id></Issuer></ReportDocument><PaymentsReport><ReportPeriod><StartDate>20261201</StartDate><EndDate>20261209</EndDate></ReportPeriod><Invoice><InvoiceID>INV-1</InvoiceID><IssueDate>20261201</IssueDate><Payment><Date>20261205</Date><SubTotals><TaxPercent>20</TaxPercent><CurrencyCode>EUR</CurrencyCode><Amount>10</Amount></SubTotals></Payment></Invoice></PaymentsReport></Report>""";
        var declarantXml = Encoding.UTF8.GetBytes(paymentCompositeXml);
        var declarantEvidence = new EInvoice.SDK.France.FrenchReportingDeclarantEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(declarantXml)), "987654321", true);
        var timestampEvidence = new EInvoice.SDK.France.FrenchReportingTimestampEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(declarantXml)), "20261210120000", true);
        var parisTime = EInvoice.SDK.France.FrenchReporting15Timestamp.Check(declarantXml, timestampEvidence);
        var unknownTime = EInvoice.SDK.France.FrenchReporting15Timestamp.Check(declarantXml, null);
        var wrongTime = EInvoice.SDK.France.FrenchReporting15Timestamp.Check(declarantXml, timestampEvidence with { UsesParisTime = false });
        CheckFrench(parisTime.Complete && parisTime.Issues.Count == 0 && !unknownTime.Complete && wrongTime.Issues.Any(i => i.Rule == "FR-PPF-G7-53"),
              "French reporting checks the creation timestamp against report-bound time evidence");
        var validDeclarant = EInvoice.SDK.France.FrenchReporting15Declarant.Check(declarantXml, new DateOnly(2026, 9, 1), declarantEvidence);
        var unknownDeclarant = EInvoice.SDK.France.FrenchReporting15Declarant.Check(declarantXml, new DateOnly(2026, 9, 1), null);
        var invalidDeclarant = EInvoice.SDK.France.FrenchReporting15Declarant.Check(declarantXml, new DateOnly(2026, 9, 1), declarantEvidence with { KnownToInsee = false });
        CheckFrench(validDeclarant.Complete && validDeclarant.Issues.Count == 0 && !unknownDeclarant.Complete && invalidDeclarant.Issues.Any(i => i.Rule == "FR-PPF-G6-26"),
              "French reporting checks the declarant against report-bound INSEE evidence");
        var invalidTransmissionId = EInvoice.SDK.France.FrenchPaymentReporting15Composite.Check(Encoding.UTF8.GetBytes(paymentCompositeXml.Replace("REPORT-1", "BAD  ID")), new DateOnly(2026, 12, 11));
        var invalidPriorIdLater = EInvoice.SDK.France.FrenchReporting15Supplement.CheckTransmissionIdentifiers(Encoding.UTF8.GetBytes(paymentCompositeXml.Replace("</ReportDocument>", "<References><ReportId schemeId=\"IN\">BAD.ID</ReportId></References></ReportDocument>")));
        CheckFrench(invalidTransmissionId.Issues.Any(i => i.Rule == "FR-PPF-G1-104") && invalidPriorIdLater.Issues.Any(i => i.Rule == "FR-PPF-G1-104"),
              "French reporting checks current and previous transmission identifier characters");
        var paymentComposite = EInvoice.SDK.France.FrenchPaymentReporting15Composite.Check(Encoding.UTF8.GetBytes(paymentCompositeXml), new DateOnly(2026, 12, 11));
        var noPaymentCurrency = Encoding.UTF8.GetBytes(paymentCompositeXml.Replace("<CurrencyCode>EUR</CurrencyCode>", ""));
        var wrongPaymentCurrency = new EInvoice.SDK.France.FrenchReportingTaxCurrencyEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(noPaymentCurrency)), new Dictionary<int, string> { [0] = "USD" });
        var schemaCheckedPaymentComposite = EInvoice.SDK.France.FrenchPaymentReporting15Composite.Check(noPaymentCurrency, new DateOnly(2026, 12, 11), null, wrongPaymentCurrency, reportSchema);
        var schemaRejectedPaymentComposite = EInvoice.SDK.France.FrenchPaymentReporting15Composite.Check(noPaymentCurrency, new DateOnly(2026, 12, 11), null, null, validator);
        var paymentDated = EInvoice.SDK.France.FrenchPaymentReporting15Composite.Check(noPaymentCurrency, new DateOnly(2026, 12, 11), null, null, boundedReportSchema.WithAssessmentDate(new DateOnly(2026, 12, 1)));
        var paymentUndated = EInvoice.SDK.France.FrenchPaymentReporting15Composite.Check(noPaymentCurrency, new DateOnly(2026, 12, 11), null, null, boundedReportSchema);
        CheckFrench(paymentDated.SelectedSchemaChecked && !paymentUndated.SelectedSchemaChecked, "French payment reporting uses its selected schema assessment date");
        CheckFrench(schemaCheckedPaymentComposite.SelectedSchemaChecked && schemaCheckedPaymentComposite.Outcome == "rejected" && schemaCheckedPaymentComposite.Issues.Any(i => i.Rule == "FR-PPF-G6-27") &&
              !schemaRejectedPaymentComposite.SelectedSchemaChecked && schemaRejectedPaymentComposite.Issues.Any(i => i.Stage == "schema-selection"), "French payment reporting combines report-bound currency and selected-schema checks");
        const string transactionTotalsXml = """<Report><TransactionsReport><Invoice><ID>INV-1</ID><TypeCode>380</TypeCode><CurrencyCode>EUR</CurrencyCode><BusinessProcess><ID>B1</ID></BusinessProcess><Seller><CompanyId schemeId="0002">987654321</CompanyId><TaxRegistrationId qualifyingId="VAT">FR987</TaxRegistrationId></Seller><Buyer><CompanyId schemeId="0002">123456789</CompanyId><TaxRegistrationId qualifyingId="VAT">FR123</TaxRegistrationId></Buyer><MonetaryTotal><TaxExclusiveAmount>20</TaxExclusiveAmount><TaxAmount>4</TaxAmount></MonetaryTotal><TaxSubTotal><TaxableAmount>20.01</TaxableAmount><TaxAmount>4.01</TaxAmount><TaxCategory><Code>S</Code><Percent>20</Percent></TaxCategory></TaxSubTotal></Invoice><Transactions><TransactionsCurrency>USD</TransactionsCurrency><CategoryCode>TLB1</CategoryCode><TaxExclusiveAmount>10</TaxExclusiveAmount><TaxTotal>9</TaxTotal><TaxSubtotal><TaxableAmount>10</TaxableAmount><TaxTotal>2</TaxTotal><TaxPercent>20</TaxPercent></TaxSubtotal></Transactions></TransactionsReport></Report>""";
        var transactionTotals = EInvoice.SDK.France.FrenchTransactionReporting15Validator.Check(Encoding.UTF8.GetBytes(transactionTotalsXml));
        var mandatoryAfterStart = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckMandatoryFields(Encoding.UTF8.GetBytes(transactionTotalsXml), new DateOnly(2026, 9, 1));
        var mandatoryComposite = EInvoice.SDK.France.FrenchTransactionReporting15Composite.Check(Encoding.UTF8.GetBytes(transactionTotalsXml), new DateOnly(2026, 9, 1), true, []);
        var mandatoryBeforeStart = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckMandatoryFields(Encoding.UTF8.GetBytes(transactionTotalsXml), new DateOnly(2026, 8, 31));
        CheckFrench(mandatoryAfterStart.Issues.Any(i => i.Rule == "FR-PPF-G6-08") && mandatoryComposite.Issues.Any(i => i.Rule == "FR-PPF-G6-08") && mandatoryBeforeStart.Complete && mandatoryBeforeStart.Issues.Count == 0,
              "French reporting applies mandatory invoice fields from the specified start date");
        var profileReportBytes = Encoding.UTF8.GetBytes(transactionTotalsXml.Replace("<BusinessProcess><ID>B1</ID>", "<BusinessProcess><ID>B1</ID><TypeID>urn.cpro.gouv.fr:1p0:ereporting</TypeID>"));
        var profileEvidence = new EInvoice.SDK.France.FrenchReportingProfileEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(profileReportBytes)), new Dictionary<int, EInvoice.SDK.France.FrenchReportingSourceProfile> { [0] = new(null) });
        var defaultReportProfile = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckSourceProfiles(profileReportBytes, profileEvidence);
        var wrongReportProfile = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckSourceProfiles(profileReportBytes, profileEvidence with { ByGroup = new Dictionary<int, EInvoice.SDK.France.FrenchReportingSourceProfile> { [0] = new("source-profile") } });
        var wrongProfileComposite = EInvoice.SDK.France.FrenchTransactionReporting15Composite.Check(profileReportBytes, new DateOnly(2026, 12, 11), true, [], null, null, null, null, null, null,
            profileEvidence with { ByGroup = new Dictionary<int, EInvoice.SDK.France.FrenchReportingSourceProfile> { [0] = new("source-profile") } });
        var unknownReportProfile = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckSourceProfiles(profileReportBytes, null);
        CheckFrench(defaultReportProfile.Complete && defaultReportProfile.Issues.Count == 0 && wrongReportProfile.Issues.Any(i => i.Rule == "FR-PPF-S1-12") && wrongProfileComposite.Issues.Any(i => i.Rule == "FR-PPF-S1-12") && !unknownReportProfile.Complete,
              "French reporting checks source-profile mapping using report-bound context");
        var deliveryBytes = Encoding.UTF8.GetBytes(transactionTotalsXml);
        var deliveryHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(deliveryBytes));
        var deliveryEvidence = new EInvoice.SDK.France.FrenchReportingDeliveryEvidence(deliveryHash, new Dictionary<int, EInvoice.SDK.France.FrenchReportingDeliveryContext> { [0] = new(false, true, null) { DeliveryDateKnownAndDifferent = true } });
        var requiredDelivery = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckDelivery(deliveryBytes, new DateOnly(2027, 9, 1), deliveryEvidence);
        var deliveryComposite = EInvoice.SDK.France.FrenchTransactionReporting15Composite.Check(deliveryBytes, new DateOnly(2027, 9, 1), true, [], null, null, null, null, null, deliveryEvidence);
        var missingDeliveryDate = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckDeliveryDate(deliveryBytes, deliveryEvidence);
        CheckFrench(missingDeliveryDate.Issues.Any(i => i.Rule == "FR-PPF-G1-38") && deliveryComposite.Issues.Any(i => i.Rule == "FR-PPF-G1-38"),
              "French reporting requires a known different delivery date or invoice period");
        var earlyDelivery = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckDelivery(deliveryBytes, new DateOnly(2027, 8, 31), deliveryEvidence);
        var unknownDelivery = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckDelivery(deliveryBytes, new DateOnly(2027, 9, 1), null);
        CheckFrench(requiredDelivery.Issues.Any(i => i.Rule == "FR-PPF-G6-30") && deliveryComposite.Issues.Any(i => i.Rule == "FR-PPF-G6-30") && earlyDelivery.Complete && earlyDelivery.Issues.Count == 0 && !unknownDelivery.Complete,
              "French reporting requires a differing goods delivery address from the target date with explicit context");
        var serviceTransactionBytes = Encoding.UTF8.GetBytes(transactionTotalsXml.Replace("<CategoryCode>TLB1</CategoryCode>", "<CategoryCode>TPS1</CategoryCode>"));
        var serviceTransactionHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(serviceTransactionBytes));
        var serviceVatEvidence = new EInvoice.SDK.France.FrenchReportingVatOptionEvidence(serviceTransactionHash, new Dictionary<int, EInvoice.SDK.France.FrenchReportingVatOptionContext> { [1] = new(true, true) });
        var missingVatOption = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckVatOption(serviceTransactionBytes, serviceVatEvidence);
        var missingVatOptionComposite = EInvoice.SDK.France.FrenchTransactionReporting15Composite.Check(serviceTransactionBytes, new DateOnly(2026, 12, 11), true, [], null, null, null, null, serviceVatEvidence);
        var unknownVatOptionLater = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckVatOption(serviceTransactionBytes, null);
        var wrongVatEvidence = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckVatOption(serviceTransactionBytes, serviceVatEvidence with { InputSha256 = new string('0', 64) });
        CheckFrench(missingVatOption.Issues.Any(i => i.Rule == "FR-PPF-G1-67") && missingVatOptionComposite.Issues.Any(i => i.Rule == "FR-PPF-G1-67") && !unknownVatOptionLater.Complete && !wrongVatEvidence.Complete,
              "French aggregate reporting checks the VAT-on-debits option using report-bound business evidence");
        var taxCurrencyBytes = Encoding.UTF8.GetBytes(transactionTotalsXml);
        var taxCurrencyHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(taxCurrencyBytes));
        var taxCurrencyEvidence = new EInvoice.SDK.France.FrenchReportingTaxCurrencyEvidence(taxCurrencyHash, new Dictionary<int, string> { [0] = "EUR", [1] = "EUR" });
        var correctTaxCurrency = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckTaxCurrency(taxCurrencyBytes, taxCurrencyEvidence);
        var wrongTaxCurrency = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckTaxCurrency(taxCurrencyBytes, taxCurrencyEvidence with { CurrencyByGroup = new Dictionary<int, string> { [0] = "USD", [1] = "EUR" } });
        var unboundTaxCurrency = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckTaxCurrency(taxCurrencyBytes, taxCurrencyEvidence with { InputSha256 = new string('0', 64) });
        CheckFrench(correctTaxCurrency.Complete && correctTaxCurrency.Issues.Count == 0 && wrongTaxCurrency.Issues.Any(i => i.Rule == "FR-PPF-G6-23") && !unboundTaxCurrency.Complete,
              "French reporting checks tax-total currency using evidence bound to the exact report");
        var reportingCurrencyDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"currency":["EUR","USD"],"country":["FR","DE"],"noteSubject":["AAB","TXD"]}}""");
        var reportingCurrencies = EInvoice.SDK.France.French15CodeLists.Load(reportingCurrencyDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(reportingCurrencyDescriptor)));
        var knownPaymentCurrency = EInvoice.SDK.France.FrenchPaymentReporting15Validator.CheckCurrencies(Encoding.UTF8.GetBytes(paymentCompositeXml), reportingCurrencies);
        var invalidPaymentCurrencyXml = Encoding.UTF8.GetBytes(paymentCompositeXml.Replace("<CurrencyCode>EUR</CurrencyCode>", "<CurrencyCode>ZZZ</CurrencyCode>"));
        var invalidPaymentCurrency = EInvoice.SDK.France.FrenchPaymentReporting15Composite.Check(invalidPaymentCurrencyXml, new DateOnly(2026, 12, 11), null, null, null, reportingCurrencies);
        var unavailablePaymentCurrencyList = EInvoice.SDK.France.FrenchPaymentReporting15Validator.CheckCurrencies(Encoding.UTF8.GetBytes(paymentCompositeXml), null);
        CheckFrench(knownPaymentCurrency.Complete && knownPaymentCurrency.Issues.Count == 0 && invalidPaymentCurrency.Outcome == "rejected" &&
            invalidPaymentCurrency.Issues.Any(i => i.Rule == "FR-PPF-G1-10") && !unavailablePaymentCurrencyList.Complete,
            "French payment reporting validates present currency codes against a trusted list");
        var supportedCurrencies = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckCurrencies(Encoding.UTF8.GetBytes(transactionTotalsXml), reportingCurrencies);
        var noteXml = transactionTotalsXml.Replace("<CurrencyCode>EUR</CurrencyCode>", "<CurrencyCode>EUR</CurrencyCode><IncludedNote><Subject>AAB</Subject><Content>Payment note</Content></IncludedNote>");
        var trustedNote = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckNoteSubjects(Encoding.UTF8.GetBytes(noteXml), reportingCurrencies);
        var invalidNote = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckNoteSubjects(Encoding.UTF8.GetBytes(noteXml.Replace("<Subject>AAB</Subject>", "<Subject>ZZZ</Subject>")), reportingCurrencies);
        var taxableEntityNote = noteXml.Replace("<Subject>AAB</Subject><Content>Payment note</Content>", "<Subject>TXD</Subject><Content>Membre d'un assujetti unique</Content>");
        var validTaxableEntityNote = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckNoteSubjects(Encoding.UTF8.GetBytes(taxableEntityNote), reportingCurrencies);
        var invalidTaxableEntityNote = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckNoteSubjects(Encoding.UTF8.GetBytes(taxableEntityNote.Replace("Membre d'un assujetti unique", "incorrect")), reportingCurrencies);
        CheckFrench(validTaxableEntityNote.Complete && validTaxableEntityNote.Issues.Count == 0 && invalidTaxableEntityNote.Issues.Any(i => i.Rule == "FR-PPF-G1-52"),
              "French reporting validates the TXD taxable-entity wording");
        var lineNoteXml = transactionTotalsXml.Replace("</Invoice>", "<Line><Note><Code>AAB</Code><Comment>Line note</Comment></Note></Line></Invoice>");
        var validLineNote = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckNoteSubjects(Encoding.UTF8.GetBytes(lineNoteXml), reportingCurrencies);
        var invalidLineNote = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckNoteSubjects(Encoding.UTF8.GetBytes(lineNoteXml.Replace("<Code>AAB</Code>", "<Code>ZZZ</Code>")), reportingCurrencies);
        var unknownLineNote = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckNoteSubjects(Encoding.UTF8.GetBytes(lineNoteXml), null);
        CheckFrench(validLineNote.Complete && validLineNote.Issues.Count == 0 && invalidLineNote.Issues.Any(i => i.Rule == "FR-PPF-G1-52") && !unknownLineNote.Complete,
              "French reporting checks line note subjects against a trusted list");
        var duplicateNoteSubject = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckNoteSubjects(Encoding.UTF8.GetBytes(noteXml.Replace("<Subject>AAB</Subject>", "<Subject>AAB</Subject><Subject>AAB</Subject>")), reportingCurrencies);
        CheckFrench(duplicateNoteSubject.Issues.Any(i => i.Rule == "FR-PPF-G1-51"), "French reporting rejects multiple subject codes on one note");
        var unknownNote = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckNoteSubjects(Encoding.UTF8.GetBytes(noteXml), null);
        CheckFrench(trustedNote.Complete && trustedNote.Issues.Count == 0 && invalidNote.Issues.Any(i => i.Rule == "FR-PPF-G1-52") && !unknownNote.Complete,
              "French reporting checks invoice note subject codes against a trusted list");
        var badCurrency = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckCurrencies(Encoding.UTF8.GetBytes(transactionTotalsXml.Replace("<CurrencyCode>EUR</CurrencyCode>", "<CurrencyCode>ZZZ</CurrencyCode>")), reportingCurrencies);
        var missingCurrencyList = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckCurrencies(Encoding.UTF8.GetBytes(transactionTotalsXml), null);
        CheckFrench(supportedCurrencies.Complete && supportedCurrencies.Issues.Count == 0 && badCurrency.Issues.Any(i => i.Rule == "FR-PPF-G1-10") && !missingCurrencyList.Complete,
              "French reporting validates currencies only against an explicitly trusted list");
        var duplicateEvidenceXml = transactionTotalsXml.Replace("<ID>INV-1</ID>", "<ID>INV-1</ID><IssueDate>20261210</IssueDate>");
        var priorInvoiceLater = new EInvoice.SDK.France.FrenchInvoiceIdentity("INV-1", 2026, "987654321");
        var duplicateHistory = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckDuplicates(Encoding.UTF8.GetBytes(duplicateEvidenceXml), true, [priorInvoiceLater]);
        var differentYearHistory = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckDuplicates(Encoding.UTF8.GetBytes(duplicateEvidenceXml), true, [priorInvoiceLater with { InvoiceYear = 2025 }]);
        var absentHistory = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckDuplicates(Encoding.UTF8.GetBytes(duplicateEvidenceXml), true, null);
        var transactionCompositeXml = duplicateEvidenceXml.Replace("<Report>", "<Report><ReportDocument><Id>REPORT-1</Id><IssueDateTime><DateTimeString>20261210120000</DateTimeString></IssueDateTime><TypeCode>IN</TypeCode><Sender><Id schemeId=\"0002\">987654321</Id><Name>Sender</Name><RoleCode>SE</RoleCode></Sender><Issuer><Id schemeId=\"0002\">987654321</Id><Name>Issuer</Name><RoleCode>SE</RoleCode></Issuer></ReportDocument>")
            .Replace("<TransactionsReport>", "<TransactionsReport><ReportPeriod><StartDate>20261201</StartDate><EndDate>20261209</EndDate></ReportPeriod>")
            .Replace("<Transactions><TransactionsCurrency>", "<Transactions><Date>20261209</Date><TransactionsCurrency>")
            .Replace("<BusinessProcess><ID>B1</ID>", "<BusinessProcess><ID>B1</ID><TypeID>urn.cpro.gouv.fr:1p0:ereporting</TypeID>")
            .Replace("<Seller><CompanyId", "<Seller><PostalAddress><CountryId>FR</CountryId></PostalAddress><CompanyId")
            .Replace("<Buyer><CompanyId", "<Buyer><PostalAddress><CountryId>DE</CountryId></PostalAddress><CompanyId")
            .Replace("<TaxExclusiveAmount>20</TaxExclusiveAmount><TaxAmount>4</TaxAmount>", "<TaxExclusiveAmount>20</TaxExclusiveAmount><TaxAmount CurrencyCode=\"EUR\">4</TaxAmount>");
        var validCountry = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckCountries(Encoding.UTF8.GetBytes(transactionCompositeXml), reportingCurrencies);
        var foreignXml = Encoding.UTF8.GetBytes(transactionCompositeXml.Replace("schemeId=\"0002\">987654321", "schemeId=\"0227\">USExample Company"));
        var foreignFacts = new EInvoice.SDK.France.FrenchReportingForeignEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(foreignXml)),
            new Dictionary<int, EInvoice.SDK.France.FrenchReportingForeignContext> { [0] = new(new("US", "Example Company"), null) });
        var validForeign = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckForeignIdentifiers(foreignXml, foreignFacts);
        var invalidForeign = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckForeignIdentifiers(foreignXml, foreignFacts with
        { ByGroup = new Dictionary<int, EInvoice.SDK.France.FrenchReportingForeignContext> { [0] = new(new("US", "Other Company"), null) } });
        var unknownForeign = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckForeignIdentifiers(foreignXml, null);
        CheckFrench(validForeign.Complete && validForeign.Issues.Count == 0 && invalidForeign.Issues.Any(i => i.Rule == "FR-PPF-G2-19") && !unknownForeign.Complete,
              "French reporting checks foreign party identifiers against report-bound source facts");
        var ridetXml = Encoding.UTF8.GetBytes(transactionCompositeXml.Replace("schemeId=\"0002\">987654321", "schemeId=\"0228\">123456789"));
        var ridetEvidence = new EInvoice.SDK.France.FrenchReportingForeignEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(ridetXml)),
            new Dictionary<int, EInvoice.SDK.France.FrenchReportingForeignContext>()) { RegistryMatches = new Dictionary<string, bool> { ["0228:123456789"] = true } };
        var validRidet = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckForeignIdentifiers(ridetXml, ridetEvidence);
        var invalidRidet = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckForeignIdentifiers(ridetXml, ridetEvidence with { RegistryMatches = new Dictionary<string, bool> { ["0228:123456789"] = false } });
        var unknownRidet = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckForeignIdentifiers(ridetXml, null);
        CheckFrench(validRidet.Complete && validRidet.Issues.Count == 0 && invalidRidet.Issues.Any(i => i.Rule == "FR-PPF-G2-19") && !unknownRidet.Complete,
              "French reporting checks RIDET identifiers against report-bound registry evidence");
        var badCountry = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckCountries(Encoding.UTF8.GetBytes(transactionCompositeXml.Replace("<CountryId>FR</CountryId>", "<CountryId>ZZ</CountryId>")), reportingCurrencies);
        var noCountryList = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckCountries(Encoding.UTF8.GetBytes(transactionCompositeXml), null);
        CheckFrench(validCountry.Complete && validCountry.Issues.Count == 0 && badCountry.Issues.Any(i => i.Rule == "FR-PPF-G2-01") && !noCountryList.Complete,
              "French reporting checks country codes against a trusted list");
        var transactionComposite = EInvoice.SDK.France.FrenchTransactionReporting15Composite.Check(Encoding.UTF8.GetBytes(transactionCompositeXml), new DateOnly(2026, 12, 11), true, []);
        var invalidTransactionComposite = EInvoice.SDK.France.FrenchTransactionReporting15Composite.Check(Encoding.UTF8.GetBytes(transactionCompositeXml.Replace("<TaxPercent>20</TaxPercent>", "<TaxPercent>19</TaxPercent>")), new DateOnly(2026, 12, 11), true, []);
        var invalidTransmissionComposite = EInvoice.SDK.France.FrenchTransactionReporting15Composite.Check(Encoding.UTF8.GetBytes(transactionCompositeXml.Replace("<TypeCode>IN</TypeCode>", "")), new DateOnly(2026, 12, 11), true, []);
        var compositeBytes = Encoding.UTF8.GetBytes(transactionCompositeXml);
        var compositeTaxEvidence = new EInvoice.SDK.France.FrenchReportingTaxCurrencyEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(compositeBytes)), new Dictionary<int, string> { [0] = "EUR", [1] = "USD" });
        var taxCurrencyComposite = EInvoice.SDK.France.FrenchTransactionReporting15Composite.Check(compositeBytes, new DateOnly(2026, 12, 11), true, [], null, null, compositeTaxEvidence);
        var schemaCheckedComposite = EInvoice.SDK.France.FrenchTransactionReporting15Composite.Check(compositeBytes, new DateOnly(2026, 12, 11), true, [], null, null, null, reportSchema);
        var schemaRejectedComposite = EInvoice.SDK.France.FrenchTransactionReporting15Composite.Check(compositeBytes, new DateOnly(2026, 12, 11), true, [], null, null, null, validator);
        var transactionDated = EInvoice.SDK.France.FrenchTransactionReporting15Composite.Check(compositeBytes, new DateOnly(2026, 12, 11), true, [], null, null, null, boundedReportSchema.WithAssessmentDate(new DateOnly(2026, 12, 1)));
        var transactionUndated = EInvoice.SDK.France.FrenchTransactionReporting15Composite.Check(compositeBytes, new DateOnly(2026, 12, 11), true, [], null, null, null, boundedReportSchema);
        CheckFrench(transactionDated.SelectedSchemaChecked && !transactionUndated.SelectedSchemaChecked, "French transaction reporting uses its selected schema assessment date");
        CheckFrench(schemaCheckedComposite.SelectedSchemaChecked && schemaCheckedComposite.Outcome == "incomplete" && !schemaRejectedComposite.SelectedSchemaChecked && schemaRejectedComposite.Issues.Any(i => i.Stage == "schema-selection"),
              "French transaction reporting applies the selected schema to the captured input");
        CheckFrench(taxCurrencyComposite.Outcome == "rejected" && taxCurrencyComposite.Issues.Any(i => i.Rule == "FR-PPF-G6-23"),
              "French transaction reporting composite applies report-bound tax currency evidence");
        CheckFrench(transactionComposite.Outcome == "incomplete" && !transactionComposite.FullCoverageEstablished && transactionComposite.InputSha256.Length == 64 &&
              invalidTransactionComposite.Outcome == "rejected" && invalidTransactionComposite.Issues.Any(i => i.Rule == "FR-PPF-G1-24"),
              "French transaction reporting combines selected checks without claiming full conformance");
        CheckFrench(invalidTransmissionComposite.Outcome == "rejected" && invalidTransmissionComposite.Issues.Any(i => i.Rule == "BR-FR-EREP-01"),
              "A missing transmission type remains a reporting rejection");
        CheckFrench(duplicateHistory.Issues.Any(i => i.Rule == "FR-PPF-G1-42") && differentYearHistory.Complete && differentYearHistory.Issues.Count == 0 && !absentHistory.Complete,
              "French reporting checks seller invoice identities against explicit prior accepted evidence and year");
        var badNumber = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckNumbers(Encoding.UTF8.GetBytes(transactionTotalsXml.Replace("<TaxExclusiveAmount>20</TaxExclusiveAmount>", "<TaxExclusiveAmount>20.001</TaxExclusiveAmount>")));
        var signedNineteenDigits = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckNumbers(Encoding.UTF8.GetBytes(transactionTotalsXml.Replace("<TaxExclusiveAmount>20</TaxExclusiveAmount>", "<TaxExclusiveAmount>-1234567890123456789</TaxExclusiveAmount>")));
        CheckFrench(badNumber.Issues.Any(i => i.Rule == "FR-PPF-G1-14") && signedNineteenDigits.Issues.Any(i => i.Rule == "FR-PPF-G1-14"), "French reporting checks amount precision and counts the sign towards its length");
        var combinedAggregateReport = EInvoice.SDK.France.FrenchTransactionReporting15Validator.Check(Encoding.UTF8.GetBytes(transactionTotalsXml.Replace("</Report>", "<PaymentsReport><Transactions /></PaymentsReport></Report>")));
        CheckFrench(combinedAggregateReport.Issues.Any(i => i.Rule == "FR-PPF-G6-29"), "French aggregated transactions and payments must use separate transmissions");
        const string creditReport = """<Report><TransactionsReport><Invoice><TypeCode>381</TypeCode><Line><ReferencedDocument><ID>OLD</ID><IssueDate>20261201</IssueDate></ReferencedDocument></Line></Invoice></TransactionsReport></Report>""";
        var creditRefs = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckReferences(Encoding.UTF8.GetBytes(creditReport));
        var missingCreditRefs = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckReferences(Encoding.UTF8.GetBytes(creditReport.Replace("<IssueDate>20261201</IssueDate>", "")));
        var correctionRefs = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckReferences(Encoding.UTF8.GetBytes(creditReport.Replace("381", "384")));
        CheckFrench(creditRefs.Complete && creditRefs.Issues.Count == 0 && missingCreditRefs.Issues.Any(i => i.Rule == "FR-PPF-G1-32") && correctionRefs.Issues.Any(i => i.Rule == "FR-PPF-G1-32"),
              "French reporting requires a dated header or per-line credit reference and a header reference for corrections");
        var emptyCredit = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckReferences(Encoding.UTF8.GetBytes("<Report><TransactionsReport><Invoice><TypeCode>381</TypeCode></Invoice></TransactionsReport></Report>"));
        CheckFrench(emptyCredit.Issues.Any(i => i.Rule == "FR-PPF-G1-32"), "French credit without header reference or lines is rejected");
        const string reportingTaxCases = """<Report><TransactionsReport><Invoice><TypeCode>380</TypeCode><AllowanceCharge ChargeIndicator="true"><TaxCategoryCode>S</TaxCategoryCode></AllowanceCharge><TaxSubTotal><TaxCategory><Code>S</Code><TaxExemptionReasonCode>VATEX-FR-CNWVAT</TaxExemptionReasonCode></TaxCategory></TaxSubTotal></Invoice></TransactionsReport></Report>""";
        var taxCases = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckTaxDetails(Encoding.UTF8.GetBytes(reportingTaxCases));
        var taxAllowed = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckTaxDetails(Encoding.UTF8.GetBytes(reportingTaxCases.Replace(">380<", ">381<").Replace("<TaxCategoryCode>S</TaxCategoryCode>", "<TaxCategoryCode>S</TaxCategoryCode><TaxPercent>20</TaxPercent>")));
        CheckFrench(taxCases.Issues.Any(i => i.Rule == "FR-PPF-G6-19") && taxCases.Issues.Any(i => i.Rule == "FR-PPF-G6-21") && !taxAllowed.Issues.Any(i => i.Rule is "FR-PPF-G6-19" or "FR-PPF-G6-21"), "French charge rates and credit-only exemption codes are checked");
        const string missingSubtotals = """<Report><TransactionsReport><Invoice><AllowanceCharge ChargeIndicator="true"><TaxPercent>99</TaxPercent></AllowanceCharge></Invoice></TransactionsReport></Report>""";
        var adjustmentRate = EInvoice.SDK.France.FrenchTransactionReporting15Validator.Check(Encoding.UTF8.GetBytes(missingSubtotals));
        CheckFrench(adjustmentRate.Issues.Any(i => i.Rule == "FR-PPF-G1-24"), "French reporting validates adjustment rates without tax subtotals");
        var mixedBlocks = EInvoice.SDK.France.FrenchPaymentReporting15Validator.Check(Encoding.UTF8.GetBytes(paymentCompositeXml.Replace("</Report>", "<TransactionsReport /></Report>")), new DateOnly(2026, 12, 11));
        CheckFrench(mixedBlocks.Issues.Any(i => i.Rule == "FR-PPF-G6-29"), "French transaction and payment report blocks must be separate even without aggregate groups");
        const string invoicePeriods = """<Report><TransactionsReport><Invoice><IssueDate>20261201</IssueDate><InvoicePeriod><StartDate>20261202</StartDate><EndDate>20261201</EndDate></InvoicePeriod><Line><InvoicePeriod><StartDate>20261204</StartDate><EndDate>20261203</EndDate></InvoicePeriod></Line></Invoice></TransactionsReport></Report>""";
        var reversedInvoicePeriods = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckDates(Encoding.UTF8.GetBytes(invoicePeriods), new DateOnly(2026, 12, 11));
        var validInvoicePeriods = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckDates(Encoding.UTF8.GetBytes(invoicePeriods.Replace("20261202", "20261201").Replace("20261204", "20261203")), new DateOnly(2026, 12, 11));
        CheckFrench(reversedInvoicePeriods.Issues.Count(i => i.Rule == "FR-PPF-G6-20") == 2 && !validInvoicePeriods.Issues.Any(i => i.Rule == "FR-PPF-G6-20"), "French header and line invoice periods permit equal dates but reject reversed dates");
        const string invoiceContextXml = """<Report><TransactionsReport><Invoice><TypeCode>386</TypeCode></Invoice></TransactionsReport></Report>""";
        var invoiceContextBytes = Encoding.UTF8.GetBytes(invoiceContextXml);
        var invoiceContextHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(invoiceContextBytes));
        var invoiceFactsLater = new EInvoice.SDK.France.FrenchReportingInvoiceContextEvidence(invoiceContextHash, new Dictionary<int, EInvoice.SDK.France.FrenchReportingInvoiceContext> { [0] = new(true, true, true) });
        var contextualErrors = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckInvoiceContext(invoiceContextBytes, new DateOnly(2026, 9, 1), invoiceFactsLater);
        var earlierContext = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckInvoiceContext(invoiceContextBytes, new DateOnly(2026, 8, 31), invoiceFactsLater);
        var unknownContext = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckInvoiceContext(invoiceContextBytes, new DateOnly(2026, 9, 1), null);
        var mismatchedContext = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckInvoiceContext(invoiceContextBytes, new DateOnly(2026, 9, 1), invoiceFactsLater with { InputSha256 = new string('0', 64) });
        CheckFrench(contextualErrors.Issues.Any(i => i.Rule == "FR-PPF-G1-18") && contextualErrors.Issues.Any(i => i.Rule == "FR-PPF-G1-44") && contextualErrors.Issues.Any(i => i.Rule == "FR-PPF-G6-11") &&
              !earlierContext.Issues.Any(i => i.Rule == "FR-PPF-G6-11") && !unknownContext.Complete && !mismatchedContext.Complete && !mismatchedContext.Issues.Any(i => i.Severity == "error"),
              "French invoice business evidence checks advance dates and VAT options at the applicable date and must match the report");
        var completeInvoiceContextBytes = Encoding.UTF8.GetBytes(invoiceContextXml.Replace("</Invoice>", "<DueDate>20261205</DueDate><TaxDueDateTypeCode>5</TaxDueDateTypeCode></Invoice>"));
        var completeInvoiceFacts = invoiceFactsLater with { InputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(completeInvoiceContextBytes)) };
        var completeInvoiceContext = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckInvoiceContext(completeInvoiceContextBytes, new DateOnly(2026, 12, 11), completeInvoiceFacts);
        var contextComposite = EInvoice.SDK.France.FrenchTransactionReporting15Composite.Check(invoiceContextBytes, new DateOnly(2026, 9, 1), null, null, null, null, null, null, null, null, null, null, invoiceFactsLater);
        CheckFrench(completeInvoiceContext.Complete && completeInvoiceContext.Issues.Count == 0 && contextComposite.Outcome == "rejected" && contextComposite.Issues.Any(i => i.Rule == "FR-PPF-G1-18"),
              "French invoice context accepts supplied required fields and participates in the composite");
        var noObligationFacts = invoiceFactsLater with { ByGroup = new Dictionary<int, EInvoice.SDK.France.FrenchReportingInvoiceContext> { [0] = new(false, false, false) } };
        var noObligations = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckInvoiceContext(invoiceContextBytes, new DateOnly(2026, 9, 1), noObligationFacts);
        CheckFrench(noObligations.Complete && noObligations.Issues.Count == 0, "French invoice context does not require fields when authenticated facts make them optional");
        const string multiDeliveryXml = """<Report><TransactionsReport><Invoice><Line><Delivery><Location><LineOne>A</LineOne><CityName>B</CityName><PostalZone>C</PostalZone><CountryId>FR</CountryId></Location></Delivery></Line><Line><Delivery><Location><LineOne>D</LineOne><CityName>E</CityName><CountryId>FR</CountryId></Location></Delivery></Line></Invoice></TransactionsReport></Report>""";
        var multiDeliveryBytes = Encoding.UTF8.GetBytes(multiDeliveryXml);
        var multiDeliveryFacts = new EInvoice.SDK.France.FrenchReportingDeliveryEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(multiDeliveryBytes)), new Dictionary<int, EInvoice.SDK.France.FrenchReportingDeliveryContext> { [0] = new(false, true, null) { LocationLineIndexes = new int?[] { 0, 1 } } });
        var multiDelivery = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckDelivery(multiDeliveryBytes, new DateOnly(2027, 9, 1), multiDeliveryFacts);
        var repeatedDelivery = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckDelivery(multiDeliveryBytes, new DateOnly(2027, 9, 1), multiDeliveryFacts with { ByGroup = new Dictionary<int, EInvoice.SDK.France.FrenchReportingDeliveryContext> { [0] = new(false, true, null) { LocationLineIndexes = new int?[] { 0, 0 } } } });
        var earlyDeliveryLater = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckDelivery(multiDeliveryBytes, new DateOnly(2027, 8, 31), multiDeliveryFacts);
        CheckFrench(multiDelivery.Issues.Count(i => i.Rule == "FR-PPF-G6-30") == 1 && !repeatedDelivery.Complete && !repeatedDelivery.Issues.Any(i => i.Severity == "error") && earlyDeliveryLater.Complete && earlyDeliveryLater.Issues.Count == 0,
              "French reporting checks each selected delivery line and rejects ambiguous selectors after the threshold");
        const string ecoReport = """<Report><TransactionsReport><Invoice><IncludedNote><Subject>BLU</Subject><Content>Other tax</Content></IncludedNote><Line><Note><Code>BLU</Code><Comment>Eco-contribution DEEE</Comment></Note></Line></Invoice></TransactionsReport></Report>""";
        var ecoBytes = Encoding.UTF8.GetBytes(ecoReport);
        var ecoFacts = new EInvoice.SDK.France.FrenchReportingEcoNoteEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(ecoBytes)), new Dictionary<int, bool> { [0] = true, [1] = true });
        var ecoBad = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckEcoNotes(ecoBytes, ecoFacts);
        var ecoOtherTax = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckEcoNotes(ecoBytes, ecoFacts with { IsEnvironmentalTaxByNote = new Dictionary<int, bool> { [0] = false, [1] = true } });
        var ecoUnknown = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckEcoNotes(ecoBytes, null);
        var ecoWrongHash = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckEcoNotes(ecoBytes, ecoFacts with { InputSha256 = new string('0', 64) });
        CheckFrench(ecoBad.Issues.Count(i => i.Rule == "FR-PPF-G1-52") == 1 && ecoOtherTax.Complete && ecoOtherTax.Issues.Count == 0 && !ecoUnknown.Complete && !ecoWrongHash.Complete,
              "French BLU note wording applies only to authenticated environmental-tax notes at header and line level");
        const string numberingReport = """<Report><TransactionsReport><Invoice><ID>AGENT-42</ID></Invoice></TransactionsReport></Report>""";
        var numberingBytes = Encoding.UTF8.GetBytes(numberingReport);
        var numberingFacts = new EInvoice.SDK.France.FrenchReportingNumberingEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(numberingBytes)), new Dictionary<int, EInvoice.SDK.France.FrenchReportingNumberingContext> { [0] = new(true, "AGENT-", true) });
        var numberingOk = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckNumbering(numberingBytes, numberingFacts);
        var numberingBad = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckNumbering(numberingBytes, numberingFacts with { ByGroup = new Dictionary<int, EInvoice.SDK.France.FrenchReportingNumberingContext> { [0] = new(true, "OTHER-", false) } });
        var numberingUnknown = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckNumbering(numberingBytes, numberingFacts with { ByGroup = new Dictionary<int, EInvoice.SDK.France.FrenchReportingNumberingContext> { [0] = new(true, null, null) } });
        var numberingMismatch = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckNumbering(numberingBytes, numberingFacts with { InputSha256 = new string('0', 64) });
        CheckFrench(numberingOk.Complete && numberingOk.Issues.Count == 0 && numberingBad.Issues.Count(i => i.Rule == "FR-PPF-G1-42") == 2 && !numberingUnknown.Complete && !numberingMismatch.Complete,
              "French reporting checks mandated numbering roots and authenticated statutory compliance without inferring missing facts");
        const string legalReport = """<Report><TransactionsReport><Invoice><Seller><CompanyId>123456789</CompanyId></Seller></Invoice></TransactionsReport></Report>""";
        var legalBytes = Encoding.UTF8.GetBytes(legalReport);
        var legalRequirements = new Dictionary<string, bool> { ["TT-201"] = true, ["TT-33"] = true, ["TT-34"] = false, ["TT-36"] = false, ["TT-38"] = false, ["TT-41"] = false, ["TT-42"] = false, ["TT-43"] = false };
        var legalEvidence = new EInvoice.SDK.France.FrenchReportingLegalFieldsEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(legalBytes)), new Dictionary<int, EInvoice.SDK.France.FrenchReportingLegalFieldsContext> { [0] = new(true, legalRequirements) });
        var legalMissing = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckLegalHeaderFields(legalBytes, new DateOnly(2026, 9, 1), legalEvidence);
        var legalEarly = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckLegalHeaderFields(legalBytes, new DateOnly(2026, 8, 31), legalEvidence);
        var legalUnknown = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckLegalHeaderFields(legalBytes, new DateOnly(2026, 9, 1), null);
        var legalMismatch = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckLegalHeaderFields(legalBytes, new DateOnly(2026, 9, 1), legalEvidence with { InputSha256 = new string('0', 64) });
        CheckFrench(legalMissing.Complete && legalMissing.Issues.Count(i => i.Rule == "FR-PPF-G6-14") == 1 && legalEarly.Complete && legalEarly.Issues.Count == 0 && !legalUnknown.Complete && !legalMismatch.Complete,
              "French reporting checks authenticated international B2B header obligations from their effective date");
        const string legalOccurrencesXml = """<Report><TransactionsReport><Invoice><IncludedNote><Subject>AAI</Subject><Content>First</Content></IncludedNote><IncludedNote><Subject>AAB</Subject></IncludedNote><ReferencedDocument><ID>PREV</ID></ReferencedDocument><TaxSubTotal><TaxCategory><TaxExemptionReason>Reason</TaxExemptionReason></TaxCategory></TaxSubTotal><AllowanceCharge ChargeIndicator="false"/><Line><Note><Code>AAI</Code></Note></Line></Invoice></TransactionsReport></Report>""";
        var legalOccurrenceBytes = Encoding.UTF8.GetBytes(legalOccurrencesXml);
        var legalOccurrenceContext = new EInvoice.SDK.France.FrenchReportingLegalFieldsContext(true, null) { Occurrences2026Complete = true, Occurrences2027Complete = true, RequiredOccurrences = new EInvoice.SDK.France.FrenchReportingLegalOccurrence[] { new("TT-27", 1), new("TT-30", 0), new("TG-16"), new("TT-59", 0), new("TT-31", 0), new("TG-20", 0), new("TG-21", 0), new("TT-61-1", 0, 0) } };
        var legalOccurrenceEvidence = new EInvoice.SDK.France.FrenchReportingLegalFieldsEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(legalOccurrenceBytes)), new Dictionary<int, EInvoice.SDK.France.FrenchReportingLegalFieldsContext> { [0] = legalOccurrenceContext });
        var legalOccurrences2026 = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckLegalOccurrences(legalOccurrenceBytes, new DateOnly(2026, 9, 1), legalOccurrenceEvidence);
        var legalOccurrences2027 = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckLegalOccurrences(legalOccurrenceBytes, new DateOnly(2027, 9, 1), legalOccurrenceEvidence);
        var incompleteOccurrences = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckLegalOccurrences(legalOccurrenceBytes, new DateOnly(2027, 9, 1), legalOccurrenceEvidence with { ByGroup = new Dictionary<int, EInvoice.SDK.France.FrenchReportingLegalFieldsContext> { [0] = legalOccurrenceContext with { Occurrences2027Complete = null } } });
        var duplicateOccurrences = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckLegalOccurrences(legalOccurrenceBytes, new DateOnly(2027, 9, 1), legalOccurrenceEvidence with { ByGroup = new Dictionary<int, EInvoice.SDK.France.FrenchReportingLegalFieldsContext> { [0] = legalOccurrenceContext with { RequiredOccurrences = new EInvoice.SDK.France.FrenchReportingLegalOccurrence[] { new("TT-30", 0), new("TT-30", 0) } } } });
        CheckFrench(legalOccurrences2026.Issues.Count(i => i.Rule == "FR-PPF-G6-14") == 3 && !legalOccurrences2026.Issues.Any(i => i.Rule == "FR-PPF-G6-15") && legalOccurrences2027.Issues.Count(i => i.Rule == "FR-PPF-G6-15") == 3 && !incompleteOccurrences.Complete && !duplicateOccurrences.Complete,
              "French reporting checks individually required repeated notes, references, groups and adjustments at the applicable effective date");
        var ambiguousLegalBytes = Encoding.UTF8.GetBytes(legalOccurrencesXml.Replace("<ID>PREV</ID>", "<ID>PREV</ID><ID>OTHER</ID>"));
        var ambiguousLegal = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckLegalOccurrences(ambiguousLegalBytes, new DateOnly(2026, 9, 1), legalOccurrenceEvidence with { InputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(ambiguousLegalBytes)) });
        CheckFrench(!ambiguousLegal.Complete && !ambiguousLegal.Issues.Any(i => i.Rule == "FR-PPF-G6-14" && i.Message.Contains("TT-30", StringComparison.Ordinal)), "French reporting leaves duplicate occurrence fields ambiguous");
        const string reportDatesXml = """<Report><TransactionsReport><Invoice><IssueDate>20261210</IssueDate><ReferencedDocument><IssueDate>20261201</IssueDate></ReferencedDocument><Line><ReferencedDocument><IssueDate>20261130</IssueDate></ReferencedDocument></Line></Invoice><Transactions><Date>20261209</Date></Transactions></TransactionsReport></Report>""";
        var datesValid = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckDates(Encoding.UTF8.GetBytes(reportDatesXml), new DateOnly(2026, 12, 11));
        var datesFuture = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckDates(Encoding.UTF8.GetBytes(reportDatesXml.Replace("20261130", "20270101")), new DateOnly(2026, 12, 11));
        var datesMalformed = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckDates(Encoding.UTF8.GetBytes(reportDatesXml.Replace("20261209", "2026-12-09")), new DateOnly(2026, 12, 11));
        var futureDueDate = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckDates(Encoding.UTF8.GetBytes(reportDatesXml.Replace("<IssueDate>20261210</IssueDate>", "<IssueDate>20261210</IssueDate><DueDate>20270110</DueDate>")), new DateOnly(2026, 12, 11));
        var invalidDeliveryDate = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckDates(Encoding.UTF8.GetBytes(reportDatesXml.Replace("<IssueDate>20261210</IssueDate>", "<IssueDate>20261210</IssueDate><Delivery><Date>2026-12-12</Date></Delivery>")), new DateOnly(2026, 12, 11));
        CheckFrench(futureDueDate.Complete && !futureDueDate.Issues.Any(i => i.Rule == "FR-PPF-G1-07") && invalidDeliveryDate.Issues.Any(i => i.Rule == "FR-PPF-G1-09"),
              "French reporting validates due and delivery date formats without treating future due dates as late issuance");
        CheckFrench(datesValid.Complete && datesValid.Issues.Count == 0 && datesFuture.Issues.Any(i => i.Rule == "FR-PPF-G1-07") && datesMalformed.Issues.Any(i => i.Rule == "FR-PPF-G1-09"),
              "French transaction reporting checks invoice, reference and aggregate dates against the control date");
        var badTransactionTotals = EInvoice.SDK.France.FrenchTransactionReporting15Validator.Check(Encoding.UTF8.GetBytes(transactionTotalsXml.Replace("20.01", "20.02")));
        var missingCurrencyTotals = EInvoice.SDK.France.FrenchTransactionReporting15Validator.Check(Encoding.UTF8.GetBytes(transactionTotalsXml.Replace("<CurrencyCode>EUR</CurrencyCode>", "")));
        var missingReportBuyer = EInvoice.SDK.France.FrenchTransactionReporting15Validator.Check(Encoding.UTF8.GetBytes(transactionTotalsXml.Replace("<Buyer><CompanyId schemeId=\"0002\">123456789</CompanyId><TaxRegistrationId qualifyingId=\"VAT\">FR123</TaxRegistrationId></Buyer>", "")));
        var missingReportVat = EInvoice.SDK.France.FrenchTransactionReporting15Validator.Check(Encoding.UTF8.GetBytes(transactionTotalsXml.Replace("<TaxRegistrationId qualifyingId=\"VAT\">FR123</TaxRegistrationId>", "")));
        CheckFrench(missingReportVat.Issues.Any(i => i.Rule == "FR-PPF-G2-33"), "French reporting requires VAT identification for SIREN and intra-EU schemes");
        var invalidReportParty = EInvoice.SDK.France.FrenchTransactionReporting15Validator.Check(Encoding.UTF8.GetBytes(transactionTotalsXml.Replace("987654321", "987")));
        var invalidTransactionCategory = EInvoice.SDK.France.FrenchTransactionReporting15Validator.Check(Encoding.UTF8.GetBytes(transactionTotalsXml.Replace("<CategoryCode>TLB1</CategoryCode>", "<CategoryCode>OTHER</CategoryCode>")));
        CheckFrench(invalidTransactionCategory.Issues.Any(i => i.Rule == "FR-PPF-G1-68"), "French aggregate reporting checks the transaction category");
        var invalidReportRate = EInvoice.SDK.France.FrenchTransactionReporting15Validator.Check(Encoding.UTF8.GetBytes(transactionTotalsXml.Replace("<TaxPercent>20</TaxPercent>", "<TaxPercent>19</TaxPercent>")));
        var equivalentReportRate = EInvoice.SDK.France.FrenchTransactionReporting15Validator.Check(Encoding.UTF8.GetBytes(transactionTotalsXml.Replace("<Percent>20</Percent>", "<Percent>20.00</Percent>")));
        CheckFrench(invalidReportRate.Issues.Any(i => i.Rule == "FR-PPF-G1-24") && !equivalentReportRate.Issues.Any(i => i.Rule == "FR-PPF-G1-24"),
              "French reporting checks VAT rates for invoice breakdowns and aggregated transactions");
        var invalidReportType = EInvoice.SDK.France.FrenchTransactionReporting15Validator.Check(Encoding.UTF8.GetBytes(transactionTotalsXml.Replace("<TypeCode>380</TypeCode>", "<TypeCode>999</TypeCode>")));
        var invalidReportFramework = EInvoice.SDK.France.FrenchTransactionReporting15Validator.Check(Encoding.UTF8.GetBytes(transactionTotalsXml.Replace("<BusinessProcess><ID>B1</ID>", "<BusinessProcess><ID>B8</ID>")));
        var invalidFinalAdvance = EInvoice.SDK.France.FrenchTransactionReporting15Validator.Check(Encoding.UTF8.GetBytes(transactionTotalsXml.Replace("<BusinessProcess><ID>B1</ID>", "<BusinessProcess><ID>B4</ID>").Replace("<TypeCode>380</TypeCode>", "<TypeCode>386</TypeCode>")));
        CheckFrench(invalidFinalAdvance.Issues.Any(i => i.Rule == "FR-PPF-G1-60"), "French reporting rejects final-invoice frameworks for advance invoice types");
        CheckFrench(invalidReportFramework.Issues.Any(i => i.Rule == "FR-PPF-G1-02"), "French reporting requires a framework permitted for individual invoice reporting");
        CheckFrench(invalidReportType.Issues.Any(i => i.Rule == "FR-PPF-G1-01"), "French reporting rejects unsupported invoice types");
        var invalidReportReference = EInvoice.SDK.France.FrenchTransactionReporting15Validator.Check(Encoding.UTF8.GetBytes(transactionTotalsXml.Replace("<ID>INV-1</ID>", "<ID>INV-1</ID><ReferencedDocument><ID>INV@1</ID></ReferencedDocument>")));
        var invalidLineReportReference = EInvoice.SDK.France.FrenchTransactionReporting15Validator.Check(Encoding.UTF8.GetBytes(transactionTotalsXml.Replace("</MonetaryTotal>", "</MonetaryTotal><Line><ReferencedDocument><ID>INV@1</ID></ReferencedDocument></Line>")));
        CheckFrench(invalidLineReportReference.Issues.Any(i => i.Rule == "FR-PPF-G1-05"), "French reporting validates prior invoice identifiers on lines");
        CheckFrench(invalidReportReference.Issues.Any(i => i.Rule == "FR-PPF-G1-05"), "French reporting validates invoice reference identifiers");
        CheckFrench(invalidReportParty.Issues.Any(i => i.Rule == "FR-PPF-G2-19"), "French reporting validates seller and buyer identifier schemes and lengths");
        var foreignVatReport = transactionTotalsXml.Replace("schemeId=\"0002\">987654321", "schemeId=\"0223\">DE123456789")
            .Replace("qualifyingId=\"VAT\">FR987", "qualifyingId=\"VAT\">DE123456789");
        var equalForeignVat = EInvoice.SDK.France.FrenchTransactionReporting15Validator.Check(Encoding.UTF8.GetBytes(foreignVatReport));
        var differentForeignVat = EInvoice.SDK.France.FrenchTransactionReporting15Validator.Check(Encoding.UTF8.GetBytes(foreignVatReport.Replace("qualifyingId=\"VAT\">DE123456789", "qualifyingId=\"VAT\">DE999999999")));
        CheckFrench(!equalForeignVat.Issues.Any(i => i.Rule == "FR-PPF-G2-19") && differentForeignVat.Issues.Any(i => i.Rule == "FR-PPF-G2-19"),
              "French reporting checks EU party identifiers against their VAT identifiers");
        CheckFrench(missingReportBuyer.Issues.Any(i => i.Rule == "FR-PPF-G6-28"), "French invoice reporting requires a buyer identifier");
        var pricedReport = transactionTotalsXml.Replace("</MonetaryTotal>", "</MonetaryTotal><Line><Price><PriceAmount>9.000000</PriceAmount><AllowanceChargeAmount>1</AllowanceChargeAmount><AllowanceChargeBaseAmount>10</AllowanceChargeBaseAmount></Price></Line>");
        var negativeReportPrice = EInvoice.SDK.France.FrenchTransactionReporting15Validator.CheckNumbers(Encoding.UTF8.GetBytes(pricedReport.Replace("9.000000", "-9.000000")));
        CheckFrench(!negativeReportPrice.Complete && !negativeReportPrice.Issues.Any(i => i.Rule == "FR-PPF-G1-16" && i.Severity == "error"),
              "French reporting leaves contradictory negative-price guidance incomplete");
        var validReportPrice = EInvoice.SDK.France.FrenchTransactionReporting15Validator.Check(Encoding.UTF8.GetBytes(pricedReport));
        var invalidReportPrice = EInvoice.SDK.France.FrenchTransactionReporting15Validator.Check(Encoding.UTF8.GetBytes(pricedReport.Replace("9.000000", "8.98")));
        var missingExemption = EInvoice.SDK.France.FrenchTransactionReporting15Validator.Check(Encoding.UTF8.GetBytes(transactionTotalsXml.Replace("<Code>S</Code>", "<Code>E</Code>")));
        var completeExemption = EInvoice.SDK.France.FrenchTransactionReporting15Validator.Check(Encoding.UTF8.GetBytes(transactionTotalsXml.Replace("<Code>S</Code>", "<Code>E</Code><TaxExemptionReason>Exempt</TaxExemptionReason><TaxExemptionReasonCode>NR</TaxExemptionReasonCode>")));
        CheckFrench(missingExemption.Issues.Any(i => i.Rule == "FR-PPF-G1-40") && completeExemption.Complete && !completeExemption.Issues.Any(i => i.Rule == "FR-PPF-G1-40"),
              "French transaction reporting requires an exemption code and reason for category E");
        CheckFrench(validReportPrice.Complete && !validReportPrice.Issues.Any(i => i.Rule == "FR-PPF-G1-55") &&
              invalidReportPrice.Issues.Any(i => i.Rule == "FR-PPF-G1-55"), "French transaction reporting checks gross, net and adjusted prices");
        CheckFrench(transactionTotals.Complete && transactionTotals.Issues.Count == 0 &&
              badTransactionTotals.Issues.Any(i => i.Rule == "FR-PPF-G1-53") && !missingCurrencyTotals.Complete,
              "French transaction reporting checks G1.53 for invoices and aggregated transactions without assuming currency");
        var paymentCompositeBad = EInvoice.SDK.France.FrenchPaymentReporting15Composite.Check(Encoding.UTF8.GetBytes(paymentCompositeXml.Replace("<TaxPercent>20</TaxPercent>", "<TaxPercent>19</TaxPercent>")), new DateOnly(2026, 12, 11));
        CheckFrench(paymentComposite.Outcome == "incomplete" && !paymentComposite.FullCoverageEstablished && paymentComposite.InputSha256.Length == 64 &&
              paymentCompositeBad.Outcome == "rejected" && paymentCompositeBad.Issues.Any(i => i.Rule == "FR-PPF-G1-24"),
              "French payment reporting combines selected rules without claiming full conformance");
        var reportingBad = EInvoice.SDK.France.FrenchReporting15Supplement.Check(new("PAPPF_123", "CO", "CO", "0002", "123456789", "SE"));
        CheckFrench(reportingOk.Complete && reportingOk.Issues.Count == 0 && reportingBad.Issues.Any(i => i.Rule == "BR-FR-EREP-01") && reportingBad.Issues.Any(i => i.Rule == "BR-FR-EREP-03"), "French reporting checks use the transmission context");
        FrenchPaymentReporting15Tests.Run();
        FrenchReporting10InvoiceTests.Run();
        SmokeCases.France.FrenchAttachmentClassificationCases.Run(CheckFrench, new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage));
        SmokeCases.France.FrenchLineAdjustmentCases.Run(CheckFrench, new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage));
        SmokeCases.France.FrenchAdjustmentCodeCases.Run(CheckFrench);
        SmokeCases.France.FrenchAdjustmentMeaningCases.Run(CheckFrench, new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage));
        SmokeCases.France.FrenchPriceChangeCases.Run(CheckFrench, new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage));
        SmokeCases.France.FrenchVatInclusiveAdjustmentCases.Run(CheckFrench, new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage));
        SmokeCases.France.FrenchVatInclusiveTotalCases.Run(CheckFrench, new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage));
        SmokeCases.France.FrenchLineVatRateCases.Run(CheckFrench, new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage));
        SmokeCases.France.FrenchDocumentVatRateCases.Run(CheckFrench, new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage));
        SmokeCases.France.FrenchVatCategoryBreakdownCases.Run(CheckFrench, new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage));
        SmokeCases.France.FrenchVatPresenceCases.Run(CheckFrench, new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage));
        SmokeCases.France.FrenchVatIdentifiersCases.Run(CheckFrench, new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage));
        SmokeCases.France.FrenchOutsideScopeCases.Run(CheckFrench, new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage));
        SmokeCases.France.FrenchStandardVatCalculationCases.Run(CheckFrench, new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage));
        SmokeCases.France.FrenchStandardVatTaxableSumCases.Run(CheckFrench, new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage));
        SmokeCases.France.FrenchInvoice14AmountCases.Run(CheckFrench);
        SmokeCases.France.FrenchRoutingAmbiguityCases.Run(CheckFrench);
        SmokeCases.France.FrenchChorusScopeCases.Run(CheckFrench, new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage));
        SmokeCases.France.FrenchVatBreakdownCases.Run(CheckFrench, new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage));
        SmokeCases.France.FrenchZeroVatPriceCases.Run(CheckFrench, new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage));
        SmokeCases.France.FrenchEffectivePriceCases.Run(CheckFrench);
        SmokeCases.France.FrenchAddressMappingCases.Run(CheckFrench);
        SmokeCases.France.FrenchLineDetailsCases.Run(CheckFrench, new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage));
        SmokeCases.France.FrenchLineCalculationCases.Run(CheckFrench, new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage));
        SmokeCases.France.FrenchCorrectionCases.Run(CheckFrench);
        SmokeCases.France.FrenchVatInclusiveCases.Run(CheckFrench, new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage));
        var codeDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"endpointScheme":["0002","0251"]}}""");
        var codeHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(codeDescriptor));
        var codes = EInvoice.SDK.France.French15CodeLists.Load(codeDescriptor, codeHash);
        var duplicateListDescriptor = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(codeDescriptor).Replace("\"endpointScheme\":[\"0002\",\"0251\"]", "\"endpointScheme\":[\"0002\"],\"endpointScheme\":[\"0251\"]"));
        var duplicateListRejected = false;
        try { EInvoice.SDK.France.French15CodeLists.Load(duplicateListDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(duplicateListDescriptor))); }
        catch (InvalidDataException) { duplicateListRejected = true; }
        CheckFrench(duplicateListRejected, "French code-list descriptors reject duplicate list names even with a matching hash");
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
        var cdarDescriptorLater = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"invoiceType":["380"],"currency":["EUR"]}}""");
        const string b2gRefusal = """<r:CrossDomainAcknowledgementAndResponse xmlns:r="urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocument><a:SenderTradeParty><a:GlobalID schemeID="0238">9999</a:GlobalID></a:SenderTradeParty></r:ExchangedDocument><r:AcknowledgementDocument><a:ReferenceReferencedDocument><a:ProcessConditionCode>210</a:ProcessConditionCode><a:SpecifiedDocumentStatus><a:ReasonCode>RETRAIT_MAN_SERV</a:ReasonCode><a:IncludedNote><a:Content>Explanation</a:Content></a:IncludedNote></a:SpecifiedDocumentStatus></a:ReferenceReferencedDocument></r:AcknowledgementDocument></r:CrossDomainAcknowledgementAndResponse>""";
        var b2gValid = EInvoice.SDK.France.FrenchCdarB2gRefusalReasons.Check(Encoding.UTF8.GetBytes(b2gRefusal), true);
        var nestedB2gXml = b2gRefusal.Replace("<a:ProcessConditionCode>210</a:ProcessConditionCode>", "").Replace("<a:SpecifiedDocumentStatus>", "<a:SpecifiedDocumentStatus><a:ProcessConditionCode>210</a:ProcessConditionCode>");
        var nestedB2g = EInvoice.SDK.France.FrenchCdarB2gRefusalReasons.Check(Encoding.UTF8.GetBytes(nestedB2gXml), true);
        var conflictingB2g = EInvoice.SDK.France.FrenchCdarB2gRefusalReasons.Check(Encoding.UTF8.GetBytes(b2gRefusal.Replace("<a:SpecifiedDocumentStatus>", "<a:SpecifiedDocumentStatus><a:ProcessConditionCode>213</a:ProcessConditionCode>")), true);
        var historicalB2g = EInvoice.SDK.France.FrenchCdarB2gRefusalReasons.Check(Encoding.UTF8.GetBytes(b2gRefusal.Replace("<a:ProcessConditionCode>210</a:ProcessConditionCode>", "<a:ProcessConditionCode>212</a:ProcessConditionCode>").Replace("<a:SpecifiedDocumentStatus>", "<a:SpecifiedDocumentStatus><a:ProcessConditionCode>210</a:ProcessConditionCode>")), true);
        CheckFrench(!nestedB2g.Complete && !nestedB2g.Issues.Any(i => i.Severity == "error") &&
              conflictingB2g.Issues.Any(i => i.Rule == "BR-FR-CDV-CL-09" && i.Severity == "error") && !historicalB2g.Complete,
              "French B2G checks use detail status without inferring the sender of an unbound or historical event");
        var b2gUnknown = EInvoice.SDK.France.FrenchCdarB2gRefusalReasons.Check(Encoding.UTF8.GetBytes(b2gRefusal), null);
        var b2gMissingNote = EInvoice.SDK.France.FrenchCdarB2gRefusalReasons.Check(Encoding.UTF8.GetBytes(b2gRefusal.Replace("<a:IncludedNote><a:Content>Explanation</a:Content></a:IncludedNote>", "")), true);
        const string b2gReason = "<a:ReasonCode>RETRAIT_MAN_SERV</a:ReasonCode>";
        var excessiveB2gReasons = EInvoice.SDK.France.FrenchCdarB2gRefusalReasons.Check(Encoding.UTF8.GetBytes(b2gRefusal.Replace(b2gReason, string.Concat(Enumerable.Repeat(b2gReason, 10001)))), true);
        CheckFrench(b2gValid.Complete && b2gValid.Issues.Count == 0 && !b2gUnknown.Complete && b2gMissingNote.Issues.Any(i => i.Rule == "BR-FR-CDV-CL-09" && i.Severity == "error"),
              "French B2G refusal reasons require established context and explanatory notes");
        var b2gExtraId = EInvoice.SDK.France.FrenchCdarB2gRefusalReasons.Check(Encoding.UTF8.GetBytes(b2gRefusal.Replace("<a:GlobalID schemeID=\"0238\">9999</a:GlobalID>", "<a:GlobalID schemeID=\"0002\">other</a:GlobalID><a:GlobalID schemeID=\"0238\">9999</a:GlobalID>")), true);
        var b2gMixedNote = EInvoice.SDK.France.FrenchCdarB2gRefusalReasons.Check(Encoding.UTF8.GetBytes(b2gRefusal.Replace("<a:Content>Explanation</a:Content>", "<a:Content><a:Value>Explanation</a:Value></a:Content>")), true);
        var historicalB2gNoNote = EInvoice.SDK.France.FrenchCdarB2gRefusalReasons.Check(Encoding.UTF8.GetBytes(b2gRefusal.Replace("<a:ProcessConditionCode>210</a:ProcessConditionCode>", "<a:ProcessConditionCode>212</a:ProcessConditionCode>").Replace("<a:SpecifiedDocumentStatus>", "<a:SpecifiedDocumentStatus><a:ProcessConditionCode>210</a:ProcessConditionCode>").Replace("<a:IncludedNote><a:Content>Explanation</a:Content></a:IncludedNote>", "")), true);
        CheckFrench(b2gExtraId.Complete && b2gExtraId.Issues.Count == 0 && !b2gMixedNote.Complete &&
              !b2gMixedNote.Issues.Any(i => i.Severity == "error") && !historicalB2gNoNote.Complete &&
              historicalB2gNoNote.Issues.Any(i => i.Severity == "error" && i.Rule == "BR-FR-CDV-CL-09"),
              "French B2G reason checks handle other identifier schemes, ambiguous notes and historical note requirements");
        CheckFrench(!excessiveB2gReasons.Complete, "French B2G refusal checks bound the number of examined reasons");
        var cdarCodes = EInvoice.SDK.France.French15CodeLists.Load(cdarDescriptorLater, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(cdarDescriptorLater)));
        var partySchemeDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"partyIdentifierScheme":["0002","0238"],"endpointScheme":["EM"],"country":["FR"]}}""");
        var partySchemes = EInvoice.SDK.France.French15CodeLists.Load(partySchemeDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(partySchemeDescriptor)));
        var partySchemeXml = cdar.Replace("<a:GlobalID>issuer-1</a:GlobalID>", "<a:GlobalID schemeID=\"0002\">issuer-1</a:GlobalID>")
            .Replace("<a:GlobalID>123456789</a:GlobalID>", "<a:GlobalID schemeID=\"0002\">123456789</a:GlobalID>")
            .Replace("</a:RecipientTradeParty></r:ExchangedDocument>", "<a:URIUniversalCommunication><a:URIID schemeID=\"EM\">endpoint</a:URIID></a:URIUniversalCommunication></a:RecipientTradeParty></r:ExchangedDocument>");
        var partySchemeOk = EInvoice.SDK.France.FrenchCdar15PartyIdentifiers.Check(Encoding.UTF8.GetBytes(partySchemeXml), partySchemes);
        var partySchemeMissing = EInvoice.SDK.France.FrenchCdar15PartyIdentifiers.Check(Encoding.UTF8.GetBytes(cdar), partySchemes);
        var partySchemeBad = EInvoice.SDK.France.FrenchCdar15PartyIdentifiers.Check(Encoding.UTF8.GetBytes(partySchemeXml.Replace("schemeID=\"EM\"", "schemeID=\"BAD\"")), partySchemes);
        var partySchemeUnknown = EInvoice.SDK.France.FrenchCdar15PartyIdentifiers.Check(Encoding.UTF8.GetBytes(partySchemeXml), null);
        CheckFrench(partySchemeOk.Complete && partySchemeOk.Issues.Count == 0 &&
              partySchemeMissing.Issues.Any(i => i.Rule == "AFNOR-1.5-CARDINALITY-MDT-37") &&
              partySchemeBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-endpointScheme") && !partySchemeUnknown.Complete,
              "French CDAR party schemes require mapped identifiers and trusted ICD and EAS lists");
        var badCdarCountry = partySchemeXml.Replace("</a:RecipientTradeParty></r:ExchangedDocument>", "<a:PostalTradeAddress><a:CountryID>ZZ</a:CountryID></a:PostalTradeAddress></a:RecipientTradeParty></r:ExchangedDocument>");
        CheckFrench(EInvoice.SDK.France.FrenchCdar15PartyIdentifiers.Check(Encoding.UTF8.GetBytes(badCdarCountry), partySchemes).Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-country") &&
              !EInvoice.SDK.France.FrenchCdar15PartyIdentifiers.Check(Encoding.UTF8.GetBytes(badCdarCountry.Replace(">ZZ<", ">FR<")), partySchemes).Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-country"),
              "French CDAR recipient countries use the trusted country list");
        var publicPartyXml = partySchemeXml.Replace("schemeID=\"0002\">issuer-1", "schemeID=\"0002\">123456789");
        var publicPartyOk = EInvoice.SDK.France.FrenchCdar15PartyIdentifiers.CheckPublicInvoiceSiren(Encoding.UTF8.GetBytes(publicPartyXml), true);
        var publicPartyTwice = EInvoice.SDK.France.FrenchCdar15PartyIdentifiers.CheckPublicInvoiceSiren(Encoding.UTF8.GetBytes(publicPartyXml.Replace("<a:GlobalID schemeID=\"0002\">123456789</a:GlobalID></a:IssuerTradeParty>", "<a:GlobalID schemeID=\"0002\">123456789</a:GlobalID><a:GlobalID schemeID=\"0002\">987654321</a:GlobalID></a:IssuerTradeParty>")), true);
        var publicPartyBadCode = EInvoice.SDK.France.FrenchCdar15PartyIdentifiers.CheckPublicInvoiceSiren(Encoding.UTF8.GetBytes(publicPartyXml.Replace("schemeID=\"0002\">123456789", "schemeID=\"0009\">123456789")), true);
        CheckFrench(publicPartyOk.Complete && publicPartyOk.Issues.Count == 0 &&
              publicPartyTwice.Issues.Any(i => i.Rule == "FR-PPF-G7-17") &&
              publicPartyBadCode.Issues.Any(i => i.Rule == "FR-PPF-G1-73") &&
              !EInvoice.SDK.France.FrenchCdar15PartyIdentifiers.CheckPublicInvoiceSiren(Encoding.UTF8.GetBytes(cdar), false).Issues.Any(),
              "French public-platform invoice references have one seller SIREN and permitted party identifiers");
        var publicB2g = publicPartyXml.Replace("schemeID=\"0002\">123456789</a:GlobalID><a:RoleCode>SE", "schemeID=\"0009\">12345678901234</a:GlobalID><a:RoleCode>SE");
        var b2gIssuerOk = EInvoice.SDK.France.FrenchCdar15PartyIdentifiers.CheckPublicIssuerContext(Encoding.UTF8.GetBytes(publicB2g), true, true);
        var b2gIssuerBad = EInvoice.SDK.France.FrenchCdar15PartyIdentifiers.CheckPublicIssuerContext(Encoding.UTF8.GetBytes(publicPartyXml), true, true);
        var b2gIssuerUnknown = EInvoice.SDK.France.FrenchCdar15PartyIdentifiers.CheckPublicIssuerContext(Encoding.UTF8.GetBytes(publicB2g), true, null);
        CheckFrench(b2gIssuerOk.Complete && b2gIssuerOk.Issues.Count == 0 &&
              b2gIssuerBad.Issues.Any(i => i.Rule == "FR-PPF-G6-26" && i.Severity == "error") && !b2gIssuerUnknown.Complete,
              "French public-platform B2G issuer SIRET uses authenticated invoice context");
        var cdarCodeOk = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(cdar), cdarCodes);
        var cdarCodeBad = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(cdar.Replace("currencyID=\"EUR\"", "currencyID=\"ZZZ\"")), cdarCodes);
        CheckFrench(cdarCodeOk.Complete && cdarCodeOk.Issues.Count == 0 && cdarCodeBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-currency"), "French CDAR currency uses the trusted code list");
        var reasonDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"cdarReason210B2B":["COMMON"],"cdarReason210B2G":["COMMON","B2G"],"cdarReason207":["DISPUTE"],"cdarReason213":["COMMON","EMIT","RECV"],"cdarReason213Emission":["COMMON","EMIT"],"cdarReason213Reception":["COMMON","RECV"]}}""");
        var reasonCodes = EInvoice.SDK.France.French15CodeLists.Load(reasonDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(reasonDescriptor)));
        var inconsistentReasons = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"cdarReason213":["EXTRA"],"cdarReason213Emission":["EMIT"],"cdarReason213Reception":["RECV"]}}""");
        var inconsistentReasonsRejected = false;
        try { EInvoice.SDK.France.French15CodeLists.Load(inconsistentReasons, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(inconsistentReasons))); }
        catch (InvalidDataException) { inconsistentReasonsRejected = true; }
        CheckFrench(inconsistentReasonsRejected, "French CDAR reason descriptors reject an inconsistent rejection-direction union");
        var sharedReason = Encoding.UTF8.GetBytes(b2gRefusal.Replace("RETRAIT_MAN_SERV", "COMMON"));
        var sharedB2g = EInvoice.SDK.France.FrenchCdarB2gRefusalReasons.Check(sharedReason, true, reasonCodes);
        var sharedB2b = EInvoice.SDK.France.FrenchCdarB2gRefusalReasons.Check(sharedReason, false, reasonCodes);
        var sharedUnknown = EInvoice.SDK.France.FrenchCdarB2gRefusalReasons.Check(sharedReason, null, reasonCodes);
        var sharedNoList = EInvoice.SDK.France.FrenchCdarB2gRefusalReasons.Check(sharedReason, true);
        CheckFrench(sharedB2g.Complete && sharedB2g.Issues.Count == 0 &&
              sharedB2b.Issues.Any(i => i.Rule == "BR-FR-CDV-CL-09" && i.Severity == "error") &&
              !sharedUnknown.Complete && !sharedNoList.Complete,
              "French B2G refusal checks bind trusted shared codes to the invoice context");
        const string cdarReason = """<r:CrossDomainAcknowledgementAndResponse xmlns:r="urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocument><a:SenderTradeParty><a:GlobalID schemeID="0238">9999</a:GlobalID></a:SenderTradeParty></r:ExchangedDocument><r:AcknowledgementDocument><a:ReferenceReferencedDocument><a:ProcessConditionCode>210</a:ProcessConditionCode><a:SpecifiedDocumentStatus><a:ReasonCode>B2G</a:ReasonCode></a:SpecifiedDocumentStatus></a:ReferenceReferencedDocument></r:AcknowledgementDocument></r:CrossDomainAcknowledgementAndResponse>""";
        var reasonOk = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(cdarReason), reasonCodes);
        var conflictingReasonStatus = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(cdarReason.Replace("<a:SpecifiedDocumentStatus>", "<a:SpecifiedDocumentStatus><a:ProcessConditionCode>213</a:ProcessConditionCode>")), reasonCodes);
        CheckFrench(conflictingReasonStatus.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-cdarReason213"),
              "French CDAR checks historical reasons against their own status list");
        var historicRejection = cdarReason.Replace("<a:SpecifiedDocumentStatus>", "<a:SpecifiedDocumentStatus><a:ProcessConditionCode>213</a:ProcessConditionCode>").Replace(">B2G<", ">EMIT<");
        CheckFrench(!EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(historicRejection), reasonCodes, true).Complete,
              "French CDAR does not infer a historical rejection direction from the current message");
        var reasonBad = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(cdarReason.Replace(">B2G<", ">UNKNOWN<")), reasonCodes);
        var reasonUnknown = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(cdarReason.Replace("<a:GlobalID schemeID=\"0238\">9999</a:GlobalID>", "")), reasonCodes);
        var reasonEmpty = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(cdarReason.Replace(">9999<", "><")), reasonCodes);
        CheckFrench(reasonOk.Complete && reasonOk.Issues.Count == 0 && reasonBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-cdarReason210B2G") && !reasonUnknown.Complete && !reasonEmpty.Complete,
              "French CDAR reason codes respect status and explicit B2G context");
        var duplicateSenderId = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(cdarReason.Replace("<a:GlobalID schemeID=\"0238\">9999</a:GlobalID>", "<a:GlobalID schemeID=\"0238\">9999</a:GlobalID><a:GlobalID schemeID=\"0238\">9999</a:GlobalID>")), reasonCodes);
        var mixedSenderId = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(cdarReason.Replace(">9999</a:GlobalID>", "><a:Value>9999</a:Value></a:GlobalID>")), reasonCodes);
        var mixedReasonCode = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(cdarReason.Replace("<a:ReasonCode>B2G</a:ReasonCode>", "<a:ReasonCode><a:Value>B2G</a:Value></a:ReasonCode>")), reasonCodes);
        CheckFrench(duplicateSenderId.Complete && !mixedSenderId.Complete && !mixedReasonCode.Complete &&
              !duplicateSenderId.Issues.Any(i => i.Severity == "error") && !mixedSenderId.Issues.Any(i => i.Severity == "error") && !mixedReasonCode.Issues.Any(i => i.Severity == "error"),
              "French CDAR accepts repeated sender identifiers but does not infer scalar values from mixed XML");
        var asymmetricDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"cdarReason210B2B":["COMMON","B2B"],"cdarReason210B2G":["COMMON","B2G"]}}""");
        var asymmetricLists = EInvoice.SDK.France.French15CodeLists.Load(asymmetricDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(asymmetricDescriptor)));
        var noSenderReason = cdarReason.Replace("<a:GlobalID schemeID=\"0238\">9999</a:GlobalID>", "");
        var noSenderCommon = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(noSenderReason.Replace(">B2G<", ">COMMON<")), asymmetricLists);
        var noSenderB2b = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(noSenderReason.Replace(">B2G<", ">B2B<")), asymmetricLists);
        var noSenderInvalid = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(noSenderReason.Replace(">B2G<", ">INVALID<")), asymmetricLists);
        CheckFrench(noSenderCommon.Complete && noSenderCommon.Issues.Count == 0 && !noSenderB2b.Complete &&
              noSenderInvalid.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-cdarReason210B2B"),
              "French CDAR without sender evidence compares both refusal lists before deciding");
        var reasonStatusDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"cdarReasonStatuses":["200","206","207","208","210","213","221","501"]}}""");
        var reasonStatusLists = EInvoice.SDK.France.French15CodeLists.Load(reasonStatusDescriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(reasonStatusDescriptor)));
        var unsupportedReasonStatus = cdarReason.Replace(">210<", ">205<");
        var knownEmptyStatus = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(unsupportedReasonStatus), reasonStatusLists);
        var olderStatusDescriptor = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(unsupportedReasonStatus), reasonCodes);
        CheckFrench(knownEmptyStatus.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-cdarReasonStatuses") && !olderStatusDescriptor.Complete,
              "French CDAR rejects reasons for statuses absent from a trusted reason table and leaves older descriptors incomplete");
        var historicalXml = cdarReason.Replace("<a:ReferenceReferencedDocument>", "<a:ReferenceReferencedDocument><a:IssuerAssignedID>inv-history</a:IssuerAssignedID>")
            .Replace(">210</a:ProcessConditionCode>", ">212</a:ProcessConditionCode>")
            .Replace("<a:SpecifiedDocumentStatus>", "<a:SpecifiedDocumentStatus><a:SequenceNumeric>1</a:SequenceNumeric><a:ProcessConditionCode>210</a:ProcessConditionCode>");
        var historyBytes = Encoding.UTF8.GetBytes(historicalXml);
        var historyEvent = new EInvoice.SDK.France.FrenchCdar15ReasonEventEvidence("inv-history", "1", "B2G", SenderIsB2gPlatform: true, InvoiceIsB2g: true);
        var historyEvidence = new EInvoice.SDK.France.FrenchCdar15ReasonEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(historyBytes)), [historyEvent]);
        var historicalWithEvidence = EInvoice.SDK.France.French15CodeListChecks.Check(historyBytes, reasonCodes, null, historyEvidence);
        var historicalB2gEvidence = EInvoice.SDK.France.FrenchCdarB2gRefusalReasons.Check(historyBytes, null, reasonCodes, historyEvidence);
        var historicalNoEvidence = EInvoice.SDK.France.French15CodeListChecks.Check(historyBytes, reasonCodes);
        CheckFrench(historicalWithEvidence.Complete && historicalWithEvidence.Issues.Count == 0 && historicalB2gEvidence.Complete &&
              !historicalNoEvidence.Complete, "French CDAR binds historical refusal sender and B2G context to the detail");
        var repeatedStatusXml = historicalXml.Replace("<a:ProcessConditionCode>212</a:ProcessConditionCode>", "<a:ProcessConditionCode>210</a:ProcessConditionCode>");
        var repeatedStatusBytes = Encoding.UTF8.GetBytes(repeatedStatusXml);
        var repeatedHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(repeatedStatusBytes));
        var repeatedCurrent = new EInvoice.SDK.France.FrenchCdar15ReasonEvidence(repeatedHash, [historyEvent with { IsCurrentStatus = true }]);
        var repeatedHistory = new EInvoice.SDK.France.FrenchCdar15ReasonEvidence(repeatedHash, [historyEvent with { IsCurrentStatus = false, SenderIsB2gPlatform = false }]);
        var repeatedUnknown = EInvoice.SDK.France.French15CodeListChecks.Check(repeatedStatusBytes, reasonCodes);
        var repeatedCurrentResult = EInvoice.SDK.France.French15CodeListChecks.Check(repeatedStatusBytes, reasonCodes, null, repeatedCurrent);
        var repeatedHistoricalResult = EInvoice.SDK.France.French15CodeListChecks.Check(repeatedStatusBytes, reasonCodes, null, repeatedHistory);
        var repeatedB2gUnknown = EInvoice.SDK.France.FrenchCdarB2gRefusalReasons.Check(repeatedStatusBytes, true, reasonCodes);
        CheckFrench(!repeatedUnknown.Complete && !repeatedB2gUnknown.Complete && repeatedCurrentResult.Complete && repeatedCurrentResult.Issues.Count == 0 &&
              repeatedHistoricalResult.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-cdarReason210B2B"),
              "French CDAR does not infer a repeated refusal event's sender from the current message");
        var historyRejectionBytes = Encoding.UTF8.GetBytes(historicalXml.Replace(">210</a:ProcessConditionCode>", ">213</a:ProcessConditionCode>").Replace(">B2G</a:ReasonCode>", ">EMIT</a:ReasonCode>"));
        var historyRejectionEvent = new EInvoice.SDK.France.FrenchCdar15ReasonEventEvidence("inv-history", "1", "EMIT", RejectedAtEmission: true);
        var historyRejectionEvidence = new EInvoice.SDK.France.FrenchCdar15ReasonEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(historyRejectionBytes)), [historyRejectionEvent]);
        var historyRejectedAtEmission = EInvoice.SDK.France.French15CodeListChecks.Check(historyRejectionBytes, reasonCodes, false, historyRejectionEvidence);
        var historyRejectedAtReception = EInvoice.SDK.France.French15CodeListChecks.Check(historyRejectionBytes, reasonCodes, true,
            historyRejectionEvidence with { Events = [historyRejectionEvent with { RejectedAtEmission = false }] });
        CheckFrench(historyRejectedAtEmission.Complete && historyRejectedAtEmission.Issues.Count == 0 &&
              historyRejectedAtReception.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-cdarReason213Reception"),
              "French CDAR selects historical rejection direction from evidence for that event");
        var sameRejectionBytes = Encoding.UTF8.GetBytes(historicalXml.Replace("<a:ProcessConditionCode>212</a:ProcessConditionCode>", "<a:ProcessConditionCode>213</a:ProcessConditionCode>")
            .Replace("<a:ProcessConditionCode>210</a:ProcessConditionCode>", "<a:ProcessConditionCode>213</a:ProcessConditionCode>").Replace(">B2G</a:ReasonCode>", ">EMIT</a:ReasonCode>"));
        var sameRejectionHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(sameRejectionBytes));
        var sameRejectionUnknown = EInvoice.SDK.France.French15CodeListChecks.Check(sameRejectionBytes, reasonCodes, true);
        var sameRejectionEvidence = new EInvoice.SDK.France.FrenchCdar15ReasonEvidence(sameRejectionHash,
            [new EInvoice.SDK.France.FrenchCdar15ReasonEventEvidence("inv-history", "1", "EMIT") { IsCurrentStatus = true }]);
        var sameRejectionCurrent = EInvoice.SDK.France.French15CodeListChecks.Check(sameRejectionBytes, reasonCodes, true, sameRejectionEvidence);
        CheckFrench(!sameRejectionUnknown.Complete && sameRejectionCurrent.Complete && sameRejectionCurrent.Issues.Count == 0,
              "French CDAR requires event-currentness evidence before using the message rejection direction");
        var detailReason = cdarReason.Replace("<a:ReasonCode>B2G</a:ReasonCode>", "<a:ProcessConditionCode>207</a:ProcessConditionCode><a:ReasonCode>DISPUTE</a:ReasonCode>");
        var detailReasonOk = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(detailReason), reasonCodes);
        var detailReasonBad = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(detailReason.Replace(">DISPUTE<", ">B2G<")), reasonCodes);
        CheckFrench(detailReasonOk.Complete && detailReasonOk.Issues.Count == 0 && detailReasonBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-cdarReason207"),
              "French CDAR reason list follows the detail status when present");
        var historicReason = cdarReason.Replace("<a:ProcessConditionCode>210</a:ProcessConditionCode>", "<a:ProcessConditionCode>212</a:ProcessConditionCode>")
            .Replace("<a:SpecifiedDocumentStatus>", "<a:SpecifiedDocumentStatus><a:ProcessConditionCode>210</a:ProcessConditionCode>");
        CheckFrench(!EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(historicReason), reasonCodes).Complete,
              "French historical refusal reason lists require the historical sender context");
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
        var ublQualifiedReferences = ublReferenceCodes.Replace("</cbc:ID></cac:AdditionalDocumentReference>", "</cbc:ID><cbc:DocumentTypeCode>130</cbc:DocumentTypeCode></cac:AdditionalDocumentReference>")
            .Replace("</cbc:ID></cac:DocumentReference>", "</cbc:ID><cbc:DocumentTypeCode>130</cbc:DocumentTypeCode></cac:DocumentReference>");
        var ciiQualifiedReferences = ciiReferenceCodes.Replace("<a:ReferenceTypeCode>", "<a:TypeCode>130</a:TypeCode><a:ReferenceTypeCode>");
        CheckFrench(!EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ublQualifiedReferences), referenceCodes).Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-referenceType") &&
              EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ublQualifiedReferences.Replace("schemeID=\"AFL\"", "schemeID=\"BAD\"")), referenceCodes).Issues.Count(i => i.Rule == "AFNOR-1.5-CODE-referenceType") == 2 &&
              EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ciiQualifiedReferences.Replace(">AFL<", ">BAD<")), referenceCodes).Issues.Count(i => i.Rule == "AFNOR-1.5-CODE-referenceType") == 2 &&
              !EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ublReferenceCodes.Replace("schemeID=\"AFL\"", "schemeID=\"BAD\"")), referenceCodes).Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-referenceType"),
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
        var ambiguousOnly = extensionInvoice.Replace("<cbc:ID>INV</cbc:ID>", "")
            .Replace("<cbc:DocumentTypeCode>381</cbc:DocumentTypeCode>", "<cbc:DocumentTypeCode>999</cbc:DocumentTypeCode><cbc:DocumentStatusCode>unknown</cbc:DocumentStatusCode>");
        var noDocumentId = ambiguousOnly
            .Replace("</Invoice>", "<cac:InvoiceLine><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>PRIOR</cbc:ID><cbc:DocumentTypeCode>999</cbc:DocumentTypeCode></cac:InvoiceDocumentReference></cac:BillingReference></cac:InvoiceLine></Invoice>");
        var ambiguousOnlyResult = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(ambiguousOnly), extensionCodes);
        var ambiguousLineStatus = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(noDocumentId), extensionCodes);
        CheckFrench(!ambiguousLineStatus.Complete && ambiguousLineStatus.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-invoiceType") &&
              !ambiguousLineStatus.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-lineReason") && !ambiguousOnlyResult.Complete &&
              !ambiguousOnlyResult.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-invoiceType"),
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
        const string extendedCharge = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:CustomizationID>urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr</cbc:CustomizationID><cac:AllowanceCharge><cbc:ChargeIndicator>true</cbc:ChargeIndicator><cbc:AllowanceChargeReasonCode listID="5153">AAA</cbc:AllowanceChargeReasonCode></cac:AllowanceCharge></Invoice>""";
        var extendedTaxCode = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(extendedCharge), chargeCodes);
        var ordinaryTaxCode = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(extendedCharge.Replace("extended-ctc-fr", "en16931")), chargeCodes);
        CheckFrench(extendedTaxCode.Complete && extendedTaxCode.Issues.Count == 0 && ordinaryTaxCode.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-chargeReason"), "French non-VAT tax codes are accepted only in the extended CTC profile");
        var priceCharge = extendedCharge.Replace("</Invoice>", "<cac:InvoiceLine><cac:Price><cac:AllowanceCharge><cbc:ChargeIndicator>true</cbc:ChargeIndicator><cbc:AllowanceChargeReasonCode listID=\"5153\">AAA</cbc:AllowanceChargeReasonCode></cac:AllowanceCharge></cac:Price></cac:InvoiceLine></Invoice>");
        var priceCodeOk = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(priceCharge), chargeCodes);
        var priceCodeBad = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(priceCharge.Replace("listID=\"5153\">AAA", "listID=\"5153\">INVALID")), chargeCodes);
        var priceListMissing = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(priceCharge.Replace(" listID=\"5153\"", "")), chargeCodes);
        CheckFrench(priceCodeOk.Complete && priceCodeOk.Issues.Count == 0 && priceCodeBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-nonVatTaxType") &&
              priceListMissing.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-nonVatTaxList"), "French unit-price non-VAT tax codes require the 5153 list identifier");
        const string fxPriceCharge = """<rsm:CrossIndustryInvoice xmlns:rsm="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:ram="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100" xmlns:udt="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100"><rsm:ExchangedDocumentContext><ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended</ram:ID></ram:GuidelineSpecifiedDocumentContextParameter></rsm:ExchangedDocumentContext><rsm:SupplyChainTradeTransaction><ram:IncludedSupplyChainTradeLineItem><ram:SpecifiedLineTradeAgreement><ram:GrossPriceProductTradePrice><ram:AppliedTradeAllowanceCharge><ram:ChargeIndicator><udt:Indicator>true</udt:Indicator></ram:ChargeIndicator><ram:ReasonCode listID="5153">AAA</ram:ReasonCode></ram:AppliedTradeAllowanceCharge></ram:GrossPriceProductTradePrice></ram:SpecifiedLineTradeAgreement></ram:IncludedSupplyChainTradeLineItem></rsm:SupplyChainTradeTransaction></rsm:CrossIndustryInvoice>""";
        var fxPriceOk = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(fxPriceCharge), chargeCodes);
        var fxPriceBad = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(fxPriceCharge.Replace(">AAA<", ">UNKNOWN<")), chargeCodes);
        var fxPriceMissing = EInvoice.SDK.France.French15CodeListChecks.Check(Encoding.UTF8.GetBytes(fxPriceCharge.Replace(" listID=\"5153\"", "")), chargeCodes);
        CheckFrench(fxPriceOk.Complete && fxPriceOk.Issues.Count == 0 && fxPriceBad.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-nonVatTaxType") &&
              fxPriceMissing.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-nonVatTaxList"), "Factur-X Extended checks unit-price non-VAT tax codes and list identifiers");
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
        var manyNoteFindings = EInvoice.SDK.France.FrenchNoteMeaning15.Check(Enumerable.Repeat(
            new EInvoice.SDK.France.FrenchClassifiedNote15("SUR", EInvoice.SDK.France.FrenchNoteMeaning.LegalInformation), 1001));
        CheckFrench(!manyNoteFindings.Complete && manyNoteFindings.Issues.Count == 1000 && manyNoteFindings.Issues.All(i => i.Rule == "BR-FR-07"),
            "French classified-note violations remain visible when the diagnostic limit is reached");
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
        var frenchInvoiceLimits = EInvoice.SDK.France.FrenchInvoiceIntakePolicy.DefaultInvoiceXmlLimits;
        var frenchReadLimits = EInvoice.SDK.France.FrenchInvoiceIntakePolicy.DefaultInvoiceReadLimits;
        CheckFrench(frenchInvoiceLimits.MaxBytes == 100_000_000 && frenchInvoiceLimits.MaxCharacters == 100_000_000 && frenchInvoiceLimits.MaxNodes == 4_000_000 &&
              frenchReadLimits.MaxBytes == 100_000_000 && frenchReadLimits.MaxSupportingDocumentTotalBytes == 100_000_000 && frenchReadLimits.MaxNodes == 4_000_000 &&
              EInvoice.SDK.France.FrenchInvoiceIntakePolicy.Assess(99_999_999, 0, frenchInvoiceLimits.MaxBytes) == EInvoice.SDK.France.FrenchInvoiceIntakeOutcome.WithinCapacity &&
              EInvoice.SDK.France.FrenchInvoiceIntakePolicy.Assess(80_000_000, 20_000_001, frenchInvoiceLimits.MaxBytes) == EInvoice.SDK.France.FrenchInvoiceIntakeOutcome.AboveFrenchThreshold,
              "French invoice XML defaults cover the below-threshold byte and character envelope and intake counts attachments");
        CheckFrench(EInvoice.SDK.France.FrenchInvoiceIntakePolicy.Assess(30_000_000, 10_000_000, 40_000_000) == EInvoice.SDK.France.FrenchInvoiceIntakeOutcome.WithinCapacity &&
              EInvoice.SDK.France.FrenchInvoiceIntakePolicy.Assess(30_000_000, 20_000_000, 40_000_000) == EInvoice.SDK.France.FrenchInvoiceIntakeOutcome.InsufficientCapacity &&
              EInvoice.SDK.France.FrenchInvoiceIntakePolicy.Assess(80_000_000, 20_000_001, 120_000_000) == EInvoice.SDK.France.FrenchInvoiceIntakeOutcome.AboveFrenchThreshold,
              "French invoice intake distinguishes configured capacity from the total-size threshold including attachments");
        CheckFrench(EInvoice.SDK.France.FrenchReporting15Mapping.TruncateReportingText("a\U0001F4C4b", 2) == "a\U0001F4C4" && EInvoice.SDK.France.FrenchReporting15Mapping.TruncateReportingText("abc", 0) == "", "French reporting field limits count Unicode characters");
        CheckFrench(EInvoice.SDK.France.FrenchReporting15Mapping.MapInvoiceId("987654321-123456782-F202500125") == "987654321-123456782-F202500125" &&
              EInvoice.SDK.France.FrenchReporting15Mapping.MapInvoiceId("xx\U0001F4C4" + new string('a', 18)) == "xx\U0001F4C4" + new string('a', 18) &&
              EInvoice.SDK.France.FrenchReporting15Mapping.MapCountry("FR", "97300") == "GF" &&
              EInvoice.SDK.France.FrenchReporting15Mapping.MapCountry("GP", "97100") == "FR" &&
              EInvoice.SDK.France.FrenchReporting15Mapping.MapVatDueDateCode("29", "CII") == "5" &&
              EInvoice.SDK.France.FrenchReporting15Mapping.MapVatDueDateCode("35", "UBL") == "3", "French reporting preserves identifiers and maps territories and tax due-date codes");
        var reportingFranchise = EInvoice.SDK.France.FrenchReporting15Mapping.MapVatExemption("E", "VATEX-FR-FRANCHISE", "franchise");
        CheckFrench(EInvoice.SDK.France.FrenchReporting15Mapping.IsValidReportingPartyIdentifier("0002", "123456789") &&
            !EInvoice.SDK.France.FrenchReporting15Mapping.IsValidReportingPartyIdentifier("0002", "12345678X") &&
            EInvoice.SDK.France.FrenchReporting15Mapping.IsValidReportingPartyIdentifier("0228", "1234567890") &&
            !EInvoice.SDK.France.FrenchReporting15Mapping.IsValidReportingPartyIdentifier("9999", "123456789"), "French reporting validates party identifier schemes and lengths");
        var reportingReason = EInvoice.SDK.France.FrenchReporting15Mapping.MapVatExemption("E", null, "exempt");
        var reportingCode = EInvoice.SDK.France.FrenchReporting15Mapping.MapVatExemption("E", "VATEX-TEST", null, new Dictionary<string, string> { ["VATEX-TEST"] = "verified description" });
        var missingVatexDescription = false;
        try { EInvoice.SDK.France.FrenchReporting15Mapping.MapVatExemption("E", "VATEX-TEST", null); }
        catch (InvalidDataException) { missingVatexDescription = true; }
        CheckFrench(reportingFranchise.Category == "Z" && reportingFranchise.Code is null && reportingFranchise.Reason is null && reportingReason.Code == "NR" && reportingCode.Reason == "verified description" && missingVatexDescription, "French reporting maps franchise exemptions and requires verified VATEX descriptions");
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
            .Replace("</a:SpecifiedLineTradeAgreement>", "</a:SpecifiedLineTradeAgreement><a:SpecifiedLineTradeSettlement><a:AdditionalReferencedDocument><a:TypeCode>130</a:TypeCode><a:ReferenceTypeCode>AFL</a:ReferenceTypeCode><a:IssuerAssignedID>INV-1</a:IssuerAssignedID></a:AdditionalReferencedDocument><a:SpecifiedTradeSettlementLineMonetarySummation><a:TaxTotalAmount currencyID=\"EUR\">2.000</a:TaxTotalAmount><a:GrandTotalAmount currencyID=\"EUR\">12.000</a:GrandTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement>");
        var groupedCiiLine = EInvoice.SDK.France.French15ExtendedReader.Read(Encoding.UTF8.GetBytes(groupedExtendedCii)).Lines.Single();
        const string groupedExtendedUbl = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:ID>INV-1</cbc:ID><cac:InvoiceLine><cbc:ID>1</cbc:ID><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>INV-1</cbc:ID><cbc:DocumentStatusCode>GROUP</cbc:DocumentStatusCode></cac:InvoiceDocumentReference><cac:BillingReferenceLine><cbc:ID>0</cbc:ID></cac:BillingReferenceLine></cac:BillingReference><cac:DocumentReference><cbc:ID schemeID="AFL">INV-1</cbc:ID></cac:DocumentReference><cac:TaxTotal><cbc:TaxAmount currencyID="EUR">2.000</cbc:TaxAmount></cac:TaxTotal><cac:Item><cac:ManufacturerParty><cac:PartyTaxScheme><cbc:CompanyID>FR123</cbc:CompanyID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:PartyTaxScheme></cac:ManufacturerParty></cac:Item></cac:InvoiceLine></Invoice>""";
        var groupedUblLine = EInvoice.SDK.France.French15ExtendedReader.Read(Encoding.UTF8.GetBytes(groupedExtendedUbl.Replace("</cbc:ID></cac:DocumentReference>", "</cbc:ID><cbc:DocumentTypeCode>130</cbc:DocumentTypeCode></cac:DocumentReference>"))).Lines.Single();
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
        CheckFrench(EInvoice.SDK.France.French15ExtendedReader.Read(Encoding.UTF8.GetBytes(groupedExtendedCii.Replace("<a:TypeCode>130</a:TypeCode>", "<a:TypeCode>916</a:TypeCode>"))).Lines.Single().AflReferenceIds.Count == 0 &&
              EInvoice.SDK.France.French15ExtendedReader.Read(Encoding.UTF8.GetBytes(groupedExtendedUbl)).Lines.Single().AflReferenceIds.Count == 0,
              "French extended reader does not classify unqualified supporting references as invoiced objects");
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
        var paidXml = identityXml.Replace("<cbc:ID>INV-1</cbc:ID>", "<cbc:ProfileID>B2</cbc:ProfileID><cbc:DueDate>2026-12-09</cbc:DueDate><cac:LegalMonetaryTotal><cbc:TaxInclusiveAmount>120.00</cbc:TaxInclusiveAmount><cbc:PrepaidAmount>120.00</cbc:PrepaidAmount><cbc:PayableAmount>0.00</cbc:PayableAmount></cac:LegalMonetaryTotal><cbc:ID>INV-1</cbc:ID>");
        var paidCorrect = EInvoice.SDK.France.FrenchInvoice15PaidProcessSupplement.Check(Encoding.UTF8.GetBytes(paidXml), new DateOnly(2026, 12, 9));
        var paidWrong = EInvoice.SDK.France.FrenchInvoice15PaidProcessSupplement.Check(Encoding.UTF8.GetBytes(paidXml.Replace("<cbc:PayableAmount>0.00", "<cbc:PayableAmount>5.00")));
        var noPrepaidZeroTotal = EInvoice.SDK.France.FrenchInvoice15PaidProcessSupplement.Check(Encoding.UTF8.GetBytes(paidXml.Replace("<cbc:TaxInclusiveAmount>120.00", "<cbc:TaxInclusiveAmount>0.00").Replace("<cbc:PrepaidAmount>120.00</cbc:PrepaidAmount>", "")), new DateOnly(2026, 12, 9));
        CheckFrench(paidCorrect.Complete && paidCorrect.Issues.Count == 0 && !paidWrong.Complete && paidWrong.Issues.Any(i => i.Rule == "BR-FR-CO-09"),
              "French already-paid invoices check amounts and require payment-date evidence");
        var paidForeignConflict = paidXml.Replace("<cbc:ProfileID>B2</cbc:ProfileID>", "<cbc:ProfileID>B2</cbc:ProfileID><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode>")
            .Replace("<cbc:TaxInclusiveAmount>120.00", "<cbc:TaxInclusiveAmount currencyID=\"USD\">130.00")
            .Replace("<cbc:PayableAmount>0.00", "<cbc:PayableAmount>5.00");
        var paidForeignResult = EInvoice.SDK.France.FrenchInvoice15PaidProcessSupplement.Check(Encoding.UTF8.GetBytes(paidForeignConflict), new DateOnly(2026, 12, 9));
        CheckFrench(!paidForeignResult.Complete && paidForeignResult.Issues.Count(i => i.Rule == "BR-FR-CO-09" && i.Severity == "error") == 1 &&
              paidForeignResult.Issues.Any(i => i.Message.Contains("zero", StringComparison.Ordinal)),
              "Already-paid zero-payable violations survive ambiguous currency without comparing unlike amounts");
        var paidWrongLocation = paidXml.Replace("<cbc:DueDate>2026-12-09</cbc:DueDate>", "<cac:PaymentMeans><cbc:PaymentDueDate>2026-12-09</cbc:PaymentDueDate></cac:PaymentMeans>");
        var paidInvoiceWrongLocation = EInvoice.SDK.France.FrenchInvoice15PaidProcessSupplement.Check(Encoding.UTF8.GetBytes(paidWrongLocation), new DateOnly(2026, 12, 9));
        var paidCreditMapped = paidWrongLocation.Replace("<Invoice ", "<CreditNote ").Replace("</Invoice>", "</CreditNote>").Replace("schema:xsd:Invoice-2", "schema:xsd:CreditNote-2");
        var paidCreditResult = EInvoice.SDK.France.FrenchInvoice15PaidProcessSupplement.Check(Encoding.UTF8.GetBytes(paidCreditMapped), new DateOnly(2026, 12, 9));
        CheckFrench(paidInvoiceWrongLocation.Issues.Any(i => i.Rule == "BR-FR-CO-09" && i.Severity == "error") && paidCreditResult.Complete && paidCreditResult.Issues.Count == 0,
              "Already-paid UBL checks use the syntax-specific due-date location");
        CheckFrench(noPrepaidZeroTotal.Issues.Any(i => i.Rule == "BR-FR-CO-09" && i.Severity == "error"),
              "French already-paid invoices require an explicit prepaid amount even when the total is zero");
        var foreignCurrencyXml = identityXml.Replace("<cbc:ID>INV-1</cbc:ID>", "<cbc:DocumentCurrencyCode>USD</cbc:DocumentCurrencyCode><cbc:TaxCurrencyCode>EUR</cbc:TaxCurrencyCode><cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">10.00</cbc:TaxAmount></cac:TaxTotal><cbc:ID>INV-1</cbc:ID>");
        foreignCurrencyXml = foreignCurrencyXml.Replace("<cbc:DocumentCurrencyCode>", "<cbc:CustomizationID>urn:cen.eu:en16931:2017</cbc:CustomizationID><cbc:DocumentCurrencyCode>");
        var extendedUnknownVat = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(foreignCurrencyXml.Replace("urn:cen.eu:en16931:2017", "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr")));
        var extendedVatBytes = Encoding.UTF8.GetBytes(foreignCurrencyXml.Replace("urn:cen.eu:en16931:2017", "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr"));
        var accountingVatFacts = new EInvoice.SDK.France.FrenchAccountingVat15Evidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(extendedVatBytes)), 0, true);
        var evidencedAccountingVat = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(extendedVatBytes, accountingVatFacts);
        var wrongAccountingVatHash = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(extendedVatBytes, accountingVatFacts with { InputSha256 = new string('0', 64) });
        var wrongAccountingVatPosition = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(extendedVatBytes, accountingVatFacts with { TaxTotalIndex = 1 });
        var rejectedAccountingVatFact = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(extendedVatBytes, accountingVatFacts with { IsAccountingVatTotal = false });
        CheckFrench(evidencedAccountingVat.Complete && evidencedAccountingVat.Issues.Count == 0 && !wrongAccountingVatHash.Complete &&
              !wrongAccountingVatPosition.Complete && rejectedAccountingVatFact.Complete &&
              rejectedAccountingVatFact.Issues.Any(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error"),
              "French accounting VAT classification is explicitly bound to the exact UBL input and tax total");
        var unknownProfileVat = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(foreignCurrencyXml.Replace("<cbc:CustomizationID>urn:cen.eu:en16931:2017</cbc:CustomizationID>", "")));
        CheckFrench(!extendedUnknownVat.Complete && !unknownProfileVat.Complete &&
              !extendedUnknownVat.Issues.Any(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error"),
              "An unidentified EUR tax total is not inferred to be VAT in extended or unknown profiles");
        var foreignCurrencyValid = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(foreignCurrencyXml));
        var foreignCurrencyMissing = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(foreignCurrencyXml.Replace("<cbc:TaxCurrencyCode>EUR</cbc:TaxCurrencyCode>", "").Replace("currencyID=\"EUR\"", "currencyID=\"USD\"")));
        CheckFrench(foreignCurrencyValid.Complete && foreignCurrencyValid.Issues.Count == 0 && foreignCurrencyMissing.Issues.Count(i => i.Rule == "BR-FR-CO-12") == 2,
              "French foreign-currency invoices require EUR accounting and VAT total");
        var nonVatSubtotal = "<cac:TaxSubtotal><cbc:TaxAmount currencyID=\"EUR\">10.00</cbc:TaxAmount><cac:TaxCategory><cac:TaxScheme><cbc:ID>OTH</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal>";
        var vatSubtotal = "<cac:TaxSubtotal><cbc:TaxAmount currencyID=\"EUR\">1.00</cbc:TaxAmount><cac:TaxCategory><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal>";
        var extendedKnownVat = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(foreignCurrencyXml.Replace("urn:cen.eu:en16931:2017", "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr").Replace("</cac:TaxTotal>", vatSubtotal + "</cac:TaxTotal>")));
        CheckFrench(extendedKnownVat.Complete && extendedKnownVat.Issues.Count == 0, "An explicitly identified extended-profile EUR VAT total remains assessable");
        var conflictingAccountingXml = Encoding.UTF8.GetString(extendedVatBytes).Replace("</cac:TaxTotal>", "</cac:TaxTotal><cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">1.00</cbc:TaxAmount>" + vatSubtotal + "</cac:TaxTotal>");
        var conflictingAccountingBytes = Encoding.UTF8.GetBytes(conflictingAccountingXml);
        var conflictingAccounting = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(conflictingAccountingBytes,
            accountingVatFacts with { InputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(conflictingAccountingBytes)) });
        CheckFrench(!conflictingAccounting.Complete, "Accounting VAT evidence cannot override a competing explicitly VAT-classified EUR total");
        var otherTaxOnlyLater = foreignCurrencyXml.Replace("</cac:TaxTotal>", nonVatSubtotal + "</cac:TaxTotal>");
        var mixedTax = foreignCurrencyXml.Replace("</cac:TaxTotal>", nonVatSubtotal + vatSubtotal + "</cac:TaxTotal>");
        var otherOnlyResult = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(otherTaxOnlyLater));
        var mixedTaxResult = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(mixedTax));
        var mixedAndMissingCode = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(mixedTax.Replace("<cbc:TaxCurrencyCode>EUR</cbc:TaxCurrencyCode>", "")));
        var malformedCurrency = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(foreignCurrencyXml.Replace("currencyID=\"EUR\"", "")));
        var duplicateCodeAndNoVat = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(otherTaxOnlyLater.Replace("<cbc:TaxCurrencyCode>EUR</cbc:TaxCurrencyCode>", "<cbc:TaxCurrencyCode>EUR</cbc:TaxCurrencyCode><cbc:TaxCurrencyCode>USD</cbc:TaxCurrencyCode>")));
        CheckFrench(otherOnlyResult.Complete && otherOnlyResult.Issues.Any(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error") &&
              !mixedTaxResult.Complete && !mixedTaxResult.Issues.Any(i => i.Severity == "error") &&
              !mixedAndMissingCode.Complete && mixedAndMissingCode.Issues.Any(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error") &&
              !malformedCurrency.Complete && !malformedCurrency.Issues.Any(i => i.Severity == "error") &&
              !duplicateCodeAndNoVat.Complete && duplicateCodeAndNoVat.Issues.Any(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error"),
              "French accounting-currency checks distinguish VAT from other taxes and retain independent findings");
        var mixedCurrencyComposite = new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage).CheckInvoice(Encoding.UTF8.GetBytes(mixedTax.Replace("<cbc:TaxCurrencyCode>EUR</cbc:TaxCurrencyCode>", "")), false, null);
        CheckFrench(mixedCurrencyComposite.Outcome == "rejected" && mixedCurrencyComposite.Issues.Any(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error"),
              "French composite retains a definite accounting-currency violation with ambiguous VAT selection");
        var unrelatedUsdTax = "<cac:TaxTotal><cbc:TaxAmount currencyID=\"USD\"><cbc:ID>malformed</cbc:ID></cbc:TaxAmount></cac:TaxTotal>";
        var ublOtherMalformed = foreignCurrencyXml.Replace("</cac:TaxTotal>", "</cac:TaxTotal>" + unrelatedUsdTax);
        var ublOtherMissingEuro = ublOtherMalformed.Replace("<cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">10.00</cbc:TaxAmount></cac:TaxTotal>", "");
        var ublIndependentEuro = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(ublOtherMalformed));
        var ublMissingEuro = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(ublOtherMissingEuro));
        var ublUnknownCurrency = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(ublOtherMissingEuro.Replace(" currencyID=\"USD\"", "")));
        CheckFrench(ublIndependentEuro.Complete && ublIndependentEuro.Issues.Count == 0 && ublMissingEuro.Complete &&
              ublMissingEuro.Issues.Any(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error") && !ublUnknownCurrency.Complete &&
              !ublUnknownCurrency.Issues.Any(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error"),
              "French accounting-currency checks isolate EUR totals from other-currency values without assuming unknown currencies");
        const string ciiAccounting = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:InvoiceCurrencyCode>USD</a:InvoiceCurrencyCode><a:SpecifiedTradeSettlementHeaderMonetarySummation><a:TaxTotalAmount currencyID="EUR">1.00</a:TaxTotalAmount><a:TaxTotalAmount currencyID="EUR">2.00</a:TaxTotalAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var ciiOtherMalformed = ciiAccounting.Replace("<a:SpecifiedTradeSettlementHeaderMonetarySummation>", "<a:TaxCurrencyCode>EUR</a:TaxCurrencyCode><a:SpecifiedTradeSettlementHeaderMonetarySummation>")
            .Replace("<a:TaxTotalAmount currencyID=\"EUR\">2.00</a:TaxTotalAmount>", "<a:TaxTotalAmount currencyID=\"USD\"><a:ID>malformed</a:ID></a:TaxTotalAmount>");
        var ciiOtherIndependent = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(ciiOtherMalformed));
        CheckFrench(ciiOtherIndependent.Complete && ciiOtherIndependent.Issues.Count == 0,
              "CII accounting-currency VAT is independent of malformed other-currency values");
        var ciiDuplicateEuro = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(ciiAccounting));
        CheckFrench(!ciiDuplicateEuro.Complete && ciiDuplicateEuro.Issues.Any(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error"),
              "Ambiguous CII EUR VAT totals do not hide a missing accounting currency");
        var dueDateXml = identityXml.Replace("<cbc:ID>INV-1</cbc:ID>", "<cbc:ProfileID>B1</cbc:ProfileID><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cbc:DueDate>2026-12-09</cbc:DueDate><cbc:ID>INV-1</cbc:ID>");
        var dueDateRejected = EInvoice.SDK.France.FrenchInvoice15DueDateSupplement.Check(Encoding.UTF8.GetBytes(dueDateXml));
        var advanceDueDate = EInvoice.SDK.France.FrenchInvoice15DueDateSupplement.Check(Encoding.UTF8.GetBytes(dueDateXml.Replace(">380<", ">386<")));
        var alreadyPaidDueDate = EInvoice.SDK.France.FrenchInvoice15DueDateSupplement.Check(Encoding.UTF8.GetBytes(dueDateXml.Replace(">B1<", ">B2<")));
        var ambiguousDueDate = EInvoice.SDK.France.FrenchInvoice15DueDateSupplement.Check(Encoding.UTF8.GetBytes(dueDateXml.Replace("<cbc:ProfileID>B1</cbc:ProfileID>", "")));
        CheckFrench(dueDateRejected.Issues.Any(i => i.Rule == "BR-FR-CO-07") && advanceDueDate.Complete && advanceDueDate.Issues.Count == 0 &&
              alreadyPaidDueDate.Complete && alreadyPaidDueDate.Issues.Count == 0 && !ambiguousDueDate.Complete,
              "French due-date rule applies advance and already-paid exceptions");
        var orderingWrongLocation = dueDateXml.Replace("<cbc:DueDate>2026-12-09</cbc:DueDate>", "<cac:PaymentMeans><cbc:PaymentDueDate>2026-12-09</cbc:PaymentDueDate></cac:PaymentMeans>");
        var orderingInvoice = EInvoice.SDK.France.FrenchInvoice15DueDateSupplement.Check(Encoding.UTF8.GetBytes(orderingWrongLocation));
        var orderingCreditXml = orderingWrongLocation.Replace("<Invoice ", "<CreditNote ").Replace("</Invoice>", "</CreditNote>").Replace("schema:xsd:Invoice-2", "schema:xsd:CreditNote-2").Replace("InvoiceTypeCode", "CreditNoteTypeCode");
        var orderingCredit = EInvoice.SDK.France.FrenchInvoice15DueDateSupplement.Check(Encoding.UTF8.GetBytes(orderingCreditXml));
        CheckFrench(orderingInvoice.Complete && !orderingInvoice.Issues.Any(i => i.Rule == "BR-FR-CO-07") && orderingCredit.Issues.Any(i => i.Rule == "BR-FR-CO-07"),
              "Due-date ordering uses the UBL invoice and credit-note BT-9 mappings");
        foreach (var process in new[] { "B4", "S4", "M4" })
        foreach (var typeCode in new[] { "386", "500", "503" })
        {
            var processXml = identityXml.Replace("<cbc:ID>INV-1</cbc:ID>", $"<cbc:ProfileID>{process}</cbc:ProfileID><cbc:InvoiceTypeCode>{typeCode}</cbc:InvoiceTypeCode><cbc:ID>INV-1</cbc:ID>");
            var processResult = EInvoice.SDK.France.FrenchInvoice15ProcessTypeSupplement.Check(Encoding.UTF8.GetBytes(processXml));
            CheckFrench(processResult.Complete && processResult.Issues.Any(i => i.Rule == "BR-FR-CO-08"), "French final process rejects advance invoice types");
            var ambiguousProcess = processXml.Replace($"<cbc:ProfileID>{process}</cbc:ProfileID>", $"<cbc:ProfileID>{process}</cbc:ProfileID><cbc:ProfileID>B1</cbc:ProfileID>");
            CheckFrench(!EInvoice.SDK.France.FrenchInvoice15ProcessTypeSupplement.Check(Encoding.UTF8.GetBytes(ambiguousProcess)).Complete, "French process/type check rejects ambiguous context");
        }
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
        var offsetIdentity = EInvoice.SDK.France.FrenchInvoiceContext15.ReadIdentity(Encoding.UTF8.GetBytes(identityXml.Replace("2026-12-10", "2026-12-10+14:00")));
        CheckFrench(offsetIdentity is { InvoiceYear: 2026 }, "French duplicate identity preserves the stated UBL issue year with an offset");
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
        var manySellerFacts = facts with { LineSellers = Enumerable.Repeat(new EInvoice.SDK.France.FrenchBusinessLineSeller15("S8", true, true, false), 1001).ToArray() };
        var limitedSellerFacts = EInvoice.SDK.France.FrenchBusinessContext15.Check(manySellerFacts);
        CheckFrench(!limitedSellerFacts.Complete && limitedSellerFacts.Issues.Count == 1000 && limitedSellerFacts.Issues.Any(i => i.Rule == "BR-FR-14"),
              "French business-context diagnostics retain earlier violations at the limit");
        var readablePdfBytes = Encoding.ASCII.GetBytes("example-readable-pdf");
        var readableHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(readablePdfBytes));
        var readableEvidence = new EInvoice.SDK.France.FrenchReadablePdfEvidence(readableHash, true, null, null, null);
        var readableBefore = EInvoice.SDK.France.FrenchReadablePdfCompliance.Check(readablePdfBytes, new DateOnly(2027, 8, 31), readableEvidence);
        var readableMissing = EInvoice.SDK.France.FrenchReadablePdfCompliance.Check(readablePdfBytes, new DateOnly(2027, 9, 1), readableEvidence);
        var readableA = readableEvidence with { PdfA3A = new EInvoice.SDK.Hybrid.PdfAValidationResult(true, true, []) };
        var readableAccessible = readableA with { PdfUa = new EInvoice.SDK.France.FrenchPdfUaEvidence(true, true) };
        var readableNotAttached = EInvoice.SDK.France.FrenchReadablePdfCompliance.Check(readablePdfBytes, new DateOnly(2028, 7, 1), readableAccessible with { AttachedToInvoice = false });
        CheckFrench(readableBefore.Complete && !readableMissing.Complete &&
              EInvoice.SDK.France.FrenchReadablePdfCompliance.Check(readablePdfBytes, new DateOnly(2027, 9, 1), readableA).Complete &&
              !EInvoice.SDK.France.FrenchReadablePdfCompliance.Check(readablePdfBytes, new DateOnly(2028, 7, 1), readableA).Complete &&
              readableNotAttached.Issues.Any(i => i.Rule == "AFNOR-READABLE-ATTACHMENT") &&
              !EInvoice.SDK.France.FrenchReadablePdfCompliance.Check(readablePdfBytes, new DateOnly(2026, 12, 1), readableEvidence with { PdfSha256 = new string('0', 64) }).Complete,
              "French readable PDF checks bind evidence and apply the dated accessibility requirements");
        CheckFrench(FrenchReadablePdfCases.RunsValidatorsOnCapturedBytes() && FrenchReadablePdfCases.ValidatorFailureIsIncomplete(),
              "French readable PDF validators use captured bytes and preserve incomplete failures");
        CheckFrench(FrenchReadablePdfCases.HybridReadFailureDoesNotBecomeAValidInvoice(),
              "French hybrid validation does not accept a failed PDF extraction");
        if (frenchFailures.Count != 0)
            throw new Exception("French smoke checks failed: " + string.Join(", ", frenchFailures));
        return 34;
    });
    Console.WriteLine($"Executed {cases.Length + 26 + additional + diagnostics + profiles + registry + portable + assets + schemaCases + documents + modular + peppol + france} validation cases.");
    if (suiteFailures.Count != 0)
        throw new Exception("Smoke suites failed: " + string.Join(", ", suiteFailures));
}
finally { folder.Delete(true); }
