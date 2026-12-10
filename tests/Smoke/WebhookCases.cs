// Checks webhook signatures, delivery retries and durable outbox behavior.

using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.Webhooks;

internal static class WebhookCases
{
    public static void Run()
    {
        var key = Enumerable.Range(0, 32).Select(x => (byte)x).ToArray();
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var timestamp = now.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        var body = Encoding.UTF8.GetBytes("{\"event\":\"accepted\"}");
        var message = Encoding.UTF8.GetBytes(timestamp + ".").Concat(body).ToArray();
        var signature = "v1=" + Convert.ToHexString(HMACSHA256.HashData(key, message)).ToLowerInvariant();
        if (!WebhookSignature.Verify(key, timestamp, signature, body, now, TimeSpan.FromMinutes(5)))
            throw new Exception("Webhook signature rejected");
        if (WebhookSignature.Verify(key, timestamp, signature, Encoding.UTF8.GetBytes("{}"), now, TimeSpan.FromMinutes(5)))
            throw new Exception("Modified webhook accepted");
        if (WebhookSignature.Verify(key, timestamp, signature, body, now.AddMinutes(6), TimeSpan.FromMinutes(5)))
            throw new Exception("Stale webhook accepted");
        TestOutboxAsync(now).GetAwaiter().GetResult();
        TestLegacyOutboxAsync(now).GetAwaiter().GetResult();
        TestQuarantineAndFairRetryAsync(now).GetAwaiter().GetResult();
        TestCrashRecoveryAsync().GetAwaiter().GetResult();
        TestConcurrentEnqueueProcessesAsync().GetAwaiter().GetResult();
    }

    public static async Task CrashChildAsync(string root)
    {
        var outbox = new FileWebhookOutbox(root);
        var item = new WebhookEvent(Guid.Parse("9d6705c2-9ebe-495d-a865-06f3dc984619"), "invoice.validated", DateTimeOffset.FromUnixTimeSeconds(1800000000), "resource-1");
        await outbox.EnqueueAsync(item);
        await outbox.DispatchAsync(new BlockingSender(root), 1);
    }

    public static async Task RestartChildAsync(string root)
    {
        var outbox = new FileWebhookOutbox(root);
        File.WriteAllText(Path.Combine(root, "replacement-started"), "ready");
        var results = await outbox.DispatchAsync(new FakeSender(System.Net.HttpStatusCode.OK), 1);
        if (results.Count != 1)
            throw new Exception("Restart did not find the webhook event");
        File.WriteAllText(Path.Combine(root, "retried"), results[0].Id.ToString("D"));
    }

