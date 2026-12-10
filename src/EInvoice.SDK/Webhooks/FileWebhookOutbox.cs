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
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly SemaphoreSlim dispatchGate = new(1, 1);
    private const int MaxEventBytes = 64 * 1024;

    public FileWebhookOutbox(string directory) : this(directory, 10_000) { }

    public FileWebhookOutbox(string directory, int maxPending)
    {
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
            if (File.Exists(target))
            {
                if (new FileInfo(target).Length > MaxEventBytes)
                    throw new InvalidDataException("Stored event exceeds the size limit.");
                var existing = await File.ReadAllBytesAsync(target, cancellationToken);
                if (!existing.AsSpan().SequenceEqual(payload))
                    throw new InvalidOperationException("Event ID already exists with different content.");
                return;
            }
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

    public async Task<IReadOnlyList<WebhookDelivery>> DispatchAsync(IWebhookSender sender, int limit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        if (limit is <= 0 or > 1000)
            throw new ArgumentOutOfRangeException(nameof(limit));
        await dispatchGate.WaitAsync(cancellationToken);
        try
        {
            using var dispatchLock = await AcquireLockAsync(".dispatch.lock", cancellationToken);
            await gate.WaitAsync(cancellationToken);
            try
            {
                using var queueLock = await AcquireLockAsync(".queue.lock", cancellationToken);
                EnsureConfiguration();
            }
            finally { gate.Release(); }
            var results = new List<WebhookDelivery>();
            foreach (var path in Directory.EnumerateFiles(directory, "*.json").OrderBy(x => x, StringComparer.Ordinal).Take(limit))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (new FileInfo(path).Length > MaxEventBytes)
                    throw new InvalidDataException("Stored event exceeds the size limit.");
                var payload = await File.ReadAllBytesAsync(path, cancellationToken);
                var notification = JsonSerializer.Deserialize<WebhookEvent>(payload) ?? throw new InvalidDataException("Empty event record.");
                if (notification.Id == Guid.Empty || string.IsNullOrWhiteSpace(notification.Type) || string.IsNullOrWhiteSpace(notification.ResourceId) || !string.Equals(path, EventPath(notification.Id), StringComparison.Ordinal))
                    throw new InvalidDataException("Event filename does not match its ID.");
                try
                {
                    var status = await sender.SendAsync(notification, cancellationToken);
                    if ((int)status is >= 200 and < 300)
                    {
                        await gate.WaitAsync(cancellationToken);
                        try
                        {
                            using var queueLock = await AcquireLockAsync(".queue.lock", cancellationToken);
                            EnsureConfiguration();
                            File.Delete(path);
                        }
                        finally { gate.Release(); }
                    }
                    results.Add(new(notification.Id, status, null));
                }
                catch (HttpRequestException)
                {
                    results.Add(new(notification.Id, null, "Delivery failed; the event remains queued."));
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    results.Add(new(notification.Id, null, "Delivery timed out; the event remains queued."));
                }
            }
            return results;
        }
        finally { dispatchGate.Release(); }
    }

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
