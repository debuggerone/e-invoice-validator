// Schedules bounded batch validation and collects results.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using EInvoice.Validation;
using EInvoice.SDK.Invoices;

namespace EInvoice.SDK.Batch;

public sealed record BatchValidationDocument(string CorrelationId, string TenantId, byte[] Xml, string RuleVersion);
public enum BatchDocumentStatus
{
    Completed, Rejected, Failed, TimedOut
}
public sealed record BatchValidationResult(long Index, string? CorrelationId, string? TenantId,
    BatchDocumentStatus Status, Result? Validation, string? Error);

/// <summary>Limits apply to one enumeration, including active work and buffered results.</summary>
public sealed record BatchValidationOptions
{
    public int MinimumWorkers { get; init; } = 1;
    public int MaximumWorkers { get; init; } = 4;
    public int MaximumCpuWorkers { get; init; } = Math.Max(1, Environment.ProcessorCount);
    public long WorkerMemoryBudgetBytes { get; init; } = 512L * 1024 * 1024;
    public long EstimatedBytesPerWorker { get; init; } = 128L * 1024 * 1024;
    public int QueueCapacity { get; init; } = 64;
    public long MaximumQueuedBytes { get; init; } = 128L * 1024 * 1024;
    public int ResultCapacity { get; init; } = 16;
    public int MaximumQueuedPerTenant { get; init; } = 16;
    public int MaximumWorkersPerTenant { get; init; } = 2;
    public int MaximumTenants { get; init; } = 64;
    public int MaximumDocumentBytes { get; init; } = 40_000_000;
    /// <summary>Maximum JSON bytes per invoice in batch issuance.</summary>
    public int MaximumJsonDocumentBytes { get; init; } = InvoiceJson.MaximumBytes;
    /// <summary>Maximum combined JSON input bytes in batch issuance.</summary>
    public int MaximumBatchJsonBytes { get; init; } = 40_000_000;
    /// <summary>Maximum combined prepared XML bytes in batch issuance.</summary>
    public int MaximumBatchXmlBytes { get; init; } = 40_000_000;
    /// <summary>Optional explicit XML and embedded attachment limits for preparation and conversion.</summary>
    public InvoiceReadLimits? InvoiceProcessingLimits { get; init; }
    public TimeSpan? DocumentTimeout
    {
        get; init;
    }

    internal void ValidateIssuanceLimits()
    {
        if (MaximumJsonDocumentBytes is < 1 or > XmlInputLimits.HardMaxBytes ||
            MaximumBatchJsonBytes is < 1 or > XmlInputLimits.HardMaxBytes ||
            MaximumBatchXmlBytes is < 1 or > XmlInputLimits.HardMaxBytes)
            throw new ArgumentOutOfRangeException(nameof(BatchValidationOptions), "Invalid batch issuance limits.");
    }
}

/// <summary>Optional bounded streaming orchestration for the existing synchronous validation API.</summary>
public sealed class InvoiceBatchValidator
{
    private readonly Func<BatchValidationDocument, CancellationToken, Task<Result>> validate;
    private readonly BatchValidationOptions options;
    private readonly int workerLimit;
    private readonly SemaphoreSlim enumerationGate = new(1, 1);

    public InvoiceBatchValidator(EInvoiceSdk sdk, BatchValidationOptions? options = null)
        : this(SdkValidation(sdk), BoundOptions(sdk?.InputLimits.MaxBytes ?? throw new ArgumentNullException(nameof(sdk)), options)) { }

    /// <summary>Uses a separately configured worker and a host-selected package and version for every document.</summary>
    public InvoiceBatchValidator(IsolatedValidator worker, string packageRoot, string ruleVersion, BatchValidationOptions? options = null)
        : this(IsolatedValidation(worker, packageRoot, ruleVersion), BoundOptions(worker?.InputLimits.MaxBytes ?? throw new ArgumentNullException(nameof(worker)), options)) { }

    private static BatchValidationOptions BoundOptions(int maximum, BatchValidationOptions? options)
    {
        var configured = options ?? new BatchValidationOptions { MaximumDocumentBytes = maximum };
        return configured.MaximumDocumentBytes is > 0 and <= XmlInputLimits.HardMaxBytes
            ? configured with { MaximumDocumentBytes = Math.Min(configured.MaximumDocumentBytes, maximum) }
            : configured;
    }

