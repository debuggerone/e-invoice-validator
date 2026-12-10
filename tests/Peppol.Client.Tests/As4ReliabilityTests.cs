// Checks duplicate detection and retry behavior for transient and permanent failures.

using System;
using System.Threading;
using System.Threading.Tasks;
using Peppol.Client;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class As4ReliabilityTests
{
    [Fact]
    public void DuplicateGuardRejectsRepeatedMessageId()
    {
        var guard = new As4DuplicateGuard();
        Assert.True(guard.TryAccept("message-1"));
        Assert.False(guard.TryAccept("message-1"));
        Assert.True(guard.Forget("message-1"));
        Assert.True(guard.TryAccept("message-1"));
    }

    [Fact]
    public async Task RetrySucceedsAfterTransientFailures()
    {
        int attempts = 0;
        int result = await As4Retry.ExecuteAsync<int>(
            _ =>
            {
                attempts++;
                if (attempts < 3)
                    throw new TimeoutException();
                return Task.FromResult(42);
            },
            ex => ex is TimeoutException,
            maxAttempts: 3,
            initialDelay: TimeSpan.Zero);
        Assert.Equal(42, result);
        Assert.Equal(3, attempts);
    }

    [Fact]
    public async Task RetryDoesNotRepeatPermanentFailures()
    {
        int attempts = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            As4Retry.ExecuteAsync<int>(_ =>
            {
                attempts++;
                throw new InvalidOperationException();
            }, ex => ex is TimeoutException, initialDelay: TimeSpan.Zero));
        Assert.Equal(1, attempts);
    }
}
