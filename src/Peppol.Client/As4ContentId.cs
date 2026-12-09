using System;
using System.Collections.Generic;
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
        // Reject characters that would require quoted local-parts or domain literals.
        // Those forms are deliberately unsupported by this restricted AS4 token policy.
        foreach (var ch in value)
            if (!(char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or '_' or '@' or '+'))
                throw new ArgumentException("Unsupported Content-ID address character", nameof(contentId));
        if (local.StartsWith('.') || local.EndsWith('.') || local.Contains("..", StringComparison.Ordinal) ||
            domain.StartsWith('.') || domain.EndsWith('.') || domain.Contains("..", StringComparison.Ordinal))
            throw new ArgumentException("Content-ID address contains invalid dot placement", nameof(contentId));
        return value;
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
