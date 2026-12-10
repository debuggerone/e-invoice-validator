// Reconciles pending AS4 deliveries with receipt and error evidence.

namespace Peppol.Client;

/// <summary>
/// Resolves interrupted outgoing attempts using independently authenticated,
/// correlated receipts or signed remote failure signals. The caller must supply
/// verifiers bound to the exact original peer, message and signed-part evidence.
/// </summary>
public sealed class As4DeliveryReconciliation
{
    private readonly As4DurableDeliveryState _states;
    private readonly PeppolStatisticsJournal? _statistics;
    private readonly As4SignalEvidenceStore? _signals;

    public As4DeliveryReconciliation(As4DurableDeliveryState states, PeppolStatisticsJournal? statistics = null,
        As4SignalEvidenceStore? signals = null)
    {
        _states = states ?? throw new ArgumentNullException(nameof(states));
        _statistics = statistics;
        _signals = signals;
    }

    public Task<As4DurableDeliveryState.Snapshot> ConfirmStoredReceiptAsync(string messageId, IAs4ReceiptVerifier verifier,
        CancellationToken cancellationToken = default) => ConfirmReceiptAsync(messageId,
            (_signals ?? throw new InvalidOperationException("Signal evidence store is not configured.")).Read(messageId, As4SignalEvidenceStore.SignalKind.Receipt), verifier, cancellationToken);

    public Task<As4DurableDeliveryState.Snapshot> ConfirmStoredRemoteFailureAsync(string messageId, IAs4ErrorVerifier verifier,
        CancellationToken cancellationToken = default) => ConfirmRemoteFailureAsync(messageId,
            (_signals ?? throw new InvalidOperationException("Signal evidence store is not configured.")).Read(messageId, As4SignalEvidenceStore.SignalKind.Error), verifier, cancellationToken);

    public async Task<As4DurableDeliveryState.Snapshot> ConfirmReceiptAsync(string messageId, ReadOnlyMemory<byte> signedReceipt,
        IAs4ReceiptVerifier verifier, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        using var lease = _states.AcquireLease(messageId);
        _ = await As4ReceiptValidation.ValidateAsync(verifier, signedReceipt, messageId, cancellationToken).ConfigureAwait(false);
        _signals?.Store(messageId, As4SignalEvidenceStore.SignalKind.Receipt, signedReceipt.Span);
        cancellationToken.ThrowIfCancellationRequested();
        var existing = _states.Read(messageId);
        if (existing?.State == As4DurableDeliveryState.Status.Delivered)
        {
            if (_statistics is not null)
                _statistics.Record(_statistics.ReadIntent(PeppolTransactionDirection.Outgoing, messageId), signedReceipt.Span);
            return existing;
        }
        EnsureUncertain(messageId);
        // If statistics are configured, commit evidence before marking delivered.
        // A crash between writes leaves a recoverable uncertain delivery.
        if (_statistics is not null)
        {
            var intent = _statistics.ReadIntent(PeppolTransactionDirection.Outgoing, messageId);
            _statistics.Record(intent, signedReceipt.Span);
        }
        return _states.Transition(messageId, As4DurableDeliveryState.Status.Delivered, DateTimeOffset.UtcNow);
    }

    public async Task<As4DurableDeliveryState.Snapshot> ConfirmRemoteFailureAsync(string messageId, ReadOnlyMemory<byte> signedError,
        IAs4ErrorVerifier verifier, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        ArgumentNullException.ThrowIfNull(verifier);
        using var lease = _states.AcquireLease(messageId);
        var error = await verifier.VerifyErrorAsync(signedError, cancellationToken).ConfigureAwait(false);
        if (error is null || !string.Equals(error.RefToMessageId, messageId, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(error.ErrorCode))
            throw new InvalidDataException("Signed remote error does not match the delivery.");
        _signals?.Store(messageId, As4SignalEvidenceStore.SignalKind.Error, signedError.Span);
        cancellationToken.ThrowIfCancellationRequested();
        var existing = _states.Read(messageId);
        if (existing?.State == As4DurableDeliveryState.Status.Failed)
        {
            if (_statistics is not null)
                _statistics.ReconcileUnacknowledged(PeppolTransactionDirection.Outgoing, messageId,
                    "Authenticated remote failure " + error.ErrorCode);
            return existing;
        }
        EnsureUncertain(messageId);
        // Commit the idempotent reporting decision first. A crash before the
        // delivery transition leaves an uncertain attempt that can be replayed.
        if (_statistics is not null)
            _statistics.ReconcileUnacknowledged(PeppolTransactionDirection.Outgoing, messageId,
                "Authenticated remote failure " + error.ErrorCode);
        return _states.Transition(messageId, As4DurableDeliveryState.Status.Failed, DateTimeOffset.UtcNow);
    }

    private void EnsureUncertain(string messageId)
    {
        var current = _states.Read(messageId) ?? throw new InvalidOperationException("Unknown delivery.");
        if (current.State is As4DurableDeliveryState.Status.Sending or As4DurableDeliveryState.Status.AwaitingReceipt)
        {
            _states.Transition(messageId, As4DurableDeliveryState.Status.Uncertain, DateTimeOffset.UtcNow);
            return;
        }
        if (current.State != As4DurableDeliveryState.Status.Uncertain)
            throw new InvalidOperationException("Delivery is not awaiting reconciliation.");
    }
}
