// Defines message delivery states and tracking events.

namespace Peppol.Core;

/// <summary>Local delivery state. Transport delivery and a business response are distinct events.</summary>
public enum DeliveryStatus
{
    Queued, Sending, AwaitingReceipt, Delivered, Failed, Uncertain
}
public enum DeliveryEventKind
{
    Queued, SendStarted, AwaitingReceipt, ReceiptAccepted, DeliveryFailed, DeliveryUncertain, ReconciledDelivered, ReconciledFailed
}

/// <summary>A trusted event supplied by the transport or an authorised reconciliation process.</summary>
public sealed record DeliveryEvent(string MessageId, DeliveryEventKind Kind, DateTimeOffset OccurredAt, string? Evidence = null);
public sealed record DeliverySnapshot(string MessageId, DeliveryStatus Status, DateTimeOffset UpdatedAt);

/// <summary>
/// Deterministically folds authenticated events. This type does not authenticate receipts,
/// persist events, or decide whether a retry is safe.
/// </summary>
public static class DeliveryTracking
{
    public static DeliverySnapshot Apply(DeliverySnapshot? current, DeliveryEvent next)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (string.IsNullOrWhiteSpace(next.MessageId) || next.MessageId.Length > 1024 || next.MessageId.Any(char.IsControl))
            throw new ArgumentException("Invalid message identifier.", nameof(next));
        if (next.OccurredAt == default || !Enum.IsDefined(next.Kind))
            throw new ArgumentException("Invalid delivery event.", nameof(next));
        if (current is not null && (!string.Equals(current.MessageId, next.MessageId, StringComparison.Ordinal) || next.OccurredAt < current.UpdatedAt))
            throw new InvalidOperationException("Delivery event does not match the current message or precedes it.");

        var status = (current?.Status, next.Kind) switch
        {
            (null, DeliveryEventKind.Queued) => DeliveryStatus.Queued,
            (DeliveryStatus.Queued, DeliveryEventKind.SendStarted) => DeliveryStatus.Sending,
            (DeliveryStatus.Queued, DeliveryEventKind.DeliveryFailed) => DeliveryStatus.Failed,
            (DeliveryStatus.Sending, DeliveryEventKind.AwaitingReceipt) => DeliveryStatus.AwaitingReceipt,
            (DeliveryStatus.Sending, DeliveryEventKind.DeliveryUncertain) => DeliveryStatus.Uncertain,
            (DeliveryStatus.AwaitingReceipt, DeliveryEventKind.ReceiptAccepted) => DeliveryStatus.Delivered,
            (DeliveryStatus.AwaitingReceipt, DeliveryEventKind.DeliveryFailed) => DeliveryStatus.Failed,
            (DeliveryStatus.AwaitingReceipt, DeliveryEventKind.DeliveryUncertain) => DeliveryStatus.Uncertain,
            (DeliveryStatus.Uncertain, DeliveryEventKind.ReconciledDelivered) => DeliveryStatus.Delivered,
            (DeliveryStatus.Uncertain, DeliveryEventKind.ReconciledFailed) => DeliveryStatus.Failed,
            _ => throw new InvalidOperationException("Illegal delivery state transition.")
        };
        if (next.Kind is DeliveryEventKind.ReceiptAccepted or DeliveryEventKind.ReconciledDelivered or DeliveryEventKind.ReconciledFailed &&
            string.IsNullOrWhiteSpace(next.Evidence))
            throw new ArgumentException("Evidence is required for a receipt or reconciliation.", nameof(next));
        return new DeliverySnapshot(next.MessageId, status, next.OccurredAt);
    }
}

/// <summary>A business response is independent of the transport receipt.</summary>
public sealed record InvoiceResponse(string OriginalMessageId, string ResponseCode, DateTimeOffset ReceivedAt, string? Description = null)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(OriginalMessageId) || OriginalMessageId.Any(char.IsControl) ||
            string.IsNullOrWhiteSpace(ResponseCode) || ResponseCode.Any(char.IsControl) || ReceivedAt == default)
            throw new ArgumentException("Invalid invoice response.");
    }
}

/// <summary>Application-owned persistence boundary for authenticated tracking data.</summary>
public interface IMessageTrackingStore
{
    Task AppendAsync(DeliveryEvent deliveryEvent, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DeliveryEvent>> ReadAsync(string messageId, CancellationToken cancellationToken = default);
    Task StoreResponseAsync(InvoiceResponse response, CancellationToken cancellationToken = default);
}
