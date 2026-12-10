// Checks bounded SOAP responses and rejects unsafe HTTP framing and content.

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using Peppol.Client;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class As4HttpResponseReaderTests
{
    private static HttpResponseMessage Response(byte[] bytes, string mediaType = "application/soap+xml")
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(bytes)
        };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        return response;
    }

    [Fact]
    public async Task ReadsBoundedSoapResponse()
    {
        using var response = Response(new byte[] { 1, 2, 3 });
        Assert.Equal(new byte[] { 1, 2, 3 },
            await As4HttpResponseReader.ReadAsync(response, 3));
    }

    [Fact]
    public async Task RejectsOversizedResponse()
    {
        using var response = Response(new byte[] { 1, 2, 3, 4 });
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            As4HttpResponseReader.ReadAsync(response, 3));
    }

    [Fact]
    public async Task RejectsEncodedResponse()
    {
        using var response = Response(new byte[] { 1 });
        response.Content.Headers.ContentEncoding.Add("gzip");
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            As4HttpResponseReader.ReadAsync(response));
    }

    [Fact]
    public async Task PreservesSoapErrorBodyForEbmsErrorParsing()
    {
        using var response = Response(new byte[] { 1 });
        response.StatusCode = HttpStatusCode.BadGateway;
        Assert.Equal(new byte[] { 1 }, await As4HttpResponseReader.ReadAsync(response));
    }

    [Fact]
    public async Task RejectsConflictingHttpFraming()
    {
        using var response = Response(new byte[] { 1 });
        response.Headers.TransferEncodingChunked = true;
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            As4HttpResponseReader.ReadAsync(response));
    }

    [Fact]
    public async Task RejectsUnexpectedMediaType()
    {
        using var response = Response(new byte[] { 1 }, "text/html");
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            As4HttpResponseReader.ReadAsync(response));
    }
}
