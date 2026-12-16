// Process-local, single-credential job store. No input or job data is persisted.
using EInvoice.SDK.Batch;
using EInvoice.Validation;
using System.Security.Cryptography;
using System.Text.Json;

internal sealed class ValidationJobs : BackgroundService
{
    private sealed record Item(string Id, byte[] Xml);
    private sealed record Job(string Key, Task<byte[]> Work, DateTimeOffset Expires);
    private readonly Dictionary<Guid, Job> jobs = [];
    private readonly CancellationTokenSource shutdown = new();
    private const string Media = "application/x-ndjson";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public IResult Submit(byte[] body, string version, string digest,
        Func<BatchValidationDocument, CancellationToken, Task<Result>> validate, bool background)
    {
        Item[]? items;
        try { items = JsonSerializer.Deserialize<Item[]>(body, Json); }
        catch (JsonException) { return Results.BadRequest(); }
        if (items is not { Length: > 0 and <= 256 } ||
            items.Any(x => x == null || string.IsNullOrWhiteSpace(x.Id) || x.Id.Length > 128 || x.Xml is not { Length: > 0 }) ||
            items.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != items.Length)
            return Results.BadRequest();
        var validator = InvoiceBatchValidator.WithValidation(validate, new BatchValidationOptions
        {
            MaximumWorkers = 2, ResultCapacity = 2, QueueCapacity = 4, MaximumQueuedPerTenant = 4
        });
        async IAsyncEnumerable<BatchValidationDocument> Documents()
        {
            await Task.CompletedTask;
            foreach (var item in items) yield return new(item.Id, "api", item.Xml, version);
        }
        async Task Stream(Stream stream, CancellationToken token)
        {
            await foreach (var row in validator.ValidateAsync(Documents(), token))
            {
                var xml = items[checked((int)row.Index)].Xml;
                var result = row.Validation;
                var line = new
                {
                    row.Index, id = row.CorrelationId, sha256 = Convert.ToHexString(SHA256.HashData(xml)).ToLowerInvariant(),
                    ruleVersion = version, ruleManifestSha256 = digest, outcome = result?.Outcome ?? "technical-error",
                    status = row.Status.ToString(), row.Error, issueCount = result?.Issues.Count,
                    issues = result?.Issues.Take(32).Select(x => new { x.Stage, x.Severity,
                        rule = x.Rule is { Length: <= 256 } ? x.Rule : null })
                };
                await JsonSerializer.SerializeAsync(stream, line, Json, token);
                await stream.WriteAsync("\n"u8.ToArray(), token);
                await stream.FlushAsync(token);
            }
        }
        if (!background) return new StreamingResponse(Stream);
        var key = digest + ":" + version + ":" + Convert.ToHexString(SHA256.HashData(body));
        lock (jobs)
        {
            foreach (var pair in jobs)
                if (pair.Value.Key == key && pair.Value.Expires > DateTimeOffset.UtcNow && !pair.Value.Work.IsFaulted)
                    return Accepted(pair.Key);
            if (jobs.Count >= 4) return Results.StatusCode(429);
            var id = Guid.NewGuid();
            var work = Task.Run(async () =>
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token);
                timeout.CancelAfter(TimeSpan.FromMinutes(10));
                using var buffer = new MemoryStream();
                await Stream(buffer, timeout.Token);
                return buffer.ToArray();
            });
            jobs.Add(id, new(key, work, DateTimeOffset.UtcNow.AddMinutes(15)));
            return Accepted(id);
        }
    }

    private static IResult Accepted(Guid id) => Results.Accepted($"/v1/invoices/validation-jobs/{id}", new { id });

    public IResult Read(Guid id)
    {
        lock (jobs)
        {
            if (!jobs.TryGetValue(id, out var job) || job.Expires <= DateTimeOffset.UtcNow) return Results.NotFound();
            if (!job.Work.IsCompleted) return Accepted(id);
            if (!job.Work.IsCompletedSuccessfully) return Results.Problem(statusCode: 503, title: "Batch execution incomplete.");
            return Results.Bytes(job.Work.Result, Media);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
                lock (jobs)
                    foreach (var pair in jobs.ToArray())
                        if (pair.Value.Expires <= DateTimeOffset.UtcNow && pair.Value.Work.IsCompleted)
                        {
                            _ = pair.Value.Work.Exception;
                            jobs.Remove(pair.Key);
                        }
        }
        finally { shutdown.Cancel(); }
    }

    private sealed class StreamingResponse(Func<Stream, CancellationToken, Task> write) : IResult
    {
        public Task ExecuteAsync(HttpContext context)
        {
            context.Response.ContentType = Media;
            return write(context.Response.Body, context.RequestAborted);
        }
    }
}
