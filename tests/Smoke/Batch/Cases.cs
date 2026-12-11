// Checks batch correlation, concurrency, failures and expired work.

using System.Runtime.CompilerServices;
using EInvoice.SDK.Batch;
using EInvoice.Validation;

namespace SmokeCases.Batch;

internal static class Cases
{
    public static async Task Run()
    {
        var instruments = new System.Collections.Concurrent.ConcurrentBag<string>();
        using var listener = new System.Diagnostics.Metrics.MeterListener();
        listener.InstrumentPublished = (instrument, observer) => { if (instrument.Meter.Name == BatchTelemetry.InstrumentationName) observer.EnableMeasurementEvents(instrument); };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, state) => instruments.Add(instrument.Name));
        listener.Start();
        var running = 0;
        var peak = 0;
        var validator = new InvoiceBatchValidator(document =>
        {
            var now = Interlocked.Increment(ref running);
            int previous;
            do
            {
                previous = Volatile.Read(ref peak);
                if (now <= previous)
                    break;
            }
            while (Interlocked.CompareExchange(ref peak, now, previous) != previous);
            try
            {
                Thread.Sleep(10);
                if (document.CorrelationId == "fault")
                    throw new InvalidOperationException("private error");
                return new Result(Array.Empty<Issue>(), true);
            }
            finally { Interlocked.Decrement(ref running); }
        }, new BatchValidationOptions
        {
            MaximumWorkers = 2,
            MaximumCpuWorkers = 2,
            QueueCapacity = 8,
            MaximumQueuedPerTenant = 8,
            MaximumWorkersPerTenant = 1,
            ResultCapacity = 2
        });
        var results = new List<BatchValidationResult>();
        await foreach (var result in validator.ValidateAsync(Documents()))
            results.Add(result);
        if (results.Count != 4 || results.Select(x => x.Index).Distinct().Count() != 4 || peak > 2 ||
            results.Single(x => x.CorrelationId == "fault").Status != BatchDocumentStatus.Failed ||
            results.Where(x => x.CorrelationId != "fault").Any(x => x.Status != BatchDocumentStatus.Completed || x.Validation?.IsValid != true))
            throw new Exception("Batch correlation, isolation or concurrency limit failed.");

        var timeout = new InvoiceBatchValidator(_ => { Thread.Sleep(10); return new Result(Array.Empty<Issue>(), true); },
            new BatchValidationOptions { DocumentTimeout = TimeSpan.FromTicks(1) });
        await foreach (var result in timeout.ValidateAsync(One()))
            if (result.Status != BatchDocumentStatus.TimedOut || result.Validation is not null)
                throw new Exception("Expired work was reported as valid.");

        var bounded = new InvoiceBatchValidator(_ => new Result(Array.Empty<Issue>(), true),
            new BatchValidationOptions { MaximumDocumentBytes = 2, MaximumQueuedBytes = 2 });
        _ = new InvoiceBatchValidator(_ => new Result(Array.Empty<Issue>(), true),
            new BatchValidationOptions { MaximumDocumentBytes = 100_000_000, MaximumQueuedBytes = 100_000_000 });
        var rejected = new List<BatchValidationResult>();
        await foreach (var result in bounded.ValidateAsync(One()))
            rejected.Add(result);
        if (rejected.Count != 1 || rejected[0].Status != BatchDocumentStatus.Rejected || rejected[0].Validation is not null)
            throw new Exception("Oversized batch input was not rejected.");

        if (!instruments.Contains("einvoice.batch.queue.depth") || !instruments.Contains("einvoice.batch.workers.active") || !instruments.Contains("einvoice.batch.rejected"))
            throw new Exception("Batch telemetry did not record bounded queue and rejection measurements.");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try
        {
            await foreach (var _ in validator.ValidateAsync(One(), cancelled.Token))
            {
            }
            throw new Exception("Cancelled batch completed normally.");
        }
        catch (OperationCanceledException) { }
    }

    private static async IAsyncEnumerable<BatchValidationDocument> Documents([EnumeratorCancellation] CancellationToken token = default)
    {
        foreach (var (id, tenant) in new[] { ("1", "a"), ("2", "b"), ("fault", "a"), ("4", "b") })
        {
            token.ThrowIfCancellationRequested();
            yield return new BatchValidationDocument(id, tenant, "<invoice/>"u8.ToArray(), "v1");
            await Task.Yield();
        }
    }
    private static async IAsyncEnumerable<BatchValidationDocument> One()
    {
        yield return new BatchValidationDocument("1", "a", "<invoice/>"u8.ToArray(), "v1");
        await Task.Yield();
    }
}
