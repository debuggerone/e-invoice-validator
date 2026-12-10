// Provides duplicate detection and retry behavior for AS4 deliveries.

using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Peppol.Client;

/// <summary>Thread-safe, in-memory duplicate guard. Production deployments need
/// a durable shared store with atomic insert and retention policy.</summary>
public sealed class As4DuplicateGuard
{
    private readonly ConcurrentDictionary<string, byte> _seen = new(StringComparer.Ordinal);

    public bool TryAccept(string messageId)
    {
        if (string.IsNullOrWhiteSpace(messageId))
            throw new ArgumentException("Message ID is required", nameof(messageId));
        return _seen.TryAdd(messageId, 0);
    }

    public bool Forget(string messageId) =>
        _seen.TryRemove(messageId, out _);
}

/// <summary>Bounded retries for transient transport failures only.
/// Caller must supply an idempotent send operation and durable deduplication.</summary>
public static class As4Retry
{
    public static async Task<T> ExecuteAsync<T>(
        Func<CancellationToken, Task<T>> send,
        Func<Exception, bool> isTransient,
        int maxAttempts = 3,
        TimeSpan? initialDelay = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(send);
        ArgumentNullException.ThrowIfNull(isTransient);
        if (maxAttempts < 1 || maxAttempts > 10)
            throw new ArgumentOutOfRangeException(nameof(maxAttempts));
        var delay = initialDelay ?? TimeSpan.FromMilliseconds(250);
        if (delay < TimeSpan.Zero || delay > TimeSpan.FromMinutes(1))
            throw new ArgumentOutOfRangeException(nameof(initialDelay));
        for (int attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return await send(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (attempt < maxAttempts &&
                ex is not OperationCanceledException && isTransient(ex))
            {
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                delay = TimeSpan.FromMilliseconds(Math.Min(delay.TotalMilliseconds * 2, 60_000));
            }
        }
    }
}
