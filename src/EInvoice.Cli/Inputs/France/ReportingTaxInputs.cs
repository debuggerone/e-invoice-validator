using System.Text.Json;
using System.Globalization;
using EInvoice.SDK.RuleUpdates;
using EInvoice.SDK.France;
using static CliFiles;

internal static class ReportingTaxInputs
{
    internal static FrenchReportingVatOptionEvidence ReadVatOptions(string path)
    {
        var bytes = ReadInput(path, 1_000_000);
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 5 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("VAT option evidence must be an object.");
        string? hash = null;
        Dictionary<int, FrenchReportingVatOptionContext>? groups = null;
        foreach (var field in document.RootElement.EnumerateObject())
        {
            if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
            else if (field.NameEquals("byGroup") && groups is null && field.Value.ValueKind == JsonValueKind.Object)
            {
                groups = new Dictionary<int, FrenchReportingVatOptionContext>();
                foreach (var entry in field.Value.EnumerateObject())
                {
                    if (groups.Count >= 10000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 || entry.Value.ValueKind != JsonValueKind.Object)
                        throw new InvalidDataException("Invalid VAT option group.");
                    bool? isService = null, opted = null;
                    foreach (var fact in entry.Value.EnumerateObject())
                    {
                        if (fact.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new InvalidDataException("VAT option facts must be boolean.");
                        if (fact.NameEquals("isServiceOrMixed") && isService is null) isService = fact.Value.GetBoolean();
                        else if (fact.NameEquals("sellerOptedForDebits") && opted is null) opted = fact.Value.GetBoolean();
                        else throw new InvalidDataException("Unknown or duplicate VAT option fact.");
                    }
                    if (isService is null && opted is null || !groups.TryAdd(index, new FrenchReportingVatOptionContext(isService, opted)))
                        throw new InvalidDataException("Empty or duplicate VAT option group.");
                }
            }
            else throw new InvalidDataException("Unknown, invalid or duplicate VAT option field.");
        }
        if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || groups is null)
            throw new InvalidDataException("VAT option evidence is incomplete.");
        return new FrenchReportingVatOptionEvidence(hash, groups);
    }