    private static Func<BatchValidationDocument, Result> SdkValidation(EInvoiceSdk sdk)
    {
        ArgumentNullException.ThrowIfNull(sdk);
        return document => sdk.Validate(document.Xml, document.RuleVersion);
    }

    private static Func<BatchValidationDocument, CancellationToken, Task<Result>> IsolatedValidation(IsolatedValidator worker, string packageRoot, string ruleVersion)
    {
        ArgumentNullException.ThrowIfNull(worker);
        ArgumentException.ThrowIfNullOrWhiteSpace(packageRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleVersion);
        if (!Path.IsPathFullyQualified(packageRoot) || ruleVersion.Length > 256)
            throw new ArgumentException("An absolute rule package path and a bounded rule version are required.");
        var root = Path.GetFullPath(packageRoot);
        return async (document, token) =>
        {
            if (!string.Equals(document.RuleVersion, ruleVersion, StringComparison.Ordinal))
                return new Result([new Issue("configuration", "error", "Document rule version does not match the selected batch version.")], false);
            var before = System.Security.Cryptography.SHA256.HashData(document.Xml);
            var result = await worker.ValidateAsync(document.Xml, root, ruleVersion, token).ConfigureAwait(false);
            return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(before, System.Security.Cryptography.SHA256.HashData(document.Xml))
                ? result : new Result([new Issue("batch", "error", "Validation changed the invoice bytes.")], false);
        };
    }

    internal InvoiceBatchValidator(Func<BatchValidationDocument, Result> validate, BatchValidationOptions? options = null)
        : this(Adapt(validate), options) { }

    private static Func<BatchValidationDocument, CancellationToken, Task<Result>> Adapt(Func<BatchValidationDocument, Result> validate)
    {
        ArgumentNullException.ThrowIfNull(validate);
        return (document, _) => Task.FromResult(validate(document));
    }

    public static InvoiceBatchValidator WithValidation(Func<BatchValidationDocument, CancellationToken, Task<Result>> validate,
        BatchValidationOptions? options = null) => new(validate, options);

    internal InvoiceBatchValidator(Func<BatchValidationDocument, CancellationToken, Task<Result>> validate, BatchValidationOptions? options = null)
    {
        this.validate = validate ?? throw new ArgumentNullException(nameof(validate));
        this.options = options ?? new BatchValidationOptions();
        var o = this.options;
        if (o.MinimumWorkers < 1 || o.MaximumWorkers < o.MinimumWorkers || o.MaximumWorkers > 256 ||
            o.MaximumCpuWorkers < 1 || o.EstimatedBytesPerWorker < 1 || o.WorkerMemoryBudgetBytes < o.EstimatedBytesPerWorker ||
            o.QueueCapacity < 1 || o.QueueCapacity > 10_000 || o.MaximumQueuedBytes < 1 || o.ResultCapacity < 1 || o.ResultCapacity > 10_000 ||
            o.MaximumQueuedPerTenant < 1 || o.MaximumWorkersPerTenant < 1 || o.MaximumTenants < 1 || o.MaximumTenants > 10_000 ||
            o.MaximumDocumentBytes < 1 || o.MaximumDocumentBytes > EInvoice.Validation.XmlInputLimits.HardMaxBytes || o.DocumentTimeout is { } timeout && timeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(options), "Invalid batch limits.");
        var memoryWorkers = (int)Math.Min(int.MaxValue, o.WorkerMemoryBudgetBytes / o.EstimatedBytesPerWorker);
        workerLimit = Math.Min(o.MaximumWorkers, Math.Min(o.MaximumCpuWorkers, memoryWorkers));
        if (o.MinimumWorkers > workerLimit)
            throw new ArgumentException("Minimum workers exceeds CPU or memory worker budget.", nameof(options));
    }

