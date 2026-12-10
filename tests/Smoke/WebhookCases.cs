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
        if (!WebhookSignature.Verify(key, timestamp, signature, body, now, TimeSpan.FromMinutes(5))) throw new Exception("Webhook signature rejected");
        if (WebhookSignature.Verify(key, timestamp, signature, Encoding.UTF8.GetBytes("{}"), now, TimeSpan.FromMinutes(5))) throw new Exception("Modified webhook accepted");
        if (WebhookSignature.Verify(key, timestamp, signature, body, now.AddMinutes(6), TimeSpan.FromMinutes(5))) throw new Exception("Stale webhook accepted");
        TestOutboxAsync(now).GetAwaiter().GetResult();
        TestCrashRecoveryAsync().GetAwaiter().GetResult();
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
        var results = await outbox.DispatchAsync(new FakeSender(System.Net.HttpStatusCode.OK), 1);
        if (results.Count != 1) throw new Exception("Restart did not find the webhook event");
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
            while (!File.Exists(ready) && !child.HasExited && DateTime.UtcNow < deadline) await Task.Delay(50);
            if (!File.Exists(ready)) throw new Exception("Webhook crash probe did not reach delivery");
            child.Kill(entireProcessTree: true);
            await child.WaitForExitAsync();
            var restart = new System.Diagnostics.ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet") { UseShellExecute = false };
            restart.ArgumentList.Add(typeof(WebhookCases).Assembly.Location);
            restart.ArgumentList.Add("--webhook-restart-child");
            restart.ArgumentList.Add(root);
            using var replacement = System.Diagnostics.Process.Start(restart) ?? throw new Exception("Failed to restart webhook probe");
            using var deadlineToken = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try { await replacement.WaitForExitAsync(deadlineToken.Token); }
            catch (OperationCanceledException) { replacement.Kill(entireProcessTree: true); await replacement.WaitForExitAsync(); throw; }
            if (replacement.ExitCode != 0) throw new Exception("Webhook restart probe failed");
            var reopened = new FileWebhookOutbox(root);
            var expected = Guid.Parse("9d6705c2-9ebe-495d-a865-06f3dc984619");
            if (File.ReadAllText(Path.Combine(root, "retried")) != expected.ToString("D") || (await reopened.GetCapacityAsync()).Pending != 0)
                throw new Exception("Webhook crash recovery did not retain the event ID");
        }
        finally
        {
            if (!child.HasExited) { child.Kill(entireProcessTree: true); await child.WaitForExitAsync(); }
            if (Directory.Exists(root)) Directory.Delete(root, true);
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
            var outbox = new FileWebhookOutbox(root, 1);
            var item = new WebhookEvent(Guid.NewGuid(), "invoice.validated", now, "resource-1");
            await outbox.EnqueueAsync(item);
            await outbox.EnqueueAsync(item);
            var capacity=await outbox.GetCapacityAsync();
            if(capacity.Pending!=1 || capacity.Limit!=1) throw new Exception("Webhook capacity not reported");
            try { await outbox.EnqueueAsync(new WebhookEvent(Guid.NewGuid(),"invoice.validated",now,"other")); throw new Exception("Full webhook outbox accepted a new event"); }
            catch(IOException) { }
            var first = await outbox.DispatchAsync(new FakeSender(System.Net.HttpStatusCode.ServiceUnavailable), 10);
            if (first.Count != 1 || first[0].Status != System.Net.HttpStatusCode.ServiceUnavailable) throw new Exception("Webhook retry was not retained");
            var second = await outbox.DispatchAsync(new FakeSender(System.Net.HttpStatusCode.OK), 10);
            if (second.Count != 1 || second[0].Id != item.Id) throw new Exception("Webhook retry was not delivered");
            if ((await outbox.DispatchAsync(new FakeSender(System.Net.HttpStatusCode.OK), 10)).Count != 0) throw new Exception("Delivered webhook remains queued");
            if ((await outbox.GetCapacityAsync()).Pending != 0) throw new Exception("Webhook capacity not released");
            var writes=Enumerable.Range(0,8).Select(async _ => {
                try { await outbox.EnqueueAsync(new WebhookEvent(Guid.NewGuid(),"invoice.validated",now,"other")); return true; }
                catch(IOException) { return false; }
            });
            if ((await Task.WhenAll(writes)).Count(x=>x)!=1 || (await outbox.GetCapacityAsync()).Pending!=1)
                throw new Exception("Parallel webhook writes bypassed capacity");
            // Simulate cancellation after the receiver saw the event but before
            // the sender returned a response. Reopening must retry the same ID.
            using var interrupted = new CancellationTokenSource();
            var interruptedSender = new InterruptedSender(interrupted);
            try { await outbox.DispatchAsync(interruptedSender, 1, interrupted.Token); throw new Exception("Interrupted delivery completed"); }
            catch (OperationCanceledException) when (interrupted.IsCancellationRequested) { }
            var reopened = new FileWebhookOutbox(root, 1);
            var retried = await reopened.DispatchAsync(new FakeSender(System.Net.HttpStatusCode.OK), 1);
            if (retried.Count != 1 || retried[0].Id != interruptedSender.SeenId || (await reopened.GetCapacityAsync()).Pending != 0)
                throw new Exception("Interrupted webhook was not recovered");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    private sealed class FakeSender(System.Net.HttpStatusCode status) : IWebhookSender
    {
        public Task<System.Net.HttpStatusCode> SendAsync(WebhookEvent notification, CancellationToken cancellationToken = default) => Task.FromResult(status);
    }

    private sealed class InterruptedSender(CancellationTokenSource source) : IWebhookSender
    {
        public Guid SeenId { get; private set; }
        public Task<System.Net.HttpStatusCode> SendAsync(WebhookEvent notification, CancellationToken cancellationToken = default)
        {
            SeenId = notification.Id;
            source.Cancel();
            return Task.FromCanceled<System.Net.HttpStatusCode>(cancellationToken);
        }
    }
}
