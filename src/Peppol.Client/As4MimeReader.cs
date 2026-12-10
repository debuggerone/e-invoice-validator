// Parses AS4 MIME packages into SOAP and attachment parts.

using System.Net.Http.Headers;
using System.Text;

namespace Peppol.Client;

public sealed record As4MimeParts(byte[] Soap, string SoapContentId, byte[] Attachment, string AttachmentContentId);

public static class As4MimeReader
{
    private sealed record Part(Dictionary<string, string> Headers, byte[] Bytes)
    {
        public string? Id => Headers.TryGetValue("Content-ID", out var value) ? As4ContentId.Normalize(value) : null;
        public bool HasType(string required) =>
            Headers.TryGetValue("Content-Type", out var value) && MediaTypeHeaderValue.TryParse(value, out var type) &&
            string.Equals(type.MediaType, required, StringComparison.OrdinalIgnoreCase);
    }

    public static As4MimeParts Parse(ReadOnlyMemory<byte> package, string contentType, int maxBytes = 32 * 1024 * 1024)
    {
        return ParseUserMessage(package, contentType, maxBytes, peppol: false);
    }

    internal static As4MimeParts ParseUserMessage(ReadOnlyMemory<byte> package, string contentType, int maxBytes, bool peppol)
    {
        var (soap, attachment) = Read(package, contentType, maxBytes, requireAttachment: true, peppol: peppol);
        // The MIME start parameter and the SOAP part's Content-ID are optional.
        // Read() selects the first part when start is absent and requires an
        // exact match when it is present. The signed attachment still needs an ID.
        if (attachment?.Id is null || soap.Id is not null && soap.Id == attachment.Id || !attachment.HasType("application/octet-stream"))
            throw new InvalidDataException("A user message requires a distinct encrypted attachment Content-ID.");
        return new As4MimeParts(soap.Bytes, soap.Id ?? "", attachment.Bytes, attachment.Id);
    }

    /// <summary>A synchronous signed signal carries a SOAP envelope and no business attachment.</summary>
    internal static byte[] ReadSignal(ReadOnlyMemory<byte> package, string contentType, int maxBytes) =>
        Read(package, contentType, maxBytes, requireAttachment: false).Soap.Bytes;

