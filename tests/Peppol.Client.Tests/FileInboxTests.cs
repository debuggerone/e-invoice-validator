// Checks idempotent inbox delivery and rejection of changed payloads.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Peppol.Core;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class FileInboxTests
{
    [Fact]
    public async Task RepeatedIdenticalMessageIsIdempotentButChangedPayloadIsRejected()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "var", "peppol-inbox-" + Guid.NewGuid().ToString("N"));
        try
        {
            var inbox = new FileInbox(directory);
            var message = new Message("message-1", new Participant("iso6523-actorid-upis", "0088:123"),
                new Participant("iso6523-actorid-upis", "0088:456"), new Capability("invoice", "billing"), new byte[] { 1, 2, 3 });
            await inbox.StoreAsync(message, CancellationToken.None);
            await inbox.StoreAsync(message, CancellationToken.None);
            await Assert.ThrowsAsync<InvalidDataException>(() => inbox.StoreAsync(message with { Payload = new byte[] { 1, 2, 4 } }, CancellationToken.None));
            Assert.Single(Directory.GetFiles(directory, "*.json"));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }
}
