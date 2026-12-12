// Loads independently authenticated code lists declared for the supplied FNFE 1.4 edition.
using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated list descriptor for selected French 1.4 reporting checks.</summary>
public sealed class FrenchReporting14CodeLists
{
    private sealed record ListDefinition(string Source, string[] Values, bool Complete);
    private sealed record Descriptor(int SchemaVersion, string Standard, string Version, string SourceArchiveSha256,
        Dictionary<string, ListDefinition> Lists);
    private const string ArchiveHash = "8728ce11486d4aa6db24c6fd653ba0c655f0fc47f8d6f69b065f2922cc595467";
    private readonly IReadOnlyDictionary<string, HashSet<string>> lists;
    private FrenchReporting14CodeLists(Descriptor descriptor, string hash)
    {
        DescriptorSha256 = hash;
        Sources = new ReadOnlyDictionary<string, string>(descriptor.Lists.ToDictionary(p => p.Key, p => p.Value.Source, StringComparer.Ordinal));
        Completeness = new ReadOnlyDictionary<string, bool>(descriptor.Lists.ToDictionary(p => p.Key, p => p.Value.Complete, StringComparer.Ordinal));
        lists = descriptor.Lists.ToDictionary(p => p.Key, p => p.Value.Values.ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
    }
    /// <summary>SHA-256 of the independently authenticated descriptor bytes.</summary>
    public string DescriptorSha256 { get; }
    /// <summary>Source URLs supplied and authenticated as part of the descriptor, indexed by list name.</summary>
    public IReadOnlyDictionary<string, string> Sources { get; }
    /// <summary>Caller-authenticated declaration of whether each list is complete for membership rejection.</summary>
    public IReadOnlyDictionary<string, bool> Completeness { get; }
    public bool IsComplete(string name) => Completeness.TryGetValue(name, out var complete) && complete;
    /// <summary>True only when a list is supplied and explicitly authenticated as complete.</summary>
    public bool HasList(string name) => lists.ContainsKey(name) && IsComplete(name);
    /// <summary>True when a list was supplied, including one not declared complete.</summary>
    public bool HasSuppliedList(string name) => lists.ContainsKey(name);
    /// <summary>Checks membership only in a list explicitly authenticated as complete.</summary>
    public bool Contains(string name, string value)
    {
        if (!HasList(name)) throw new InvalidOperationException("The requested 1.4 list is unavailable or not declared complete.");
        return lists[name].Contains(value);
    }

    /// <summary>Authenticates descriptor bytes and rejects metadata for a different source edition.</summary>
    public static FrenchReporting14CodeLists Load(byte[] descriptor, string trustedSha256)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (descriptor.Length is 0 or > 16_000_000 || trustedSha256 is null || trustedSha256.Length != 64 || !trustedSha256.All(char.IsAsciiHexDigit))
            throw new InvalidDataException("Invalid French 1.4 code-list descriptor identity.");
        var snapshot = (byte[])descriptor.Clone();
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(snapshot), Convert.FromHexString(trustedSha256)))
            throw new InvalidDataException("French 1.4 code-list descriptor identity mismatch.");
        using (var json = JsonDocument.Parse(snapshot, new JsonDocumentOptions { MaxDepth = 8 })) RejectDuplicates(json.RootElement);
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true };
        var definition = JsonSerializer.Deserialize<Descriptor>(snapshot, options) ?? throw new InvalidDataException("Missing French 1.4 code-list descriptor.");
        if (definition.SchemaVersion != 1 || definition.Standard != "afnor-xp-z12-012" || definition.Version != "1.4" ||
            !string.Equals(definition.SourceArchiveSha256, ArchiveHash, StringComparison.OrdinalIgnoreCase) || definition.Lists is null || definition.Lists.Count is 0 or > 4)
            throw new InvalidDataException("French 1.4 code-list edition does not match the pinned source.");
        foreach (var (name, list) in definition.Lists)
        {
            if (name is not ("currency" or "country" or "noteSubject" or "unit") || list is null ||
                !Uri.TryCreate(list.Source, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
                list.Values is null || list.Values.Length is 0 or > 10000 || list.Values.Any(v => string.IsNullOrWhiteSpace(v) || v.Length > 128) ||
                list.Values.Distinct(StringComparer.Ordinal).Count() != list.Values.Length)
                throw new InvalidDataException("Invalid French 1.4 code list or provenance.");
        }
        return new(definition, Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant());
    }

    private static void RejectDuplicates(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate French 1.4 descriptor property.");
                RejectDuplicates(property.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array) foreach (var item in value.EnumerateArray()) RejectDuplicates(item);
    }
}
