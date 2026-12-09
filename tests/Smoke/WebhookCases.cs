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
    }

    private static async Task TestOutboxAsync(DateTimeOffset now)
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "var", "tests", "webhook-" + Guid.NewGuid().ToString("N")));
        try
        {
            var outbox = new FileWebhookOutbox(root);
            var item = new WebhookEvent(Guid.NewGuid(), "invoice.validated", now, "resource-1");
            await outbox.EnqueueAsync(item);
            await outbox.EnqueueAsync(item);
            var first = await outbox.DispatchAsync(new FakeSender(System.Net.HttpStatusCode.ServiceUnavailable), 10);
            if (first.Count != 1 || first[0].Status != System.Net.HttpStatusCode.ServiceUnavailable) throw new Exception("Webhook retry was not retained");
            var second = await outbox.DispatchAsync(new FakeSender(System.Net.HttpStatusCode.OK), 10);
            if (second.Count != 1 || second[0].Id != item.Id) throw new Exception("Webhook retry was not delivered");
            if ((await outbox.DispatchAsync(new FakeSender(System.Net.HttpStatusCode.OK), 10)).Count != 0) throw new Exception("Delivered webhook remains queued");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    private sealed class FakeSender(System.Net.HttpStatusCode status) : IWebhookSender
    {
        public Task<System.Net.HttpStatusCode> SendAsync(WebhookEvent notification, CancellationToken cancellationToken = default) => Task.FromResult(status);
    }
}
