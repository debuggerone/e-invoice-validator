// Sends queued webhook notifications.

using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EInvoice.SDK.Webhooks;

public sealed record WebhookEvent(Guid Id, string Type, DateTimeOffset OccurredAt, string ResourceId);

public interface IWebhookSender
{
    Task<HttpStatusCode> SendAsync(WebhookEvent notification, CancellationToken cancellationToken = default);
}

/// <summary>Delivers events to one operator-configured HTTPS endpoint. Retry and storage are managed by the caller.</summary>
public sealed class WebhookSender : IWebhookSender, IDisposable
{
    private readonly Uri endpoint;
    private readonly byte[] key;
    private readonly HttpClient client;

    public WebhookSender(Uri endpoint, byte[] signingKey, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(signingKey);
        if (!endpoint.IsAbsoluteUri || endpoint.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(endpoint.UserInfo) || !string.IsNullOrEmpty(endpoint.Fragment))
            throw new ArgumentException("An absolute HTTPS endpoint without user information or fragment is required.", nameof(endpoint));
        if (signingKey.Length < 32)
            throw new ArgumentException("A signing key of at least 32 bytes is required.", nameof(signingKey));
        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromMinutes(2))
            throw new ArgumentOutOfRangeException(nameof(timeout));
        this.endpoint = endpoint;
        key = signingKey.ToArray();
        client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = timeout };
    }

    public async Task<HttpStatusCode> SendAsync(WebhookEvent notification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notification);
        if (notification.Id == Guid.Empty || string.IsNullOrWhiteSpace(notification.Type) || string.IsNullOrWhiteSpace(notification.ResourceId))
            throw new ArgumentException("Event ID, type and resource ID are required.", nameof(notification));
        var body = JsonSerializer.SerializeToUtf8Bytes(notification);
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        var prefix = Encoding.UTF8.GetBytes(timestamp + ".");
        using var mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
        mac.AppendData(prefix);
        mac.AppendData(body);
        var signature = Convert.ToHexString(mac.GetHashAndReset()).ToLowerInvariant();
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Content = new ByteArrayContent(body);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.TryAddWithoutValidation("X-EInvoice-Timestamp", timestamp);
        request.Headers.TryAddWithoutValidation("X-EInvoice-Signature", "v1=" + signature);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        return response.StatusCode;
    }

    public void Dispose()
    {
        client.Dispose();
        CryptographicOperations.ZeroMemory(key);
    }
}
