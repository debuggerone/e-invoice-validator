using System.Text.Json;
using EInvoice.SDK.Persistence;
using EInvoice.SDK.RuleUpdates;
using EInvoice.SDK.France;
using static CliFiles;

internal static class ChorusInputs
{
    internal static FrenchChorusDirectoryEvidence ReadChorusDirectoryEvidence(string path)
    {
        var bytes = ReadInput(path);
        if (bytes.Length > 100_000) throw new InvalidDataException("Chorus directory evidence exceeds its size limit.");
        using var document = JsonDocument.Parse(bytes);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid Chorus directory evidence.");
        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var field in document.RootElement.EnumerateObject())
            if (!new[] { "buyerSiret", "requiresServiceCode", "requiresPurchaseOrder", "requiresEither", "allowedServiceCodes", "buyerIsPublic", "agentSiretActivity", "sellerSiretPrivacy", "accountIsIban", "sellerIdentifierRegistryMatches", "sellerSiretActivity", "sellerIdentifierPrivacy", "bicCountryCodes", "bicDirectoryMembership", "sellerVatIdentifierSelection" }.Contains(field.Name, StringComparer.Ordinal) || !fields.TryAdd(field.Name, field.Value))
                throw new InvalidDataException("Invalid or duplicate Chorus directory field.");
        if (!new[] { "buyerSiret", "requiresServiceCode", "requiresPurchaseOrder", "requiresEither", "allowedServiceCodes" }.All(fields.ContainsKey) || fields["buyerSiret"].ValueKind != JsonValueKind.String ||
            fields["requiresServiceCode"].ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            fields["requiresPurchaseOrder"].ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            fields["requiresEither"].ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            fields["allowedServiceCodes"].ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Invalid Chorus directory evidence fields.");
        var siret = fields["buyerSiret"].GetString()!;
        if (siret.Length != 14 || siret.Any(c => c is < '0' or > '9')) throw new InvalidDataException("Invalid buyer SIRET.");
        var codes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in fields["allowedServiceCodes"].EnumerateArray())
        {
            if (value.ValueKind != JsonValueKind.String) throw new InvalidDataException("Invalid Chorus service code.");
            var code = value.GetString();
            if (code is null || code.Length is 0 or > 100 || codes.Count >= 10000 || !codes.Add(code))
                throw new InvalidDataException("Invalid or duplicate Chorus service code.");
        }
        bool? buyerIsPublic = null;
        if (fields.TryGetValue("buyerIsPublic", out var publicValue))
        {
            if (publicValue.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new InvalidDataException("Invalid buyer public-status evidence.");
            buyerIsPublic = publicValue.GetBoolean();
        }
        Dictionary<string, bool>? ReadSiretFlags(string name)
        {
            if (!fields.TryGetValue(name, out var value)) return null;
            if (value.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid SIRET evidence.");
            var result = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (var item in value.EnumerateObject())
            {
                if (item.Name.Length != 14 || item.Name.Any(c => c is < '0' or > '9') || item.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                    result.Count >= 10000 || !result.TryAdd(item.Name, item.Value.GetBoolean()))
                    throw new InvalidDataException("Invalid or duplicate SIRET evidence.");
            }
            return result;
        }
        Dictionary<string, bool>? accountIsIban = null;
        if (fields.TryGetValue("accountIsIban", out var accounts))
        {
            if (accounts.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid payment account evidence.");
            accountIsIban = new(StringComparer.Ordinal);
            foreach (var account in accounts.EnumerateObject())
                if (string.IsNullOrWhiteSpace(account.Name) || account.Name.Length > 255 || account.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                    accountIsIban.Count >= 10000 || !accountIsIban.TryAdd(account.Name, account.Value.GetBoolean()))
                    throw new InvalidDataException("Invalid or duplicate payment account evidence.");
        }
        Dictionary<string, bool>? sellerIdentifierMatches = null;
        if (fields.TryGetValue("sellerIdentifierRegistryMatches", out var identifierMatches))
        {
            if (identifierMatches.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid seller identifier evidence.");
            sellerIdentifierMatches = new(StringComparer.Ordinal);
            foreach (var item in identifierMatches.EnumerateObject())
                if (item.Name.Length is < 6 or > 100 || item.Name[4] != ':' || item.Name[..4] is not ("0226" or "0227" or "0228" or "0229") ||
                    item.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) || sellerIdentifierMatches.Count >= 10000 ||
                    !sellerIdentifierMatches.TryAdd(item.Name, item.Value.GetBoolean()))
                    throw new InvalidDataException("Invalid or duplicate seller identifier evidence.");
        }
        Dictionary<string, bool>? ReadFlags(string name)
        {
            if (!fields.TryGetValue(name, out var value)) return null;
            if (value.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid Chorus evidence.");
            var result = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (var item in value.EnumerateObject())
                if (string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 255 || item.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) || result.Count >= 10000 || !result.TryAdd(item.Name, item.Value.GetBoolean()))
                    throw new InvalidDataException("Invalid or duplicate Chorus evidence.");
            return result;
        }
        Dictionary<string, string>? vatSelections = null;
        if (fields.TryGetValue("sellerVatIdentifierSelection", out var selections))
        {
            if (selections.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid seller VAT selection.");
            vatSelections = new(StringComparer.Ordinal);
            foreach (var item in selections.EnumerateObject())
                if (string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 255 || item.Value.ValueKind != JsonValueKind.String ||
                    string.IsNullOrWhiteSpace(item.Value.GetString()) || item.Value.GetString()!.Length > 255 || vatSelections.Count >= 10000 || !vatSelections.TryAdd(item.Name, item.Value.GetString()!))
                    throw new InvalidDataException("Invalid or duplicate seller VAT selection.");
        }
        HashSet<string>? bicCountries = null;
        if (fields.TryGetValue("bicCountryCodes", out var countries))
        {
            if (countries.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Invalid BIC country codes.");
            bicCountries = new(StringComparer.Ordinal);
            foreach (var item in countries.EnumerateArray())
            {
                var code = item.ValueKind == JsonValueKind.String ? item.GetString() : null;
                if (code is null || code.Length != 2 || code.Any(c => c is < 'A' or > 'Z') || bicCountries.Count >= 1000 || !bicCountries.Add(code))
                    throw new InvalidDataException("Invalid or duplicate BIC country code.");
            }
        }
        return new FrenchChorusDirectoryEvidence(siret, fields["requiresServiceCode"].GetBoolean(), fields["requiresPurchaseOrder"].GetBoolean(), fields["requiresEither"].GetBoolean(), codes)
        {
            BuyerIsPublic = buyerIsPublic,
            AgentSiretActivity = ReadSiretFlags("agentSiretActivity"),
            SellerSiretPrivacy = ReadSiretFlags("sellerSiretPrivacy"),
            SellerSiretActivity = ReadSiretFlags("sellerSiretActivity"),
            SellerIdentifierPrivacy = ReadFlags("sellerIdentifierPrivacy"),
            BicCountryCodes = bicCountries,
            BicDirectoryMembership = ReadFlags("bicDirectoryMembership"),
            SellerVatIdentifierSelection = vatSelections,
            AccountIsIban = accountIsIban,
            SellerIdentifierRegistryMatches = sellerIdentifierMatches
        };
    }
}
