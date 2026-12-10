// Checks HTTPS delivery, timeout limits and rejection of unsafe endpoints and redirects.

using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Peppol.Client;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class As4HttpSenderTests
{
    private sealed class CaptureHandler : HttpMessageHandler
    {
        public HttpMethod? Method
        {
            get; private set;
        }
        public Uri? Endpoint
        {
            get; private set;
        }
        public HttpVersionPolicy? VersionPolicy
        {
            get; private set;
        }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Method = request.Method;
            Endpoint = request.RequestUri;
            VersionPolicy = request.VersionPolicy;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted));
        }
    }

    [Fact]
    public async Task PostsMimeContentToHttpsEndpoint()
    {
        var handler = new CaptureHandler();
        using var client = As4HttpSender.CreateClient(handler);
        using var message = new ByteArrayContent(new byte[] { 1 });
        using var response = await As4HttpSender.SendAsync(client,
            new Uri("https://access-point.example.org/as4"), message);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal("https", handler.Endpoint!.Scheme);
        Assert.Equal(HttpVersionPolicy.RequestVersionExact, handler.VersionPolicy);
    }

    [Fact]
    public async Task RejectsRedirectResponse()
    {
        using var client = As4HttpSender.CreateClient(new RedirectHandler());
        using var message = new ByteArrayContent(new byte[] { 1 });
        await Assert.ThrowsAsync<HttpRequestException>(() => As4HttpSender.SendAsync(
            client, new Uri("https://access-point.example.org/as4"), message));
    }

    private sealed class RedirectHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)
            {
                Headers = { Location = new Uri("https://other.example.org/as4") }
            });
    }

    [Fact]
    public async Task DefaultClientHasBoundedTimeout()
    {
        using var client = As4HttpSender.CreateClient();
        Assert.Equal(TimeSpan.FromSeconds(60), client.Timeout);
        await Task.CompletedTask;
    }

    [Theory]
    [InlineData("http://access-point.example.org/as4")]
    [InlineData("https://user:pass@access-point.example.org/as4")]
    [InlineData("https://access-point.example.org/as4#fragment")]
    [InlineData("https://access-point.example.org//as4")]
    public async Task RejectsUnsafeEndpoint(string url)
    {
        using var client = As4HttpSender.CreateClient(new CaptureHandler());
        using var message = new ByteArrayContent(new byte[] { 1 });
        await Assert.ThrowsAsync<ArgumentException>(() =>
            As4HttpSender.SendAsync(client, new Uri(url), message));
    }
}
