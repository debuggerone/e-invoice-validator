using System.Text.Json;
using System.Globalization;
using EInvoice.SDK.RuleUpdates;
using EInvoice.SDK.France;
using static CliFiles;

internal static class ReportingPartyInputs
{
    internal static FrenchReportingRegistrationEvidence ReadReportingRegistration(string path)
    {
        using var document = JsonDocument.Parse(ReadInput(path, 1_000_000), new JsonDocumentOptions { MaxDepth = 6 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Registration evidence must be an object.");
        string? hash = null;
        Dictionary<int, FrenchReportingRegistrationContext>? groups = null;
        foreach (var field in document.RootElement.EnumerateObject())
        {
            if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
            else if (field.NameEquals("byGroup") && groups is null && field.Value.ValueKind == JsonValueKind.Object)
            {
                groups = new();
                foreach (var entry in field.Value.EnumerateObject())
                {
                    if (groups.Count >= 10000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 ||
                        entry.Name != index.ToString(CultureInfo.InvariantCulture) || entry.Value.ValueKind != JsonValueKind.Object)
                        throw new InvalidDataException("Invalid registration evidence group.");
                    FrenchReportingRegistrationParty? seller = null, buyer = null;
                    FrenchReportingAggregateSellerBinding? aggregateSellerBinding = null;
                    bool? aggregateIsB2C = null, aggregateSellerSirenPresent = null;
                    string? aggregateSellerSiren = null;
                    foreach (var party in entry.Value.EnumerateObject())
                    {
                        if (party.NameEquals("aggregateIsB2C") && aggregateIsB2C is null && party.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False))
                        {
                            aggregateIsB2C = party.Value.GetBoolean();
                            continue;
                        }
                        if (party.NameEquals("aggregateSellerSiren") && aggregateSellerSiren is null && party.Value.ValueKind == JsonValueKind.String)
                        {
                            aggregateSellerSiren = party.Value.GetString() ?? throw new InvalidDataException("Invalid aggregate seller SIREN.");
                            continue;
                        }
                        if (party.NameEquals("aggregateSellerSirenPresent") && aggregateSellerSirenPresent is null && party.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False))
                        {
                            aggregateSellerSirenPresent = party.Value.GetBoolean();
                            continue;
                        }
                        if (party.NameEquals("aggregateSellerBinding") && aggregateSellerBinding is null && party.Value.ValueKind == JsonValueKind.Object)
                        {
                            string? source = null;
                            int? invoiceGroupIndex = null;
                            foreach (var binding in party.Value.EnumerateObject())
                            {
                                if (binding.NameEquals("source") && source is null && binding.Value.ValueKind == JsonValueKind.String) source = binding.Value.GetString();
                                else if (binding.NameEquals("invoiceGroupIndex") && invoiceGroupIndex is null && binding.Value.ValueKind == JsonValueKind.Number && binding.Value.TryGetInt32(out var groupIndex) && groupIndex >= 0) invoiceGroupIndex = groupIndex;
                                else throw new InvalidDataException("Invalid or duplicate aggregate seller binding field.");
                            }
                            if ((source == "issuer" && invoiceGroupIndex is null) || (source == "invoiceSeller" && invoiceGroupIndex is not null))
                                aggregateSellerBinding = new(source!, invoiceGroupIndex);
                            else throw new InvalidDataException("Invalid aggregate seller binding.");
                            continue;
                        }
                        if (party.Value.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid registration party.");
                        bool? liable = null, known = null;
                        string? assessedSiren = null;
                        foreach (var fact in party.Value.EnumerateObject())
                        {
                            if (fact.NameEquals("assessedSiren") && assessedSiren is null && fact.Value.ValueKind == JsonValueKind.String)
                            {
                                assessedSiren = fact.Value.GetString() ?? throw new InvalidDataException("Invalid assessed SIREN.");
                                continue;
                            }
                            if (fact.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new InvalidDataException("Registration facts must be boolean.");
                            if (fact.NameEquals("subjectToFrenchVat") && liable is null) liable = fact.Value.GetBoolean();
                            else if (fact.NameEquals("reportedSirenKnownToInsee") && known is null) known = fact.Value.GetBoolean();
                            else throw new InvalidDataException("Unknown or duplicate registration fact.");
                        }
                        if (liable is null && known is null && assessedSiren is null) throw new InvalidDataException("Empty registration party.");
                        var value = new FrenchReportingRegistrationParty(liable, known) { AssessedSiren = assessedSiren };
                        if (party.NameEquals("seller") && seller is null) seller = value;
                        else if (party.NameEquals("buyer") && buyer is null) buyer = value;
                        else throw new InvalidDataException("Unknown or duplicate registration party.");
                    }
                    if ((seller is null && buyer is null && aggregateIsB2C is null && aggregateSellerSiren is null && aggregateSellerSirenPresent is null && aggregateSellerBinding is null) ||
                        !groups.TryAdd(index, new FrenchReportingRegistrationContext(seller, buyer, aggregateIsB2C, aggregateSellerSiren) { AggregateSellerSirenPresent = aggregateSellerSirenPresent, AggregateSellerBinding = aggregateSellerBinding }))
                        throw new InvalidDataException("Empty or duplicate registration group.");
                }
            }
            else throw new InvalidDataException("Unknown, invalid or duplicate registration evidence field.");
        }
        if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || groups is null)
            throw new InvalidDataException("Registration evidence is incomplete.");
        return new FrenchReportingRegistrationEvidence(hash, groups);
    }

    internal static FrenchReportingLegalFieldsEvidence ReadReportingLegalFields(string path)
    {
        using var document = JsonDocument.Parse(ReadInput(path, 1_000_000), new JsonDocumentOptions { MaxDepth = 6 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Legal field evidence must be an object.");
        string? hash = null;
        Dictionary<int, FrenchReportingLegalFieldsContext>? groups = null;
        var allowed = new HashSet<string>(StringComparer.Ordinal) { "TT-201", "TT-33", "TT-34", "TT-36", "TT-38", "TT-41", "TT-42", "TT-43" };
        foreach (var field in document.RootElement.EnumerateObject())
        {
            if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
            else if (field.NameEquals("byGroup") && groups is null && field.Value.ValueKind == JsonValueKind.Object)
            {
                groups = new();
                foreach (var entry in field.Value.EnumerateObject())
                {
                    if (groups.Count >= 10000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 || entry.Value.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid legal field group.");
                    bool? isB2B = null, complete2026 = null, complete2027 = null;
                    Dictionary<string, bool>? fields = null;
                    List<FrenchReportingLegalOccurrence>? occurrences = null;
                    foreach (var fact in entry.Value.EnumerateObject())
                    {
                        if (fact.NameEquals("isInternationalB2B") && isB2B is null && fact.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) isB2B = fact.Value.GetBoolean();
                        else if (fact.NameEquals("requiredFields") && fields is null && fact.Value.ValueKind == JsonValueKind.Object)
                        {
                            fields = new(StringComparer.Ordinal);
                            foreach (var requirement in fact.Value.EnumerateObject())
                                if (!allowed.Contains(requirement.Name) || requirement.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) || !fields.TryAdd(requirement.Name, requirement.Value.GetBoolean())) throw new InvalidDataException("Unknown, invalid or duplicate legal field obligation.");
                        }
                        else if (fact.NameEquals("occurrences2026Complete") && complete2026 is null && fact.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) complete2026 = fact.Value.GetBoolean();
                        else if (fact.NameEquals("occurrences2027Complete") && complete2027 is null && fact.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) complete2027 = fact.Value.GetBoolean();
                        else if (fact.NameEquals("requiredOccurrences") && occurrences is null && fact.Value.ValueKind == JsonValueKind.Array)
                        {
                            occurrences = new();
                            foreach (var occurrence in fact.Value.EnumerateArray())
                            {
                                if (occurrences.Count >= 10000 || occurrence.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid legal occurrence.");
                                string? occurrenceField = null;
                                int? occurrenceIndex = null, subIndex = null;
                                foreach (var part in occurrence.EnumerateObject())
                                {
                                    if (part.NameEquals("field") && occurrenceField is null && part.Value.ValueKind == JsonValueKind.String) occurrenceField = part.Value.GetString();
                                    else if (part.NameEquals("index") && occurrenceIndex is null && part.Value.ValueKind == JsonValueKind.Number && part.Value.TryGetInt32(out var n) && n is >= 0 and < 10000) occurrenceIndex = n;
                                    else if (part.NameEquals("subIndex") && subIndex is null && part.Value.ValueKind == JsonValueKind.Number && part.Value.TryGetInt32(out var m) && m is >= 0 and < 10000) subIndex = m;
                                    else throw new InvalidDataException("Unknown, invalid or duplicate occurrence field.");
                                }
                                var valid = occurrenceField is "TT-26" or "TT-27" or "TT-30" or "TG-16" or "TG-17" or "TG-18" or "TT-58" or "TT-59" or "TT-31" or "TG-20" or "TG-21" or "TG-24" or "TT-61" or "TT-61-0" or "TT-61-1";
                                var indexed = occurrenceField is not ("TG-16" or "TG-17" or "TG-18");
                                var subIndexed = occurrenceField is "TT-61" or "TT-61-0" or "TT-61-1";
                                var value = new FrenchReportingLegalOccurrence(occurrenceField!, occurrenceIndex, subIndex);
                                if (!valid || indexed != (occurrenceIndex is not null) || subIndexed != (subIndex is not null) || occurrences.Contains(value)) throw new InvalidDataException("Invalid or duplicate occurrence selector.");
                                occurrences.Add(value);
                            }
                        }
                        else throw new InvalidDataException("Unknown, invalid or duplicate legal field fact.");
                    }
                    if ((isB2B is null && fields is null && complete2026 is null && complete2027 is null && occurrences is null) || !groups.TryAdd(index, new FrenchReportingLegalFieldsContext(isB2B, fields) { Occurrences2026Complete = complete2026, Occurrences2027Complete = complete2027, RequiredOccurrences = occurrences })) throw new InvalidDataException("Empty or duplicate legal field group.");
                }
            }
            else throw new InvalidDataException("Unknown, invalid or duplicate legal field evidence.");
        }
        if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || groups is null) throw new InvalidDataException("Legal field evidence is incomplete.");
        return new FrenchReportingLegalFieldsEvidence(hash, groups);
    }

    internal static FrenchReportingForeignEvidence ReadReportingForeign(string path)
    {
        using var document = JsonDocument.Parse(ReadInput(path, 1_000_000), new JsonDocumentOptions { MaxDepth = 6 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Foreign identity evidence must be an object.");
        string? hash = null;
        Dictionary<int, FrenchReportingForeignContext>? groups = null;
        Dictionary<string, bool>? registryMatches = null;
        foreach (var field in document.RootElement.EnumerateObject())
        {
            if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
            else if (field.NameEquals("byGroup") && groups is null && field.Value.ValueKind == JsonValueKind.Object)
            {
                groups = new();
                foreach (var entry in field.Value.EnumerateObject())
                {
                    if (groups.Count >= 10000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 || entry.Value.ValueKind != JsonValueKind.Object)
                        throw new InvalidDataException("Invalid foreign identity group.");
                    FrenchReportingForeignParty? seller = null, buyer = null;
                    foreach (var party in entry.Value.EnumerateObject())
                    {
                        if (party.Value.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid foreign identity party.");
                        string? country = null, name = null;
                        foreach (var fact in party.Value.EnumerateObject())
                        {
                            if (fact.Value.ValueKind != JsonValueKind.String) throw new InvalidDataException("Foreign identity facts must be strings.");
                            if (fact.NameEquals("country") && country is null) country = fact.Value.GetString();
                            else if (fact.NameEquals("legalName") && name is null) name = fact.Value.GetString();
                            else throw new InvalidDataException("Unknown or duplicate foreign identity fact.");
                        }
                        if (country is null || country.Length != 2 || country.Any(c => c is < 'A' or > 'Z') || string.IsNullOrWhiteSpace(name))
                            throw new InvalidDataException("Foreign identity party is incomplete.");
                        var value = new FrenchReportingForeignParty(country, name);
                        if (party.NameEquals("seller") && seller is null) seller = value;
                        else if (party.NameEquals("buyer") && buyer is null) buyer = value;
                        else throw new InvalidDataException("Unknown or duplicate foreign identity party.");
                    }
                    if ((seller is null && buyer is null) || !groups.TryAdd(index, new FrenchReportingForeignContext(seller, buyer)))
                        throw new InvalidDataException("Empty or duplicate foreign identity group.");
                }
            }
            else if (field.NameEquals("registryMatches") && registryMatches is null && field.Value.ValueKind == JsonValueKind.Object)
            {
                registryMatches = new(StringComparer.Ordinal);
                foreach (var entry in field.Value.EnumerateObject())
                    if (registryMatches.Count >= 10000 || !(entry.Name.StartsWith("0228:", StringComparison.Ordinal) || entry.Name.StartsWith("0229:", StringComparison.Ordinal)) ||
                        entry.Name.Length <= 5 || entry.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) || !registryMatches.TryAdd(entry.Name, entry.Value.GetBoolean()))
                        throw new InvalidDataException("Unknown, invalid or duplicate foreign registry fact.");
            }
            else throw new InvalidDataException("Unknown, invalid or duplicate foreign identity evidence field.");
        }
        if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || groups is null)
            throw new InvalidDataException("Foreign identity evidence is incomplete.");
        return new FrenchReportingForeignEvidence(hash, groups) { RegistryMatches = registryMatches };
    }

    internal static FrenchReportingInvoiceContextEvidence ReadReportingInvoiceContext(string path)
    {
        using var document = JsonDocument.Parse(ReadInput(path, 1_000_000), new JsonDocumentOptions { MaxDepth = 5 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invoice context evidence must be an object.");
        string? hash = null;
        Dictionary<int, FrenchReportingInvoiceContext>? groups = null;
        foreach (var field in document.RootElement.EnumerateObject())
        {
            if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
            else if (field.NameEquals("byGroup") && groups is null && field.Value.ValueKind == JsonValueKind.Object)
            {
                groups = new();
                foreach (var entry in field.Value.EnumerateObject())
                {
                    if (groups.Count >= 10000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 || entry.Value.ValueKind != JsonValueKind.Object)
                        throw new InvalidDataException("Invalid invoice context group.");
                    bool? deposit = null, opted = null, required = null;
                    foreach (var fact in entry.Value.EnumerateObject())
                    {
                        if (fact.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new InvalidDataException("Invoice context facts must be boolean.");
                        if (fact.NameEquals("depositDateKnownAndDifferent") && deposit is null) deposit = fact.Value.GetBoolean();
                        else if (fact.NameEquals("sellerOptedForDebits") && opted is null) opted = fact.Value.GetBoolean();
                        else if (fact.NameEquals("vatDueDateLegallyRequired") && required is null) required = fact.Value.GetBoolean();
                        else throw new InvalidDataException("Unknown or duplicate invoice context fact.");
                    }
                    if ((deposit is null && opted is null && required is null) || !groups.TryAdd(index, new FrenchReportingInvoiceContext(deposit, opted, required)))
                        throw new InvalidDataException("Empty or duplicate invoice context group.");
                }
            }
            else throw new InvalidDataException("Unknown, invalid or duplicate invoice context field.");
        }
        if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || groups is null)
            throw new InvalidDataException("Invoice context evidence is incomplete.");
        return new FrenchReportingInvoiceContextEvidence(hash, groups);
    }
}
