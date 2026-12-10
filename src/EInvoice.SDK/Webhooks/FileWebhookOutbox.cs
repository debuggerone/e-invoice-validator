// Persists and coordinates pending webhook deliveries.

using System.Net;
using System.Text.Json;

namespace EInvoice.SDK.Webhooks;

public sealed record WebhookDelivery(Guid Id, HttpStatusCode? Status, string? Error);
public sealed record WebhookQueueCapacity(int Pending, int Limit);

/// <summary>File-backed durable queue using shared-filesystem locks; receivers must deduplicate event IDs.</summary>
public sealed class FileWebhookOutbox
{
    private readonly string directory;
    private readonly int maxPending;
    private readonly TimeProvider clock;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly SemaphoreSlim dispatchGate = new(1, 1);
    private const int MaxEventBytes = 64 * 1024;

    public FileWebhookOutbox(string directory) : this(directory, 10_000) { }

    public FileWebhookOutbox(string directory, int maxPending) : this(directory, maxPending, TimeProvider.System) { }

    public FileWebhookOutbox(string directory, int maxPending, TimeProvider clock)
    {
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        if (maxPending is < 1 or > 100_000)
            throw new ArgumentOutOfRangeException(nameof(maxPending));
        this.maxPending = maxPending;
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        this.directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(this.directory);
    }

    public async Task EnqueueAsync(WebhookEvent notification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notification);
        if (notification.Id == Guid.Empty || string.IsNullOrWhiteSpace(notification.Type) || string.IsNullOrWhiteSpace(notification.ResourceId))
            throw new ArgumentException("Event ID, type and resource ID are required.", nameof(notification));
        var payload = JsonSerializer.SerializeToUtf8Bytes(notification);
        if (payload.Length > MaxEventBytes)
            throw new ArgumentException("Event exceeds the size limit.", nameof(notification));
        var target = EventPath(notification.Id);
        await gate.WaitAsync(cancellationToken);
        try
        {
            using var storageLock = await AcquireLockAsync(".queue.lock", cancellationToken);
            EnsureConfiguration();
            if (File.Exists(QuarantinePath(Path.GetFileName(target))))
                throw new InvalidOperationException("Event ID is quarantined and requires operator review.");
            if (File.Exists(target))
            {
                if (new FileInfo(target).Length > MaxEventBytes)
                    throw new InvalidDataException("Stored event exceeds the size limit.");
                var existing = await File.ReadAllBytesAsync(target, cancellationToken);
                if (!existing.AsSpan().SequenceEqual(payload))
                    throw new InvalidOperationException("Event ID already exists with different content.");
                return;
            }
            DeleteRetry(notification.Id); // Remove retry state left after an interrupted deletion.
            if (CountPending(cancellationToken) >= maxPending)
                throw new IOException("Webhook outbox is full.");
            var temporary = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
                {
                    await stream.WriteAsync(payload, cancellationToken);
                    await stream.FlushAsync(cancellationToken);
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temporary, target);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        finally { gate.Release(); }
    }

    private int CountPending(CancellationToken cancellationToken)
    {
        var count = 0;
        foreach (var _ in Directory.EnumerateFiles(directory, "*.json"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++count >= maxPending)
                break;
        }
        return count;
    }

