// Checks durable outbox reservations, concurrent access and conservative recovery after corruption.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Peppol.Core;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class PersistentOutboxTests
{
    [Fact]
    public async Task PersistsPayloadAndReservationAcrossInstancesAndRejectsChangedContent()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "var", "peppol-outbox-" + Guid.NewGuid().ToString("N"));
        try
        {
            var message = new Message("message-1", new Participant("scheme", "sender"),
                new Participant("scheme", "receiver"), new Capability("invoice", "billing"), new byte[] { 1, 2, 3 });
            var first = new PersistentOutbox(directory);
            Assert.Equal(As4DurableDeliveryState.Status.Reserved, (await first.EnqueueAsync(message)).State);
            var reopened = new PersistentOutbox(directory);
            Assert.Equal(message.Id, (await reopened.ReadAsync(message.Id))!.Id);
            var pending = new List<PersistentOutbox.RecoveryItem>();
            await foreach (var item in reopened.FindRecoveryAsync())
                pending.Add(item);
            Assert.Single(pending);
            Assert.Equal(As4DurableDeliveryState.Status.Reserved, pending[0].State!.State);
            await Assert.ThrowsAsync<InvalidDataException>(() => reopened.EnqueueAsync(message with { Payload = new byte[] { 4 } }));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }
    [Fact]
    public async Task SeparateRootsRecoverOnlyTheirOwnMessagesEvenWithSameId()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "var", "tenant-outboxes-" + Guid.NewGuid().ToString("N"));
        try
        {
            var firstRoot = Path.Combine(root, "first");
            var secondRoot = Path.Combine(root, "second");
            var firstMessage = new Message("shared-id", new Participant("scheme", "first-sender"),
                new Participant("scheme", "first-receiver"), new Capability("invoice", "billing"), new byte[] { 1 });
            var secondMessage = firstMessage with
            {
                Payload = new byte[] { 2 },
                Receiver = new Participant("scheme", "second-receiver")
            };
            var first = new PersistentOutbox(firstRoot);
            var second = new PersistentOutbox(secondRoot);
            await Task.WhenAll(first.EnqueueAsync(firstMessage), second.EnqueueAsync(secondMessage));
            first = new PersistentOutbox(firstRoot);
            second = new PersistentOutbox(secondRoot);
            Assert.Equal(new byte[] { 1 }, (await first.ReadAsync("shared-id"))!.Payload);
            Assert.Equal(new byte[] { 2 }, (await second.ReadAsync("shared-id"))!.Payload);
            var firstRecovery = new List<PersistentOutbox.RecoveryItem>();
            var secondRecovery = new List<PersistentOutbox.RecoveryItem>();
            await foreach (var item in first.FindRecoveryAsync())
                firstRecovery.Add(item);
            await foreach (var item in second.FindRecoveryAsync())
                secondRecovery.Add(item);
            Assert.Single(firstRecovery);
            Assert.Single(secondRecovery);
            Assert.Equal(As4DurableDeliveryState.Status.Reserved, firstRecovery[0].State!.State);
            Assert.Equal(As4DurableDeliveryState.Status.Reserved, secondRecovery[0].State!.State);
            first.States.Transition("shared-id", As4DurableDeliveryState.Status.Sending, DateTimeOffset.UtcNow);
            Assert.Equal(As4DurableDeliveryState.Status.Reserved, second.States.Read("shared-id")!.State);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ReopeningWithMissingStateOrPayloadDirectoryFailsClosed()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "var", "outbox-outage-" + Guid.NewGuid().ToString("N"));
        try
        {
            var outbox = new PersistentOutbox(root);
            var message = new Message("outage-id", new Participant("scheme", "sender"),
                new Participant("scheme", "receiver"), new Capability("invoice", "billing"), new byte[] { 1 });
            await outbox.EnqueueAsync(message);
            var now = DateTimeOffset.UtcNow;
            outbox.States.Transition(message.Id, As4DurableDeliveryState.Status.Sending, now);
            var states = Path.Combine(root, "states");
            Directory.Move(states, states + "-offline");
            Assert.Throws<IOException>(() => new PersistentOutbox(root));
            Assert.False(Directory.Exists(states));
            Directory.Move(states + "-offline", states);
            Assert.Equal(As4DurableDeliveryState.Status.Sending, new PersistentOutbox(root).States.Read(message.Id)!.State);
            var payloads = Path.Combine(root, "payloads");
            Directory.Move(payloads, payloads + "-offline");
            Assert.Throws<IOException>(() => new PersistentOutbox(root));
            Assert.False(Directory.Exists(payloads));
            Directory.Move(payloads + "-offline", payloads);
            Assert.Equal(new byte[] { 1 }, (await new PersistentOutbox(root).ReadAsync(message.Id))!.Payload);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task LegacyOutboxWithoutMarkerKeepsInFlightStateWhenReopened()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "var", "legacy-outbox-" + Guid.NewGuid().ToString("N"));
        try
        {
            var original = new PersistentOutbox(root);
            var message = new Message("legacy-id", new Participant("scheme", "sender"),
                new Participant("scheme", "receiver"), new Capability("invoice", "billing"), new byte[] { 4, 5 });
            await original.EnqueueAsync(message);
            original.States.Transition(message.Id, As4DurableDeliveryState.Status.Sending, DateTimeOffset.UtcNow);
            File.Delete(Path.Combine(root, ".outbox-v1")); // Layout written by versions before the marker.
            var reopened = new PersistentOutbox(root);
            Assert.True(File.Exists(Path.Combine(root, ".outbox-v1")));
            Assert.Equal(new byte[] { 4, 5 }, (await reopened.ReadAsync(message.Id))!.Payload);
            Assert.Equal(As4DurableDeliveryState.Status.Sending, reopened.States.Read(message.Id)!.State);
            Assert.False(reopened.States.TryClaim(message.Id, DateTimeOffset.UtcNow, out _));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ParallelLegacyOpenersPreserveSendingState()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "var", "parallel-outbox-" + Guid.NewGuid().ToString("N"));
        try
        {
            var old = new PersistentOutbox(root);
            var message = new Message("parallel-id", new Participant("scheme", "sender"),
                new Participant("scheme", "receiver"), new Capability("invoice", "billing"), new byte[] { 7 });
            await old.EnqueueAsync(message);
            old.States.Transition(message.Id, As4DurableDeliveryState.Status.Sending, DateTimeOffset.UtcNow);
            File.Delete(Path.Combine(root, ".outbox-v1"));
            using var start = new ManualResetEventSlim();
            var opens = Enumerable.Range(0, 12).Select(_ => Task.Run(() =>
            {
                start.Wait();
                return new PersistentOutbox(root);
            })).ToArray();
            start.Set();
            var stores = await Task.WhenAll(opens).WaitAsync(TimeSpan.FromSeconds(15));
            foreach (var store in stores)
            {
                Assert.Equal(As4DurableDeliveryState.Status.Sending, store.States.Read(message.Id)!.State);
                Assert.False(store.States.TryClaim(message.Id, DateTimeOffset.UtcNow, out _));
                Assert.Equal(new byte[] { 7 }, (await store.ReadAsync(message.Id))!.Payload);
            }
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void InitializationLockHonorsTimeoutAndCancellation()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "var", "outbox-init-timeout-" + Guid.NewGuid().ToString("N"));
        try
        {
            _ = new PersistentOutbox(root);
            using var held = new FileStream(Path.Combine(root, ".initialization.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.Throws<TimeoutException>(() => new PersistentOutbox(root, 1024, TimeSpan.FromMilliseconds(100), CancellationToken.None));
            using var canceled = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
            Assert.ThrowsAny<OperationCanceledException>(() => new PersistentOutbox(root, 1024, TimeSpan.FromSeconds(10), canceled.Token));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task CorruptOrUnavailableTenantStoreDoesNotAffectOtherTenantAndRestoresConservatively()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "var", "tenant-outage-" + Guid.NewGuid().ToString("N"));
        try
        {
            var firstRoot = Path.Combine(root, "first");
            var secondRoot = Path.Combine(root, "second");
            var first = new PersistentOutbox(firstRoot);
            var second = new PersistentOutbox(secondRoot);
            var firstMessage = new Message("same-id", new Participant("scheme", "first-sender"),
                new Participant("scheme", "first-receiver"), new Capability("invoice", "billing"), new byte[] { 1, 1 });
            var secondMessage = firstMessage with
            {
                Sender = new Participant("scheme", "second-sender"),
                Receiver = new Participant("scheme", "second-receiver"),
                Payload = new byte[] { 2, 2 }
            };
            await first.EnqueueAsync(firstMessage);
            await second.EnqueueAsync(secondMessage);
            first.States.Transition(firstMessage.Id, As4DurableDeliveryState.Status.Sending, DateTimeOffset.UtcNow);
            var statePath = Directory.GetFiles(Path.Combine(firstRoot, "states"), "*.json").Single();
            var intactState = await File.ReadAllBytesAsync(statePath);
            await File.WriteAllTextAsync(statePath, "{broken");
            var damaged = new PersistentOutbox(firstRoot);
            await Assert.ThrowsAsync<System.Text.Json.JsonException>(async () =>
            {
                await foreach (var _ in damaged.FindRecoveryAsync())
                {
                }
            });
            var healthy = new PersistentOutbox(secondRoot);
            var healthyRecovery = new List<PersistentOutbox.RecoveryItem>();
            await foreach (var item in healthy.FindRecoveryAsync())
                healthyRecovery.Add(item);
            Assert.Single(healthyRecovery);
            Assert.Equal(new byte[] { 2, 2 }, healthyRecovery[0].Message.Payload);
            Assert.Equal(As4DurableDeliveryState.Status.Reserved, healthyRecovery[0].State!.State);
            await File.WriteAllBytesAsync(statePath, intactState);
            var stateDirectory = Path.Combine(firstRoot, "states");
            Directory.Move(stateDirectory, stateDirectory + "-offline");
            Assert.Throws<IOException>(() => new PersistentOutbox(firstRoot));
            Assert.Equal(new byte[] { 2, 2 }, (await new PersistentOutbox(secondRoot).ReadAsync(secondMessage.Id))!.Payload);
            Directory.Move(stateDirectory + "-offline", stateDirectory);
            var restored = new PersistentOutbox(firstRoot);
            var firstRecovery = new List<PersistentOutbox.RecoveryItem>();
            await foreach (var item in restored.FindRecoveryAsync())
                firstRecovery.Add(item);
            Assert.Single(firstRecovery);
            Assert.Equal(new byte[] { 1, 1 }, firstRecovery[0].Message.Payload);
            Assert.Equal(As4DurableDeliveryState.Status.Sending, firstRecovery[0].State!.State);
            Assert.False(restored.States.TryClaim(firstMessage.Id, DateTimeOffset.UtcNow, out _));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ConcurrentEnqueueWaitsForPublicationAndReturnsExistingReservation()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "var", "enqueue-overlap-" + Guid.NewGuid().ToString("N"));
        try
        {
            var first = new PersistentOutbox(root);
            var second = new PersistentOutbox(root);
            var message = new Message("overlap-id", new Participant("scheme", "sender"),
                new Participant("scheme", "receiver"), new Capability("invoice", "billing"), new byte[] { 1, 2 });
            // Hold the real message lease while reproducing the exact publication
            // window: payload committed, state not yet reserved.
            Task<As4DurableDeliveryState.Snapshot> concurrent;
            using (first.States.AcquireLease(message.Id))
            {
                await new FileInbox(Path.Combine(root, "payloads")).StoreAsync(message, CancellationToken.None);
                concurrent = second.EnqueueAsync(message);
                await Task.Delay(150);
                Assert.False(concurrent.IsCompleted);
                first.States.Transition(message.Id, As4DurableDeliveryState.Status.Reserved, DateTimeOffset.UtcNow);
            }
            Assert.Equal(As4DurableDeliveryState.Status.Reserved, (await concurrent.WaitAsync(TimeSpan.FromSeconds(10))).State);
            var attempts = Enumerable.Range(0, 16).Select(_ => Task.Run(() => second.EnqueueAsync(message))).ToArray();
            var results = await Task.WhenAll(attempts).WaitAsync(TimeSpan.FromSeconds(15));
            Assert.All(results, state => Assert.Equal(As4DurableDeliveryState.Status.Reserved, state.State));
            await Assert.ThrowsAsync<InvalidDataException>(() => second.EnqueueAsync(message with { Payload = new byte[] { 9 } }));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task EnqueueAndOrphanReservationHonorCancellationWhileLeaseIsHeld()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "var", "enqueue-lease-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new PersistentOutbox(root);
            var message = new Message("lease-id", new Participant("scheme", "sender"),
                new Participant("scheme", "receiver"), new Capability("invoice", "billing"), new byte[] { 3 });
            using var held = store.States.AcquireLease(message.Id);
            using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.EnqueueAsync(message, cancel.Token));
            using var cancelOrphan = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.ReserveReconciledOrphanAsync(message.Id, cancelOrphan.Token));
            Assert.Null(store.States.Read(message.Id));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

}
