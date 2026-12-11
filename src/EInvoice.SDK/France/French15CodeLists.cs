// Loads a caller-protected local descriptor of privately supplied AFNOR code lists.

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EInvoice.SDK.France;

/// <summary>Versioned code-list lookup. A match does not establish complete document conformance.</summary>
public sealed class French15CodeLists
{
    private sealed record Descriptor(int SchemaVersion, string Standard, string Version, string SourceArchiveSha256,
        Dictionary<string, string[]> Lists);
    private readonly IReadOnlyDictionary<string, HashSet<string>> lists;

    private French15CodeLists(Descriptor descriptor, string descriptorSha256)
    {
        DescriptorSha256 = descriptorSha256;
        SourceArchiveSha256 = descriptor.SourceArchiveSha256;
        lists = descriptor.Lists.ToDictionary(p => p.Key, p => p.Value.ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    public string DescriptorSha256 { get; }
    public string SourceArchiveSha256 { get; }
    public IReadOnlyCollection<string> ListNames => lists.Keys.ToArray();

    public bool HasList(string listName)
    {
        ArgumentNullException.ThrowIfNull(listName);
        return lists.ContainsKey(listName);
    }

    /// <summary>Loads descriptor bytes only after matching an independently protected SHA-256 digest.</summary>
    public static French15CodeLists Load(byte[] descriptorBytes, string trustedSha256)
    {
        ArgumentNullException.ThrowIfNull(descriptorBytes);
        if (descriptorBytes.Length is 0 or > 16_000_000 || trustedSha256 is null || trustedSha256.Length != 64 || !trustedSha256.All(char.IsAsciiHexDigit))
            throw new InvalidDataException("Invalid code-list descriptor or identity.");
        var snapshot = (byte[])descriptorBytes.Clone();
        var digest = SHA256.HashData(snapshot);
        if (!CryptographicOperations.FixedTimeEquals(digest, Convert.FromHexString(trustedSha256)))
            throw new InvalidDataException("Code-list descriptor identity mismatch.");
        using (var json = JsonDocument.Parse(snapshot, new JsonDocumentOptions { MaxDepth = 8 }))
            RejectDuplicateProperties(json.RootElement);
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
        var descriptor = JsonSerializer.Deserialize<Descriptor>(snapshot, options) ?? throw new InvalidDataException("Missing code-list descriptor.");
        if (descriptor.SchemaVersion != 1 || descriptor.Standard != "afnor-xp-z12-012" || descriptor.Version != "1.5" ||
            descriptor.SourceArchiveSha256 is null || descriptor.SourceArchiveSha256.Length != 64 || !descriptor.SourceArchiveSha256.All(char.IsAsciiHexDigit) ||
            descriptor.Lists is null || descriptor.Lists.Count is 0 or > 100)
            throw new InvalidDataException("Invalid French code-list metadata.");
        foreach (var (name, values) in descriptor.Lists)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 64 || values is null || values.Length is 0 or > 10_000 ||
                values.Any(v => string.IsNullOrWhiteSpace(v) || v.Length > 128) || values.Distinct(StringComparer.Ordinal).Count() != values.Length)
                throw new InvalidDataException("Invalid French code-list values.");
        }
        if (descriptor.Lists.TryGetValue("cdarReason213", out var allRejected) &&
            descriptor.Lists.TryGetValue("cdarReason213Emission", out var emitted) &&
            descriptor.Lists.TryGetValue("cdarReason213Reception", out var received) &&
            !allRejected.ToHashSet(StringComparer.Ordinal).SetEquals(emitted.Concat(received)))
            throw new InvalidDataException("Inconsistent rejected-status reason lists.");
        return new(descriptor, Convert.ToHexString(digest).ToLowerInvariant());
    }

    private static void RejectDuplicateProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate code-list descriptor property.");
                RejectDuplicateProperties(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) RejectDuplicateProperties(item);
    }

    /// <summary>Returns false for an unknown list or code; callers should identify the intended list explicitly.</summary>
    public bool Contains(string listName, string code)
    {
        ArgumentNullException.ThrowIfNull(listName);
        ArgumentNullException.ThrowIfNull(code);
        return lists.TryGetValue(listName, out var values) && values.Contains(code);
    }
}
