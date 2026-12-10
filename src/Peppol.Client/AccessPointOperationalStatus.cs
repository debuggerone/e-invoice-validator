// Summarizes access point queue and operational status.

namespace Peppol.Client;

/// <summary>Point-in-time operational inventory for an access point.</summary>
public sealed record AccessPointOperationalSnapshot(DateTimeOffset CapturedAt, int Unreserved, int Reserved,
    int Sending, int AwaitingReceipt, int Uncertain, int? UnresolvedStatisticsIntents)
{
    public DateTimeOffset? OldestReservedAt
    {
        get; init;
    }
    public DateTimeOffset? OldestInFlightAt
    {
        get; init;
    }
    public DateTimeOffset? OldestUncertainAt
    {
        get; init;
    }
}

/// <summary>
/// Reads queue and reporting recovery state for an operator. This is a snapshot,
/// not a liveness probe, atomic database view or evidence of remote delivery.
/// </summary>
public sealed class AccessPointOperationalStatus
{
    private readonly PersistentOutbox _outbox;
    private readonly PeppolStatisticsJournal? _statistics;

    public AccessPointOperationalStatus(PersistentOutbox outbox, PeppolStatisticsJournal? statistics = null)
    {
        _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
        _statistics = statistics;
    }

    public async Task<AccessPointOperationalSnapshot> CaptureAsync(DateOnly reportingMonth, CancellationToken ct = default)
    {
        if (reportingMonth == default || reportingMonth.Day != 1)
            throw new ArgumentException("Reporting month must be the first day of a month.", nameof(reportingMonth));
        var unreserved = 0;
        var reserved = 0;
        var sending = 0;
        var awaiting = 0;
        var uncertain = 0;
        DateTimeOffset? oldestReserved = null, oldestInFlight = null, oldestUncertain = null;
        static DateTimeOffset? Earliest(DateTimeOffset? a, DateTimeOffset b) => a is null || b < a.Value ? b : a;
        await foreach (var item in _outbox.FindRecoveryAsync(ct).ConfigureAwait(false))
        {
            switch (item.State?.State)
            {
                case null:
                    checked
                    {
                        unreserved++;
                    }
                    break;
                case As4DurableDeliveryState.Status.Reserved:
                    checked
                    {
                        reserved++;
                    }
                    oldestReserved = Earliest(oldestReserved, item.State!.UpdatedAt);
                    break;
                case As4DurableDeliveryState.Status.Sending:
                    checked
                    {
                        sending++;
                    }
                    oldestInFlight = Earliest(oldestInFlight, item.State!.UpdatedAt);
                    break;
                case As4DurableDeliveryState.Status.AwaitingReceipt:
                    checked
                    {
                        awaiting++;
                    }
                    oldestInFlight = Earliest(oldestInFlight, item.State!.UpdatedAt);
                    break;
                case As4DurableDeliveryState.Status.Uncertain:
                    checked
                    {
                        uncertain++;
                    }
                    oldestUncertain = Earliest(oldestUncertain, item.State!.UpdatedAt);
                    break;
                default:
                    throw new InvalidDataException("Unexpected recovery status.");
            }
        }
        ct.ThrowIfCancellationRequested();
        return new AccessPointOperationalSnapshot(DateTimeOffset.UtcNow, unreserved, reserved, sending, awaiting, uncertain,
            _statistics?.FindUnresolved(reportingMonth).Count)
        {
            OldestReservedAt = oldestReserved,
            OldestInFlightAt = oldestInFlight,
            OldestUncertainAt = oldestUncertain
        };
    }
}
