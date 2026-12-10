// Applies TLS handling for negotiated hybrid Peppol connections.

using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

namespace Peppol.Client;

/// <summary>A bilateral, provisioned TLS profile for peers with a separate ML-DSA certificate.</summary>
public sealed record PeppolHybridTlsPeer(Uri Endpoint, DateTimeOffset ExpiresAt, string ServerSpkiSha256,
    string TrustedCaPem, string ClientCertificatePem, string ClientKeyPem);

/// <summary>Negotiates only X25519MLKEM768 and mldsa65 over TLS 1.3. Classical AS4 security stays in the message.</summary>
public sealed class PeppolHybridTlsHandler : HttpMessageHandler
{
    private readonly string _curl;
    private readonly Func<Uri, PeppolHybridTlsPeer?> _select;
    private readonly TimeSpan _timeout;
    private readonly int _maxRequest;
    private readonly int _maxResponse;

    public PeppolHybridTlsHandler(string curlExecutable, Func<Uri, PeppolHybridTlsPeer?> resolveAuthenticatedPeer,
        TimeSpan? timeout = null, int maxRequestBytes = 32 * 1024 * 1024, int maxResponseBytes = 4 * 1024 * 1024)
    {
        if (!Path.IsPathFullyQualified(curlExecutable))
            throw new ArgumentException("Expected an absolute curl executable path.", nameof(curlExecutable));
        _curl = curlExecutable;
        _select = resolveAuthenticatedPeer ?? throw new ArgumentNullException(nameof(resolveAuthenticatedPeer));
        _timeout = timeout ?? TimeSpan.FromSeconds(60);
        if (_timeout <= TimeSpan.Zero || _timeout > TimeSpan.FromMinutes(10) || maxRequestBytes is < 1 or > 134217728 || maxResponseBytes is < 1 or > 33554432)
            throw new ArgumentOutOfRangeException(nameof(timeout));
        _maxRequest = maxRequestBytes;
        _maxResponse = maxResponseBytes;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var address = request.RequestUri;
        if (request.Method != HttpMethod.Post || address is not { IsAbsoluteUri: true } || address.Scheme != "https" ||
            address.Port != 443 || address.UserInfo.Length != 0 || address.Fragment.Length != 0 || request.Content is null)
            throw new HttpRequestException("Expected a complete AS4 HTTPS POST.");
        var peer = _select(address) ?? throw new CryptographicException("No authenticated hybrid agreement for this endpoint.");
        var remaining = peer.ExpiresAt - DateTimeOffset.UtcNow;
        if (peer.Endpoint != address || remaining <= TimeSpan.Zero || Convert.FromBase64String(peer.ServerSpkiSha256).Length != 32 ||
            new[] { peer.TrustedCaPem, peer.ClientCertificatePem, peer.ClientKeyPem }.Any(path => !Path.IsPathFullyQualified(path)))
            throw new CryptographicException("Expired or invalid hybrid TLS peer configuration.");
        var contentType = request.Content.Headers.ContentType?.ToString();
        if (contentType is null || contentType.Any(char.IsControl) ||
            !string.Equals(request.Content.Headers.ContentType!.MediaType, "multipart/related", StringComparison.OrdinalIgnoreCase))
            throw new HttpRequestException("Expected an AS4 multipart message.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(remaining < _timeout ? remaining : _timeout);
        var ct = deadline.Token;
        await using var source = await request.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var requestBytes = await ReadLimitedAsync(source, _maxRequest, ct).ConfigureAwait(false);
        var start = new ProcessStartInfo(_curl)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var arg in new[]
        {
            "--disable", "--silent", "--show-error", "--http1.1", "--tlsv1.3", "--tls-max", "1.3",
            "--curves", "X25519MLKEM768", "--sigalgs", "mldsa65", "--proto", "=https", "--noproxy", "*",
            "--disallow-username-in-url", "--no-sessionid", "--pinnedpubkey", "sha256//" + peer.ServerSpkiSha256,
            "--cacert", peer.TrustedCaPem, "--cert", peer.ClientCertificatePem, "--key", peer.ClientKeyPem,
            "--max-filesize", _maxResponse.ToString(System.Globalization.CultureInfo.InvariantCulture), "--include",
            "--header", "Expect:", "--header", "Content-Type: " + contentType, "--data-binary", "@-", "--url", address.AbsoluteUri
        })
            start.ArgumentList.Add(arg);
        // Keep TLS traffic secrets out of tooling logs, even if the parent enabled a key log.
        start.Environment.Remove("SSLKEYLOGFILE");
        using var process = Process.Start(start) ?? throw new HttpRequestException("Unable to start the hybrid TLS provider.");
        using var stop = ct.Register(() => Kill(process));
        try
        {
            async Task<byte[]> ReadPipe(Stream stream, int max)
            {
                try
                {
                    return await ReadLimitedAsync(stream, max, ct).ConfigureAwait(false);
                }
                catch { Kill(process); throw; }
            }
            async Task SendBody()
            {
                try
                {
                    await process.StandardInput.BaseStream.WriteAsync(requestBytes, ct).ConfigureAwait(false);
                }
                finally { process.StandardInput.Close(); }
            }
            var output = ReadPipe(process.StandardOutput.BaseStream, _maxResponse + 65536);
            var errors = ReadPipe(process.StandardError.BaseStream, 16384);
            await Task.WhenAll(output, errors, SendBody(), process.WaitForExitAsync(ct)).ConfigureAwait(false);
            if (process.ExitCode != 0)
                throw new HttpRequestException($"Hybrid TLS negotiation or HTTP exchange failed (curl {process.ExitCode}).");
            return ParseResponse(await output.ConfigureAwait(false), request);
        }
        finally { Kill(process); }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { }
    }

