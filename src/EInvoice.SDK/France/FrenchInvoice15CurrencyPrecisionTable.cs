// Loads a hash-verified currency precision descriptor derived from the supplied AFNOR workbook.

using System.Security.Cryptography;
using System.Text.Json;

namespace EInvoice.SDK.France;

/// <summary>Currency precision from a caller-authenticated private descriptor.</summary>
public sealed class FrenchInvoice15CurrencyPrecisionTable
{
    private readonly IReadOnlyDictionary<string, int> digits;

    private FrenchInvoice15CurrencyPrecisionTable(string descriptorSha256, string sourceArchiveSha256, Dictionary<string, int> digits)
    {
        DescriptorSha256 = descriptorSha256;
        SourceArchiveSha256 = sourceArchiveSha256;
        this.digits = digits;
    }

    public string DescriptorSha256 { get; }
    public string SourceArchiveSha256 { get; }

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
        if (fields.Count != 5 || !fields.TryGetValue("schemaVersion", out var schema) || schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var number) || number != 1 ||
            !fields.TryGetValue("standard", out var standard) || standard.ValueKind != JsonValueKind.String || standard.GetString() != "afnor-xp-z12-012-currency-precision" ||
            !fields.TryGetValue("version", out var version) || version.ValueKind != JsonValueKind.String || version.GetString() != "1.5" ||
            !fields.TryGetValue("sourceArchiveSha256", out var source) || source.ValueKind != JsonValueKind.String ||
            !fields.TryGetValue("minorUnits", out var units) || units.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid currency precision descriptor metadata.");
        var sourceHash = source.GetString();
        if (sourceHash is null || sourceHash.Length != 64 || !sourceHash.All(char.IsAsciiHexDigit))
            throw new InvalidDataException("Invalid currency precision source identity.");
        var values = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var entry in units.EnumerateObject())
        {
            if (values.Count >= 10_000 || entry.Name.Length != 3 || entry.Name.Any(c => c is < 'A' or > 'Z') ||
                entry.Value.ValueKind != JsonValueKind.Number || !entry.Value.TryGetInt32(out var unit) || unit is < 0 or > 6 || !values.TryAdd(entry.Name, unit))
                throw new InvalidDataException("Invalid or duplicate currency precision entry.");
        }
        if (values.Count == 0) throw new InvalidDataException("Empty currency precision table.");
        return new(Convert.ToHexString(digest).ToLowerInvariant(), sourceHash.ToLowerInvariant(), values);
    }
}
