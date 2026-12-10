// Checks receipt-backed delivery transitions and reconciliation of uncertain sends.

using System;
using Peppol.Core;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class MessageTrackingTests
{
    private static readonly DateTimeOffset Time = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AuthenticatedReceiptCompletesDelivery()
    {
        var snapshot = DeliveryTracking.Apply(null, new("m1", DeliveryEventKind.Queued, Time));
        snapshot = DeliveryTracking.Apply(snapshot, new("m1", DeliveryEventKind.SendStarted, Time.AddSeconds(1)));
        snapshot = DeliveryTracking.Apply(snapshot, new("m1", DeliveryEventKind.AwaitingReceipt, Time.AddSeconds(2)));
        snapshot = DeliveryTracking.Apply(snapshot, new("m1", DeliveryEventKind.ReceiptAccepted, Time.AddSeconds(3), "signed receipt"));
        Assert.Equal(DeliveryStatus.Delivered, snapshot.Status);
    }

    [Fact]
    public void UncertainDeliveryCannotBeRetriedWithoutReconciliation()
    {
        var snapshot = DeliveryTracking.Apply(null, new("m1", DeliveryEventKind.Queued, Time));
        snapshot = DeliveryTracking.Apply(snapshot, new("m1", DeliveryEventKind.SendStarted, Time));
        snapshot = DeliveryTracking.Apply(snapshot, new("m1", DeliveryEventKind.DeliveryUncertain, Time));
        Assert.Throws<InvalidOperationException>(() => DeliveryTracking.Apply(snapshot, new("m1", DeliveryEventKind.SendStarted, Time)));
        Assert.Throws<ArgumentException>(() => DeliveryTracking.Apply(snapshot, new("m1", DeliveryEventKind.ReconciledDelivered, Time)));
        Assert.Equal(DeliveryStatus.Delivered, DeliveryTracking.Apply(snapshot, new("m1", DeliveryEventKind.ReconciledDelivered, Time, "evidence")).Status);
    }

    [Fact]
    public void RejectsWrongMessageOutOfOrderEventsAndMissingReceiptEvidence()
    {
        var snapshot = DeliveryTracking.Apply(null, new("m1", DeliveryEventKind.Queued, Time));
        Assert.Throws<InvalidOperationException>(() => DeliveryTracking.Apply(snapshot, new("m2", DeliveryEventKind.SendStarted, Time)));
        Assert.Throws<InvalidOperationException>(() => DeliveryTracking.Apply(snapshot, new("m1", DeliveryEventKind.SendStarted, Time.AddSeconds(-1))));
        snapshot = DeliveryTracking.Apply(snapshot, new("m1", DeliveryEventKind.SendStarted, Time));
        snapshot = DeliveryTracking.Apply(snapshot, new("m1", DeliveryEventKind.AwaitingReceipt, Time));
        Assert.Throws<ArgumentException>(() => DeliveryTracking.Apply(snapshot, new("m1", DeliveryEventKind.ReceiptAccepted, Time)));
    }
}
