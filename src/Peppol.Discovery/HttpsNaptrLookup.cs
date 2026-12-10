// Performs DNS-over-HTTPS NAPTR lookups using a configured resolver.

using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

namespace Peppol.Discovery;

/// <summary>
/// DNS-over-HTTPS NAPTR lookup using an explicitly configured, trusted recursive
/// resolver. If requireAuthenticatedData is true the resolver must validate
/// DNSSEC and set AD. This trusts the HTTPS resolver's assertion; it is not a
/// local DNSSEC validation implementation. CNAME chains are bounded and each
/// additional DNS-over-HTTPS response must satisfy the configured trust policy.
/// </summary>
public sealed class HttpsNaptrLookup : INaptrLookup, IDisposable
{
    private readonly Uri _server;
    private readonly bool _requireAuthenticatedData;
    private readonly HttpClient _client;
    private readonly TimeSpan _timeout;

    public HttpsNaptrLookup(Uri server, bool requireAuthenticatedData = true, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(server);
        if (!server.IsAbsoluteUri || server.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(server.Host) ||
            !string.IsNullOrEmpty(server.UserInfo) || !string.IsNullOrEmpty(server.Fragment))
            throw new ArgumentException("DNS-over-HTTPS resolver must use HTTPS without credentials or fragment.", nameof(server));
        var limit = timeout ?? TimeSpan.FromSeconds(10);
        if (limit <= TimeSpan.Zero || limit > TimeSpan.FromMinutes(2))
            throw new ArgumentOutOfRangeException(nameof(timeout));
        _server = server;
        _requireAuthenticatedData = requireAuthenticatedData;
        _timeout = limit;
        _client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = limit };
    }

    public async Task<IReadOnlyList<NaptrRecord>> QueryAsync(string dnsName, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_timeout);
        cancellationToken = deadline.Token;
        var name = NormalizeName(dnsName);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ttl = uint.MaxValue;
        for (var hop = 0; hop < 16; hop++)
        {
            if (!seen.Add(name))
                throw new InvalidDataException("DNS CNAME loop.");
            var answer = await QueryOneAsync(name, cancellationToken).ConfigureAwait(false);
            ttl = Math.Min(ttl, answer.AliasTtl);
            if (answer.NextName is null)
                return Array.AsReadOnly(answer.Records.Select(x => x with { TtlSeconds = Math.Min(x.TtlSeconds, ttl) }).ToArray());
            name = NormalizeName(answer.NextName);
        }
        throw new InvalidDataException("DNS CNAME chain exceeds the supported depth.");
    }

    private async Task<DnsAnswer> QueryOneAsync(string name, CancellationToken cancellationToken)
    {
        var id = (ushort)RandomNumberGenerator.GetInt32(65536);
        using var wire = new MemoryStream();
        Write16(wire, id);
        Write16(wire, 0x0120); // recursion desired and authenticated data requested
        Write16(wire, 1);
        Write16(wire, 0);
        Write16(wire, 0);
        Write16(wire, 0);
        foreach (var label in name.Split('.'))
        {
            var bytes = Encoding.ASCII.GetBytes(label);
            wire.WriteByte((byte)bytes.Length);
            wire.Write(bytes);
        }
        wire.WriteByte(0);
        Write16(wire, 35);
        Write16(wire, 1);
        using var request = new HttpRequestMessage(HttpMethod.Post, _server);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/dns-message"));
        request.Content = new ByteArrayContent(wire.ToArray());
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/dns-message");
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK ||
            !string.Equals(response.Content.Headers.ContentType?.MediaType, "application/dns-message", StringComparison.OrdinalIgnoreCase))
            throw new HttpRequestException("DNS-over-HTTPS lookup failed.", null, response.StatusCode);
        if (response.Content.Headers.ContentLength is long length && (length < 0 || length > 65535))
            throw new InvalidDataException("DNS response too large.");
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var result = new MemoryStream();
        var buffer = new byte[4096];
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) != 0)
        {
            if (result.Length + read > 65535)
                throw new InvalidDataException("DNS response too large.");
            result.Write(buffer, 0, read);
        }
        return Parse(result.ToArray(), id, name, _requireAuthenticatedData);
    }

    private sealed record DnsAnswer(IReadOnlyList<NaptrRecord> Records, string? NextName, uint AliasTtl);

    private static DnsAnswer Parse(byte[] data, ushort id, string name, bool requireAd)
    {
        var offset = 0;
        if (Read16(data, ref offset) != id)
            throw new InvalidDataException("DNS transaction mismatch.");
        var flags = Read16(data, ref offset);
        var questions = Read16(data, ref offset);
        var answers = Read16(data, ref offset);
        _ = Read16(data, ref offset);
        _ = Read16(data, ref offset);
        if ((flags & 0x8000) == 0 || (flags & 0x7800) != 0 || questions != 1)
            throw new DnsNaptrLookupException(DnsNaptrFailure.UnexpectedResponse);
        if ((flags & 0x0200) != 0)
            throw new DnsNaptrLookupException(DnsNaptrFailure.Truncated);
        if (!string.Equals(ReadName(data, ref offset), name, StringComparison.OrdinalIgnoreCase) ||
            Read16(data, ref offset) != 35 || Read16(data, ref offset) != 1)
            throw new InvalidDataException("DNS question mismatch.");
        var error = flags & 0x000f;
        if (requireAd && (flags & 0x0020) == 0 && (error is 0 or 3))
            throw new DnsNaptrLookupException(DnsNaptrFailure.Unauthenticated);
        if (error != 0)
            throw new DnsNaptrLookupException(error switch
            {
                2 => DnsNaptrFailure.ServerFailure,
                3 => DnsNaptrFailure.NameNotFound,
                5 => DnsNaptrFailure.Refused,
                _ => DnsNaptrFailure.UnexpectedResponse
            });
        var records = new List<(string Owner, NaptrRecord Record)>();
        var aliases = new Dictionary<string, (string Target, uint Ttl)>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < answers; i++)
        {
            var owner = ReadName(data, ref offset);
            var type = Read16(data, ref offset);
            var cls = Read16(data, ref offset);
            var ttl = ((uint)Read16(data, ref offset) << 16) | Read16(data, ref offset);
            var length = Read16(data, ref offset);
            if (offset > data.Length - length)
                throw new InvalidDataException("Truncated DNS record.");
            var end = offset + length;
            if (type == 5 && cls == 1)
            {
                var target = ReadName(data, ref offset);
                if (offset != end || string.IsNullOrWhiteSpace(target) || !aliases.TryAdd(owner, (target, ttl)))
                    throw new InvalidDataException("Invalid or ambiguous DNS CNAME.");
            }
            else if (type == 35 && cls == 1)
            {
                var order = Read16(data, ref offset);
                var preference = Read16(data, ref offset);
                var rrFlags = ReadCharacterString(data, ref offset, end);
                var service = ReadCharacterString(data, ref offset, end);
                var regexp = ReadCharacterString(data, ref offset, end);
                var replacement = ReadName(data, ref offset);
                if (offset != end)
                    throw new InvalidDataException("Invalid NAPTR record length.");
                records.Add((owner, new NaptrRecord(order, preference, rrFlags, service, regexp, replacement.Length == 0 ? "." : replacement, ttl)));
            }
            offset = end;
        }
        var current = name;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var aliasTtl = uint.MaxValue;
        for (var hop = 0; hop < 16; hop++)
        {
            if (!seen.Add(current))
                throw new InvalidDataException("DNS CNAME loop.");
            var matches = records.Where(x => string.Equals(x.Owner, current, StringComparison.OrdinalIgnoreCase)).Select(x => x.Record).ToArray();
            if (matches.Length != 0)
            {
                if (aliases.ContainsKey(current))
                    throw new InvalidDataException("DNS CNAME and NAPTR coexist at one name.");
                return new DnsAnswer(Array.AsReadOnly(matches), null, aliasTtl);
            }
            if (!aliases.TryGetValue(current, out var alias))
                return new DnsAnswer(Array.Empty<NaptrRecord>(), seen.Count > 1 ? current : null, aliasTtl);
            aliasTtl = Math.Min(aliasTtl, alias.Ttl);
            current = alias.Target;
        }
        throw new InvalidDataException("DNS CNAME chain exceeds the supported depth.");
    }

    private static string NormalizeName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var value = name.TrimEnd('.');
        if (value.Length is 0 or > 253)
            throw new ArgumentException("Invalid DNS name.", nameof(name));
        foreach (var label in value.Split('.'))
            if (label.Length is 0 or > 63 || label[0] == '-' || label[^1] == '-' ||
                label.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
                throw new ArgumentException("Invalid DNS name.", nameof(name));
        return value;
    }

    private static string ReadName(byte[] data, ref int offset)
    {
        var labels = new List<string>();
        var position = offset;
        var jumped = false;
        var hops = 0;
        while (true)
        {
            if (position >= data.Length || ++hops > 128)
                throw new InvalidDataException("Invalid compressed DNS name.");
            var length = data[position++];
            if ((length & 0xc0) == 0xc0)
            {
                if (position >= data.Length)
                    throw new InvalidDataException("Truncated DNS pointer.");
                var pointer = ((length & 0x3f) << 8) | data[position++];
                if (pointer >= data.Length)
                    throw new InvalidDataException("Invalid DNS pointer.");
                if (!jumped)
                    offset = position;
                jumped = true;
                position = pointer;
                continue;
            }
            if ((length & 0xc0) != 0 || length > 63 || position > data.Length - length)
                throw new InvalidDataException("Invalid DNS label.");
            if (length == 0)
            {
                if (!jumped)
                    offset = position;
                break;
            }
            for (var j = 0; j < length; j++)
                if (data[position + j] > 127)
                    throw new InvalidDataException("Invalid DNS label encoding.");
            labels.Add(Encoding.ASCII.GetString(data, position, length));
            position += length;
        }
        var name = string.Join('.', labels);
        if (name.Length > 253)
            throw new InvalidDataException("DNS name too long.");
        return name;
    }

    private static string ReadCharacterString(byte[] data, ref int offset, int end)
    {
        if (offset >= end)
            throw new InvalidDataException("Truncated NAPTR field.");
        var length = data[offset++];
        if (offset > end - length)
            throw new InvalidDataException("Truncated NAPTR field.");
        for (var i = 0; i < length; i++)
            if (data[offset + i] > 127)
                throw new InvalidDataException("Invalid NAPTR field encoding.");
        var value = Encoding.ASCII.GetString(data, offset, length);
        offset += length;
        return value;
    }

    private static ushort Read16(byte[] data, ref int offset)
    {
        if (offset > data.Length - 2)
            throw new InvalidDataException("Truncated DNS response.");
        var value = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset, 2));
        offset += 2;
        return value;
    }
    private static void Write16(Stream output, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        output.Write(bytes);
    }
    public void Dispose() => _client.Dispose();
}
