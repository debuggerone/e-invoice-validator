using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;
using EInvoice.SDK.RuleUpdates;
using EInvoice.SDK.France;
using static CliFiles;

internal static class CdarInputs
{
    internal static FrenchCdar15ReasonEvidence ReadCdarReasonEvidence(string path)
    {
        using var document = JsonDocument.Parse(ReadInput(path, 1_000_000), new JsonDocumentOptions { MaxDepth = 5 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Reason evidence must be an object.");
        string? hash = null;
        List<FrenchCdar15ReasonEventEvidence>? entries = null;
        var topFields = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in document.RootElement.EnumerateObject())
        {
            if (!topFields.Add(field.Name)) throw new InvalidDataException("Duplicate reason evidence property.");
            if (field.NameEquals("inputSha256") && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
            else if (field.NameEquals("events") && field.Value.ValueKind == JsonValueKind.Array)
            {
                entries = [];
                var keys = new HashSet<(string, string, string)>();
                foreach (var item in field.Value.EnumerateArray())
                {
                    if (entries.Count >= 10000 || item.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid reason event.");
                    var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                    foreach (var property in item.EnumerateObject())
                        if (!fields.TryAdd(property.Name, property.Value)) throw new InvalidDataException("Duplicate reason event property.");
                    string Required(string name) => fields.Remove(name, out var value) && value.ValueKind == JsonValueKind.String &&
                        value.GetString() is { Length: > 0 and <= 256 } text && !string.IsNullOrWhiteSpace(text)
                        ? text : throw new InvalidDataException("Invalid reason event " + name + ".");
                    bool? Optional(string name)
                    {
                        if (!fields.Remove(name, out var value)) return null;
                        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new InvalidDataException("Invalid reason event " + name + ".");
                        return value.GetBoolean();
                    }
                    string? OptionalString(string name)
                    {
                        if (!fields.Remove(name, out var value)) return null;
                        if (value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: > 0 and <= 256 } text || string.IsNullOrWhiteSpace(text))
                            throw new InvalidDataException("Invalid reason event " + name + ".");
                        return text;
                    }
                    IReadOnlyList<string>? OptionalCodes(string name)
                    {
                        if (!fields.Remove(name, out var value)) return null;
                        if (value.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Invalid reason event " + name + ".");
                        var values = new List<string>();
                        var unique = new HashSet<string>(StringComparer.Ordinal);
                        foreach (var codeElement in value.EnumerateArray())
                        {
                            if (values.Count >= 10000 || codeElement.ValueKind != JsonValueKind.String || codeElement.GetString() is not { Length: > 0 and <= 128 } code ||
                                string.IsNullOrWhiteSpace(code) || !unique.Add(code)) throw new InvalidDataException("Invalid reason event " + name + ".");
                            values.Add(code);
                        }
                        return values;
                    }
                    var reference = Required("referenceId");
                    var sequence = OptionalString("sequence") ?? "";
                    var reason = OptionalString("reasonCode") ?? "";
                    if (sequence.Length == 0 && reason.Length > 0) throw new InvalidDataException("Reason evidence requires a detail sequence.");
                    var anomaly = OptionalString("anomalyKind") switch
                    {
                        null => (FrenchCdarAnomalyKind?)null,
                        "functional" => FrenchCdarAnomalyKind.Functional,
                        "application" => FrenchCdarAnomalyKind.Application,
                        _ => throw new InvalidDataException("Invalid reason event anomalyKind.")
                    };
                    var anomalySource = OptionalString("anomalySource") switch
                    {
                        null => (FrenchCdarAnomalySource?)null,
                        "flow1" => FrenchCdarAnomalySource.Flow1,
                        "flow10" => FrenchCdarAnomalySource.Flow10,
                        "invoice-lifecycle-flow6" => FrenchCdarAnomalySource.InvoiceLifecycleFlow6,
                        "directory-flow13" => FrenchCdarAnomalySource.DirectoryFlow13,
                        "other" => FrenchCdarAnomalySource.Other,
                        _ => throw new InvalidDataException("Invalid reason event anomalySource.")
                    };
                    var entry = new FrenchCdar15ReasonEventEvidence(reference, sequence, reason,
                        Optional("orderProvidedBeforeInvoicing"), Optional("referenceIdentified"),
                        Optional("referenceContractuallyRequiredAndAbsent"), Optional("referenceIncorrect"),
                        Optional("recipientListedWithoutActivePlatform"), Optional("transmissionPrevented"),
                        Optional("senderIsB2gPlatform"), Optional("rejectedAtEmission"), Optional("invoiceIsB2g"))
                    {
                        EmittedByPublicPlatform = Optional("emittedByPublicPlatform"),
                        AddressedToPublicPlatform = Optional("addressedToPublicPlatform"),
                        IsCurrentStatus = Optional("isCurrentStatus"),
                        AnomalyKind = anomaly,
                        AnomalySource = anomalySource,
                        NoteSubjectCode = OptionalString("noteSubjectCode"),
                        LifecycleRefersToInvoice = Optional("lifecycleRefersToInvoice"),
                        ErrorMessageMatchesSubject = Optional("errorMessageMatchesSubject"),
                        DirectorySubjectIdentifiesIteration = Optional("directorySubjectIdentifiesIteration"),
                        DirectoryContentIdentifiesFieldAndRule = Optional("directoryContentIdentifiesFieldAndRule"),
                        DirectoryMessageIncludedWhenAvailable = Optional("directoryMessageIncludedWhenAvailable"),
                        SubjectIdentifiesInvalidFiles = Optional("subjectIdentifiesInvalidFiles"),
                        SenderReasonPolicyId = OptionalString("senderReasonPolicyId"),
                        SenderAllowedReasonCodes = OptionalCodes("senderAllowedReasonCodes"),
                        SenderReasonListComplete = Optional("senderReasonListComplete")
                    };
                    if (fields.Count != 0 || !keys.Add((reference, sequence, reason))) throw new InvalidDataException("Unknown or duplicate reason event.");
                    entries.Add(entry);
                }
            }
            else throw new InvalidDataException("Unknown or invalid reason evidence property.");
        }
        if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || entries is null) throw new InvalidDataException("Invalid reason evidence identity.");
        return new FrenchCdar15ReasonEvidence(hash, entries);
    }

    internal static IReadOnlyDictionary<int, FrenchCdarTransportEvidence15> ReadCdarTransportEvidence(string path)
    {
        var bytes = ReadInput(path, 1_000_000);
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Transport evidence must be a JSON object.");
        var entries = new Dictionary<int, FrenchCdarTransportEvidence15>();
        foreach (var item in document.RootElement.EnumerateObject())
        {
            if (entries.Count >= 10_000 || !int.TryParse(item.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var position) ||
                position <= 0 || item.Name != position.ToString(CultureInfo.InvariantCulture) || item.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Invalid transport evidence position.");
            bool? envelope = null;
            string? file = null, sbdh = null;
            var fields = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in item.Value.EnumerateObject())
            {
                if (!fields.Add(field.Name)) throw new InvalidDataException("Duplicate transport evidence field.");
                if (field.NameEquals("hasSbdhEnvelope") && (field.Value.ValueKind is JsonValueKind.True or JsonValueKind.False))
                    envelope = field.Value.GetBoolean();
                else if (field.NameEquals("originalFileName") && field.Value.ValueKind == JsonValueKind.String) file = field.Value.GetString();
                else if (field.NameEquals("sbdhInstanceId") && field.Value.ValueKind == JsonValueKind.String) sbdh = field.Value.GetString();
                else throw new InvalidDataException("Unknown or invalid transport evidence field.");
            }
            if ((file?.Length ?? 0) > 10_000 || (sbdh?.Length ?? 0) > 10_000 || !entries.TryAdd(position, new(envelope, file, sbdh)))
                throw new InvalidDataException("Invalid or duplicate transport evidence.");
        }
        return entries;
    }

    internal static IReadOnlyDictionary<int, FrenchCdarInvoiceEvidence15> ReadCdarInvoiceEvidence(string path)
    {
        var bytes = ReadInput(path, 1_000_000);
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invoice evidence must be a JSON object.");
        var entries = new Dictionary<int, FrenchCdarInvoiceEvidence15>();
        foreach (var item in document.RootElement.EnumerateObject())
        {
            if (entries.Count >= 10_000 || !int.TryParse(item.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var position) ||
                position <= 0 || item.Name != position.ToString(CultureInfo.InvariantCulture) || item.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Invalid invoice evidence position.");
            DateOnly? date = null;
            string? seller = null;
            var fields = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in item.Value.EnumerateObject())
            {
                if (!fields.Add(field.Name) || field.Value.ValueKind != JsonValueKind.String) throw new InvalidDataException("Duplicate or invalid invoice evidence field.");
                if (field.NameEquals("issueDate") && DateOnly.TryParseExact(field.Value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) date = parsed;
                else if (field.NameEquals("sellerLegalIdentifier")) seller = field.Value.GetString();
                else throw new InvalidDataException("Unknown or invalid invoice evidence field.");
            }
            if ((seller?.Length ?? 0) > 256 || !entries.TryAdd(position, new(date, seller))) throw new InvalidDataException("Invalid or duplicate invoice evidence.");
        }
        return entries;
    }

    internal static IReadOnlyDictionary<string, bool> ReadCdarParisEvidence(string path)
    {
        var bytes = ReadInput(path, 1_000_000);
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 2 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Timestamp evidence must be a JSON object.");
        var entries = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var item in document.RootElement.EnumerateObject())
            if (entries.Count >= 10_000 || item.Name.Length is 0 or > 100 || item.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                !entries.TryAdd(item.Name, item.Value.GetBoolean())) throw new InvalidDataException("Invalid or duplicate timestamp evidence.");
        return entries;
    }

    internal static byte[] ReadCdarContextJson(string path)
    {
        var bytes = ReadInput(path, 1_000_000);
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
        static void Check(JsonElement value)
        {
            if (value.ValueKind == JsonValueKind.Object)
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var field in value.EnumerateObject())
                {
                    if (!names.Add(field.Name)) throw new InvalidDataException("Duplicate CDAR context field.");
                    Check(field.Value);
                }
            }
            else if (value.ValueKind == JsonValueKind.Array) foreach (var item in value.EnumerateArray()) Check(item);
        }
        Check(document.RootElement);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("CDAR context must be an object.");
        foreach (var property in new[] { "references", "priorByReference" })
        if (document.RootElement.TryGetProperty(property, out var references) && references.ValueKind == JsonValueKind.Object)
            foreach (var item in references.EnumerateObject())
                if (!int.TryParse(item.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var position) || position <= 0 ||
                    item.Name != position.ToString(CultureInfo.InvariantCulture)) throw new InvalidDataException("Invalid CDAR reference position.");
        return bytes;
    }