    private static (Part Soap, Part? Attachment) Read(ReadOnlyMemory<byte> package, string contentType, int maxBytes, bool requireAttachment, bool peppol = false)
    {
        if (maxBytes <= 0 || package.IsEmpty || package.Length > maxBytes)
            throw new InvalidDataException("Invalid AS4 MIME package size.");
        if (!MediaTypeHeaderValue.TryParse(contentType, out var type) || !string.Equals(type.MediaType, "multipart/related", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Expected multipart/related.");
        string? Parameter(string name)
        {
            var fields = type.Parameters.Where(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (fields.Length > 1)
                throw new InvalidDataException("Ambiguous MIME parameter: " + name);
            return fields.SingleOrDefault()?.Value?.Trim('"');
        }
        var boundary = Parameter("boundary") ?? throw new InvalidDataException("Missing MIME boundary.");
        if (boundary.Length is < 1 or > 70 || boundary.EndsWith(' ') ||
            boundary.Any(c => !char.IsAsciiLetterOrDigit(c) && "'()+_,-./:=? ".IndexOf(c) < 0))
            throw new InvalidDataException("Invalid MIME boundary.");
        if (Parameter("type") is string rootType && !string.Equals(rootType, "application/soap+xml", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Invalid multipart root type.");
        var startId = Parameter("start") is string start ? As4ContentId.Normalize(start) : null;
        var marker = Encoding.ASCII.GetBytes("--" + boundary);
        var bytes = package.Span;
        var opening = NextBoundary(bytes, marker, 0, out var position, out var closed);
        if (opening < 0 || closed)
            throw new InvalidDataException("Missing opening MIME boundary.");
        var count = requireAttachment ? 2 : 1;
        var parts = new List<Part>(count);
        while (!closed)
        {
            if (parts.Count == count)
                throw new InvalidDataException("Unexpected additional MIME part.");
            var headerEnd = bytes[position..].IndexOf("\r\n\r\n"u8);
            if (headerEnd < 0 || headerEnd > 16384)
                throw new InvalidDataException("Invalid MIME part headers.");
            var headers = Headers(bytes.Slice(position, headerEnd));
            var bodyStart = position + headerEnd + 4;
            var next = NextBoundary(bytes, marker, bodyStart, out position, out closed);
            if (next < bodyStart + 2)
                throw new InvalidDataException("Missing closing MIME boundary.");
            var body = bytes.Slice(bodyStart, next - bodyStart - 2);
            if (body.IsEmpty)
                throw new InvalidDataException("Empty AS4 MIME part.");
            parts.Add(new Part(headers, Decode(headers, body)));
        }
        if (parts.Count != count)
            throw new InvalidDataException("Unexpected MIME part count.");
        var roots = startId is null ? new[] { parts[0] } : parts.Where(p => p.Id == startId).ToArray();
        if (roots.Length != 1 || !roots[0].HasType("application/soap+xml"))
            throw new InvalidDataException("Missing or ambiguous SOAP root part.");
        if (peppol)
        {
            if (!ReferenceEquals(roots[0], parts[0]))
                throw new InvalidDataException("The Peppol SBDH attachment must follow the SOAP header part.");
            if (parts[1].Headers.TryGetValue("Content-Disposition", out var value))
            {
                if (!ContentDispositionHeaderValue.TryParse(value, out var disposition) ||
                    new[] { disposition.FileName, disposition.FileNameStar }.Any(n => n is not null && n.Trim('"') != "payload.xml"))
                    throw new InvalidDataException("Unsupported Peppol payload filename.");
            }
        }
        return (roots[0], parts.SingleOrDefault(p => !ReferenceEquals(p, roots[0])));
    }

    private static int NextBoundary(ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> marker, int from, out int after, out bool closed)
    {
        after = 0;
        closed = false;
        while (from < bytes.Length)
        {
            var offset = bytes[from..].IndexOf(marker);
            if (offset < 0)
                break;
            var index = from + offset;
            from = index + marker.Length;
            if (index != 0 && (index < 2 || !bytes.Slice(index - 2, 2).SequenceEqual("\r\n"u8)))
                continue;
            var end = from;
            var final = bytes[end..].StartsWith("--"u8);
            if (final)
                end += 2;
            while (end < bytes.Length && bytes[end] is 32 or 9)
                end++;
            if (bytes[end..].StartsWith("\r\n"u8))
                after = end + 2;
            else if (final && end == bytes.Length)
                after = end;
            else
                continue;
            closed = final;
            return index;
        }
        return -1;
    }

    private static Dictionary<string, string> Headers(ReadOnlySpan<byte> bytes)
    {
        foreach (var b in bytes)
            if (b > 126 || b < 32 && b is not (9 or 10 or 13))
                throw new InvalidDataException("Invalid MIME header encoding.");
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? previous = null;
        foreach (var line in Encoding.ASCII.GetString(bytes).Split("\r\n", StringSplitOptions.None))
        {
            if (line.Length == 0 || line.Contains('\r') || line.Contains('\n'))
                throw new InvalidDataException("Invalid MIME header line.");
            if (line[0] is ' ' or '\t')
            {
                if (previous is null)
                    throw new InvalidDataException("Unexpected MIME header continuation.");
                result[previous] += " " + line.Trim();
                continue;
            }
            var colon = line.IndexOf(':');
            if (colon < 1)
                throw new InvalidDataException("Missing MIME header name.");
            previous = line[..colon];
            if (previous.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-') || !result.TryAdd(previous, line[(colon + 1)..].Trim()))
                throw new InvalidDataException("Invalid or duplicate MIME header.");
        }
        return result;
    }

    private static byte[] Decode(Dictionary<string, string> headers, ReadOnlySpan<byte> body)
    {
        if (!headers.TryGetValue("Content-Transfer-Encoding", out var encoding))
            return body.ToArray();
        switch (encoding.ToLowerInvariant())
        {
            case "base64":
                try
                {
                    return Convert.FromBase64String(Encoding.ASCII.GetString(body));
                }
                catch (FormatException e) { throw new InvalidDataException("Invalid base64 MIME content.", e); }
            case "7bit":
                foreach (var b in body)
                    if (b > 127)
                        throw new InvalidDataException("Non-ASCII 7bit MIME content.");
                return body.ToArray();
            case "8bit":
            case "binary":
                return body.ToArray();
            default:
                throw new InvalidDataException("Unsupported MIME transfer encoding.");
        }
    }
}
