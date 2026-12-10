// Checks duplicate reservations survive reopening and invalid message IDs are rejected.

using System;
using System.IO;
using Peppol.Client;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class As4DurableDuplicateStoreTests
{
    [Fact]
    public void ReservationSurvivesNewStoreInstance()
    {
        var path = Path.Combine(Path.GetTempPath(), "as4-duplicates-" + Guid.NewGuid().ToString("N"));
        try
        {
            var first = new As4DurableDuplicateStore(path);
            Assert.True(first.TryReserve("message-1@example.org"));
            Assert.False(first.TryReserve("message-1@example.org"));
            var afterRestart = new As4DurableDuplicateStore(path);
            Assert.False(afterRestart.TryReserve("message-1@example.org"));
            Assert.True(afterRestart.TryReserve("message-2@example.org"));
        }
        finally
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("message\r\nInjected: yes")]
    public void RejectsInvalidMessageIds(string messageId)
    {
        var path = Path.Combine(Path.GetTempPath(), "as4-duplicates-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new As4DurableDuplicateStore(path);
            Assert.Throws<ArgumentException>(() => store.TryReserve(messageId));
        }
        finally
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
    }
}
