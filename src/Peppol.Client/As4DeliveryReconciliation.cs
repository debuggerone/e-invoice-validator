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

    public As4DeliveryReconciliation(As4DurableDeliveryState states, PeppolStatisticsJournal? statistics = null)
    {
        _states = states ?? throw new ArgumentNullException(nameof(states));
        _statistics = statistics;
    }

    public async Task<As4DurableDeliveryState.Snapshot> ConfirmReceiptAsync(string messageId, ReadOnlyMemory<byte> signedReceipt,
        IAs4ReceiptVerifier verifier, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        _ = await As4ReceiptValidation.ValidateAsync(verifier, signedReceipt, messageId, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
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
        var error = await verifier.VerifyErrorAsync(signedError, cancellationToken).ConfigureAwait(false);
        if (error is null || !string.Equals(error.RefToMessageId, messageId, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(error.ErrorCode))
            throw new InvalidDataException("Signed remote error does not match the delivery.");
        cancellationToken.ThrowIfCancellationRequested();
        EnsureUncertain(messageId);
        var result = _states.Transition(messageId, As4DurableDeliveryState.Status.Failed, DateTimeOffset.UtcNow);
        // Reconciliation is separate from the state store; a crash here leaves
        // the statistics intent unresolved, which blocks report generation.
        if (_statistics is not null)
            _statistics.ReconcileUnacknowledged(PeppolTransactionDirection.Outgoing, messageId,
                "Authenticated remote failure " + error.ErrorCode + "; signed error evidence retained by operator.");
        return result;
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
