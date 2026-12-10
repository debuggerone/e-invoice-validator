// Defines a report of delivery activity over a time interval.

namespace Peppol.Core;

/// <summary>Local snapshot counts, not a Peppol-mandated transaction report.</summary>
public sealed record DeliveryReport(DateTimeOffset FromInclusive, DateTimeOffset ToExclusive,
    IReadOnlyDictionary<DeliveryStatus, int> Counts)
{
    /// <summary>Counts latest snapshots updated in the requested interval, once per message.</summary>
    public static DeliveryReport Create(IEnumerable<DeliverySnapshot> snapshots, DateTimeOffset fromInclusive, DateTimeOffset toExclusive)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        if (fromInclusive == default || toExclusive <= fromInclusive)
            throw new ArgumentException("Invalid reporting interval.");
        var counts = Enum.GetValues<DeliveryStatus>().ToDictionary(status => status, _ => 0);
        var messageIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var snapshot in snapshots)
        {
            if (snapshot is null || string.IsNullOrWhiteSpace(snapshot.MessageId) || snapshot.UpdatedAt == default || !Enum.IsDefined(snapshot.Status))
                throw new ArgumentException("Invalid delivery snapshot.", nameof(snapshots));
            if (!messageIds.Add(snapshot.MessageId))
                throw new ArgumentException("Duplicate message snapshot.", nameof(snapshots));
            if (snapshot.UpdatedAt >= fromInclusive && snapshot.UpdatedAt < toExclusive)
                counts[snapshot.Status] = checked(counts[snapshot.Status] + 1);
        }
        return new DeliveryReport(fromInclusive, toExclusive,
            new System.Collections.ObjectModel.ReadOnlyDictionary<DeliveryStatus, int>(counts));
    }
}
