using Peppol.Core;

namespace Peppol.Client;

/// <summary>
/// Durable outbound payloads and delivery states on one shared filesystem.
/// Payload publication precedes state reservation; a crash between these writes
/// leaves an unreserved payload that recovery can enumerate. This is not a
/// distributed transactional queue: a worker must atomically transition Reserved
/// to Sending, and never retry Sending or later states without reconciliation.
/// </summary>
public sealed class PersistentOutbox
{
    public sealed record RecoveryItem(Message Message, As4DurableDeliveryState.Snapshot? State);
    private readonly FileInbox _payloads;
    private readonly As4DurableDeliveryState _states;

    public PersistentOutbox(string directory, int maxPayloadBytes = 16 * 1024 * 1024)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var root = Path.GetFullPath(directory);
        _payloads = new FileInbox(Path.Combine(root, "payloads"), maxPayloadBytes);
        _states = new As4DurableDeliveryState(Path.Combine(root, "states"));
    }

    /// <summary>Exposes the state store for the durable sending coordinator.</summary>
    public As4DurableDeliveryState States => _states;

    public async Task<As4DurableDeliveryState.Snapshot> EnqueueAsync(Message message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        await _payloads.StoreAsync(message, ct).ConfigureAwait(false);
        var existing = _states.Read(message.Id);
        if (existing is not null) return existing;
        try { return _states.Transition(message.Id, As4DurableDeliveryState.Status.Reserved, DateTimeOffset.UtcNow); }
        catch (InvalidOperationException)
        {
            // Another writer may have reserved the identical payload concurrently.
            var concurrent = _states.Read(message.Id);
            if (concurrent is null) throw;
            return concurrent;
        }
    }

    public Task<Message?> ReadAsync(string messageId, CancellationToken ct = default) => _payloads.ReadAsync(messageId, ct);

    /// <summary>Send the persisted payload using this outbox's own state store.</summary>
    public async Task<Receipt> SendReservedAsync(string messageId, Client client, IReceiptTrustPolicy receiptTrust,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(receiptTrust);
        var message = await _payloads.ReadAsync(messageId, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Outbox payload is missing.");
        return await new DurablePeppolSender(client, _states, receiptTrust).SendReservedAsync(message, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Enumerates non-final attempts and payloads orphaned before reservation.
    /// Only unreserved/Reserved entries are eligible for initial sending; Sending,
    /// AwaitingReceipt and Uncertain entries require reconciliation first.
    /// </summary>
    public async IAsyncEnumerable<RecoveryItem> FindRecoveryAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        await foreach (var message in _payloads.EnumerateAsync(ct).ConfigureAwait(false))
        {
            var state = _states.Read(message.Id);
            if (state is null || state.State is As4DurableDeliveryState.Status.Reserved or
                As4DurableDeliveryState.Status.Sending or As4DurableDeliveryState.Status.AwaitingReceipt or
                As4DurableDeliveryState.Status.Uncertain)
                yield return new RecoveryItem(message, state);
        }
    }
}
