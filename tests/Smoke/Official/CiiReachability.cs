// Analyzes CII fixture and rule reachability evidence.

using System.Text.Json;

namespace SmokeCases.Official;

internal static class CiiReachability
{
    internal static Dictionary<string, object> ForPackage(string root, string edition)
    {
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "manifest.json")));
        var pinned = manifest.RootElement.GetProperty("artifacts").EnumerateObject()
            .Select(a => a.Value.GetProperty("sha256").GetString()).ToHashSet(StringComparer.Ordinal);
        using var inventory = JsonDocument.Parse(File.ReadAllBytes(
            Path.Combine("docs", "validation", "inventories", "cii-pinned-rule-reachability.json")));
        var entry = inventory.RootElement.EnumerateArray().Single(e => e.GetProperty("edition").GetString() == edition);
        string Hash(string asset) => entry.GetProperty(asset).GetProperty("sha256").GetString()!;
        var result = new Dictionary<string, object>(StringComparer.Ordinal);
        if (!pinned.Contains(Hash("runtime")) || !pinned.Contains(Hash("schema")))
            return result;
        foreach (var rule in entry.GetProperty("rules").EnumerateObject())
            result.Add(rule.Name, new
            {
                status = rule.Value.GetProperty("status").GetString(),
                reason = rule.Value.GetProperty("reason").GetString(),
                sourceSha256 = Hash("source"),
                stylesheetSha256 = Hash("runtime"),
                schemaSha256 = Hash("schema")
            });
        return result;
    }
}