    internal static FrenchReportingDeliveryEvidence ReadReportingDelivery(string path)
    {
        var bytes = ReadInput(path, 1_000_000);
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 5 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Delivery evidence must be an object.");
        string? hash = null;
        Dictionary<int, FrenchReportingDeliveryContext>? groups = null;
        foreach (var field in document.RootElement.EnumerateObject())
        {
            if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
            else if (field.NameEquals("byGroup") && groups is null && field.Value.ValueKind == JsonValueKind.Object)
            {
                groups = new Dictionary<int, FrenchReportingDeliveryContext>();
                foreach (var entry in field.Value.EnumerateObject())
                {
                    if (groups.Count >= 10000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 || entry.Value.ValueKind != JsonValueKind.Object)
                        throw new InvalidDataException("Invalid reporting delivery group.");
                    bool? isService = null, differs = null, dateKnown = null;
                    int? lineIndex = null;
                    List<int?>? locationLineIndexes = null;
                    foreach (var fact in entry.Value.EnumerateObject())
                    {
                        if (fact.NameEquals("isServiceOnly") && isService is null && fact.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) isService = fact.Value.GetBoolean();
                        else if (fact.NameEquals("deliveryDiffersFromBilling") && differs is null && fact.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) differs = fact.Value.GetBoolean();
                        else if (fact.NameEquals("deliveryDateKnownAndDifferent") && dateKnown is null && fact.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) dateKnown = fact.Value.GetBoolean();
                        else if (fact.NameEquals("lineIndex") && lineIndex is null && fact.Value.ValueKind == JsonValueKind.Number && fact.Value.TryGetInt32(out var line) && line >= 0) lineIndex = line;
                        else if (fact.NameEquals("locationLineIndexes") && locationLineIndexes is null && fact.Value.ValueKind == JsonValueKind.Array)
                        {
                            locationLineIndexes = new();
                            foreach (var item in fact.Value.EnumerateArray())
                            {
                                int? selected = null;
                                if (item.ValueKind != JsonValueKind.Null)
                                {
                                    if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out var selectedLine) || selectedLine < 0) throw new InvalidDataException("Invalid delivery location selector.");
                                    selected = selectedLine;
                                }
                                if (locationLineIndexes.Count >= 10000 || locationLineIndexes.Contains(selected)) throw new InvalidDataException("Duplicate or excessive delivery location selectors.");
                                locationLineIndexes.Add(selected);
                            }
                            if (locationLineIndexes.Count == 0) throw new InvalidDataException("Delivery location selectors cannot be empty.");
                        }
                        else throw new InvalidDataException("Unknown, invalid or duplicate delivery fact.");
                    }
                    if ((lineIndex is not null && locationLineIndexes is not null) || (isService is null && differs is null && dateKnown is null) || !groups.TryAdd(index, new FrenchReportingDeliveryContext(isService, differs, lineIndex) { DeliveryDateKnownAndDifferent = dateKnown, LocationLineIndexes = locationLineIndexes }))
                        throw new InvalidDataException("Empty or duplicate delivery group.");
                }
            }
            else throw new InvalidDataException("Unknown, invalid or duplicate delivery evidence field.");
        }
        if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || groups is null)
            throw new InvalidDataException("Reporting delivery evidence is incomplete.");
        return new FrenchReportingDeliveryEvidence(hash, groups);
    }

    internal static FrenchReportingProfileEvidence ReadReportingProfiles(string path)
    {
        var bytes = ReadInput(path, 1_000_000);
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Source profile evidence must be an object.");
        string? hash = null;
        Dictionary<int, FrenchReportingSourceProfile>? groups = null;
        foreach (var field in document.RootElement.EnumerateObject())
        {
            if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
            else if (field.NameEquals("byGroup") && groups is null && field.Value.ValueKind == JsonValueKind.Object)
            {
                groups = new Dictionary<int, FrenchReportingSourceProfile>();
                foreach (var entry in field.Value.EnumerateObject())
                {
                    if (groups.Count >= 10000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 ||
                        entry.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Null)) throw new InvalidDataException("Invalid source profile entry.");
                    var profile = entry.Value.ValueKind == JsonValueKind.Null ? null : entry.Value.GetString();
                    if (profile is not null && (string.IsNullOrWhiteSpace(profile) || profile.Length > 1024) ||
                        !groups.TryAdd(index, new FrenchReportingSourceProfile(profile))) throw new InvalidDataException("Invalid or duplicate source profile entry.");
                }
            }
            else throw new InvalidDataException("Unknown, invalid or duplicate source profile evidence field.");
        }
        if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || groups is null)
            throw new InvalidDataException("Source profile evidence is incomplete.");
        return new FrenchReportingProfileEvidence(hash, groups);
    }

    internal static IReadOnlyDictionary<string, FrenchInvoice15VatInclusiveLine> ReadVatInclusiveLines(string path)
    {
        var bytes = ReadInput(path, 1_000_000);
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 5 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("VAT-inclusive line evidence must be an object.");
        static FrenchInvoice15UblInclusiveAmounts ReadUblAmounts(JsonElement element)
        {
            if (element.ValueKind != JsonValueKind.Object) throw new InvalidDataException("UBL inclusive amounts must be an object.");
            string? hash = null, currency = null, lineAmount = null, unitPrice = null;
            List<string>? adjustments = null;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in element.EnumerateObject())
            {
                if (!seen.Add(field.Name)) throw new InvalidDataException("Duplicate UBL inclusive amount field.");
                if (field.NameEquals("adjustmentAmounts"))
                {
                    if (field.Value.ValueKind == JsonValueKind.Null) continue;
                    if (field.Value.ValueKind != JsonValueKind.Array) throw new InvalidDataException("UBL inclusive adjustments must be an array.");
                    adjustments = [];
                    foreach (var item in field.Value.EnumerateArray())
                    {
                        var value = item.ValueKind == JsonValueKind.String ? item.GetString() : null;
                        if (adjustments.Count >= 10_000 || value is null || value.Length is 0 or > 32)
                            throw new InvalidDataException("Invalid UBL inclusive adjustment amount.");
                        adjustments.Add(value);
                    }
                    continue;
                }
                if (field.Value.ValueKind == JsonValueKind.Null && field.Name is ("lineAmount" or "unitPrice")) continue;
                var text = field.Value.ValueKind == JsonValueKind.String ? field.Value.GetString() : null;
                if (text is null || text.Length is 0 or > 128)
                    throw new InvalidDataException("Invalid UBL inclusive amount field.");
                if (field.NameEquals("inputSha256")) hash = text;
                else if (field.NameEquals("currencyCode")) currency = text;
                else if (field.NameEquals("lineAmount")) lineAmount = text;
                else if (field.NameEquals("unitPrice")) unitPrice = text;
                else throw new InvalidDataException("Unknown UBL inclusive amount field.");
            }
            if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || currency is null ||
                currency.Length != 3 || currency.Any(c => c is < 'A' or > 'Z'))
                throw new InvalidDataException("UBL inclusive amounts require an input hash and currency code.");
            return new(hash, currency, lineAmount, unitPrice, adjustments);
        }
        var result = new Dictionary<string, FrenchInvoice15VatInclusiveLine>(StringComparer.Ordinal);
        foreach (var entry in document.RootElement.EnumerateObject())
        {
            if (result.Count >= 10_000 || string.IsNullOrWhiteSpace(entry.Name) || entry.Name.Length > 1024 || entry.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Invalid VAT-inclusive line evidence.");
            bool? method = null, vatCharged = null;
            FrenchInvoice15UblInclusiveAmounts? ublAmounts = null;
            var fields = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in entry.Value.EnumerateObject())
            {
                if (!fields.Add(field.Name)) throw new InvalidDataException("Duplicate VAT-inclusive line evidence field.");
                if (field.NameEquals("usesVatInclusiveMethod") && field.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) method = field.Value.GetBoolean();
                else if (field.NameEquals("vatCharged") && field.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) vatCharged = field.Value.GetBoolean();
                else if (field.NameEquals("ublAmounts") && field.Value.ValueKind == JsonValueKind.Object) ublAmounts = ReadUblAmounts(field.Value);
                else if (!field.NameEquals("vatCharged") || field.Value.ValueKind != JsonValueKind.Null) throw new InvalidDataException("Invalid VAT-inclusive line evidence field.");
            }
            if (method is null || !result.TryAdd(entry.Name, new(method.Value, vatCharged) { UblAmounts = ublAmounts }))
                throw new InvalidDataException("Missing method or duplicate VAT-inclusive line evidence.");
        }
        return result;
    }
}
