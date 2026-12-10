// Checks that incoming messages are verified before persistence.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Peppol.Core;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class IncomingMessageReceiverTests
{
    private sealed class Verifier(bool reject) : IInboundMessageVerifier
    {
        public Task<Message> VerifyAsync(ReadOnlyMemory<byte> package, string contentType, CancellationToken cancellationToken)
        {
            if (reject)
                throw new InvalidDataException("Authentication failed");
            return Task.FromResult(new Message("m1", new Participant("scheme", "sender"),
                new Participant("scheme", "receiver"), new Capability("invoice", "billing"), package.ToArray()));
        }
    }
    private sealed class Inbox : IReplaySafeInbox
    {
        public int Count
        {
            get; private set;
        }
        public Task StoreAsync(Message message, CancellationToken ct)
        {
            Count++;
            return Task.CompletedTask;
        }
    }
    private sealed class Routing : IInboundRoutingPolicy
    {
        public Task<bool> IsServicedAsync(Participant recipient, Capability capability, CancellationToken cancellationToken) => Task.FromResult(true);
    }

    [Fact]
    public async Task PersistsOnlyAfterVerification()
    {
        var inbox = new Inbox();
        var rejected = new IncomingMessageReceiver(new Verifier(true), inbox, new Routing());
        await Assert.ThrowsAsync<InvalidDataException>(() => rejected.ReceiveAsync(new byte[] { 1 }, "multipart/related; boundary=test"));
        Assert.Equal(0, inbox.Count);
        var accepted = new IncomingMessageReceiver(new Verifier(false), inbox, new Routing());
        var message = await accepted.ReceiveAsync(new byte[] { 1 }, "multipart/related; boundary=test");
        Assert.Equal("m1", message.Id);
        Assert.Equal(1, inbox.Count);
    }
}
