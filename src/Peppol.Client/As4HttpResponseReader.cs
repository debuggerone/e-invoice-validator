// Reads bounded HTTP responses returned by AS4 endpoints.

using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Peppol.Client;

/// <summary>Reads AS4 HTTP response bytes with an explicit size limit.
/// This is a transport primitive; receipt signature verification is separate.</summary>
public static class As4HttpResponseReader
{
    public const int DefaultMaxBytes = 4 * 1024 * 1024;

    public static async Task<byte[]> ReadAsync(HttpResponseMessage response,
        int maxBytes = DefaultMaxBytes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (maxBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxBytes));
        // HTTP errors may carry an ebMS Error or SOAP Fault and must be
        // parsed by the caller rather than discarded here.
        if (response.Content is null)
            throw new InvalidDataException("AS4 HTTP response has no content");
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (!string.Equals(mediaType, "application/soap+xml", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(mediaType, "multipart/related", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unexpected AS4 response Content-Type");
        if (response.Content.Headers.ContentLength is long declared && declared < 0)
            throw new InvalidDataException("Invalid negative AS4 Content-Length");
        if (response.Content.Headers.ContentLength is long declaredSize && declaredSize > maxBytes)
            throw new InvalidDataException("AS4 response exceeds configured size limit");
        if (response.Content.Headers.ContentEncoding.Count > 0)
            throw new InvalidDataException("Encoded AS4 response requires explicit decoding policy");
        if (response.Headers.TransferEncodingChunked == true &&
            response.Content.Headers.ContentLength.HasValue)
            throw new InvalidDataException("Conflicting AS4 HTTP response framing");
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int count;
        while ((count = await source.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) != 0)
        {
            if (count > maxBytes - buffer.Length)
                throw new InvalidDataException("AS4 response exceeds configured size limit");
            buffer.Write(chunk, 0, count);
        }
        if (response.Content.Headers.ContentLength is long expected && expected != buffer.Length)
            throw new InvalidDataException("AS4 response Content-Length mismatch");
        return buffer.ToArray();
    }
}
