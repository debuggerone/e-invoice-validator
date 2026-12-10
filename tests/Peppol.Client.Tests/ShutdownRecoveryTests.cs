using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Peppol.Client;
using Peppol.Core;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class ShutdownRecoveryTests
{
    [Fact]
    public async Task CrashProbe()
    {
        var root = Environment.GetEnvironmentVariable("EINVOICE_CRASH_PROBE_DIRECTORY");
        if (root is null) return;
        var outbox = new PersistentOutbox(root);
        var message = new Message("crash-probe@example.org", new Participant("scheme", "sender"),
            new Participant("scheme", "receiver"), new Capability("invoice", "billing"), new byte[] { 1, 2, 3 });
        await outbox.EnqueueAsync(message);
        using var lease = outbox.States.AcquireLease(message.Id);
        outbox.States.Transition(message.Id, As4DurableDeliveryState.Status.Sending, DateTimeOffset.UtcNow);
        File.WriteAllText(Path.Combine(root, "ready"), "ready");
        // A broken parent must not leave the test host alive indefinitely.
        await Task.Delay(TimeSpan.FromSeconds(90));
        throw new TimeoutException("The crash probe was not terminated by its parent.");
    }

    [Fact]
    public async Task KilledSenderLeavesDurableMessageForReconciliation()
    {
        // Defense in depth: an unexpectedly broad child test filter cannot recurse.
        if (Environment.GetEnvironmentVariable("EINVOICE_CRASH_PROBE_DIRECTORY") is not null) return;
        // The child runs only CrashProbe through the same built test assembly.
        var root = Path.Combine(AppContext.BaseDirectory, "var", "as4-crash-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet") { UseShellExecute = false };
        start.ArgumentList.Add("vstest");
        start.ArgumentList.Add(typeof(ShutdownRecoveryTests).Assembly.Location);
        start.ArgumentList.Add("--TestCaseFilter:FullyQualifiedName~ShutdownRecoveryTests.CrashProbe");
        start.Environment["EINVOICE_CRASH_PROBE_DIRECTORY"] = root;
        using var child = Process.Start(start) ?? throw new InvalidOperationException("Could not start AS4 crash probe.");
        try
        {
            var ready = Path.Combine(root, "ready");
            var deadline = DateTime.UtcNow.AddSeconds(45);
            while (!File.Exists(ready) && !child.HasExited && DateTime.UtcNow < deadline) await Task.Delay(50);
            Assert.True(File.Exists(ready), "AS4 crash probe did not reach the in-flight state.");
            child.Kill(entireProcessTree: true);
            await child.WaitForExitAsync();
            var restarted = new PersistentOutbox(root);
            var message = await restarted.ReadAsync("crash-probe@example.org");
            Assert.NotNull(message);
            Assert.Equal(new byte[] { 1, 2, 3 }, message!.Payload);
            var found = new System.Collections.Generic.List<PersistentOutbox.RecoveryItem>();
            await foreach (var item in restarted.FindRecoveryAsync()) found.Add(item);
            Assert.Single(found);
            Assert.Equal(As4DurableDeliveryState.Status.Sending, found[0].State!.State);
            Assert.False(restarted.States.TryClaim(message.Id, DateTimeOffset.UtcNow, out _));
            As4DurableDeliveryState.Snapshot? recovered = null;
            var leaseDeadline = DateTime.UtcNow.AddSeconds(10);
            while (recovered is null)
            {
                var now = DateTimeOffset.UtcNow;
                try { recovered = restarted.States.MarkInterruptedUncertain(message.Id, now, now); }
                catch (IOException) when (DateTime.UtcNow < leaseDeadline) { await Task.Delay(50); }
            }
            Assert.Equal(As4DurableDeliveryState.Status.Uncertain, recovered.State);
        }
        finally
        {
            if (!child.HasExited) { child.Kill(entireProcessTree: true); await child.WaitForExitAsync(); }
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task ShutdownWaitTimesOutForNonCooperativeWork()
    {
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Assert.ThrowsAsync<TimeoutException>(() => ShutdownWait.WaitAsync(pending.Task, TimeSpan.FromMilliseconds  (50)));
        pending.SetResult();
        await pending.Task;
    }

    [Fact]
    public void InterruptedSendRequiresExclusiveLeaseAndReconciliation()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "var", "recovery-" + Guid.NewGuid().ToString("N"));
        try
        {
            var now = DateTimeOffset.UtcNow;
            var first = new As4DurableDeliveryState(path);
            first.Transition("id", As4DurableDeliveryState.Status.Reserved, now);
            first.Transition("id", As4DurableDeliveryState.Status.Sending, now);
            var restarted = new As4DurableDeliveryState(path);
            using (first.AcquireLease("id"))
                Assert.Throws<IOException>(() => restarted.MarkInterruptedUncertain("id", now, now));
            Assert.False(restarted.TryClaim("id", now, out _));
            Assert.Equal(As4DurableDeliveryState.Status.Uncertain, restarted.MarkInterruptedUncertain("id", now, now).State);
            Assert.False(restarted.TryClaim("id", now, out _));
            Assert.Throws<InvalidOperationException>(() => restarted.Transition("id", As4DurableDeliveryState.Status.Reserved, now));
        }
        finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
    }

    [Fact]
    public void MissingStateDirectoryIsNotTreatedAsAnUnreservedMessage()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "var", "state-outage-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new As4DurableDeliveryState(path);
            store.Transition("id", As4DurableDeliveryState.Status.Reserved, DateTimeOffset.UtcNow);
            Directory.Move(path, path + "-offline");
            Assert.Throws<IOException>(() => store.Read("id"));
            Directory.Move(path + "-offline", path);
            Assert.Equal(As4DurableDeliveryState.Status.Reserved, store.Read("id")!.State);
        }
        finally
        {
            if (Directory.Exists(path)) Directory.Delete(path, true);
            if (Directory.Exists(path + "-offline")) Directory.Delete(path + "-offline", true);
        }
    }
}
