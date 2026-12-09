using System.Net.Http.Headers;
using System.Text;

namespace Peppol.Client;

/// <summary>Strict bounded subset of AS4 MIME used by the single-attachment receiver.</summary>
public sealed record As4MimeParts(byte[] Soap, string SoapContentId, byte[] Attachment, string AttachmentContentId);

public static class As4MimeReader
{
    public static As4MimeParts Parse(ReadOnlyMemory<byte> package, string contentType, int maxBytes = 32 * 1024 * 1024)
    {
        if (maxBytes <= 0 || package.IsEmpty || package.Length > maxBytes) throw new InvalidDataException("Invalid AS4 MIME package size.");
        if (!MediaTypeHeaderValue.TryParse(contentType, out var type) ||
            !string.Equals(type.MediaType, "multipart/related", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Expected multipart/related.");
        var boundaries = type.Parameters.Where(x => string.Equals(x.Name, "boundary", StringComparison.OrdinalIgnoreCase)).ToArray();
        var starts = type.Parameters.Where(x => string.Equals(x.Name, "start", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (boundaries.Length != 1 || starts.Length != 1) throw new InvalidDataException("MIME boundary and start are required.");
        var boundary = Unquote(boundaries[0].Value);
        if (boundary.Length is < 1 or > 70 || boundary.Any(c => !char.IsAsciiLetterOrDigit(c) && "'()+_,-./:=?".IndexOf(c) < 0))
            throw new InvalidDataException("Unsupported MIME boundary.");
        var startId = As4ContentId.Normalize(Unquote(starts[0].Value));
        var bytes = package.Span;
        var opening = Encoding.ASCII.GetBytes("--" + boundary + "\r\n");
        var delimiter = Encoding.ASCII.GetBytes("\r\n--" + boundary);
        if (!bytes.StartsWith(opening)) throw new InvalidDataException("Invalid MIME opening boundary.");
        var position = opening.Length;
        var parts = new List<(Dictionary<string, string> Headers, byte[] Body)>();
        for (var index = 0; index < 2; index++)
        {
            var headerEnd = bytes[position..].IndexOf("\r\n\r\n"u8);
            if (headerEnd < 0 || headerEnd > 16384) throw new InvalidDataException("Invalid MIME part headers.");
            var headers = ParseHeaders(bytes.Slice(position, headerEnd));
            position += headerEnd + 4;
            var end = bytes[position..].IndexOf(delimiter);
            if (end < 0) throw new InvalidDataException("Missing MIME part boundary.");
            var body = bytes.Slice(position, end).ToArray();
            if (body.Length == 0) throw new InvalidDataException("Empty MIME part.");
            parts.Add((headers, body));
            position += end + delimiter.Length;
            if (index == 0)
            {
                if (!bytes[position..].StartsWith("\r\n"u8)) throw new InvalidDataException("Expected a second MIME part.");
                position += 2;
            }
            else
            {
                if (!bytes[position..].SequenceEqual("--\r\n"u8) && !bytes[position..].SequenceEqual("--"u8))
                    throw new InvalidDataException("Unexpected MIME parts or epilogue.");
            }
        }
        var rootId = ContentId(parts[0].Headers);
        var payloadId = ContentId(parts[1].Headers);
        if (!string.Equals(rootId, startId, StringComparison.Ordinal) || rootId == payloadId)
            throw new InvalidDataException("MIME start or part IDs are invalid.");
        if (!parts[0].Headers.TryGetValue("Content-Type", out var rootType) ||
            !MediaTypeHeaderValue.TryParse(rootType, out var rootMedia) ||
            !string.Equals(rootMedia.MediaType, "application/soap+xml", StringComparison.OrdinalIgnoreCase) ||
            !parts[1].Headers.TryGetValue("Content-Type", out var payloadType) ||
            !MediaTypeHeaderValue.TryParse(payloadType, out var payloadMedia) ||
            !string.Equals(payloadMedia.MediaType, "application/octet-stream", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Invalid MIME part content type.");
        foreach (var part in parts)
            if (part.Headers.TryGetValue("Content-Transfer-Encoding", out var encoding) &&
                !string.Equals(encoding, "binary", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Unsupported MIME transfer encoding.");
        return new As4MimeParts(parts[0].Body, rootId, parts[1].Body, payloadId);
    }

    private static Dictionary<string, string> ParseHeaders(ReadOnlySpan<byte> bytes)
    {
        foreach (var value in bytes) if (value > 127 || value == 0) throw new InvalidDataException("Invalid MIME header encoding.");
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in Encoding.ASCII.GetString(bytes).Split("\r\n", StringSplitOptions.None))
        {
            var colon = line.IndexOf(':');
            if (colon < 1 || line[0] is ' ' or '\t') throw new InvalidDataException("Invalid or folded MIME header.");
            var name = line[..colon];
            if (name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')) throw new InvalidDataException("Invalid MIME header name.");
            var value = line[(colon + 1)..].Trim();
            if (value.Any(char.IsControl) || !result.TryAdd(name, value)) throw new InvalidDataException("Duplicate or invalid MIME header.");
        }
        return result;
    }

    private static string ContentId(Dictionary<string, string> headers) =>
        headers.TryGetValue("Content-ID", out var value) ? As4ContentId.Normalize(value) : throw new InvalidDataException("Missing MIME Content-ID.");
    private static string Unquote(string? value)
    {
        if (string.IsNullOrEmpty(value)) throw new InvalidDataException("Missing MIME parameter.");
        if (value[0] == '"' && value[^1] == '"' && value.Length >= 2) return value[1..^1];
        return value;
    }
}
