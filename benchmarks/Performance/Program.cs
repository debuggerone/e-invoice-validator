// Measures validation performance on benchmark workloads.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using EInvoice.SDK;

if (args.Length != 6 || !int.TryParse(args[3], out var iterations) || iterations < 1 ||
    !int.TryParse(args[4], out var concurrency) || concurrency < 1 || concurrency > 64)
    throw new ArgumentException("Usage: Performance <package> <version> <fixture.json> <iterations> <concurrency> <output.json>");
var files = JsonSerializer.Deserialize<string[]>(File.ReadAllText(args[2])) ?? throw new InvalidDataException("Missing fixtures");
if (files.Length == 0) throw new InvalidDataException("Empty workload");
var payloads = files.Select(p => (Path: p, Data: File.ReadAllBytes(p))).ToArray();
var phases = new ConcurrentQueue<(string Stage, string Phase, double Ms)>();
var phase = "cold";
using var listener = new ActivityListener
{
    ShouldListenTo = source => source.Name.StartsWith("EInvoice.", StringComparison.Ordinal),
    Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
    ActivityStopped = activity => phases.Enqueue((activity.OperationName, phase, activity.Duration.TotalMilliseconds))
};
ActivitySource.AddActivityListener(listener);
using var process = Process.GetCurrentProcess();
var cpu0 = process.TotalProcessorTime;
var alloc0 = GC.GetTotalAllocatedBytes(true);
var pause0 = GC.GetTotalPauseDuration();
var cold = Stopwatch.StartNew();
var sdk = EInvoiceSdk.FromRulePackage(args[0]);
var initMs = cold.Elapsed.TotalMilliseconds;
var first = sdk.Validate(payloads[0].Data, args[1]);
var firstMs = cold.Elapsed.TotalMilliseconds - initMs;
if (!first.Complete) throw new InvalidDataException("Cold validation incomplete");
var coldAllocatedBytes = GC.GetTotalAllocatedBytes(true) - alloc0;
var coldGcPauseMs = (GC.GetTotalPauseDuration() - pause0).TotalMilliseconds;
phase = "warmup";
for (var i = 0; i < Math.Min(5, iterations); i++)
    if (!sdk.Validate(payloads[i % payloads.Length].Data, args[1]).Complete)
        throw new InvalidDataException("Warmup incomplete");
