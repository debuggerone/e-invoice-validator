// Checks batch correlation, concurrency, failures and expired work.

using System.Runtime.CompilerServices;
using EInvoice.SDK.Batch;
using EInvoice.SDK;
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

        var cancellationObserved = false;
        var cancellable = new InvoiceBatchValidator(async (document, token) =>
        {
            if (document.CorrelationId == "slow")
            {
                try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
                catch (OperationCanceledException) { cancellationObserved = true; throw; }
            }
            return new Result([], true);
        }, new BatchValidationOptions { MaximumWorkers = 1, MaximumCpuWorkers = 1, DocumentTimeout = TimeSpan.FromMilliseconds(100) });
        var timedResults = new List<BatchValidationResult>();
        await foreach (var result in cancellable.ValidateAsync(SlowThenFast())) timedResults.Add(result);
        if (!cancellationObserved || timedResults.Count != 2 || timedResults.Single(x => x.CorrelationId == "slow").Status != BatchDocumentStatus.TimedOut ||
            timedResults.Single(x => x.CorrelationId == "fast").Validation?.IsValid != true)
            throw new Exception("Cooperative timeout did not cancel the item and allow its neighbor to complete.");

        var occupied = 0;
        var overlap = false;
        var uncooperative = new InvoiceBatchValidator(async (_, _) =>
        {
            if (Interlocked.Increment(ref occupied) != 1) overlap = true;
            try { await Task.Delay(100); return new Result([], true); }
            finally { Interlocked.Decrement(ref occupied); }
        }, new BatchValidationOptions { MaximumWorkers = 1, MaximumCpuWorkers = 1, DocumentTimeout = TimeSpan.FromMilliseconds(10) });
        var expired = new List<BatchValidationResult>();
        await foreach (var result in uncooperative.ValidateAsync(SlowThenFast())) expired.Add(result);
        if (overlap || expired.Count != 2 || expired.Any(x => x.Status != BatchDocumentStatus.TimedOut))
            throw new Exception("Timed-out callbacks that ignore cancellation must retain their worker slots until they finish.");

        var invalidReply = new InvoiceBatchValidator(document => document.CorrelationId == "slow"
            ? new Result(null!, true) : new Result([], true));
        var replyResults = new List<BatchValidationResult>();
        await foreach (var result in invalidReply.ValidateAsync(SlowThenFast())) replyResults.Add(result);
        if (replyResults.Single(x => x.CorrelationId == "slow").Status != BatchDocumentStatus.Failed ||
            replyResults.Single(x => x.CorrelationId == "fast").Validation?.IsValid != true)
            throw new Exception("Malformed validator results were not isolated.");

        var bounded = new InvoiceBatchValidator(_ => new Result(Array.Empty<Issue>(), true),
            new BatchValidationOptions { MaximumDocumentBytes = 2, MaximumQueuedBytes = 2 });
        _ = new InvoiceBatchValidator(_ => new Result(Array.Empty<Issue>(), true),
            new BatchValidationOptions { MaximumDocumentBytes = 100_000_000, MaximumQueuedBytes = 100_000_000 });
        var rejected = new List<BatchValidationResult>();
        await foreach (var result in bounded.ValidateAsync(One()))
            rejected.Add(result);
        if (rejected.Count != 1 || rejected[0].Status != BatchDocumentStatus.Rejected || rejected[0].Validation is not null)
            throw new Exception("Oversized batch input was not rejected.");

        var smallSdk = new EInvoiceSdk(new ProfileRuleRegistry([]), new Validator(new SaxonSchematron(), null, new XmlInputLimits(4, 4)));
        foreach (var selectedOptions in new BatchValidationOptions?[] { null, new() { MaximumDocumentBytes = 5 } })
        {
            var sized = new List<BatchValidationResult>();
            await foreach (var result in new InvoiceBatchValidator(smallSdk, selectedOptions).ValidateAsync(SizedDocuments())) sized.Add(result);
            if (sized.Single(r => r.CorrelationId == "exact").Status != BatchDocumentStatus.Completed ||
                sized.Single(r => r.CorrelationId == "over").Status != BatchDocumentStatus.Rejected)
                throw new Exception("SDK batch admission did not honor its validator's byte limit.");
        }
        var smallWorker = new IsolatedValidator(new ValidationWorkerOptions(Path.GetFullPath("synthetic-worker"), [], TimeSpan.FromSeconds(1), 64_000_000, 32_000_000)
        { InputLimits = new XmlInputLimits(4, 4) });
        var oversizedWorkerBatch = new List<BatchValidationResult>();
        await foreach (var result in new InvoiceBatchValidator(smallWorker, Path.GetFullPath("trusted-rules"), "v1",
            new BatchValidationOptions { MaximumDocumentBytes = 5 }).ValidateAsync(SizedDocuments())) oversizedWorkerBatch.Add(result);
        if (oversizedWorkerBatch.Single(r => r.CorrelationId == "over").Status != BatchDocumentStatus.Rejected)
            throw new Exception("Isolated batch admission exceeded the worker's byte limit.");

        if (!instruments.Contains("einvoice.batch.queue.depth") || !instruments.Contains("einvoice.batch.workers.active") || !instruments.Contains("einvoice.batch.rejected"))
            throw new Exception("Batch telemetry did not record bounded queue and rejection measurements.");
        var issuer = new InvoiceBatchIssuer(new InvoiceBatchValidator(_ => new Result(Array.Empty<Issue>(), true)));
        var issued = await issuer.IssueAsync([
            new BatchIssueDocument("valid", "a", SmokeCases.Documents.JsonCases.Input(SmokeCases.Documents.JsonCases.Document()), "v1"),
            new BatchIssueDocument("invalid", "a", "{}"u8.ToArray(), "v1")
        ]);
        if (issued.Count != 2 || issued[0].Xml is null || issued[1].Status != BatchDocumentStatus.Rejected || issued[1].Xml is not null)
            throw new Exception("Batch issuance did not isolate invalid JSON.");
        var worker = new IsolatedValidator(new ValidationWorkerOptions(Path.GetFullPath("synthetic-worker"), [], TimeSpan.FromSeconds(1), 64_000_000, 32_000_000));
        var isolatedIssuer = new InvoiceBatchIssuer(worker, Path.GetFullPath("trusted-rules"), "selected");
        var mismatch = await isolatedIssuer.IssueAsync([new BatchIssueDocument("wrong", "a", SmokeCases.Documents.JsonCases.Input(SmokeCases.Documents.JsonCases.Document()), "other")]);
        if (mismatch[0].Xml is not null || mismatch[0].Validation?.Outcome != "incomplete" || mismatch[0].Validation?.Issues[0].Stage != "configuration")
            throw new Exception("The isolated batch issuer did not enforce its host-selected version.");
        if (OperatingSystem.IsLinux() && File.Exists("/bin/sh") && File.Exists("/bin/sleep"))
        {
            var singleSlot = new IsolatedValidator(new ValidationWorkerOptions("/bin/sh", ["-c", "exec /bin/sleep 10"], TimeSpan.FromSeconds(3),
                128_000_000, 64_000_000, MaxConcurrency: 1, MaxQueued: 0) { InputLimits = new XmlInputLimits(4, 4) });
            using var stopWorker = new CancellationTokenSource();
            var occupiedWorker = singleSlot.ValidateAsync("<x/>"u8.ToArray(), Path.GetFullPath("trusted-rules"), "v1", stopWorker.Token);
            await Task.Delay(100);
            var oversize = await singleSlot.ValidateAsync("<x />"u8.ToArray(), Path.GetFullPath("trusted-rules"), "v1");
            if (!oversize.Issues.Any(i => i.Message.Contains("byte limit", StringComparison.Ordinal)))
                throw new Exception("An oversized worker request occupied or waited for a worker slot.");
            stopWorker.Cancel();
            try { await occupiedWorker; } catch (OperationCanceledException) { }
            var sleepingWorker = new IsolatedValidator(new ValidationWorkerOptions("/bin/sh", ["-c", "exec /bin/sleep 10"], TimeSpan.FromSeconds(3), 128_000_000, 64_000_000));
            var boundedIssuer = new InvoiceBatchIssuer(sleepingWorker, Path.GetFullPath("trusted-rules"), "v1",
                new BatchValidationOptions { MaximumWorkers = 1, MaximumCpuWorkers = 1, DocumentTimeout = TimeSpan.FromMilliseconds(200) });
            var isolatedResults = await boundedIssuer.IssueAsync([
                new("first", "a", SmokeCases.Documents.JsonCases.Input(SmokeCases.Documents.JsonCases.Document()), "v1"),
                new("second", "a", SmokeCases.Documents.JsonCases.Input(SmokeCases.Documents.JsonCases.Document()), "v1")
            ]).WaitAsync(TimeSpan.FromSeconds(8));
            if (isolatedResults.Any(x => x.Status != BatchDocumentStatus.TimedOut || x.Xml is not null))
                throw new Exception("Isolated batch timeout did not withhold XML for stuck workers.");
        }
        var manyWarnings = Enumerable.Range(0, 6).Select(_ => new Issue("xsd", "warning", new string('\u0001', 16000))).ToArray();
        var diagnosticIssuer = new InvoiceBatchIssuer(new InvoiceBatchValidator(_ => new Result(manyWarnings, true), new BatchValidationOptions { MaximumWorkers = 1, MaximumCpuWorkers = 1 }));
        var diagnosticJson = SmokeCases.Documents.JsonCases.Input(SmokeCases.Documents.JsonCases.Document());
        var diagnostics = await diagnosticIssuer.IssueAsync([new("one", "a", diagnosticJson, "v1"), new("two", "a", diagnosticJson, "v1")]);
        if (diagnostics.Count(x => x.Xml is not null) != 1 || diagnostics.Count(x => x.Status == BatchDocumentStatus.Failed && x.Xml is null) != 1)
            throw new Exception("Batch issuance did not enforce its aggregate diagnostic byte budget.");
        var validJson = Encoding.UTF8.GetString(SmokeCases.Documents.JsonCases.Input(SmokeCases.Documents.JsonCases.Document()));
        var batchJson = Encoding.UTF8.GetBytes("{\"documents\":[{\"correlationId\":\"ok\",\"invoice\":" + validJson + "},{\"correlationId\":\"bad\",\"invoice\":{}}]}");
        var jsonResults = await JsonInvoiceBatch.IssueAsync(batchJson, (_, _) => Task.FromResult(new Result(Array.Empty<Issue>(), true)));
        if (jsonResults.Count != 2 || jsonResults[0].Xml is null || jsonResults[1].Outcome != "rejected" || jsonResults[1].Xml is not null)
            throw new Exception("JSON batch did not isolate the invalid document.");
        var validBytes = Encoding.UTF8.GetBytes(validJson);
        var modelLimits = new EInvoice.SDK.Invoices.InvoiceReadLimits(100_000, 100_000, 100_000, 100_000);
        var preparedXml = EInvoice.SDK.Invoices.InvoiceJson.PrepareXml(EInvoice.SDK.Invoices.InvoiceJson.Read(validBytes, validBytes.Length), modelLimits);
        var batchLimits = new BatchValidationOptions { MaximumJsonDocumentBytes = validBytes.Length, MaximumBatchJsonBytes = batchJson.Length,
            MaximumBatchXmlBytes = preparedXml.Length, MaximumDocumentBytes = preparedXml.Length, MaximumQueuedBytes = preparedXml.Length,
            InvoiceProcessingLimits = modelLimits };
        var exactBatch = await JsonInvoiceBatch.IssueAsync(batchJson, (_, _) => Task.FromResult(new Result([], true)), batchLimits);
        var shortDocument = await JsonInvoiceBatch.IssueAsync(batchJson, (_, _) => Task.FromResult(new Result([], true)),
            batchLimits with { MaximumJsonDocumentBytes = validBytes.Length - 1 });
        var shortOutput = await JsonInvoiceBatch.IssueAsync(batchJson, (_, _) => Task.FromResult(new Result([], true)),
            batchLimits with { MaximumBatchXmlBytes = preparedXml.Length - 1 });
        var validationCalls = 0;
        var shortQueue = await JsonInvoiceBatch.IssueAsync(batchJson, (_, _) => { validationCalls++; return Task.FromResult(new Result([], true)); },
            batchLimits with { MaximumQueuedBytes = preparedXml.Length - 1 });
        if (exactBatch[0].Xml is null || shortDocument[0].Outcome != "rejected" || shortOutput[0].Outcome != "incomplete" ||
            shortQueue[0].Outcome != "incomplete" || validationCalls != 0)
            throw new Exception("Configured JSON batch document and prepared XML boundaries were not enforced.");
        var configuredSdk = new EInvoiceSdk(new ProfileRuleRegistry([]), new Validator(new SaxonSchematron(), null, new XmlInputLimits(100_000, 100_000)));
        var configuredIssuer = new InvoiceBatchIssuer(configuredSdk, batchLimits);
        var sdkExact = await configuredIssuer.IssueAsync([new("exact", "a", validBytes, "v1")]);
        var sdkShort = await new InvoiceBatchIssuer(configuredSdk, batchLimits with { MaximumJsonDocumentBytes = validBytes.Length - 1 })
            .IssueAsync([new("over", "a", validBytes, "v1")]);
        if (sdkExact[0].Status != BatchDocumentStatus.Completed || sdkShort[0].Status != BatchDocumentStatus.Rejected)
            throw new Exception("SDK JSON batch issuance did not use its configured per-document bound.");
        try
        {
            await JsonInvoiceBatch.IssueAsync(batchJson, (_, _) => Task.FromResult(new Result([], true)), batchLimits with { MaximumBatchJsonBytes = batchJson.Length - 1 });
            throw new Exception("JSON batch exceeded its configured input limit.");
        }
        catch (ArgumentException) { }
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
        var malformedValidation = await JsonInvoiceBatch.IssueAsync(batchJson, (_, _) => Task.FromResult(new Result(null!, true)));
        if (malformedValidation[0].Outcome != "incomplete" || malformedValidation[0].Xml is not null || malformedValidation[1].Outcome != "rejected")
            throw new Exception("JSON batch did not isolate a malformed validation response.");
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
    private static async IAsyncEnumerable<BatchValidationDocument> SizedDocuments()
    {
        yield return new("exact", "a", "<x/>"u8.ToArray(), "v1");
        yield return new("over", "a", "<x />"u8.ToArray(), "v1");
        await Task.Yield();
    }
    private static async IAsyncEnumerable<BatchValidationDocument> One()
    {
        yield return new BatchValidationDocument("1", "a", "<invoice/>"u8.ToArray(), "v1");
        await Task.Yield();
    }
    private static async IAsyncEnumerable<BatchValidationDocument> SlowThenFast()
    {
        yield return new BatchValidationDocument("slow", "a", "<invoice/>"u8.ToArray(), "v1");
        await Task.Yield();
        yield return new BatchValidationDocument("fast", "a", "<invoice/>"u8.ToArray(), "v1");
    }
}
