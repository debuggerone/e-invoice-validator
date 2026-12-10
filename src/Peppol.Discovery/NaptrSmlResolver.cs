// Resolves Peppol SML records through DNS NAPTR lookup.

namespace Peppol.Discovery;

/// <summary>DNS NAPTR answer as returned by the configured DNS client.</summary>
public sealed record NaptrRecord(ushort Order, ushort Preference, string Flags, string Service, string Regexp, string Replacement, uint TtlSeconds = 0);

/// <summary>DNS lookup boundary. DNSSEC and resolver transport policy belong to the implementation.</summary>
public interface INaptrLookup
{
    Task<IReadOnlyList<NaptrRecord>> QueryAsync(string dnsName, CancellationToken cancellationToken);
}

/// <summary>Resolves the constant HTTPS URI in a Peppol Meta:SMP U-NAPTR response.</summary>
public sealed class NaptrSmlResolver : ISmlResolver
{
    private readonly INaptrLookup _lookup;
    private readonly bool _allowPrivateExpressions;

    public NaptrSmlResolver(INaptrLookup lookup) : this(lookup, false) { }

    public NaptrSmlResolver(INaptrLookup lookup, bool allowPrivateExpressions)
    {
        _lookup = lookup ?? throw new ArgumentNullException(nameof(lookup));
        _allowPrivateExpressions = allowPrivateExpressions;
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (Uri Uri, long Expires)> _cache =
        new(StringComparer.OrdinalIgnoreCase);

    public async Task<Uri> ResolveSmpAsync(string participantDnsName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(participantDnsName);
        if (participantDnsName.Length > 253 || participantDnsName.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '.'))
            throw new ArgumentException("Invalid SML DNS name.", nameof(participantDnsName));
        cancellationToken.ThrowIfCancellationRequested();
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_cache.TryGetValue(participantDnsName, out var cached))
        {
            if (now < cached.Expires)
                return cached.Uri;
            _cache.TryRemove(participantDnsName, out _);
        }
        var records = await _lookup.QueryAsync(participantDnsName, cancellationToken).ConfigureAwait(false);
        if (records is null)
            throw new InvalidDataException("DNS returned no NAPTR result.");
        var eligible = records.Where(r => r is not null &&
            string.Equals(r.Flags, "U", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(r.Service, "Meta:SMP", StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => r.Order).ThenBy(r => r.Preference).ToArray();
        if (eligible.Length == 0)
            throw new InvalidDataException("No Meta:SMP U-NAPTR record found.");
        var selected = eligible[0];
        if (eligible.Length > 1 && eligible[1].Order == selected.Order && eligible[1].Preference == selected.Preference)
            throw new InvalidDataException("Ambiguous equally preferred SMP NAPTR records.");
        if (selected.Replacement != ".")
            throw new InvalidDataException("Unsupported SMP NAPTR replacement name.");
        // RFC 4848 section 2.2 specifies a literal URI, with no captures or regex evaluation.
        string text;
        if (selected.Regexp is { Length: >= 6 and <= 255 } expression &&
            expression.StartsWith("!.*!", StringComparison.Ordinal) && expression.EndsWith('!'))
            text = expression[4..^1];
        else if (_allowPrivateExpressions)
            text = Substitute(selected.Regexp, participantDnsName);
        else
            throw new InvalidDataException("Expected an RFC 4848 constant SMP URI.");

        if (text.Any(char.IsWhiteSpace) || text.Any(char.IsControl) || text.IndexOfAny(['?', '#', '\\']) >= 0 ||
            !Uri.IsWellFormedUriString(text, UriKind.Absolute) || !Uri.TryCreate(text, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || uri.Port != 443 || string.IsNullOrEmpty(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            throw new InvalidDataException("Invalid SMP URL in NAPTR record.");
        // A DNS answer is never cached longer than its lowest eligible record TTL.
        // Zero TTL disables caching. Monotonic time avoids wall-clock rollback.
        var ttl = Math.Min(eligible.Min(x => x.TtlSeconds), 300u);
        if (ttl > 0)
        {
            if (_cache.Count >= 4096)
                _cache.Clear();
            var expires = System.Diagnostics.Stopwatch.GetTimestamp() + (long)ttl * System.Diagnostics.Stopwatch.Frequency;
            _cache[participantDnsName] = (uri, expires);
        }
        return uri;
    }

    private static string Substitute(string expression, string name)
    {
        if (string.IsNullOrEmpty(expression) || expression.Length > 1024 || !char.IsAscii(expression[0]) || char.IsAsciiLetterOrDigit(expression[0]))
            throw new InvalidDataException("Invalid SMP NAPTR substitution.");
        var delimiter = expression[0];
        var fields = new List<string>();
        var buffer = new System.Text.StringBuilder();
        for (var i = 1; i < expression.Length; i++)
        {
            var c = expression[i];
            if (c == '\\' && i + 1 < expression.Length && expression[i + 1] == delimiter)
            {
                buffer.Append(delimiter);
                i++;
                continue;
            }
            if (c == delimiter)
            {
                fields.Add(buffer.ToString());
                buffer.Clear();
            }
            else
                buffer.Append(c);
        }
        fields.Add(buffer.ToString());
        if (fields.Count != 3 || fields[0].Length is < 2 or > 512 || fields[0][0] != '^' || fields[0][^1] != '$' ||
            fields[2] is not ("" or "i" or "I"))
            throw new InvalidDataException("Unsupported SMP NAPTR substitution.");
        var replacement = new System.Text.StringBuilder();
        for (var i = 0; i < fields[1].Length; i++)
        {
            var c = fields[1][i];
            if (c == '$')
                throw new InvalidDataException("Unsupported SMP NAPTR replacement syntax.");
            if (c == '\\')
            {
                if (++i >= fields[1].Length || fields[1][i] is < '1' or > '9')
                    throw new InvalidDataException("Unsupported SMP NAPTR backreference.");
                replacement.Append('$').Append(fields[1][i]);
            }
            else
                replacement.Append(c);
        }
        try
        {
            var options = System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.NonBacktracking;
            if (fields[2].Length != 0)
                options |= System.Text.RegularExpressions.RegexOptions.IgnoreCase;
            var regex = new System.Text.RegularExpressions.Regex(fields[0], options, TimeSpan.FromMilliseconds(100));
            if (!regex.IsMatch(name))
                throw new InvalidDataException("SMP NAPTR substitution did not match the query name.");
            var result = regex.Replace(name, replacement.ToString(), 1);
            if (result.Length > 4096)
                throw new InvalidDataException("SMP NAPTR result too long.");
            return result;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            throw new InvalidDataException("Unsupported SMP NAPTR substitution.", ex);
        }
    }
}
