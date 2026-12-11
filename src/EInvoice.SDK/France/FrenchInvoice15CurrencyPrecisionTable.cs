// Loads a hash-verified currency precision descriptor derived from the supplied AFNOR workbook.

using System.Security.Cryptography;
using System.Globalization;
using System.Text.Json;

namespace EInvoice.SDK.France;

/// <summary>Currency precision from a caller-authenticated private descriptor.</summary>
public sealed class FrenchInvoice15CurrencyPrecisionTable
{
    private readonly IReadOnlyDictionary<string, int> digits;

    private FrenchInvoice15CurrencyPrecisionTable(string descriptorSha256, string sourceArchiveSha256, Dictionary<string, int> digits,
        DateOnly? validFrom, DateOnly? validUntilExclusive)
    {
        DescriptorSha256 = descriptorSha256;
        SourceArchiveSha256 = sourceArchiveSha256;
        this.digits = digits;
        ValidFrom = validFrom;
        ValidUntilExclusive = validUntilExclusive;
    }

    public string DescriptorSha256 { get; }
    public string SourceArchiveSha256 { get; }
    /// <summary>Caller-verified inclusive applicability date, or null for legacy descriptors.</summary>
    public DateOnly? ValidFrom { get; }
    /// <summary>Caller-verified exclusive applicability date, or null for legacy descriptors.</summary>
    public DateOnly? ValidUntilExclusive { get; }

    /// <summary>Whether a supplied validation date falls within the descriptor's asserted interval.</summary>
    public bool AppliesOn(DateOnly? validationDate) => validationDate is not null && ValidFrom is not null && ValidUntilExclusive is not null &&
        validationDate.Value >= ValidFrom.Value && validationDate.Value < ValidUntilExclusive.Value;

    public bool TryGetMinorUnitDigits(string currency, out int value)
    {
        ArgumentNullException.ThrowIfNull(currency);
        return digits.TryGetValue(currency, out value);
    }

    /// <summary>Authenticates descriptor bytes against an independently protected SHA-256 digest.</summary>
    public static FrenchInvoice15CurrencyPrecisionTable Load(byte[] descriptorBytes, string trustedSha256)
    {
        ArgumentNullException.ThrowIfNull(descriptorBytes);
        if (descriptorBytes.Length is 0 or > 1_000_000 || trustedSha256 is null || trustedSha256.Length != 64 || !trustedSha256.All(char.IsAsciiHexDigit))
            throw new InvalidDataException("Invalid currency precision descriptor or identity.");
        var snapshot = (byte[])descriptorBytes.Clone();
        var digest = SHA256.HashData(snapshot);
        if (!CryptographicOperations.FixedTimeEquals(digest, Convert.FromHexString(trustedSha256)))
            throw new InvalidDataException("Currency precision descriptor identity mismatch.");
        using var document = JsonDocument.Parse(snapshot, new JsonDocumentOptions { MaxDepth = 4 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid currency precision descriptor.");
        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var field in document.RootElement.EnumerateObject())
            if (!fields.TryAdd(field.Name, field.Value)) throw new InvalidDataException("Duplicate currency precision descriptor property.");
        if (!fields.TryGetValue("schemaVersion", out var schema) || schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var number) ||
            (number != 1 && number != 2) || fields.Count != (number == 1 ? 5 : 7) ||
            !fields.TryGetValue("standard", out var standard) || standard.ValueKind != JsonValueKind.String || standard.GetString() != "afnor-xp-z12-012-currency-precision" ||
            !fields.TryGetValue("version", out var version) || version.ValueKind != JsonValueKind.String || version.GetString() != "1.5" ||
            !fields.TryGetValue("sourceArchiveSha256", out var source) || source.ValueKind != JsonValueKind.String ||
            !fields.TryGetValue("minorUnits", out var units) || units.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid currency precision descriptor metadata.");
        var sourceHash = source.GetString();
        if (sourceHash is null || sourceHash.Length != 64 || !sourceHash.All(char.IsAsciiHexDigit))
            throw new InvalidDataException("Invalid currency precision source identity.");
        DateOnly? validFrom = null, validUntil = null;
        if (number == 2)
        {
            if (!fields.TryGetValue("validFrom", out var from) || from.ValueKind != JsonValueKind.String ||
                !fields.TryGetValue("validUntilExclusive", out var until) || until.ValueKind != JsonValueKind.String ||
                !DateOnly.TryParseExact(from.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedFrom) ||
                !DateOnly.TryParseExact(until.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedUntil) || parsedFrom >= parsedUntil)
                throw new InvalidDataException("Invalid currency precision applicability interval.");
            validFrom = parsedFrom;
            validUntil = parsedUntil;
        }
        var values = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var entry in units.EnumerateObject())
        {
            if (values.Count >= 10_000 || entry.Name.Length != 3 || entry.Name.Any(c => c is < 'A' or > 'Z') ||
                entry.Value.ValueKind != JsonValueKind.Number || !entry.Value.TryGetInt32(out var unit) || unit is < 0 or > 6 || !values.TryAdd(entry.Name, unit))
                throw new InvalidDataException("Invalid or duplicate currency precision entry.");
        }
        if (values.Count == 0) throw new InvalidDataException("Empty currency precision table.");
        return new(Convert.ToHexString(digest).ToLowerInvariant(), sourceHash.ToLowerInvariant(), values, validFrom, validUntil);
    }
}
