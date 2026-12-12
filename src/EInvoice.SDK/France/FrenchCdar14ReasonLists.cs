using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EInvoice.SDK.France;

/// <summary>Independently authenticated, explicitly complete FNFE 1.4 reason lists.</summary>
public sealed class FrenchCdar14ReasonLists
{
    private sealed record ListDefinition(string Source, string[] Values, bool Complete);
    private sealed record Descriptor(int SchemaVersion, string Standard, string Version, string SourceArchiveSha256,
        Dictionary<string, ListDefinition> Lists);
    private const string ArchiveHash = "8728ce11486d4aa6db24c6fd653ba0c655f0fc47f8d6f69b065f2922cc595467";
    private static readonly HashSet<string> Names = new(StringComparer.Ordinal)
        { "status200", "status206", "status207", "status208", "status210B2b", "status210B2g", "status213Emission", "status213Reception", "status221", "status501" };
    private readonly Dictionary<string, HashSet<string>> completeLists;

    private FrenchCdar14ReasonLists(Descriptor descriptor, string hash)
    {
        DescriptorSha256 = hash;
        completeLists = descriptor.Lists.Where(p => p.Value.Complete)
            .ToDictionary(p => p.Key, p => p.Value.Values.ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    public string DescriptorSha256 { get; }
    public bool HasList(string name) => completeLists.ContainsKey(name);
    public bool Contains(string name, string value) => completeLists.TryGetValue(name, out var list)
        ? list.Contains(value) : throw new InvalidOperationException("The requested 1.4 reason list is not authenticated as complete.");

    /// <summary>Checks descriptor identity and edition before using any list.</summary>
    public static FrenchCdar14ReasonLists Load(byte[] descriptor, string trustedSha256)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (descriptor.Length is 0 or > 16_000_000 || trustedSha256 is null || trustedSha256.Length != 64 || !trustedSha256.All(char.IsAsciiHexDigit))
            throw new InvalidDataException("Invalid French 1.4 reason-list descriptor identity.");
        var snapshot = (byte[])descriptor.Clone();
        var hash = SHA256.HashData(snapshot);
        if (!CryptographicOperations.FixedTimeEquals(hash, Convert.FromHexString(trustedSha256)))
            throw new InvalidDataException("French 1.4 reason-list descriptor identity mismatch.");
        using (var json = JsonDocument.Parse(snapshot, new JsonDocumentOptions { MaxDepth = 8 })) RejectDuplicates(json.RootElement);
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true };
        var definition = JsonSerializer.Deserialize<Descriptor>(snapshot, options) ?? throw new InvalidDataException("Missing 1.4 reason-list descriptor.");
        if (definition.SchemaVersion != 1 || definition.Standard != "afnor-xp-z12-012-cdar-reasons" || definition.Version != "1.4" ||
            !string.Equals(definition.SourceArchiveSha256, ArchiveHash, StringComparison.OrdinalIgnoreCase) ||
            definition.Lists is null || definition.Lists.Count is 0 or > 10)
            throw new InvalidDataException("The reason-list edition does not match the pinned 1.4 source.");
        foreach (var (name, list) in definition.Lists)
        {
            if (!Names.Contains(name) || list is null || !Uri.TryCreate(list.Source, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
                list.Values is null || list.Values.Length is 0 or > 10000 || list.Values.Any(v => string.IsNullOrWhiteSpace(v) || v.Length > 128) ||
                list.Values.Distinct(StringComparer.Ordinal).Count() != list.Values.Length)
                throw new InvalidDataException("Invalid 1.4 reason list or provenance.");
        }
        return new(definition, Convert.ToHexString(hash).ToLowerInvariant());
    }

    private static void RejectDuplicates(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate 1.4 reason-list property.");
                RejectDuplicates(property.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray()) RejectDuplicates(item);
    }
}
