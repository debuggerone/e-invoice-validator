// Exercises validation and webhook recovery while recording long-running resource use.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using EInvoice.SDK;
using EInvoice.SDK.Webhooks;
using EInvoice.Validation;

if (args.Length != 9 || !int.TryParse(args[4], out var seconds) || seconds is < 30 or > 7200)
    throw new ArgumentException("Usage: Soak <package> <version> <workload.json> <worker.dll> <seconds> <output.json> <scratch> <second-package> <second-version>");
var package = Path.GetFullPath(args[0]);
var version = args[1];
var fixturePaths = JsonSerializer.Deserialize<string[]>(File.ReadAllText(args[2])) ?? throw new InvalidDataException("Missing workload");
if (fixturePaths.Length < 2) throw new InvalidDataException("At least two fixtures are required");
var fixtures = fixturePaths.Select(path => (Path: path, Bytes: File.ReadAllBytes(path), Package: path.Contains("/en16931-", StringComparison.Ordinal) ? 1 : 0)).ToArray();
if (!fixtures.Any(f => f.Package == 0) || !fixtures.Any(f => f.Package == 1)) throw new InvalidDataException("Both XRechnung and EN 16931 profiles are required");
var packages = new[] { package, Path.GetFullPath(args[7]) };
var versions = new[] { version, args[8] };
var workerDll = Path.GetFullPath(args[3]);
var dotnetRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT") ?? throw new InvalidOperationException("DOTNET_ROOT required");
var host = Path.Combine(dotnetRoot, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
var scratch = Path.GetFullPath(args[6]);
Directory.CreateDirectory(scratch);
var output = Path.GetFullPath(args[5]);
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
var sdks = packages.Select(path => EInvoiceSdk.FromRulePackage(path)).ToArray();
var worker = new IsolatedValidator(new ValidationWorkerOptions(host, [workerDll], TimeSpan.FromSeconds(60), 1_000_000_000, 512_000_000, MaxConcurrency: 2, MaxQueued: 4));
var signatures = fixtures.Select(f => Fingerprint(sdks[f.Package].Validate(f.Bytes, versions[f.Package]))).ToArray();
for (var i = 0; i < fixtures.Length; i++)
{
    var result = sdks[fixtures[i].Package].Validate(fixtures[i].Bytes, versions[fixtures[i].Package]);
    if (!result.Complete) throw new InvalidDataException("Baseline validation incomplete: " + fixtures[i].Path);
}
var samples = new ConcurrentQueue<Sample>();
var observations = new List<ResourceSample>();
var problems = new List<string>();
var timer = Stopwatch.StartNew();
var gc0 = new[] { GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2) };
var pause0 = GC.GetTotalPauseDuration();
var alloc0 = GC.GetTotalAllocatedBytes(true);
using var process = Process.GetCurrentProcess();
GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
var baseline = Capture(process, 0, 0);
var peakQueue = 0;
var pending = 0;
var completed = 0;
var reloads = 0;
var workerRuns = 0;
var faults = 0;
var webhooks = 0;
var idlePeriods = 0;
var peppolCycles = 0;
try
{
    // Reload once before timed work so a short run exercises package capture twice.
    sdks = packages.Select(path => EInvoiceSdk.FromRulePackage(path)).ToArray();
    reloads += packages.Length;
    var bad = await worker.ValidateAsync("<bad"u8.ToArray(), package, version);
    if (bad.IsValid) throw new InvalidDataException("Malformed XML was accepted");
    faults++;
    var afterFault = await worker.ValidateAsync(fixtures[0].Bytes, package, version);
    if (Fingerprint(afterFault) != signatures[0]) throw new InvalidDataException("Worker failed to recover after malformed XML");
    workerRuns++;
    var cycle = 0;
    while (timer.Elapsed < TimeSpan.FromSeconds(seconds))
    {
        var current = sdks;
        await Parallel.ForEachAsync(Enumerable.Range(0, 8), new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (index, ct) =>
        {
            var queued = Interlocked.Increment(ref pending);
            UpdateMax(ref peakQueue, queued);
            var fixtureIndex = (cycle * 8 + index) % fixtures.Length;
            var isolated = index % 4 == 0;
            var watch = Stopwatch.StartNew();
            try
            {
                var f = fixtures[fixtureIndex];
                var result = isolated ? await worker.ValidateAsync(f.Bytes, packages[f.Package], versions[f.Package], ct) : current[f.Package].Validate(f.Bytes, versions[f.Package]);
                if (Fingerprint(result) != signatures[fixtureIndex]) throw new InvalidDataException("Validation result changed: " + fixtures[fixtureIndex].Path);
                samples.Enqueue(new Sample(fixtureIndex, isolated ? "worker" : "in_process", watch.Elapsed.TotalMilliseconds));
                Interlocked.Increment(ref completed);
                if (isolated) Interlocked.Increment(ref workerRuns);
            }
            finally { Interlocked.Decrement(ref pending); }
        });
        if (++cycle % 4 == 0)
        {
            sdks = packages.Select(path => EInvoiceSdk.FromRulePackage(path)).ToArray();
            reloads += packages.Length;
            var afterReload = sdks[fixtures[0].Package].Validate(fixtures[0].Bytes, versions[fixtures[0].Package]);
            if (Fingerprint(afterReload) != signatures[0]) throw new InvalidDataException("Reload changed validation result");
            await ExerciseWebhookAsync(scratch);
            webhooks++;
            await PeppolLifecycle.RunAsync(scratch);
            peppolCycles++;
            await Task.Delay(TimeSpan.FromMilliseconds(250));
            idlePeriods++;
        }
        observations.Add(Capture(process, timer.Elapsed.TotalSeconds, pending));
    }
    if (webhooks == 0) { await ExerciseWebhookAsync(scratch); webhooks++; }
    if (peppolCycles == 0) { await PeppolLifecycle.RunAsync(scratch); peppolCycles++; }
    if (idlePeriods == 0) { await Task.Delay(250); idlePeriods++; }
    if (reloads < 1 || workerRuns < 1 || faults < 1 || completed < 8) problems.Add("Workload did not complete all required phases");
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    var final = Capture(process, timer.Elapsed.TotalSeconds, pending);
    observations.Add(final);
    // Generous CI ceilings catch unbounded leaks, not subtle long-term degradation.
    if (final.ManagedBytes - baseline.ManagedBytes > 536_870_912) problems.Add("Managed memory growth exceeds 512 MiB");
    if (final.WorkingSetBytes - baseline.WorkingSetBytes > 1_073_741_824) problems.Add("Working set growth exceeds 1 GiB");
    if (final.Handles - baseline.Handles > 256) problems.Add("Handle/file-descriptor growth exceeds 256");
    if (final.Threads - baseline.Threads > 64) problems.Add("Thread growth exceeds 64");
    if (final.Pending != 0 || peakQueue > 4) problems.Add("Harness queue did not drain within its limit");
    var leftovers = Directory.EnumerateFiles(scratch, "*.tmp", SearchOption.AllDirectories).Take(101).Count();
    if (leftovers != 0) problems.Add("Temporary outbox files remain");
    foreach (var group in samples.GroupBy(x => (x.Fixture, x.Mode)))
    {
        var values = group.Select(x => x.Milliseconds).ToArray();
        if (values.Length < 8) continue;
        var n = Math.Min(8, values.Length / 2);
        var early = values.Take(n).Average();
        var late = values.TakeLast(n).Average();
        if (late > early * 4 + 250) problems.Add($"Latency drift for fixture {group.Key.Fixture} / {group.Key.Mode}");
    }
}
catch (Exception error)
{
    problems.Add(error.GetType().Name + ": " + error.Message);
}
finally
{
    timer.Stop();
    var report = new
    {
        schemaVersion = 1,
        framework = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
        os = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
        requestedSeconds = seconds,
        ruleVersions = versions,
        elapsedSeconds = timer.Elapsed.TotalSeconds,
        fixtureSha256 = fixtures.Select(f => Convert.ToHexString(SHA256.HashData(f.Bytes)).ToLowerInvariant()).ToArray(),
        completed, reloads, workerRuns, faults, webhooks, peppolCycles, idlePeriods, peakHarnessQueue = peakQueue,
        gcCollections = new[] { GC.CollectionCount(0) - gc0[0], GC.CollectionCount(1) - gc0[1], GC.CollectionCount(2) - gc0[2] },
        gcPauseMs = (GC.GetTotalPauseDuration() - pause0).TotalMilliseconds,
        allocatedBytes = GC.GetTotalAllocatedBytes(true) - alloc0,
        baseline, resources = observations, latency = samples.ToArray(), problems
    };
    File.WriteAllText(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
}
if (problems.Count != 0) throw new InvalidDataException(string.Join("; ", problems));
Console.WriteLine($"Soak completed: {completed} validations, {reloads} reloads, {workerRuns} worker requests");

static string Fingerprint(Result result)
{
    var canonical = JsonSerializer.Serialize(new { result.Complete, result.IsValid, Issues = result.Issues.OrderBy(x => x.Stage).ThenBy(x => x.Rule).ThenBy(x => x.Severity).Select(x => new { x.Stage, x.Rule, x.Severity }) });
    return Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(canonical)));
}
static ResourceSample Capture(Process process, double seconds, int pending)
{
    process.Refresh();
    return new ResourceSample(seconds, GC.GetTotalMemory(false), process.WorkingSet64, process.HandleCount, process.Threads.Count, pending);
}
static void UpdateMax(ref int target, int value)
{
    int previous;
    do { previous = Volatile.Read(ref target); if (previous >= value) return; }
    while (Interlocked.CompareExchange(ref target, value, previous) != previous);
}
static async Task ExerciseWebhookAsync(string scratch)
{
    var path = Path.Combine(scratch, "outbox");
    var clock = new TestClock(DateTimeOffset.UtcNow);
    var outbox = new FileWebhookOutbox(path, 10, clock);
    var id = Guid.NewGuid();
    await outbox.EnqueueAsync(new WebhookEvent(id, "invoice.validated", clock.GetUtcNow(), "synthetic"));
    var first = await outbox.DispatchAsync(new FixedSender(HttpStatusCode.ServiceUnavailable), 1);
    if (first.Count != 1 || first[0].Status != HttpStatusCode.ServiceUnavailable) throw new InvalidDataException("Webhook failure phase failed");
    if ((await outbox.DispatchAsync(new FixedSender(HttpStatusCode.OK), 1)).Count != 0) throw new InvalidDataException("Webhook retried too early");
    clock.Advance(TimeSpan.FromSeconds(30));
    var recovered = await new FileWebhookOutbox(path, 10, clock).DispatchAsync(new FixedSender(HttpStatusCode.OK), 1);
    if (recovered.Count != 1 || recovered[0].Id != id || (await outbox.GetCapacityAsync()).Pending != 0) throw new InvalidDataException("Webhook retry recovery failed");
}
internal sealed record Sample(int Fixture, string Mode, double Milliseconds);
internal sealed record ResourceSample(double Seconds, long ManagedBytes, long WorkingSetBytes, int Handles, int Threads, int Pending);
internal sealed class TestClock(DateTimeOffset value) : TimeProvider
{
    private DateTimeOffset now = value;
    public override DateTimeOffset GetUtcNow() => now;
    public void Advance(TimeSpan amount) => now += amount;
}
internal sealed class FixedSender(HttpStatusCode status) : IWebhookSender
{
    public Task<HttpStatusCode> SendAsync(WebhookEvent notification, CancellationToken cancellationToken = default) => Task.FromResult(status);
}
