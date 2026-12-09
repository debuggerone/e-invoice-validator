using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Peppol.Client;

/// <summary>
/// Minimal outbound HTTPS transport for an already assembled AS4 MIME message.
/// The caller owns message signing, endpoint discovery, trust configuration,
/// receipts and ebMS error handling; a 2xx HTTP status is not a delivery receipt.
/// </summary>
public static class As4HttpSender
{
    public static HttpClient CreateClient(HttpMessageHandler? handler = null)
    {
        if (handler is not null) return new HttpClient(handler, disposeHandler: true);
        return new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.None
        })
        {
            Timeout = TimeSpan.FromSeconds(60),
            MaxResponseContentBufferSize = 1024 * 1024
        };
    }

    public static async Task<HttpResponseMessage> SendAsync(
        HttpClient client, Uri endpoint, HttpContent message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(message);
        if (!endpoint.IsAbsoluteUri || endpoint.Scheme != Uri.UriSchemeHttps ||
            endpoint.HostNameType == UriHostNameType.Unknown ||
            endpoint.AbsolutePath.Contains("//", StringComparison.Ordinal) ||
            !string.IsNullOrEmpty(endpoint.UserInfo) || !string.IsNullOrEmpty(endpoint.Fragment))
            throw new ArgumentException("AS4 endpoint must be an absolute HTTPS URI without credentials or fragment",
                nameof(endpoint));
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = message,
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower
        };
        request.Headers.ExpectContinue = false;
        request.Headers.Referrer = null;
        request.Headers.Authorization = null;
        request.Headers.ProxyAuthorization = null;
        // Use CreateClient() for redirect-safe defaults. An externally supplied
        // HttpClient must also disable automatic redirects at handler level.
        var response = await client.SendAsync(request,
            HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (response.RequestMessage?.RequestUri is Uri finalUri &&
            !Uri.Compare(finalUri, endpoint, UriComponents.AbsoluteUri,
                UriFormat.SafeUnescaped, StringComparison.OrdinalIgnoreCase).Equals(0))
        {
            response.Dispose();
            throw new HttpRequestException("AS4 endpoint changed during HTTP transport");
        }
        if ((int)response.StatusCode is >= 300 and < 400)
        {
            response.Dispose();
            throw new HttpRequestException("AS4 endpoint redirect is not accepted");
        }
        return response;
    }
}