alloc0 = GC.GetTotalAllocatedBytes(true);
pause0 = GC.GetTotalPauseDuration();
cpu0 = process.TotalProcessorTime;
var samples = new ConcurrentBag<Measurement>();
var diagnostics = new ConcurrentDictionary<string, string>();
phase = "warm";
var started = Stopwatch.StartNew();
var sampleStop = new CancellationTokenSource();
long peakRss = 0;
int peakThreads = 0;
var sampler = Task.Run(async () =>
{
    while (!sampleStop.IsCancellationRequested)
    {
        process.Refresh();
        peakRss = Math.Max(peakRss, process.WorkingSet64);
        peakThreads = Math.Max(peakThreads, process.Threads.Count);
        try
        {
            await Task.Delay(20, sampleStop.Token);
        }
        catch (OperationCanceledException) { break; }
    }
});
await Parallel.ForEachAsync(Enumerable.Range(0, iterations), new ParallelOptions { MaxDegreeOfParallelism = concurrency }, (i, _) =>
{
    var item = payloads[i % payloads.Length];
    var timer = Stopwatch.StartNew();
    var result = sdk.Validate(item.Data, args[1]);
    var elapsed = timer.Elapsed.TotalMilliseconds;
    if (!result.Complete)
        throw new InvalidDataException("Incomplete validation: " + item.Path);
    var canonical = JsonSerializer.Serialize(result.Issues.OrderBy(x => x.Stage).ThenBy(x => x.Rule).ThenBy(x => x.Severity).Select(x => new { x.Stage, x.Rule, x.Severity }));
    var fingerprint = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(canonical)));
    var expected = diagnostics.GetOrAdd(item.Path, fingerprint);
    if (expected != fingerprint)
        throw new InvalidDataException("Nondeterministic diagnostics: " + item.Path);
    samples.Add(new Measurement(i, item.Path, Convert.ToHexString(SHA256.HashData(item.Data)).ToLowerInvariant(), elapsed, result.IsValid, fingerprint));
    return ValueTask.CompletedTask;
});
started.Stop();
sampleStop.Cancel();
await sampler;
process.Refresh();
var output = new
{
    schemaVersion = 1,
    framework = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
    os = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
    processors = Environment.ProcessorCount,
    version = args[1],
    concurrency,
    iterations,
    coldInitializationMs = initMs,
    coldFirstValidationMs = firstMs,
    coldAllocatedBytes,
    coldGcPauseMs,
    warmWallMs = started.Elapsed.TotalMilliseconds,
    throughputPerSecond = iterations / started.Elapsed.TotalSeconds,
    allocatedBytes = GC.GetTotalAllocatedBytes(true) - alloc0,
    gcPauseMs = (GC.GetTotalPauseDuration() - pause0).TotalMilliseconds,
    cpuMs = (process.TotalProcessorTime - cpu0).TotalMilliseconds,
    peakRssBytes = Math.Max(peakRss, process.WorkingSet64),
    peakThreads = Math.Max(peakThreads, process.Threads.Count),
    retainedManagedBytes = GC.GetTotalMemory(false),
    manifestSha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(args[0], "manifest.json")))),
    engine = typeof(EInvoiceSdk).Assembly.ManifestModule.ModuleVersionId,
    architecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
    sizes = payloads.Select(p => new { p.Path, bytes = p.Data.Length }).ToArray(),
    phaseCost = phases.GroupBy(x => (x.Phase, x.Stage)).Select(g => new
    {
        g.Key.Phase, g.Key.Stage, calls = g.Count(), totalMs = g.Sum(x => x.Ms), samplesMs = g.Select(x => x.Ms).ToArray()
    }).OrderByDescending(x => x.totalMs).ToArray(),
    samples = samples.OrderBy(x => x.Iteration).ToArray()
};
// Outside the paired warm interval, recreate an SDK first with the shared cache
// and then after explicit invalidation. The exact same package and input must agree.
object Reopen(string label)
{
    phase = label;
    var allocated = GC.GetTotalAllocatedBytes(true);
    var watch = Stopwatch.StartNew();
    var next = EInvoiceSdk.FromRulePackage(args[0]);
    var checkedAgain = next.Validate(payloads[0].Data, args[1]);
    watch.Stop();
    if (first.Complete != checkedAgain.Complete || first.IsValid != checkedAgain.IsValid ||
        !first.Issues.SequenceEqual(checkedAgain.Issues)) throw new InvalidDataException("Reload changed validation.");
    return new { label, elapsedMs = watch.Elapsed.TotalMilliseconds,
        allocatedBytes = GC.GetTotalAllocatedBytes(true) - allocated, managedBytes = GC.GetTotalMemory(false),
        compileCount = phases.Count(x => x.Phase == label && x.Stage == "xslt.compile") };
}
// The historical SDK predates explicit invalidation.
if (typeof(EInvoice.Validation.SaxonSchematron).GetMethod("InvalidateCache", Type.EmptyTypes) is { } invalidate)
{
    var shared = Reopen("shared");
    invalidate.Invoke(null, null);
    var cleared = Reopen("cleared");
    File.WriteAllText(args[5] + ".reload.json", JsonSerializer.Serialize(new { shared, cleared }));
}
if (Environment.GetEnvironmentVariable("BENCHMARK_WORKER") is { Length: > 0 } workerPath &&
    concurrency == 1 && iterations == 40)
{
    phase = "isolated";
    var worker = new EInvoice.Validation.IsolatedValidator(new EInvoice.Validation.ValidationWorkerOptions(
        Environment.ProcessPath!, [Path.GetFullPath(workerPath)], TimeSpan.FromSeconds(90), 1_500_000_000, 768_000_000));
    var wallMs = new List<double>();
    for (var index = 0; index < 5; index++)
    {
        var clock = Stopwatch.StartNew();
        var isolated = await worker.ValidateAsync(payloads[0].Data, Path.GetFullPath(args[0]), args[1]);
        wallMs.Add(clock.Elapsed.TotalMilliseconds);
        if (!isolated.Complete || first.IsValid != isolated.IsValid ||
            !first.Issues.Select(i => (i.Stage, i.Rule, i.Severity)).SequenceEqual(
                isolated.Issues.Select(i => (i.Stage, i.Rule, i.Severity))))
            throw new InvalidDataException("Worker changed the validation result.");
    }
    var launches = phases.Where(x => x.Phase == phase && x.Stage == "worker.launch").Select(x => x.Ms).ToArray();
    if (launches.Length != wallMs.Count) throw new InvalidDataException("Missing process launch timing.");
    File.WriteAllText(args[5] + ".worker.json", JsonSerializer.Serialize(new
    {
        fixture = output.samples[0].InputSha256, output.manifestSha256, launches, wallMs
    }));
}
File.WriteAllText(args[5], JsonSerializer.Serialize(output, new JsonSerializerOptions { WriteIndented = true }));

internal sealed record Measurement(int Iteration, string Fixture, string InputSha256, double Milliseconds, bool Valid, string DiagnosticsSha256);
