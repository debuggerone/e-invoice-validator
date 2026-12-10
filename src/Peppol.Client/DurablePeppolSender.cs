// Sends messages with persistent delivery state and receipt trust checks.

using Peppol.Core;

namespace Peppol.Client;

/// <summary>Authenticates and correlates a transport receipt using deployment-specific trust policy.</summary>
public interface IReceiptTrustPolicy
{
    Task VerifyAsync(Message message, Receipt receipt, CancellationToken cancellationToken);
}

/// <summary>
/// Persists an outbound attempt before sending and never retries an uncertain outcome.
/// Recovery requires operator reconciliation. The transport must itself enforce AS4 security;
/// this coordinator does not make an arbitrary transport Peppol compliant.
/// </summary>
public sealed class DurablePeppolSender(Client client, As4DurableDeliveryState state, IReceiptTrustPolicy receiptTrust)
{
    private readonly Client _client = client ?? throw new ArgumentNullException(nameof(client));
    private readonly As4DurableDeliveryState _state = state ?? throw new ArgumentNullException(nameof(state));
    private readonly IReceiptTrustPolicy _receiptTrust = receiptTrust is As4Transport transport && !transport.RetainsSignals
        ? throw new ArgumentException("Durable AS4 sending requires persistent authenticated signal evidence.", nameof(receiptTrust))
        : receiptTrust ?? throw new ArgumentNullException(nameof(receiptTrust));

    public async Task<Receipt> SendAsync(Message message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();
        _state.Transition(message.Id, As4DurableDeliveryState.Status.Reserved, DateTimeOffset.UtcNow);
        return await SendReservedAsync(message, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends a previously reserved message; competing workers cannot both enter Sending.</summary>
    public Task<Receipt> SendReservedAsync(Message message, CancellationToken cancellationToken = default) =>
        SendClaimedAsync(message, false, cancellationToken);

    internal async Task<Receipt> SendClaimedAsync(Message message, bool retransmission, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();
        using var lease = _state.AcquireLease(message.Id);
        if (!_state.TryClaim(message.Id, DateTimeOffset.UtcNow, retransmission, out _))
            throw new InvalidOperationException("Delivery is not reserved or has already been claimed.");
        try
        {
            var receipt = await _client.SendAsync(message, cancellationToken).ConfigureAwait(false);
            _state.Transition(message.Id, As4DurableDeliveryState.Status.AwaitingReceipt, DateTimeOffset.UtcNow);
            await _receiptTrust.VerifyAsync(message, receipt, cancellationToken).ConfigureAwait(false);
            _state.Transition(message.Id, As4DurableDeliveryState.Status.Delivered, DateTimeOffset.UtcNow);
            return receipt;
        }
        catch (As4RemoteErrorException)
        {
            // A trusted, correlated error is a terminal rejection, not an
            // uncertain delivery. Persist it before surfacing the rejection.
            var current = _state.Read(message.Id);
            if (current?.State == As4DurableDeliveryState.Status.Sending)
                _state.Transition(message.Id, As4DurableDeliveryState.Status.AwaitingReceipt, DateTimeOffset.UtcNow);
            _state.Transition(message.Id, As4DurableDeliveryState.Status.Failed, DateTimeOffset.UtcNow);
            throw;
        }
        catch
        {
            // Once sending begins, failure or cancellation may follow a remote delivery.
            // If state storage itself fails, the existing Sending/AwaitingReceipt record is
            // already discoverable for recovery; do not replace the original exception.
            try
            {
                var current = _state.Read(message.Id);
                if (current?.State is As4DurableDeliveryState.Status.Sending or As4DurableDeliveryState.Status.AwaitingReceipt)
                    _state.Transition(message.Id, As4DurableDeliveryState.Status.Uncertain, DateTimeOffset.UtcNow);
            }
            catch (Exception) { }
            throw;
        }
    }
}
