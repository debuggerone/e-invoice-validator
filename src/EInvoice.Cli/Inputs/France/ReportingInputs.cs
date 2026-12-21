using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;
using EInvoice.SDK.Persistence;
using EInvoice.SDK.RuleUpdates;
using EInvoice.SDK.France;
using static CliFiles;

internal static class ReportingInputs
{
    internal static FrenchOrdinaryInvoiceReporting15Context ReadOrdinaryReportingContext(string path)
    {
        var bytes = ReadInput(path, 1_000_000);
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
        void CheckDuplicates(JsonElement value)
        {
            if (value.ValueKind == JsonValueKind.Object)
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var item in value.EnumerateObject())
                {
                    if (!names.Add(item.Name)) throw new InvalidDataException("Duplicate reporting context field.");
                    CheckDuplicates(item.Value);
                }
            }
            else if (value.ValueKind == JsonValueKind.Array) foreach (var item in value.EnumerateArray()) CheckDuplicates(item);
        }
        CheckDuplicates(document.RootElement);
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true, MaxDepth = 8 };
        return JsonSerializer.Deserialize<FrenchOrdinaryInvoiceReporting15Context>(bytes, options) ?? throw new InvalidDataException("Missing reporting context.");
    }

    internal static FrenchGroupedInvoiceReporting15Context ReadGroupedReportingContext(string path)
    {
        var bytes = ReadInput(path, 1_000_000);
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
        void CheckDuplicates(JsonElement value)
        {
            if (value.ValueKind == JsonValueKind.Object)
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var item in value.EnumerateObject())
                {
                    if (!names.Add(item.Name)) throw new InvalidDataException("Duplicate grouped reporting context field.");
                    CheckDuplicates(item.Value);
                }
            }
            else if (value.ValueKind == JsonValueKind.Array) foreach (var item in value.EnumerateArray()) CheckDuplicates(item);
        }
        CheckDuplicates(document.RootElement);
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true, MaxDepth = 16 };
        return JsonSerializer.Deserialize<FrenchGroupedInvoiceReporting15Context>(bytes, options) ?? throw new InvalidDataException("Missing grouped reporting context.");
    }

    internal static IReadOnlyCollection<FrenchInvoiceIdentity> ReadPriorInvoiceIdentities(string path)
    {
        var bytes = ReadInput(path, 8_000_000);
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
        if (document.RootElement.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Prior identities must be a JSON array.");
        var identities = new HashSet<FrenchInvoiceIdentity>();
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (identities.Count >= 100_000 || item.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid prior invoice identity.");
            string? invoiceNumber = null, sellerSiren = null;
            int? invoiceYear = null;
            foreach (var field in item.EnumerateObject())
            {
                if (field.NameEquals("invoiceNumber") && invoiceNumber is null && field.Value.ValueKind == JsonValueKind.String) invoiceNumber = field.Value.GetString();
                else if (field.NameEquals("invoiceYear") && invoiceYear is null && field.Value.ValueKind == JsonValueKind.Number && field.Value.TryGetInt32(out var year)) invoiceYear = year;
                else if (field.NameEquals("sellerSiren") && sellerSiren is null && field.Value.ValueKind == JsonValueKind.String) sellerSiren = field.Value.GetString();
                else throw new InvalidDataException("Unknown, invalid or duplicate prior identity field.");
            }
            if (string.IsNullOrWhiteSpace(invoiceNumber) || invoiceNumber.Length > 35 || invoiceNumber[0] == ' ' || invoiceNumber[^1] == ' ' ||
                invoiceNumber.Contains("  ", StringComparison.Ordinal) || invoiceNumber.Any(c => c is not (>= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or ' ' or '-' or '+' or '_' or '/')) ||
                invoiceYear is < 2000 or > 2099 or null ||
                sellerSiren is null || sellerSiren.Length != 9 || sellerSiren.Any(c => c is < '0' or > '9') ||
                !identities.Add(new FrenchInvoiceIdentity(invoiceNumber, invoiceYear.Value, sellerSiren)))
                throw new InvalidDataException("Invalid or duplicate prior invoice identity.");
        }
        return identities;
    }

    internal static FrenchReportingTaxCurrencyEvidence ReadTaxCurrencies(string path)
    {
        var bytes = ReadInput(path, 1_000_000);
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Tax currency evidence must be an object.");
        string? hash = null;
        Dictionary<int, string>? currencies = null;
        foreach (var field in document.RootElement.EnumerateObject())
        {
            if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
            else if (field.NameEquals("currencyByGroup") && currencies is null && field.Value.ValueKind == JsonValueKind.Object)
            {
                currencies = new Dictionary<int, string>();
                foreach (var entry in field.Value.EnumerateObject())
                {
                    if (currencies.Count >= 10000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 ||
                        entry.Name != index.ToString(CultureInfo.InvariantCulture) || entry.Value.ValueKind != JsonValueKind.String || entry.Value.GetString() is not string code ||
                        code.Length != 3 || code.Any(c => c is < 'A' or > 'Z') || !currencies.TryAdd(index, code))
                        throw new InvalidDataException("Invalid or duplicate tax currency entry.");
                }
            }
            else throw new InvalidDataException("Unknown, invalid or duplicate tax currency field.");
        }
        if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || currencies is null)
            throw new InvalidDataException("Tax currency evidence is incomplete.");
        return new FrenchReportingTaxCurrencyEvidence(hash, currencies);
    }

    internal static FrenchReportingTimestampEvidence ReadReportingTimestamp(string path)
    {
        using var document = JsonDocument.Parse(ReadInput(path, 1_000_000), new JsonDocumentOptions { MaxDepth = 3 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Timestamp evidence must be an object.");
        string? hash = null, localTimestamp = null;
        bool? usesParisTime = null;
        foreach (var field in document.RootElement.EnumerateObject())
        {
            if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
            else if (field.NameEquals("localTimestamp") && localTimestamp is null && field.Value.ValueKind == JsonValueKind.String) localTimestamp = field.Value.GetString();
            else if (field.NameEquals("usesParisTime") && usesParisTime is null && field.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) usesParisTime = field.Value.GetBoolean();
            else throw new InvalidDataException("Unknown, invalid or duplicate timestamp evidence field.");
        }
        if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) ||
            !DateTime.TryParseExact(localTimestamp, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) || usesParisTime is null)
            throw new InvalidDataException("Timestamp evidence is incomplete or invalid.");
        return new FrenchReportingTimestampEvidence(hash, localTimestamp!, usesParisTime.Value);
    }

    internal static FrenchReportingNumberingEvidence ReadReportingNumbering(string path)
    {
        using var document = JsonDocument.Parse(ReadInput(path, 1_000_000), new JsonDocumentOptions { MaxDepth = 5 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Numbering evidence must be an object.");
        string? hash = null;
        Dictionary<int, FrenchReportingNumberingContext>? groups = null;
        foreach (var field in document.RootElement.EnumerateObject())
        {
            if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
            else if (field.NameEquals("byGroup") && groups is null && field.Value.ValueKind == JsonValueKind.Object)
            {
                groups = new();
                foreach (var entry in field.Value.EnumerateObject())
                {
                    if (groups.Count >= 10000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 || entry.Value.ValueKind != JsonValueKind.Object)
                        throw new InvalidDataException("Invalid numbering evidence group.");
                    bool? mandated = null, compliant = null;
                    string? agentRoot = null;
                    foreach (var fact in entry.Value.EnumerateObject())
                    {
                        if (fact.NameEquals("isMandated") && mandated is null && fact.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) mandated = fact.Value.GetBoolean();
                        else if (fact.NameEquals("statutoryNumberingCompliant") && compliant is null && fact.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) compliant = fact.Value.GetBoolean();
                        else if (fact.NameEquals("agentRoot") && agentRoot is null && fact.Value.ValueKind == JsonValueKind.String) agentRoot = fact.Value.GetString();
                        else throw new InvalidDataException("Unknown, invalid or duplicate numbering fact.");
                    }
                    if ((mandated is null && compliant is null && agentRoot is null) || (agentRoot is not null && (string.IsNullOrWhiteSpace(agentRoot) || agentRoot.Length > 35)) ||
                        !groups.TryAdd(index, new FrenchReportingNumberingContext(mandated, agentRoot, compliant)))
                        throw new InvalidDataException("Empty, invalid or duplicate numbering group.");
                }
            }
            else throw new InvalidDataException("Unknown, invalid or duplicate numbering evidence field.");
        }
        if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || groups is null) throw new InvalidDataException("Numbering evidence is incomplete.");
        return new FrenchReportingNumberingEvidence(hash, groups);
    }

    internal static FrenchReportingEcoNoteEvidence ReadReportingEcoNotes(string path)
    {
        using var document = JsonDocument.Parse(ReadInput(path, 1_000_000), new JsonDocumentOptions { MaxDepth = 4 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Environmental-tax note evidence must be an object.");
        string? hash = null;
        Dictionary<int, bool>? notes = null;
        foreach (var field in document.RootElement.EnumerateObject())
        {
            if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
            else if (field.NameEquals("isEnvironmentalTaxByNote") && notes is null && field.Value.ValueKind == JsonValueKind.Object)
            {
                notes = new();
                foreach (var entry in field.Value.EnumerateObject())
                    if (notes.Count >= 10000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 ||
                        entry.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) || !notes.TryAdd(index, entry.Value.GetBoolean()))
                        throw new InvalidDataException("Invalid or duplicate environmental-tax note fact.");
            }
            else throw new InvalidDataException("Unknown, invalid or duplicate environmental-tax evidence field.");
        }
        if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || notes is null) throw new InvalidDataException("Environmental-tax evidence is incomplete.");
        return new FrenchReportingEcoNoteEvidence(hash, notes);
    }

    internal static FrenchReportingDeclarantEvidence ReadReportingDeclarant(string path)
    {
        using var document = JsonDocument.Parse(ReadInput(path, 1_000_000), new JsonDocumentOptions { MaxDepth = 3 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Declarant evidence must be an object.");
        string? hash = null, siren = null;
        bool? known = null;
        foreach (var field in document.RootElement.EnumerateObject())
        {
            if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
            else if (field.NameEquals("siren") && siren is null && field.Value.ValueKind == JsonValueKind.String) siren = field.Value.GetString();
            else if (field.NameEquals("knownToInsee") && known is null && field.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) known = field.Value.GetBoolean();
            else throw new InvalidDataException("Unknown, invalid or duplicate declarant evidence field.");
        }
        if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || siren is null || siren.Length != 9 || siren.Any(c => c is < '0' or > '9') || known is null)
            throw new InvalidDataException("Declarant evidence is incomplete or invalid.");
        return new FrenchReportingDeclarantEvidence(hash, siren, known.Value);
    }

    internal static IReadOnlyDictionary<string, FrenchReportingPeriod15> ReadReportingPeriods(string path)
    {
        var bytes = ReadInput(path);
        if (bytes.Length > 1_000_000) throw new InvalidDataException("Reporting period context exceeds its size limit.");
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Reporting periods must be a JSON object.");
        var periods = new Dictionary<string, FrenchReportingPeriod15>(StringComparer.Ordinal);
        foreach (var item in document.RootElement.EnumerateObject())
        {
            if (periods.Count >= 10_000 || item.Name.Length is 0 or > 256 || item.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Invalid reporting period entry.");
            string? startText = null, endText = null;
            foreach (var field in item.Value.EnumerateObject())
            {
                if (field.Value.ValueKind != JsonValueKind.String) throw new InvalidDataException("Invalid reporting period date.");
                if (field.NameEquals("start") && startText is null) startText = field.Value.GetString();
                else if (field.NameEquals("end") && endText is null) endText = field.Value.GetString();
                else throw new InvalidDataException("Unknown or duplicate reporting period field.");
            }
            if (!DateOnly.TryParseExact(startText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ||
                !DateOnly.TryParseExact(endText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) || start > end ||
                !periods.TryAdd(item.Name, new(start, end)))
                throw new InvalidDataException("Invalid or duplicate reporting period.");
        }
        return periods;
    }
}
