// Processes queued outbound messages and records delivery attempts.

using Peppol.Core;

namespace Peppol.Client;

/// <summary>Outcome of one initial delivery attempt. Uncertain attempts require reconciliation.</summary>
public sealed record OutboxAttempt(string MessageId, As4DurableDeliveryState.Status? State, Exception? Error);

/// <summary>
/// Runs a bounded pass over pending outbox messages. Only Reserved
/// messages are eligible; missing states require manual reconciliation. Attempts in Sending, AwaitingReceipt or Uncertain are
/// never automatically repeated. The configured transport and receipt trust policy
/// remain responsible for their AS4 and certificate security guarantees.
/// </summary>
public sealed class OutboxWorker
{
    private readonly PersistentOutbox _outbox;
    private readonly Client? _client;
    private readonly IReceiptTrustPolicy? _receiptTrust;
    private readonly PeppolAs4Client? _as4Client;

    public OutboxWorker(PersistentOutbox outbox, Client client, IReceiptTrustPolicy receiptTrust)
    {
        _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _receiptTrust = receiptTrust ?? throw new ArgumentNullException(nameof(receiptTrust));
    }

    /// <summary>Processes the client's own queue with its pinned profile and receipt validation.</summary>
    public OutboxWorker(PersistentOutbox outbox, PeppolAs4Client client)
    {
        _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
        _as4Client = client ?? throw new ArgumentNullException(nameof(client));
        if (!client.UsesOutbox(outbox))
            throw new ArgumentException("Client and worker must use the same outbox instance.", nameof(client));
    }

    /// <summary>
    /// Processes at most <paramref name="maxAttempts"/> eligible messages sequentially.
    /// Errors are returned per message; corrupt recovery records abort the pass.
    /// Callers schedule passes and apply access/retention controls to reported errors.
    /// </summary>
    public async Task<IReadOnlyList<OutboxAttempt>> RunOnceAsync(int maxAttempts, CancellationToken ct = default)
    {
        if (maxAttempts < 1 || maxAttempts > 10000)
            throw new ArgumentOutOfRangeException(nameof(maxAttempts));
        var attempts = new List<OutboxAttempt>();
        await foreach (var item in _outbox.FindRecoveryAsync(ct).ConfigureAwait(false))
        {
            ct.ThrowIfCancellationRequested();
            if (item.State is not null && item.State.State != As4DurableDeliveryState.Status.Reserved)
                continue;
            if (attempts.Count == maxAttempts)
                break;
            try
            {
                if (item.State is null)
                {
                    attempts.Add(new OutboxAttempt(item.Message.Id, null,
                        new InvalidOperationException("Outbox payload has no delivery state; reconcile before reserving it.")));
                    continue;
                }
                if (_as4Client is not null)
                    await _as4Client.SendAsync(item.Message.Id, ct).ConfigureAwait(false);
                else
                    await _outbox.SendReservedAsync(item.Message.Id, _client!, _receiptTrust!, ct).ConfigureAwait(false);
                attempts.Add(new OutboxAttempt(item.Message.Id, _outbox.States.Read(item.Message.Id)?.State, null));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                // State lookup is best-effort only: an unavailable store must not
                // cause the worker to silently retry a potentially delivered message.
                As4DurableDeliveryState.Status? state = null;
                try
                {
                    state = _outbox.States.Read(item.Message.Id)?.State;
                }
                catch (Exception) { }
                attempts.Add(new OutboxAttempt(item.Message.Id, state, ex));
            }
        }
        return attempts.AsReadOnly();
    }

    /// <summary>Runs periodic bounded passes until cancelled; scheduling never retries uncertain deliveries.</summary>
    public async Task RunAsync(int maxAttemptsPerPass, TimeSpan interval,
        Func<IReadOnlyList<OutboxAttempt>, CancellationToken, Task> observe, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(observe);
        if (maxAttemptsPerPass < 1 || maxAttemptsPerPass > 10000)
            throw new ArgumentOutOfRangeException(nameof(maxAttemptsPerPass));
        if (interval <= TimeSpan.Zero || interval > TimeSpan.FromDays(1))
            throw new ArgumentOutOfRangeException(nameof(interval));
        using var timer = new PeriodicTimer(interval);
        do
        {
            ct.ThrowIfCancellationRequested();
            var results = await RunOnceAsync(maxAttemptsPerPass, ct).ConfigureAwait(false);
            await observe(results, ct).ConfigureAwait(false);
        }
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
    }
}
