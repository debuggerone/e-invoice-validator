using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;
using System.Security.Cryptography;
using EInvoice.SDK.Persistence;
using EInvoice.SDK.RuleUpdates;
using EInvoice.SDK.France;
using static CliFiles;

internal static class InvoiceInputs
{
    internal static IReadOnlyDictionary<string, string> ReadGroupGross(string path, string description = "Group gross")
    {
        var bytes = ReadInput(path);
        if (bytes.Length > 1_000_000) throw new InvalidDataException(description + " context exceeds its size limit.");
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException(description + " context must be a JSON object.");
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in document.RootElement.EnumerateObject())
        {
            if (values.Count >= 10_000 || entry.Value.ValueKind != JsonValueKind.String ||
                !values.TryAdd(entry.Name, entry.Value.GetString()!))
                throw new InvalidDataException("Invalid or duplicate " + description + " context entry.");
        }
        return values;
    }

    internal static FrenchCorrection15Evidence ReadCorrectionEvidence(string path)
    {
        var bytes = ReadInput(path, 1_000_000);
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
        static void RejectDuplicates(JsonElement item)
        {
            if (item.ValueKind == JsonValueKind.Object)
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in item.EnumerateObject())
                {
                    if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate correction evidence field.");
                    RejectDuplicates(property.Value);
                }
            }
            else if (item.ValueKind == JsonValueKind.Array)
                foreach (var value in item.EnumerateArray()) RejectDuplicates(value);
        }
        RejectDuplicates(document.RootElement);
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true, MaxDepth = 8
        };
        options.Converters.Add(new JsonStringEnumConverter<FrenchNegativeInvoicePurpose>(allowIntegerValues: false));
        return JsonSerializer.Deserialize<FrenchCorrection15Evidence>(bytes, options) ?? throw new InvalidDataException("Missing correction evidence.");
    }

    internal static IReadOnlyDictionary<string, DateOnly> ReadInvoiceDates(string path)
    {
        var values = ReadGroupGross(path, "Invoice date");
        var dates = new Dictionary<string, DateOnly>(StringComparer.Ordinal);
        foreach (var (identifier, text) in values)
        {
            if (identifier.Length is 0 or > 256 || !DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                throw new InvalidDataException("Invalid invoice-date context.");
            dates.Add(identifier, date);
        }
        return dates;
    }

    internal static IReadOnlyDictionary<int, FrenchNoteMeaning> ReadNoteMeanings(string path)
    {
        var bytes = ReadInput(path);
        if (bytes.Length > 1_000_000) throw new InvalidDataException("Note classifications exceed their size limit.");
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 3 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Note classifications must be a JSON object.");
        var values = new Dictionary<int, FrenchNoteMeaning>();
        foreach (var entry in document.RootElement.EnumerateObject())
        {
            if (values.Count >= 10_000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ||
                index < 0 || entry.Value.ValueKind != JsonValueKind.String ||
                !Enum.TryParse<FrenchNoteMeaning>(entry.Value.GetString(), false, out var meaning) ||
                !string.Equals(Enum.GetName(meaning), entry.Value.GetString(), StringComparison.Ordinal) || !values.TryAdd(index, meaning))
                throw new InvalidDataException("Invalid or duplicate note classification.");
        }
        return values;
    }

    internal static FrenchNoteMeaning15Evidence ReadBoundNoteMeanings(string path)
    {
        using var document = JsonDocument.Parse(ReadInput(path, 1_000_000), new JsonDocumentOptions { MaxDepth = 4 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid note classification evidence.");
        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var field in document.RootElement.EnumerateObject())
            if (field.Name is not ("inputSha256" or "meanings") || !fields.TryAdd(field.Name, field.Value))
                throw new InvalidDataException("Invalid or duplicate note evidence field.");
        if (!fields.TryGetValue("inputSha256", out var hashField) || hashField.ValueKind != JsonValueKind.String ||
            hashField.GetString() is not string hash || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) ||
            !fields.TryGetValue("meanings", out var values) || values.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid note evidence identity or classifications.");
        var meanings = new Dictionary<int, FrenchNoteMeaning>();
        foreach (var field in values.EnumerateObject())
            if (meanings.Count >= 10_000 || !int.TryParse(field.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ||
                index < 0 || field.Name != index.ToString(CultureInfo.InvariantCulture) || field.Value.ValueKind != JsonValueKind.String ||
                !Enum.TryParse<FrenchNoteMeaning>(field.Value.GetString(), false, out var meaning) ||
                !string.Equals(Enum.GetName(meaning), field.Value.GetString(), StringComparison.Ordinal) || !meanings.TryAdd(index, meaning))
                throw new InvalidDataException("Invalid or duplicate note classification.");
        return new(hash, meanings);
    }

    internal static (string Hash, IReadOnlyDictionary<int, string> Formats, IReadOnlyDictionary<int, int> Years) ReadCardDateEvidence(string path)
    {
        using var document = JsonDocument.Parse(ReadInput(path, 1_000_000), new JsonDocumentOptions { MaxDepth = 4 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid card-date evidence.");
        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var field in document.RootElement.EnumerateObject())
            if (field.Name is not ("inputSha256" or "formats" or "years") || !fields.TryAdd(field.Name, field.Value))
                throw new InvalidDataException("Invalid or duplicate card-date evidence field.");
        if (!fields.TryGetValue("inputSha256", out var hashElement) || hashElement.ValueKind != JsonValueKind.String ||
            hashElement.GetString() is not string hash || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) ||
            !fields.TryGetValue("formats", out var formatElement) || formatElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid card-date evidence identity or formats.");
        var formats = new Dictionary<int, string>();
        var years = new Dictionary<int, int>();
        int Index(string value) => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index >= 0 &&
            value == index.ToString(CultureInfo.InvariantCulture) ? index : throw new InvalidDataException("Invalid card-date index.");
        foreach (var field in formatElement.EnumerateObject())
            if (formats.Count >= 10_000 || field.Value.ValueKind != JsonValueKind.String || field.Value.GetString() is not string format ||
                format.Length is 0 or > 16 || !formats.TryAdd(Index(field.Name), format))
                throw new InvalidDataException("Invalid card-date format.");
        if (formats.Count == 0) throw new InvalidDataException("Card-date formats are required.");
        if (fields.TryGetValue("years", out var yearElement))
        {
            if (yearElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid card-date years.");
            foreach (var field in yearElement.EnumerateObject())
            {
                var index = Index(field.Name);
                if (years.Count >= 10_000 || !formats.ContainsKey(index) || field.Value.ValueKind != JsonValueKind.Number || !field.Value.TryGetInt32(out var year) || !years.TryAdd(index, year))
                    throw new InvalidDataException("Invalid card-date year.");
            }
        }
        return (hash, formats, years);
    }

    internal static IReadOnlyDictionary<string, bool> ReadRequiredNoteContent(string path)
    {
        var bytes = ReadInput(path);
        if (bytes.Length > 10_000) throw new InvalidDataException("Note-content evidence exceeds its size limit.");
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 2 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Note-content evidence must be a JSON object.");
        var values = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var entry in document.RootElement.EnumerateObject())
        {
            if (entry.Name is not ("PMT" or "PMD" or "AAB") || entry.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                !values.TryAdd(entry.Name, entry.Value.GetBoolean()))
                throw new InvalidDataException("Invalid or duplicate note-content evidence.");
        }
        return values;
    }

    internal static T ReadLinePriceEvidence<T>(string path) where T : class
    {
        var bytes = ReadInput(path, 1_000_000);
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 12 });
        void CheckDuplicates(JsonElement value)
        {
            if (value.ValueKind == JsonValueKind.Object)
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var item in value.EnumerateObject())
                {
                    if (!names.Add(item.Name)) throw new InvalidDataException("Duplicate line price evidence field.");
                    CheckDuplicates(item.Value);
                }
            }
            else if (value.ValueKind == JsonValueKind.Array) foreach (var item in value.EnumerateArray()) CheckDuplicates(item);
        }
        CheckDuplicates(document.RootElement);
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true, MaxDepth = 12 };
        return JsonSerializer.Deserialize<T>(bytes, options) ?? throw new InvalidDataException("Missing line price evidence.");
    }

    internal static T ReadFrenchExternalEvidence<T>(string path) where T : class
    {
        var bytes = ReadInput(path, 1_000_000);
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 12 });
        void Check(JsonElement value)
        {
            if (value.ValueKind == JsonValueKind.Object)
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in value.EnumerateObject())
                {
                    if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate external evidence property.");
                    Check(property.Value);
                }
            }
            else if (value.ValueKind == JsonValueKind.Array) foreach (var item in value.EnumerateArray()) Check(item);
        }
        Check(document.RootElement);
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("inputSha256", out var identity) || identity.ValueKind != JsonValueKind.String ||
            identity.GetString() is not { Length: 64 } hash || !hash.All(char.IsAsciiHexDigit))
            throw new InvalidDataException("External evidence requires a SHA-256 identity.");
        if (document.RootElement.TryGetProperty("byGroup", out var groups))
        {
            if (groups.ValueKind != JsonValueKind.Object) throw new InvalidDataException("External evidence groups must be an object.");
            var count = 0;
            foreach (var group in groups.EnumerateObject())
                if (++count > 10000 || !int.TryParse(group.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ||
                    index < 0 || group.Name != index.ToString(CultureInfo.InvariantCulture))
                    throw new InvalidDataException("Invalid external evidence group position.");
        }
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true, MaxDepth = 12 };
        return JsonSerializer.Deserialize<T>(bytes, options) ?? throw new InvalidDataException("Missing external evidence.");
    }
}
