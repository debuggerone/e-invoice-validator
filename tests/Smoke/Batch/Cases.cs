// Checks batch correlation, concurrency, failures and expired work.

using System.Runtime.CompilerServices;
using EInvoice.SDK.Batch;
using EInvoice.Validation;
using System.Text;
using System.Text.Json;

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

        var asyncRunning = 0;
        var asyncPeak = 0;
        var asynchronous = new InvoiceBatchValidator(async (_, token) =>
        {
            var current = Interlocked.Increment(ref asyncRunning);
            int prior;
            do { prior = Volatile.Read(ref asyncPeak); if (current <= prior) break; }
            while (Interlocked.CompareExchange(ref asyncPeak, current, prior) != prior);
            try { await Task.Delay(10, token); return new Result([], true); }
            finally { Interlocked.Decrement(ref asyncRunning); }
        }, new BatchValidationOptions { MaximumWorkers = 2, MaximumCpuWorkers = 2, MaximumWorkersPerTenant = 2 });
        var asyncResults = new List<BatchValidationResult>();
        await foreach (var result in asynchronous.ValidateAsync(Documents())) asyncResults.Add(result);
        if (asyncResults.Count != 4 || asyncPeak > 2 || asyncResults.Any(x => x.Validation?.IsValid != true))
            throw new Exception("Asynchronous batch validation exceeded limits or lost results.");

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
        var issuer = new InvoiceBatchIssuer(new InvoiceBatchValidator(_ => new Result(Array.Empty<Issue>(), true)));
        var issued = await issuer.IssueAsync([
            new BatchIssueDocument("valid", "a", SmokeCases.Documents.JsonCases.Input(SmokeCases.Documents.JsonCases.Document()), "v1"),
            new BatchIssueDocument("invalid", "a", "{}"u8.ToArray(), "v1")
        ]);
        if (issued.Count != 2 || issued[0].Xml is null || issued[1].Status != BatchDocumentStatus.Rejected || issued[1].Xml is not null)
            throw new Exception("Batch issuance did not isolate invalid JSON.");
        var validJson = Encoding.UTF8.GetString(SmokeCases.Documents.JsonCases.Input(SmokeCases.Documents.JsonCases.Document()));
        var batchJson = Encoding.UTF8.GetBytes("{\"documents\":[{\"correlationId\":\"ok\",\"invoice\":" + validJson + "},{\"correlationId\":\"bad\",\"invoice\":{}}]}");
        var jsonResults = await JsonInvoiceBatch.IssueAsync(batchJson, (_, _) => Task.FromResult(new Result(Array.Empty<Issue>(), true)));
        if (jsonResults.Count != 2 || jsonResults[0].Xml is null || jsonResults[1].Outcome != "rejected" || jsonResults[1].Xml is not null)
            throw new Exception("JSON batch did not isolate the invalid document.");
        var failedValidation = await JsonInvoiceBatch.IssueAsync(batchJson, (_, _) => throw new InvalidOperationException("Unavailable validator"));
        if (failedValidation[0].Outcome != "incomplete" || failedValidation[0].Xml is not null)
            throw new Exception("JSON batch misreported a validator failure as a document rejection.");
        var changedValidation = await JsonInvoiceBatch.IssueAsync(batchJson, (bytes, _) =>
        {
            bytes[0] ^= 1;
            return Task.FromResult(new Result([], true));
        });
        if (changedValidation[0].Outcome != "incomplete" || changedValidation[0].Xml is not null)
            throw new Exception("JSON batch returned XML after the validation input was changed.");
        try
        {
            await JsonInvoiceBatch.IssueAsync("{\"documents\":[],\"documents\":[]}"u8.ToArray(), (_, _) => Task.FromResult(new Result([], true)));
            throw new Exception("JSON batch accepted duplicate top-level properties.");
        }
        catch (JsonException) { }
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
