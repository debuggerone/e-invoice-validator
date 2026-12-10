// Combines participant and capability code lists for Peppol.

using System.Security.Cryptography;
using System.Text.Json;

namespace Peppol.Core;

/// <summary>Loads the pinned OpenPeppol eDelivery identifier lists, version 9.8.</summary>
public sealed record OpenPeppolCodeLists(PeppolParticipantRegistry Participants, PeppolCapabilityRegistry Capabilities)
{
    public static OpenPeppolCodeLists Load(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        using var participants = Read(directory, "Participant identifier schemes.json", "56286477c7758c4fa21b88e70592cd4b2e5e5e73a71e3238085a866dd20ad7b4");
        using var documents = Read(directory, "Document types.json", "588c1b3c05736253ae23695b49b9f7f388e477fe8e20d1e60f28b2056bd1ebc4");
        using var processes = Read(directory, "Processes.json", "dc28473a46be3894906ba49ced8a1504da0e393eab7c0c0a781b78315bb3b5c2");
        var schemes = Values(participants).Where(x => Text(x, "state") == "active" &&
            x.TryGetProperty("registrable", out var registerable) && registerable.ValueKind == JsonValueKind.True)
            .Select(x => Text(x, "iso6523")).Where(x => x.Length == 4 && x.All(char.IsAsciiDigit)).ToArray();
        var activeProcesses = Values(processes).Where(x => Text(x, "state") == "active")
            .Select(x => (Scheme: Text(x, "scheme"), Value: Text(x, "value"))).ToHashSet();
        var capabilities = new List<Capability>();
        foreach (var document in Values(documents))
        {
            var documentValue = Text(document, "value");
            var first = documentValue.IndexOf("::", StringComparison.Ordinal);
            var profile = documentValue.IndexOf("##", StringComparison.Ordinal);
            var last = documentValue.LastIndexOf("::", StringComparison.Ordinal);
            if (Text(document, "state") != "active" || Text(document, "scheme") != "busdox-docid-qns" ||
                document.TryGetProperty("abstract", out var abstractValue) && abstractValue.ValueKind == JsonValueKind.True ||
                first <= 0 || profile <= first + 2 || last <= profile + 2 || last + 2 >= documentValue.Length ||
                documentValue.Any(char.IsWhiteSpace) ||
                !document.TryGetProperty("process-ids", out var ids) || ids.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var process in ids.EnumerateArray())
            {
                var scheme = Text(process, "scheme");
                var value = Text(process, "value");
                if (scheme != "cenbii-procid-ubl" || !activeProcesses.Contains((scheme, value)))
                    continue;
                if (!value.Any(char.IsWhiteSpace))
                    capabilities.Add(new Capability(documentValue, value));
            }
        }
        return new OpenPeppolCodeLists(new PeppolParticipantRegistry(schemes, validatePublishedFormats: true), new PeppolCapabilityRegistry(capabilities));
    }

    private static JsonDocument Read(string directory, string name, string expectedHash)
    {
        using var stream = new FileStream(Path.Combine(directory, name), FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is <= 0 or > 5_000_000)
            throw new InvalidDataException("Invalid Peppol code list size.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var bytes = buffer.ToArray();
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Peppol code list hash mismatch: " + name);
        var document = JsonDocument.Parse(bytes);
        if (Text(document.RootElement, "version") != "9.8")
        {
            document.Dispose();
            throw new InvalidDataException("Unexpected Peppol code list version.");
        }
        return document;
    }

    private static IEnumerable<JsonElement> Values(JsonDocument document) => document.RootElement.GetProperty("values").EnumerateArray();
    private static string Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
}
