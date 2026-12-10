// Caches verified schema sets for portable rule packages.

using System.Text.Json;
using System.Xml.Schema;

namespace EInvoice.Validation;

// Only portable-package registration may use this cache: its sets never escape
// the registry. The public VerifiedSchemaLoader.Load still returns uncached sets.
internal static class VerifiedSchemaCache
{
    private const int Capacity = 8;
    private static readonly object Gate = new();
    private static readonly Dictionary<string, Lazy<XmlSchemaSet>> Entries = new(StringComparer.Ordinal);
    private static readonly LinkedList<string> Recency = new();
    private static long generation;

    internal static void Invalidate()
    {
        lock (Gate)
        {
            generation++;
            Entries.Clear();
            Recency.Clear();
        }
    }

    internal static XmlSchemaSet Get(string root, RuleAssetManifest manifest, string entry,
        string[] preloaded, string[] internalDtd, string[] dependencies, IReadOnlyDictionary<string, byte[]> snapshot)
    {
        // The caller supplies the same verified snapshot used for the entire package.
        var identity = JsonSerializer.Serialize(new
        {
            Root = Path.GetFullPath(root),
            manifest.Version,
            manifest.Source,
            manifest.License,
            Assets = manifest.Assets.OrderBy(x => x.Path, StringComparer.Ordinal),
            Entry = entry,
            Preloaded = preloaded,
            InternalDtd = internalDtd,
            Dependencies = dependencies,
            Runtime = typeof(XmlSchemaSet).Assembly.FullName,
            Policy = "verified-local-schema-v1"
        });
        Lazy<XmlSchemaSet> item;
        string key;
        lock (Gate)
        {
            key = generation.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + identity;
            if (!Entries.TryGetValue(key, out item!))
            {
                item = new Lazy<XmlSchemaSet>(() => VerifiedSchemaLoader.LoadSnapshot(root, manifest, snapshot, entry, preloaded, internalDtd, dependencies), LazyThreadSafetyMode.ExecutionAndPublication);
                while (Entries.Count >= Capacity)
                {
                    var oldest = Recency.First!.Value;
                    Recency.RemoveFirst();
                    Entries.Remove(oldest);
                }
                Entries.Add(key, item);
            }
            else
                Recency.Remove(key);
            Recency.AddLast(key);
        }
        try
        {
            return item.Value;
        }
        catch
        {
            lock (Gate)
            if (Entries.TryGetValue(key, out var current) && ReferenceEquals(current, item))
            {
                Entries.Remove(key);
                Recency.Remove(key);
            }
            throw;
        }
    }
}