    private static async Task<byte[]> ReadLimitedAsync(Stream input, int limit, CancellationToken ct)
    {
        using var output = new MemoryStream();
        var buffer = new byte[16384];
        int count;
        while ((count = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) != 0)
        {
            if (count > limit - output.Length)
                throw new InvalidDataException("Hybrid HTTP message exceeds its size limit.");
            output.Write(buffer, 0, count);
        }
        return output.ToArray();
    }

    private HttpResponseMessage ParseResponse(byte[] bytes, HttpRequestMessage request)
    {
        var offset = 0;
        while (offset < bytes.Length)
        {
            var end = bytes.AsSpan(offset).IndexOf("\r\n\r\n"u8);
            if (end < 0 || offset + end + 4 > 65536)
                throw new InvalidDataException("Invalid hybrid HTTP response headers.");
            var lines = Encoding.Latin1.GetString(bytes, offset, end).Split("\r\n", StringSplitOptions.None);
            offset += end + 4;
            var status = lines[0].Split(' ', 3);
            if (status.Length < 2 || status[0] != "HTTP/1.1" || status[1].Length != 3 ||
                !int.TryParse(status[1], out var code) || code is < 100 or > 599 || code == 101)
                throw new InvalidDataException("Invalid hybrid HTTP response status.");
            if (code < 200)
                continue;
            if (bytes.Length - offset > _maxResponse)
                throw new InvalidDataException("Hybrid response exceeds configured limit.");
            var types = lines.Skip(1).Where(l => l.StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (types.Length != 1 || !MediaTypeHeaderValue.TryParse(types[0]["Content-Type:".Length..].Trim(), out var type) ||
                lines.Any(l => l.StartsWith("Content-Encoding:", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Invalid hybrid AS4 response media type or encoding.");
            var response = new HttpResponseMessage((HttpStatusCode)code)
            {
                RequestMessage = request,
                Content = new ByteArrayContent(bytes, offset, bytes.Length - offset)
            };
            response.Content.Headers.ContentType = type;
            return response;
        }
        throw new InvalidDataException("Missing final AS4 response.");
    }
}