    private static async Task TestCrashRecoveryAsync()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "var", "webhook-crash-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var start = new System.Diagnostics.ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet") { UseShellExecute = false };
        start.ArgumentList.Add(typeof(WebhookCases).Assembly.Location);
        start.ArgumentList.Add("--webhook-crash-child");
        start.ArgumentList.Add(root);
        using var child = System.Diagnostics.Process.Start(start) ?? throw new Exception("Failed to start webhook crash probe");
        try
        {
            var ready = Path.Combine(root, "ready");
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (!File.Exists(ready) && !child.HasExited && DateTime.UtcNow < deadline)
                await Task.Delay(50);
            if (!File.Exists(ready))
                throw new Exception("Webhook crash probe did not reach delivery");
            // Start the replacement while the original still owns the send.
            // It must wait rather than deliver the same event concurrently.
            var restart = new System.Diagnostics.ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet") { UseShellExecute = false };
            restart.ArgumentList.Add(typeof(WebhookCases).Assembly.Location);
            restart.ArgumentList.Add("--webhook-restart-child");
            restart.ArgumentList.Add(root);
            using var replacement = System.Diagnostics.Process.Start(restart) ?? throw new Exception("Failed to restart webhook probe");
            using var deadlineToken = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try
            {
                while (!File.Exists(Path.Combine(root, "replacement-started")) && !replacement.HasExited)
                    await Task.Delay(25, deadlineToken.Token);
                if (!File.Exists(Path.Combine(root, "replacement-started")))
                    throw new Exception("Replacement did not start");
                await Task.Delay(250, deadlineToken.Token);
                if (replacement.HasExited || File.Exists(Path.Combine(root, "retried")))
                    throw new Exception("Replacement dispatched while original sender held the lock");
                child.Kill(entireProcessTree: true);
                await child.WaitForExitAsync();
                await replacement.WaitForExitAsync(deadlineToken.Token);
            }
            finally { if (!replacement.HasExited) { replacement.Kill(entireProcessTree: true); await replacement.WaitForExitAsync(); } }
            if (replacement.ExitCode != 0)
                throw new Exception("Webhook restart probe failed");
            var reopened = new FileWebhookOutbox(root);
            var expected = Guid.Parse("9d6705c2-9ebe-495d-a865-06f3dc984619");
            if (File.ReadAllText(Path.Combine(root, "retried")) != expected.ToString("D") || (await reopened.GetCapacityAsync()).Pending != 0)
                throw new Exception("Webhook crash recovery did not retain the event ID");
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
                await child.WaitForExitAsync();
            }
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    public static async Task EnqueueChildAsync(string root, string id)
    {
        var outbox = new FileWebhookOutbox(root, 1);
        File.WriteAllText(Path.Combine(root, "ready-" + id), "ready");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!File.Exists(Path.Combine(root, "go")))
            await Task.Delay(25, timeout.Token);
        try
        {
            await outbox.EnqueueAsync(new WebhookEvent(Guid.Parse(id), "invoice.validated", DateTimeOffset.FromUnixTimeSeconds(1800000000), "resource"), timeout.Token);
            File.WriteAllText(Path.Combine(root, "result-" + id), "queued");
        }
        catch (IOException error) when (error.Message == "Webhook outbox is full.")
        {
            File.WriteAllText(Path.Combine(root, "result-" + id), "full");
        }
    }

    private static async Task TestConcurrentEnqueueProcessesAsync()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "var", "webhook-concurrent-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var ids = new[] { Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N") };
        var children = new List<System.Diagnostics.Process>();
        try
        {
            foreach (var id in ids)
            {
                var start = new System.Diagnostics.ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet") { UseShellExecute = false };
                start.ArgumentList.Add(typeof(WebhookCases).Assembly.Location);
                start.ArgumentList.Add("--webhook-enqueue-child");
                start.ArgumentList.Add(root);
                start.ArgumentList.Add(id);
                children.Add(System.Diagnostics.Process.Start(start) ?? throw new Exception("Could not start webhook enqueue probe"));
            }
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            while (ids.Any(id => !File.Exists(Path.Combine(root, "ready-" + id))) && children.All(child => !child.HasExited))
                await Task.Delay(25, timeout.Token);
            if (ids.Any(id => !File.Exists(Path.Combine(root, "ready-" + id))))
                throw new Exception("Webhook enqueue probe failed to start");
            File.WriteAllText(Path.Combine(root, "go"), "go");
            foreach (var child in children)
                await child.WaitForExitAsync(timeout.Token);
            if (children.Any(child => child.ExitCode != 0))
                throw new Exception("Webhook enqueue probe failed");
            var results = ids.Select(id => File.ReadAllText(Path.Combine(root, "result-" + id))).ToArray();
            if (results.Count(x => x == "queued") != 1 || results.Count(x => x == "full") != 1 ||
                (await new FileWebhookOutbox(root, 1).GetCapacityAsync()).Pending != 1)
                throw new Exception("Cross-process webhook capacity was not enforced");
        }
        finally
        {
            foreach (var child in children)
            {
                if (!child.HasExited)
                {
                    child.Kill(entireProcessTree: true);
                    await child.WaitForExitAsync();
                }
                child.Dispose();
            }
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    private sealed class BlockingSender(string root) : IWebhookSender
    {
        public async Task<System.Net.HttpStatusCode> SendAsync(WebhookEvent notification, CancellationToken cancellationToken = default)
        {
            File.WriteAllText(Path.Combine(root, "ready"), notification.Id.ToString("D"));
            await Task.Delay(TimeSpan.FromSeconds(90), cancellationToken);
            throw new TimeoutException("The webhook crash probe was not terminated by its parent.");
        }
    }

    private static async Task TestOutboxAsync(DateTimeOffset now)
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "var", "tests", "webhook-" + Guid.NewGuid().ToString("N")));
        try
        {
            var clock = new TestClock(now);
            var outbox = new FileWebhookOutbox(root, 1, clock);
            var item = new WebhookEvent(Guid.NewGuid(), "invoice.validated", now, "resource-1");
            await outbox.EnqueueAsync(item);
            await outbox.EnqueueAsync(item);
            var capacity = await outbox.GetCapacityAsync();
            if (capacity.Pending != 1 || capacity.Limit != 1)
                throw new Exception("Webhook capacity not reported");
            try
            {
                await outbox.EnqueueAsync(new WebhookEvent(Guid.NewGuid(), "invoice.validated", now, "other"));
                throw new Exception("Full webhook outbox accepted a new event");
            }
            catch (IOException) { }
            var first = await outbox.DispatchAsync(new FakeSender(System.Net.HttpStatusCode.ServiceUnavailable), 10);
            if (first.Count != 1 || first[0].Status != System.Net.HttpStatusCode.ServiceUnavailable)
                throw new Exception("Webhook retry was not retained");
            if ((await new FileWebhookOutbox(root, 1, clock).DispatchAsync(new FakeSender(System.Net.HttpStatusCode.OK), 10)).Count != 0)
                throw new Exception("Webhook retry schedule did not persist");
            clock.Advance(TimeSpan.FromSeconds(30));
            var second = await outbox.DispatchAsync(new FakeSender(System.Net.HttpStatusCode.OK), 10);
            if (second.Count != 1 || second[0].Id != item.Id)
                throw new Exception("Webhook retry was not delivered");
            if ((await outbox.DispatchAsync(new FakeSender(System.Net.HttpStatusCode.OK), 10)).Count != 0)
                throw new Exception("Delivered webhook remains queued");
            if ((await outbox.GetCapacityAsync()).Pending != 0)
                throw new Exception("Webhook capacity not released");
            var writes = Enumerable.Range(0, 8).Select(async _ =>
            {
                try
                {
                    await outbox.EnqueueAsync(new WebhookEvent(Guid.NewGuid(), "invoice.validated", now, "other"));
                    return true;
                }
                catch (IOException) { return false; }
            });
            if ((await Task.WhenAll(writes)).Count(x => x) != 1 || (await outbox.GetCapacityAsync()).Pending != 1)
                throw new Exception("Parallel webhook writes bypassed capacity");
            // Simulate cancellation after the receiver saw the event but before
            // the sender returned a response. Reopening must retry the same ID.
            using var interrupted = new CancellationTokenSource();
            var interruptedSender = new InterruptedSender(interrupted);
            try
            {
                await outbox.DispatchAsync(interruptedSender, 1, interrupted.Token);
                throw new Exception("Interrupted delivery completed");
            }
            catch (OperationCanceledException) when (interrupted.IsCancellationRequested) { }
            var reopened = new FileWebhookOutbox(root, 1);
            var retried = await reopened.DispatchAsync(new FakeSender(System.Net.HttpStatusCode.OK), 1);
            if (retried.Count != 1 || retried[0].Id != interruptedSender.SeenId || (await reopened.GetCapacityAsync()).Pending != 0)
                throw new Exception("Interrupted webhook was not recovered");
            try
            {
                await new FileWebhookOutbox(root, 2).GetCapacityAsync();
                throw new Exception("Different capacity was accepted");
            }
            catch (IOException) { }
            using var held = new FileStream(Path.Combine(root, ".dispatch.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
            try
            {
                await reopened.DispatchAsync(new FakeSender(System.Net.HttpStatusCode.OK), 1, cancel.Token);
                throw new Exception("Waiting for webhook dispatch ignored cancellation");
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    private static async Task TestLegacyOutboxAsync(DateTimeOffset now)
    {
        var root = Path.Combine(AppContext.BaseDirectory, "var", "webhook-legacy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var item = new WebhookEvent(Guid.NewGuid(), "invoice.validated", now, "legacy");
            var eventPath = Path.Combine(root, item.Id.ToString("N") + ".json");
            var bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(item);
            await File.WriteAllBytesAsync(eventPath, bytes);
            var outbox = new FileWebhookOutbox(root, 1);
            await outbox.EnqueueAsync(item);
            if (!(await File.ReadAllBytesAsync(eventPath)).AsSpan().SequenceEqual(bytes))
                throw new Exception("Webhook migration modified a legacy event");
            var result = await outbox.DispatchAsync(new FakeSender(System.Net.HttpStatusCode.OK), 1);
            if (result.Count != 1 || result[0].Id != item.Id || (await outbox.GetCapacityAsync()).Pending != 0)
                throw new Exception("Legacy webhook event did not survive migration");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static async Task TestQuarantineAndFairRetryAsync(DateTimeOffset now)
    {
        var root = Path.Combine(AppContext.BaseDirectory, "var", "webhook-quarantine-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var clock = new TestClock(now);
            var outbox = new FileWebhookOutbox(root, 3, clock);
            var brokenId = Guid.Parse("00000000-0000-0000-0000-000000000001");
            var brokenPath = Path.Combine(root, brokenId.ToString("N") + ".json");
            var broken = Encoding.UTF8.GetBytes("{invalid json");
            await File.WriteAllBytesAsync(brokenPath, broken);
            var first = new WebhookEvent(Guid.Parse("00000000-0000-0000-0000-000000000002"), "invoice.validated", now, "first");
            var second = new WebhookEvent(Guid.Parse("00000000-0000-0000-0000-000000000003"), "invoice.validated", now, "second");
            await outbox.EnqueueAsync(first);
            await outbox.EnqueueAsync(second);
            var failed = await outbox.DispatchAsync(new FakeSender(System.Net.HttpStatusCode.ServiceUnavailable), 1);
            var quarantined = Path.Combine(root, "quarantine", Path.GetFileName(brokenPath));
            if (failed.Count != 2 || !File.Exists(quarantined) || !(await File.ReadAllBytesAsync(quarantined)).AsSpan().SequenceEqual(broken) ||
                failed.Count(x => x.Status == System.Net.HttpStatusCode.ServiceUnavailable) != 1 || (await outbox.GetCapacityAsync()).Pending != 2)
                throw new Exception("Webhook quarantine did not isolate the corrupt record and continue delivery");
            try
            {
                await outbox.EnqueueAsync(new WebhookEvent(brokenId, "invoice.validated", now, "conflict"));
                throw new Exception("Quarantined event ID was reused");
            }
            catch (InvalidOperationException error) when (error.Message.Contains("quarantined", StringComparison.Ordinal)) { }
            var reopened = new FileWebhookOutbox(root, 3, clock);
            var next = await reopened.DispatchAsync(new FakeSender(System.Net.HttpStatusCode.OK), 1);
            if (next.Count != 1 || next[0].Id == failed.Single(x => x.Status is not null).Id)
                throw new Exception("Deferred event blocked a later event");
            if ((await reopened.DispatchAsync(new FakeSender(System.Net.HttpStatusCode.OK), 1)).Count != 0)
                throw new Exception("Deferred event was retried too early");
            clock.Advance(TimeSpan.FromSeconds(30));
            var failedAgain = await reopened.DispatchAsync(new FakeSender(System.Net.HttpStatusCode.ServiceUnavailable), 1);
            if (failedAgain.Count != 1)
                throw new Exception("First retry was not eligible");
            clock.Advance(TimeSpan.FromSeconds(59));
            if ((await new FileWebhookOutbox(root, 3, clock).DispatchAsync(new FakeSender(System.Net.HttpStatusCode.OK), 1)).Count != 0)
                throw new Exception("Retry backoff did not increase");
            clock.Advance(TimeSpan.FromSeconds(1));
            var retried = await new FileWebhookOutbox(root, 3, clock).DispatchAsync(new FakeSender(System.Net.HttpStatusCode.OK), 1);
            if (retried.Count != 1 || retried[0].Id != failed.Single(x => x.Status is not null).Id || (await reopened.GetCapacityAsync()).Pending != 0)
                throw new Exception("Persisted retry did not become eligible");
            var malformedRetry = new WebhookEvent(Guid.NewGuid(), "invoice.validated", now, "bad-retry");
            var healthy = new WebhookEvent(Guid.NewGuid(), "invoice.validated", now, "healthy");
            await reopened.EnqueueAsync(malformedRetry);
            await reopened.EnqueueAsync(healthy);
            var retryPath = Path.Combine(root, ".retry", malformedRetry.Id.ToString("N") + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(retryPath)!);
            await File.WriteAllTextAsync(retryPath, "{bad retry");
            var afterBadRetry = await reopened.DispatchAsync(new FakeSender(System.Net.HttpStatusCode.OK), 1);
            var quarantinedRetry = Path.Combine(root, "quarantine", malformedRetry.Id.ToString("N") + ".json.retry");
            if (afterBadRetry.Count != 2 || !File.Exists(quarantinedRetry) || await File.ReadAllTextAsync(quarantinedRetry) != "{bad retry" ||
                !afterBadRetry.Any(x => x.Id == healthy.Id && x.Status == System.Net.HttpStatusCode.OK))
                throw new Exception("Invalid retry state prevented healthy event delivery");

            var locked = new WebhookEvent(Guid.NewGuid(), "invoice.validated", now, "locked");
            var following = new WebhookEvent(Guid.NewGuid(), "invoice.validated", now, "following");
            await reopened.EnqueueAsync(locked);
            await reopened.EnqueueAsync(following);
            var lockedPath = Path.Combine(root, locked.Id.ToString("N") + ".json");
            using (var held = new FileStream(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var result = await reopened.DispatchAsync(new FakeSender(System.Net.HttpStatusCode.OK), 1);
                if (!result.Any(x => x.Id == locked.Id && x.Error is not null) ||
                    !result.Any(x => x.Id == following.Id && x.Status == System.Net.HttpStatusCode.OK))
                    throw new Exception("Unreadable event prevented healthy event delivery");
            }

            // Simulate a crash after the event move and before the retry move,
            // including an existing artifact at the intended retry destination.
            var crashId = Guid.NewGuid();
            var crashEvent = Path.Combine(root, "quarantine", crashId.ToString("N") + ".json");
            var crashRetry = Path.Combine(root, ".retry", crashId.ToString("N") + ".json");
            await File.WriteAllTextAsync(crashEvent, "event evidence");
            await File.WriteAllTextAsync(crashEvent + ".retry", "previous evidence");
            await File.WriteAllTextAsync(crashRetry, "retry evidence");
            await reopened.DispatchAsync(new FakeSender(System.Net.HttpStatusCode.OK), 10);
            var recoveredPrefix = Path.GetFileName(crashEvent) + ".retry.";
            var recovered = Directory.EnumerateFiles(Path.Combine(root, "quarantine"))
                .Where(path => Path.GetFileName(path).StartsWith(recoveredPrefix, StringComparison.Ordinal)).ToArray();
            var retryStillPending = File.Exists(crashRetry);
            var existingEvidence = File.ReadAllText(crashEvent + ".retry");
            if (retryStillPending || existingEvidence != "previous evidence" ||
                recovered.Length != 1 || File.ReadAllText(recovered[0]) != "retry evidence")
                throw new Exception($"Quarantine crash recovery failed: retry pending={retryStillPending}, existing preserved={existingEvidence == "previous evidence"}, recovered files={recovered.Length}");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset current = now;
        public override DateTimeOffset GetUtcNow() => current;
        public void Advance(TimeSpan amount) => current = current.Add(amount);
    }

    private sealed class FakeSender(System.Net.HttpStatusCode status) : IWebhookSender
    {
        public Task<System.Net.HttpStatusCode> SendAsync(WebhookEvent notification, CancellationToken cancellationToken = default) => Task.FromResult(status);
    }

    private sealed class InterruptedSender(CancellationTokenSource source) : IWebhookSender
    {
        public Guid SeenId
        {
            get; private set;
        }
        public Task<System.Net.HttpStatusCode> SendAsync(WebhookEvent notification, CancellationToken cancellationToken = default)
        {
            SeenId = notification.Id;
            source.Cancel();
            return Task.FromCanceled<System.Net.HttpStatusCode>(cancellationToken);
        }
    }
}
