// Checks persisted send outcomes and prevents automatic replay of uncertain delivery.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Peppol.Core;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class DurablePeppolSenderTests
{
    private sealed class Discovery : IDiscovery
    {
        public Task<Endpoint> ResolveAsync(Participant participant, Capability capability, CancellationToken ct) =>
            Task.FromResult(new Endpoint(new Uri("https://example.test/as4"), "profile", new byte[] { 1 }));
    }
    private sealed class Transport : ITransport
    {
        public int Attempts
        {
            get; private set;
        }
        public Task<Receipt> SendAsync(Message message, Endpoint endpoint, CancellationToken ct)
        {
            Attempts++;
            return Task.FromResult(new Receipt(message.Id, "evidence"));
        }
    }
    private sealed class Trust(bool reject) : IReceiptTrustPolicy
    {
        public Task VerifyAsync(Message message, Receipt receipt, CancellationToken ct) =>
            reject ? Task.FromException(new InvalidDataException("Invalid receipt")) : Task.CompletedTask;
    }

    [Theory]
    [InlineData(false, As4DurableDeliveryState.Status.Delivered)]
    [InlineData(true, As4DurableDeliveryState.Status.Uncertain)]
    public async Task PersistsOutcomeAndNeverRepeatsAnExistingAttempt(bool reject, As4DurableDeliveryState.Status expected)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "var", "peppol-outbox-" + Guid.NewGuid().ToString("N"));
        try
        {
            var state = new As4DurableDeliveryState(directory);
            var transport = new Transport();
            var sender = new DurablePeppolSender(new Client(new Discovery(), transport), state, new Trust(reject));
            var message = new Message("message-1", new Participant("iso6523-actorid-upis", "0088:123"),
                new Participant("iso6523-actorid-upis", "0088:456"), new Capability("invoice", "billing"), new byte[] { 1 });
            if (reject)
                await Assert.ThrowsAsync<InvalidDataException>(() => sender.SendAsync(message));
            else
                await sender.SendAsync(message);
            Assert.Equal(expected, state.Read(message.Id)!.State);
            await Assert.ThrowsAsync<InvalidOperationException>(() => sender.SendAsync(message));
            Assert.Equal(1, transport.Attempts);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }
    [Fact]
    public async Task MissingDeliveryRecordCannotBeAutomaticallyResent()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "var", "orphan-recovery-" + Guid.NewGuid().ToString("N"));
        try
        {
            var outbox = new PersistentOutbox(root);
            var message = new Message("orphan-id", new Participant("iso6523-actorid-upis", "0088:123"),
                new Participant("iso6523-actorid-upis", "0088:456"), new Capability("invoice", "billing"), new byte[] { 1 });
            await outbox.EnqueueAsync(message);
            outbox.States.Transition(message.Id, As4DurableDeliveryState.Status.Sending, DateTimeOffset.UtcNow);
            var stateFiles = Directory.GetFiles(Path.Combine(root, "states"), "*.json");
            Assert.Single(stateFiles);
            File.Delete(stateFiles[0]); // Simulates lost state, indistinguishable from an interrupted initial reservation.
            var reopened = new PersistentOutbox(root);
            await Assert.ThrowsAsync<InvalidOperationException>(() => reopened.EnqueueAsync(message));
            var transport = new Transport();
            var worker = new OutboxWorker(reopened, new Client(new Discovery(), transport), new Trust(false));
            var attempts = await worker.RunOnceAsync(1);
            Assert.Single(attempts);
            Assert.NotNull(attempts[0].Error);
            Assert.Null(attempts[0].State);
            Assert.Equal(0, transport.Attempts);
            Assert.Equal(As4DurableDeliveryState.Status.Reserved,
                (await reopened.ReserveReconciledOrphanAsync(message.Id)).State);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

}