    public async IAsyncEnumerable<BatchValidationResult> ValidateAsync(IAsyncEnumerable<BatchValidationDocument> documents,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(documents);
        if (!enumerationGate.Wait(0))
            throw new InvalidOperationException("This batch validator already has an active enumeration.");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var output = Channel.CreateBounded<BatchValidationResult>(new BoundedChannelOptions(options.ResultCapacity)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait
        });
        var pump = PumpAsync(documents, output.Writer, stop.Token);
        try
        {
            await foreach (var result in output.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                yield return result;
            await pump.ConfigureAwait(false);
        }
        finally
        {
            stop.Cancel();
            try
            {
                await pump.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            finally { enumerationGate.Release(); }
        }
    }

    private async Task PumpAsync(IAsyncEnumerable<BatchValidationDocument> documents, ChannelWriter<BatchValidationResult> output, CancellationToken token)
    {
        var queues = new Dictionary<string, Queue<Pending>>(StringComparer.Ordinal);
        var tenantOrder = new Queue<string>();
        var active = new List<(string Tenant, Task<BatchValidationResult> Task)>();
        var activePerTenant = new Dictionary<string, int>(StringComparer.Ordinal);
        var queued = 0;
        long queuedBytes = 0;
        var workers = options.MinimumWorkers;
        long index = 0;
        Task<bool>? read = null;
        IAsyncEnumerator<BatchValidationDocument>? iterator = null;
        var ended = false;
        try
        {
            iterator = documents.GetAsyncEnumerator(token);
            while (!ended || queued > 0 || active.Count > 0 || read is not null)
            {
                token.ThrowIfCancellationRequested();
                BatchTelemetry.RecordDepth(queued, active.Count);
                // One pending MoveNext is included in the documented queue bound.
                if (!ended && read is null && queued < options.QueueCapacity)
                    read = iterator.MoveNextAsync().AsTask();
                if (queued > workers && workers < workerLimit)
                    workers++;
                else if (queued == 0 && active.Count < workers && workers > options.MinimumWorkers)
                    workers--;
                var attempts = tenantOrder.Count;
                while (active.Count < workers && attempts-- > 0 && tenantOrder.Count > 0)
                {
                    var tenant = tenantOrder.Dequeue();
                    var queue = queues[tenant];
                    if (activePerTenant.GetValueOrDefault(tenant) >= options.MaximumWorkersPerTenant)
                    {
                        tenantOrder.Enqueue(tenant);
                        continue;
                    }
                    var item = queue.Dequeue();
                    queued--;
                    queuedBytes -= item.Document.Xml.Length;
                    if (queue.Count > 0)
                        tenantOrder.Enqueue(tenant);
                    else
                        queues.Remove(tenant);
                    activePerTenant[tenant] = activePerTenant.GetValueOrDefault(tenant) + 1;
                    active.Add((tenant, Task.Run(() => ExecuteAsync(item, token))));
                    attempts = tenantOrder.Count;
                }
                var ready = active.FindIndex(x => x.Task.IsCompleted);
                if (ready >= 0)
                {
                    var item = active[ready];
                    active.RemoveAt(ready);
                    if (--activePerTenant[item.Tenant] == 0)
                        activePerTenant.Remove(item.Tenant);
                    await output.WriteAsync(await item.Task.ConfigureAwait(false), token).ConfigureAwait(false);
                    continue;
                }
                if (read is { IsCompleted: true })
                {
                    if (!await read.ConfigureAwait(false))
                    {
                        ended = true;
                        read = null;
                        continue;
                    }
                    var document = iterator.Current;
                    read = null;
                    var current = index++;
                    var xml = document?.Xml;
                    string? error = document is null ? "Document is null." :
                        string.IsNullOrWhiteSpace(document.CorrelationId) || document.CorrelationId.Length > 256 ? "Invalid correlation identifier." :
                        string.IsNullOrWhiteSpace(document.TenantId) || document.TenantId.Length > 256 ? "Invalid tenant identifier." :
                        string.IsNullOrWhiteSpace(document.RuleVersion) || document.RuleVersion.Length > 256 ? "Invalid rule version." :
                        xml is null || xml.Length > options.MaximumDocumentBytes ? "Document exceeds the input limit or is null." : null;
                    if (error is null && document is not null && !queues.ContainsKey(document.TenantId) &&
                        !activePerTenant.ContainsKey(document.TenantId) && queues.Keys.Union(activePerTenant.Keys, StringComparer.Ordinal).Count() >= options.MaximumTenants)
                        error = "Tenant limit reached.";
                    if (error is null && document is not null && queues.TryGetValue(document.TenantId, out var existing) && existing.Count >= options.MaximumQueuedPerTenant)
                        error = "Tenant queue limit reached.";
                    if (error is null && xml is not null && xml.Length > options.MaximumQueuedBytes - queuedBytes)
                        error = "Batch queue byte limit reached.";
                    if (error is not null || document is null || xml is null)
                    {
                        BatchTelemetry.RecordRejection();
                        await output.WriteAsync(new(current, document?.CorrelationId is { Length: <= 256 } id ? id : null,
                            document?.TenantId is { Length: <= 256 } tenant ? tenant : null, BatchDocumentStatus.Rejected, null, error), token).ConfigureAwait(false);
                        continue;
                    }
                    if (!queues.TryGetValue(document.TenantId, out var target))
                    {
                        target = new Queue<Pending>();
                        queues.Add(document.TenantId, target);
                        tenantOrder.Enqueue(document.TenantId);
                    }
                    // Snapshot only after all count and size admission checks.
                    target.Enqueue(new Pending(current, document with
                    {
                        Xml = (byte[])xml.Clone()
                    }));
                    queued++;
                    queuedBytes += xml.Length;
                    continue;
                }
                var waits = active.Select(x => (Task)x.Task).ToList();
                if (read is not null)
                    waits.Add(read);
                if (waits.Count == 0)
                    break;
                await Task.WhenAny(waits).WaitAsync(token).ConfigureAwait(false);
            }
            output.TryComplete();
        }
        catch (Exception ex) { output.TryComplete(ex); }
        finally
        {
            // Synchronous validators and callbacks that ignore cancellation may keep running.
            // Never abandon or reuse their slots while they are still active.
            if (read is not null)
            {
                try
                {
                    await read.ConfigureAwait(false);
                }
                catch { }
            }
            try
            {
                await Task.WhenAll(active.Select(x => x.Task)).ConfigureAwait(false);
            }
            catch { }
            if (iterator is not null)
            {
                try
                {
                    await iterator.DisposeAsync().ConfigureAwait(false);
                }
                catch { }
            }
        }
    }

    private async Task<BatchValidationResult> ExecuteAsync(Pending pending, CancellationToken token)
    {
        var watch = Stopwatch.StartNew();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        // Timer-based cancellation is cooperative. A synchronous validator cannot be terminated here.
        if (options.DocumentTimeout is { } limit && limit <= TimeSpan.FromMilliseconds(uint.MaxValue - 1d))
            deadline.CancelAfter(limit);
        try
        {
            var result = await validate(pending.Document, deadline.Token).ConfigureAwait(false);
            if (options.DocumentTimeout is { } timeout && (deadline.IsCancellationRequested || watch.Elapsed > timeout))
                return new(pending.Index, pending.Document.CorrelationId, pending.Document.TenantId, BatchDocumentStatus.TimedOut, null, "Validation exceeded the configured execution time.");
            if (result is null || !SafeResult(result))
                return new(pending.Index, pending.Document.CorrelationId, pending.Document.TenantId, BatchDocumentStatus.Failed, null, "Validator returned an invalid or oversized result.");
            return new(pending.Index, pending.Document.CorrelationId, pending.Document.TenantId, BatchDocumentStatus.Completed, result, null);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && deadline.IsCancellationRequested)
        { return new(pending.Index, pending.Document.CorrelationId, pending.Document.TenantId, BatchDocumentStatus.TimedOut, null, "Validation exceeded the configured execution time."); }
        catch (Exception) { return new(pending.Index, pending.Document.CorrelationId, pending.Document.TenantId, BatchDocumentStatus.Failed, null, "Document validation failed."); }
    }

    private static bool SafeResult(Result result)
    {
        if (result.Issues is null || result.Issues.Count > 1000 || result.Complete && result.RejectedDuringSchema) return false;
        if (result.Profile is { } profile && (profile.SpecificationId is null || profile.SpecificationId.Length > 16384 || profile.ProcessId is { Length: > 16384 })) return false;
        long total = 0;
        foreach (var issue in result.Issues)
        {
            if (issue is null || string.IsNullOrWhiteSpace(issue.Stage) || issue.Severity is not ("error" or "warning" or "information") || issue.Message is null) return false;
            foreach (var value in new[] { issue.Stage, issue.Severity, issue.Message, issue.Rule, issue.Location, issue.Test })
            {
                if (value is { Length: > 16384 }) return false;
                total += value?.Length ?? 0;
                if (total > 1_000_000) return false;
            }
        }
        return true;
    }
    private sealed record Pending(long Index, BatchValidationDocument Document);
}