    public async Task<WebhookQueueCapacity> GetCapacityAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            using var storageLock = await AcquireLockAsync(".queue.lock", cancellationToken);
            EnsureConfiguration();
            return new WebhookQueueCapacity(CountPending(cancellationToken), maxPending);
        }
        finally { gate.Release(); }
    }

    private sealed record RetryState(int Attempts, DateTimeOffset NextAttempt);
    private sealed record Candidate(string Path, WebhookEvent Event, RetryState? Retry, DateTimeOffset AvailableAt);

    public async Task<IReadOnlyList<WebhookDelivery>> DispatchAsync(IWebhookSender sender, int limit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        if (limit is <= 0 or > 1000)
            throw new ArgumentOutOfRangeException(nameof(limit));
        await dispatchGate.WaitAsync(cancellationToken);
        try
        {
            using var dispatchLock = await AcquireLockAsync(".dispatch.lock", cancellationToken);
            var results = new List<WebhookDelivery>();
            var candidates = new List<Candidate>();
            await gate.WaitAsync(cancellationToken);
            try
            {
                using var queueLock = await AcquireLockAsync(".queue.lock", cancellationToken);
                EnsureConfiguration();
                RecoverQuarantinedRetries(results, cancellationToken);
                foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        if (new FileInfo(path).Length > MaxEventBytes)
                            throw new InvalidDataException("Stored event exceeds the size limit.");
                        var payload = await File.ReadAllBytesAsync(path, cancellationToken);
                        var notification = JsonSerializer.Deserialize<WebhookEvent>(payload) ?? throw new InvalidDataException("Empty event record.");
                        if (notification.Id == Guid.Empty || string.IsNullOrWhiteSpace(notification.Type) || string.IsNullOrWhiteSpace(notification.ResourceId) || !string.Equals(path, EventPath(notification.Id), StringComparison.Ordinal))
                            throw new InvalidDataException("Event filename does not match its ID.");
                        var retry = await ReadRetryAsync(notification.Id, cancellationToken);
                        candidates.Add(new Candidate(path, notification, retry, retry?.NextAttempt ?? new DateTimeOffset(File.GetLastWriteTimeUtc(path))));
                    }
                    catch (Exception error) when (error is JsonException or InvalidDataException or NotSupportedException or IOException or UnauthorizedAccessException)
                    {
                        // Creating the destination is a storage-level operation; fail clearly if it is unavailable.
                        Directory.CreateDirectory(Path.Combine(directory, "quarantine"));
                        var message = "Invalid event moved to quarantine.";
                        try { Quarantine(path); }
                        catch (Exception moveError) when (moveError is IOException or UnauthorizedAccessException)
                        {
                            if (!Directory.Exists(directory) || !Directory.Exists(Path.Combine(directory, "quarantine")))
                                throw new IOException("Webhook outbox storage is unavailable.", moveError);
                            message = "Event could not be fully quarantined; operator review required.";
                        }
                        var id = Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var parsedId) ? parsedId : Guid.Empty;
                        results.Add(new WebhookDelivery(id, null, message));
                    }
                }
            }
            finally { gate.Release(); }

            foreach (var candidate in candidates.Where(x => x.Retry is null || x.Retry.NextAttempt <= clock.GetUtcNow())
                .OrderBy(x => x.AvailableAt).ThenBy(x => x.Path, StringComparer.Ordinal).Take(limit))
            {
                cancellationToken.ThrowIfCancellationRequested();
                HttpStatusCode? status = null;
                string? error = null;
                try { status = await sender.SendAsync(candidate.Event, cancellationToken); }
                catch (HttpRequestException) { error = "Delivery failed; the event remains queued."; }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { error = "Delivery timed out; the event remains queued."; }

                await gate.WaitAsync(cancellationToken);
                try
                {
                    using var queueLock = await AcquireLockAsync(".queue.lock", cancellationToken);
                    EnsureConfiguration();
                    if (status is not null && (int)status >= 200 && (int)status < 300)
                    {
                        // Removing retry state first ensures a crash can only cause an immediate duplicate.
                        DeleteRetry(candidate.Event.Id);
                        File.Delete(candidate.Path);
                    }
                    else
                    {
                        var attempts = Math.Min((candidate.Retry?.Attempts ?? 0) + 1, 20);
                        var seconds = Math.Min(3600, 30 * (1 << Math.Min(attempts - 1, 7)));
                        await WriteRetryAsync(candidate.Event.Id, new RetryState(attempts, clock.GetUtcNow().AddSeconds(seconds)), cancellationToken);
                    }
                }
                finally { gate.Release(); }
                results.Add(new WebhookDelivery(candidate.Event.Id, status, error));
            }
            return results;
        }
        finally { dispatchGate.Release(); }
    }

    private void DeleteRetry(Guid id)
    {
        try { File.Delete(RetryPath(id)); }
        catch (DirectoryNotFoundException) when (Directory.Exists(directory) && !Directory.Exists(Path.Combine(directory, ".retry")))
        {
            // No retry has been recorded yet. A missing outbox itself remains an error.
        }
    }

    private async Task<RetryState?> ReadRetryAsync(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = new FileStream(RetryPath(id), FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
            if (stream.Length > 4096)
                throw new InvalidDataException("Stored retry state exceeds the size limit.");
            var retry = await JsonSerializer.DeserializeAsync<RetryState>(stream, cancellationToken: cancellationToken);
            if (retry is null || retry.Attempts is < 1 or > 20 || retry.NextAttempt == default)
                throw new InvalidDataException("Invalid retry state.");
            return retry;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private async Task WriteRetryAsync(Guid id, RetryState retry, CancellationToken cancellationToken)
    {
        var target = RetryPath(id);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, retry, cancellationToken: cancellationToken);
                await stream.FlushAsync(cancellationToken);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, target, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    // Called while both dispatch and queue locks are held. The event is moved
    // first so a crash cannot leave it eligible with its retry state removed.
    private void Quarantine(string path)
    {
        var target = MoveUnique(path, QuarantinePath(Path.GetFileName(path)));
        if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var id))
        {
            var retry = RetryPath(id);
            if (File.Exists(retry))
                MoveUnique(retry, target + ".retry");
        }
    }

    private static string MoveUnique(string source, string target)
    {
        var candidate = target;
        while (true)
        {
            try { File.Move(source, candidate); return candidate; }
            catch (IOException) when (File.Exists(candidate) || Directory.Exists(candidate))
            {
                candidate = target + "." + Guid.NewGuid().ToString("N");
            }
        }
    }

    // A crash between the two moves can leave retry state behind. Move it on
    // the next dispatch; never replace an existing quarantine artifact.
    private void RecoverQuarantinedRetries(List<WebhookDelivery> results, CancellationToken cancellationToken)
    {
        var retryDirectory = Path.Combine(directory, ".retry");
        if (!Directory.Exists(retryDirectory)) return;
        foreach (var retry in Directory.EnumerateFiles(retryDirectory, "*.json"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(retry), "N", out var id)) continue;
            var eventPath = EventPath(id);
            var quarantined = QuarantinePath(Path.GetFileName(eventPath));
            if (File.Exists(eventPath) || !File.Exists(quarantined)) continue;
            try { MoveUnique(retry, quarantined + ".retry"); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                if (!Directory.Exists(directory) || !Directory.Exists(Path.Combine(directory, "quarantine")))
                    throw new IOException("Webhook outbox storage is unavailable.", error);
                results.Add(new WebhookDelivery(id, null, "Event could not be fully quarantined; operator review required."));
            }
        }
    }

    private string RetryPath(Guid id) => Path.Combine(directory, ".retry", id.ToString("N") + ".json");
    private string QuarantinePath(string filename) => Path.Combine(directory, "quarantine", filename);

    // Lock files are never deleted or renamed: doing so could split owners
    // between different inodes. The OS releases the open lock on process exit.
    private async Task<FileStream> AcquireLockAsync(string name, CancellationToken cancellationToken)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var path = Path.Combine(directory, name);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException error)
            {
                if (!Directory.Exists(directory))
                    throw new IOException("Webhook outbox directory is unavailable.", error);
                var remaining = TimeSpan.FromSeconds(30) - System.Diagnostics.Stopwatch.GetElapsedTime(start);
                if (remaining <= TimeSpan.Zero)
                    throw new IOException("Webhook outbox lock timed out.", error);
                await Task.Delay(remaining < TimeSpan.FromMilliseconds(25) ? remaining : TimeSpan.FromMilliseconds(25), cancellationToken);
            }
        }
    }

    // Existing queues are upgraded in place while the queue lock is held.
    // Every cooperating process must use the same capacity for this directory.
    private void EnsureConfiguration()
    {
        var path = Path.Combine(directory, ".queue-config");
        var expected = maxPending.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (File.Exists(path))
        {
            if (File.ReadAllText(path) != expected)
                throw new IOException("Webhook outbox capacity configuration differs.");
            return;
        }
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            using (var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false), 1024, leaveOpen: true))
            {
                writer.Write(expected);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private string EventPath(Guid id) => Path.Combine(directory, id.ToString("N") + ".json");
}
