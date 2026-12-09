using System;
using System.Collections.Generic;
using System.IO;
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
            await foreach (var item in reopened.FindRecoveryAsync()) pending.Add(item);
            Assert.Single(pending);
            Assert.Equal(As4DurableDeliveryState.Status.Reserved, pending[0].State!.State);
            await Assert.ThrowsAsync<InvalidDataException>(() => reopened.EnqueueAsync(message with { Payload = new byte[] { 4 } }));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }
}
