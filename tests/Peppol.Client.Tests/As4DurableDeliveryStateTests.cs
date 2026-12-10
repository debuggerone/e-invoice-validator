// Checks durable delivery transitions, replay rejection and restart recovery.

using System;
using System.IO;
using Peppol.Client;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class As4DurableDeliveryStateTests
{
    [Fact]
    public void PersistsTransitionsAcrossInstancesAndRejectsReplay()
    {
        var path = Path.Combine(Path.GetTempPath(), "as4-state-" + Guid.NewGuid().ToString("N"));
        try
        {
            var now = DateTimeOffset.UtcNow;
            var first = new As4DurableDeliveryState(path);
            Assert.Equal(As4DurableDeliveryState.Status.Reserved,
                first.Transition("message@example.org", As4DurableDeliveryState.Status.Reserved, now).State);
            first.Transition("message@example.org", As4DurableDeliveryState.Status.Sending, now.AddSeconds(1));
            var restarted = new As4DurableDeliveryState(path);
            Assert.Equal(As4DurableDeliveryState.Status.Sending,
                restarted.Read("message@example.org")!.State);
            restarted.Transition("message@example.org",
                As4DurableDeliveryState.Status.AwaitingReceipt, now.AddSeconds(2));
            restarted.Transition("message@example.org",
                As4DurableDeliveryState.Status.Delivered, now.AddSeconds(3));
            Assert.Throws<InvalidOperationException>(() => restarted.Transition(
                "message@example.org", As4DurableDeliveryState.Status.Sending, now.AddSeconds(4)));
            Assert.Throws<InvalidOperationException>(() => restarted.Transition(
                "message@example.org", As4DurableDeliveryState.Status.Reserved, now.AddSeconds(4)));
        }
        finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
    }

    [Fact]
    public void FindsPendingDeliveryAfterRestart()
    {
        var path = Path.Combine(Path.GetTempPath(), "as4-state-" + Guid.NewGuid().ToString("N"));
        try
        {
            var now = DateTimeOffset.UtcNow;
            var first = new As4DurableDeliveryState(path);
            first.Transition("pending@example.org", As4DurableDeliveryState.Status.Reserved, now);
            first.Transition("pending@example.org", As4DurableDeliveryState.Status.Sending, now.AddSeconds(1));
            first.Transition("done@example.org", As4DurableDeliveryState.Status.Reserved, now);
            first.Transition("done@example.org", As4DurableDeliveryState.Status.Failed, now.AddSeconds(1));
            var restarted = new As4DurableDeliveryState(path);
            var pending = restarted.FindUncertain();
            Assert.Single(pending);
            Assert.Equal("pending@example.org", pending[0].MessageId);
        }
        finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
    }

    [Fact]
    public void RejectsSkippingReceiptAndBackdatedTransitions()
    {
        var path = Path.Combine(Path.GetTempPath(), "as4-state-" + Guid.NewGuid().ToString("N"));
        try
        {
            var now = DateTimeOffset.UtcNow;
            var store = new As4DurableDeliveryState(path);
            store.Transition("id@example.org", As4DurableDeliveryState.Status.Reserved, now);
            Assert.Throws<InvalidOperationException>(() => store.Transition(
                "id@example.org", As4DurableDeliveryState.Status.Delivered, now));
            Assert.Throws<InvalidOperationException>(() => store.Transition(
                "id@example.org", As4DurableDeliveryState.Status.Sending, now.AddSeconds(-1)));
        }
        finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
    }
}
