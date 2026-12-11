using System.Security.Cryptography;
using System.Text.Json;

namespace EInvoice.SDK.Edifact;

/// <summary>An operator-provisioned code list identified by directory, data element, qualifiers and a trusted SHA-256 hash.</summary>
public sealed class EdifactExternalCodeList
{
    private const int MaxBytes = 2_000_000;
    private readonly HashSet<string> values;
    public EdifactDirectory Directory { get; }
    public string ElementId { get; }
    public string? CodeList { get; }
    public string? Agency { get; }
    public string Sha256 { get; }

    private EdifactExternalCodeList(EdifactDirectory directory, string elementId, string? codeList, string? agency, string sha256, HashSet<string> values)
    { Directory = directory; ElementId = elementId; CodeList = codeList; Agency = agency; Sha256 = sha256; this.values = values; }

    /// <summary>Loads a bounded UTF-8 JSON list only when its bytes match the independently trusted hash.</summary>
    public static EdifactExternalCodeList Load(string path, string expectedSha256)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path); ArgumentException.ThrowIfNullOrWhiteSpace(expectedSha256);
        byte[] expected;
        try { expected = Convert.FromHexString(expectedSha256); }
        catch (FormatException ex) { throw new InvalidDataException("The trusted code-list hash must be SHA-256 hex.", ex); }
        if (expected.Length != 32) throw new InvalidDataException("The trusted code-list hash must be SHA-256 hex.");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is <= 0 or > MaxBytes) throw new InvalidDataException("External code list exceeds the size limit.");
        using var buffer = new MemoryStream(); var chunk = new byte[16_384]; int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) != 0)
        { if (buffer.Length + read > MaxBytes) throw new InvalidDataException("External code list exceeds the size limit."); buffer.Write(chunk, 0, read); }
        var bytes = buffer.ToArray(); var actual = SHA256.HashData(bytes);
        if (!CryptographicOperations.FixedTimeEquals(expected, actual)) throw new InvalidDataException("External code-list hash does not match its trusted identity.");
        try
        {
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("External code list must be an object.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in root.EnumerateObject())
                if (!seen.Add(item.Name) || item.Name is not ("directory" or "elementId" or "codeList" or "agency" or "codes"))
                    throw new InvalidDataException("External code list has a duplicate or unknown field.");
            string? Text(string name, bool required = false)
            {
                if (!root.TryGetProperty(name, out var item) || item.ValueKind == JsonValueKind.Null)
                    return required ? throw new InvalidDataException("External code-list identity is incomplete.") : null;
                if (item.ValueKind != JsonValueKind.String) throw new InvalidDataException("External code-list identity must be textual.");
                var value = item.GetString();
                if (string.IsNullOrWhiteSpace(value) || value.Length > 35 || value.Any(c => c < ' ' || c > '~')) throw new InvalidDataException("Invalid external code-list identity.");
                return value;
            }
            var directory = Text("directory", true) switch { "D96A" => EdifactDirectory.D96A, "D22A" => EdifactDirectory.D22A, _ => throw new InvalidDataException("Unsupported external code-list directory.") };
            var element = Text("elementId", true)!;
            if (element.Length != 4 || !element.All(char.IsAsciiDigit)) throw new InvalidDataException("Invalid external code-list element identifier.");
            var list = Text("codeList"); var agency = Text("agency");
            if (!root.TryGetProperty("codes", out var codes) || codes.ValueKind != JsonValueKind.Array) throw new InvalidDataException("External code-list values are required.");
            var values = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in codes.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String || item.GetString() is not { Length: > 0 and <= 512 } value || value.Any(c => c < ' ' || c > '\u00ff' || c is >= '\u007f' and < '\u00a0') || !values.Add(value) || values.Count > 100_000)
                    throw new InvalidDataException("Invalid or duplicate external code-list value.");
            }
            if (values.Count == 0) throw new InvalidDataException("External code list is empty.");
            return new(directory, element, list, agency, Convert.ToHexString(actual), values);
        }
        catch (JsonException ex) { throw new InvalidDataException("External code-list JSON is invalid.", ex); }
    }

    internal bool Contains(string value) => values.Contains(value);
}