    internal static JsonSerializerOptions CdarContextOptions()
    {
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true, MaxDepth = 8 };
        options.Converters.Add(new JsonStringEnumConverter<FrenchStatusSubject>(allowIntegerValues: false));
        options.Converters.Add(new ReadOnlyStringSetJsonConverter());
        return options;
    }

    internal static FrenchCdarReferenceEvidence15 ReadCdarReferenceContext(string path)
    {
        var evidence = JsonSerializer.Deserialize<FrenchCdarReferenceEvidence15>(ReadCdarContextJson(path), CdarContextOptions())
            ?? throw new InvalidDataException("Missing CDAR reference evidence.");
        if (evidence.InputSha256 is not { Length: 64 } || !evidence.InputSha256.All(char.IsAsciiHexDigit) ||
            evidence.References is null || evidence.References.Count > 10_000 || !Enum.IsDefined(evidence.Subject))
            throw new InvalidDataException("Invalid CDAR reference evidence.");
        return evidence;
    }

    internal static FrenchCdarPlatformEvidence15 ReadCdarPlatformContext(string path)
    {
        var evidence = JsonSerializer.Deserialize<FrenchCdarPlatformEvidence15>(ReadCdarContextJson(path), CdarContextOptions())
            ?? throw new InvalidDataException("Missing CDAR platform evidence.");
        if (evidence.InputSha256 is not { Length: 64 } || !evidence.InputSha256.All(char.IsAsciiHexDigit) ||
            evidence.SenderPlatformId is not { Length: 4 } || !evidence.SenderPlatformId.All(char.IsAsciiDigit))
            throw new InvalidDataException("Invalid CDAR platform evidence.");
        return evidence;
    }
}
