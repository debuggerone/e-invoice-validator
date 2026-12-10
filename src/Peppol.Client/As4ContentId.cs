// Normalizes and validates MIME content identifiers used by AS4.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;

namespace Peppol.Client;

/// <summary>
/// Validates AS4 MIME Content-ID tokens before serialization or attachment lookup.
/// This does not implement MIME parsing or establish Peppol profile conformance.
/// </summary>
public static class As4ContentId
{
    public static string Normalize(string contentId)
    {
        ArgumentNullException.ThrowIfNull(contentId);
        // Only MIME linear whitespace around the field value may be ignored.
        // Do not trim CR/LF: they can smuggle additional MIME headers.
        var value = contentId.Trim(' ', '\t');
        if (value.StartsWith("<", StringComparison.Ordinal) ||
            value.EndsWith(">", StringComparison.Ordinal))
        {
            if (!value.StartsWith("<", StringComparison.Ordinal) ||
                !value.EndsWith(">", StringComparison.Ordinal))
                throw new ArgumentException("Unbalanced Content-ID brackets", nameof(contentId));
            value = value[1..^1];
            // Bracketed values must not hide whitespace inside the brackets.
            if (value.Length > 0 && (value[0] is ' ' or '\t' || value[^1] is ' ' or '\t'))
                throw new ArgumentException("Whitespace inside Content-ID brackets", nameof(contentId));
        }
        if (value.Length is 0 or > 998)
            throw new ArgumentException("Content-ID length is invalid", nameof(contentId));
        foreach (var ch in value)
        {
            if (ch <= 32 || ch >= 127 || ch is '<' or '>' or '"' or '\\')
                throw new ArgumentException("Content-ID contains an unsafe character", nameof(contentId));
        }
        if (!value.Contains('@') || value.StartsWith('@') ||
            value.EndsWith('@') || value.IndexOf('@') != value.LastIndexOf('@'))
            throw new ArgumentException("Content-ID must contain one address separator", nameof(contentId));
        var at = value.IndexOf('@');
        var local = value[..at];
        var domain = value[(at + 1)..];
        if (local.Length > 64 || domain.Length > 253)
            throw new ArgumentException("Content-ID address component exceeds length limit", nameof(contentId));
        // Reject characters that would require quoted local-parts or domain literals.
        // Those forms are deliberately unsupported by this restricted AS4 token policy.
        foreach (var ch in value)
            if (!(char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or '_' or '@' or '+'))
                throw new ArgumentException("Unsupported Content-ID address character", nameof(contentId));
        if (local.StartsWith('-') || local.EndsWith('-') ||
            local.StartsWith('+') || local.EndsWith('+'))
            throw new ArgumentException("Content-ID local part has invalid boundary", nameof(contentId));
        if (domain.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-')))
            throw new ArgumentException("Content-ID domain contains unsupported characters", nameof(contentId));
        if (domain.StartsWith('-') || domain.EndsWith('-') ||
            domain.Split('.').Any(label => label.Length is 0 or > 63 ||
                label.StartsWith('-') || label.EndsWith('-')))
            throw new ArgumentException("Content-ID domain label is invalid", nameof(contentId));
        if (local.StartsWith('.') || local.EndsWith('.') || local.Contains("..", StringComparison.Ordinal) ||
            domain.StartsWith('.') || domain.EndsWith('.') || domain.Contains("..", StringComparison.Ordinal))
            throw new ArgumentException("Content-ID address contains invalid dot placement", nameof(contentId));
        return value;
    }

    internal static bool MatchesWireReference(string value, string contentId)
    {
        if (!value.StartsWith("cid:", StringComparison.OrdinalIgnoreCase))
            return false;
        var encoded = value[4..];
        if (encoded.Contains('?') || encoded.Contains('#') || encoded.Length > 3000)
            return false;
        for (var i = 0; i < encoded.Length; i++)
            if (encoded[i] == '%')
            {
                if (i + 2 >= encoded.Length || !Uri.IsHexDigit(encoded[i + 1]) || !Uri.IsHexDigit(encoded[i + 2]))
                    return false;
                i += 2;
            }
        // Decode the URI form exactly once; the MIME header supplies the unescaped identifier.
        return string.Equals(Uri.UnescapeDataString(encoded), contentId, StringComparison.Ordinal);
    }

    /// <summary>Creates a canonical MIME Content-ID header value.</summary>
    public static string ToHeaderValue(string contentId) => "<" + Normalize(contentId) + ">";

    /// <summary>Creates an RFC 2392 cid: reference for an attachment.</summary>
    public static string ToCidUri(string contentId)
    {
        var id = Normalize(contentId);
        // Encode the address separator and any reserved URI characters.
        return "cid:" + Uri.EscapeDataString(id);
    }

    /// <summary>Resolves a cid: URI to a normalized MIME Content-ID.</summary>
    public static string FromCidUri(string uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.StartsWith("cid:", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Expected cid: URI", nameof(uri));
        var encoded = uri[4..];
        if (encoded.Length == 0 || encoded.Contains('#') || encoded.Contains('?'))
            throw new ArgumentException("Invalid cid: URI", nameof(uri));
        // Require canonical percent encoding: malformed escapes and double encoding
        // must never be accepted as attachment references.
        for (var i = 0; i < encoded.Length; i++)
        {
            if (encoded[i] != '%')
                continue;
            if (i + 2 >= encoded.Length || !Uri.IsHexDigit(encoded[i + 1]) ||
                !Uri.IsHexDigit(encoded[i + 2]))
                throw new ArgumentException("Malformed cid: percent escape", nameof(uri));
            i += 2;
        }
        var decoded = Uri.UnescapeDataString(encoded);
        var normalized = Normalize(decoded);
        if (!string.Equals(ToCidUri(normalized), "cid:" + encoded, StringComparison.Ordinal))
            throw new ArgumentException("Non-canonical cid: URI", nameof(uri));
        return normalized;
    }

    /// <summary>Finds the matching attachment by its cid: URI, rejecting duplicates.</summary>
    public static string ResolveReference(string cidUri, IEnumerable<string> contentIds)
    {
        ArgumentNullException.ThrowIfNull(contentIds);
        var requested = FromCidUri(cidUri);
        var found = false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in contentIds)
        {
            var candidate = Normalize(id);
            if (!seen.Add(candidate))
                throw new CryptographicException("Duplicate AS4 MIME Content-ID");
            if (string.Equals(candidate, requested, StringComparison.Ordinal))
                found = true;
        }
        if (!found)
            throw new CryptographicException("Unresolved AS4 MIME attachment reference");
        return requested;
    }

    public static void EnsureUnique(IEnumerable<string> contentIds)
    {
        ArgumentNullException.ThrowIfNull(contentIds);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in contentIds)
            if (!seen.Add(Normalize(id)))
                throw new CryptographicException("Duplicate AS4 MIME Content-ID");
    }
}
