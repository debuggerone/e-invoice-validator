// Loads schemas and dependencies from verified rule assets.

using System.Net;
using System.Xml;
using System.Xml.Schema;

namespace EInvoice.Validation;

/// <summary>Loads schema dependencies only from checksum-verified files in a trusted local bundle.</summary>
public static class VerifiedSchemaLoader
{
    private static readonly System.Diagnostics.ActivitySource Timing = new("EInvoice.Validation.Runtime");
    public static XmlSchemaSet Load(string directory, RuleAssetManifest manifest, string entry, IReadOnlyList<string>? preloadedSchemas, IReadOnlyList<string>? trustedInternalDtdSchemas) =>
     Load(directory, manifest, entry, preloadedSchemas, trustedInternalDtdSchemas, null);
    public static XmlSchemaSet Load(string directory, RuleAssetManifest manifest, string entry, IReadOnlyList<string>? preloadedSchemas = null, IReadOnlyList<string>? trustedInternalDtdSchemas = null, IReadOnlyList<string>? declaredDependencies = null, IReadOnlyDictionary<string, string>? aliases = null)
    {
        return LoadSnapshot(directory, manifest, manifest.Capture(directory), entry, preloadedSchemas, trustedInternalDtdSchemas, declaredDependencies, aliases);
    }
    internal static XmlSchemaSet LoadSnapshot(string directory, RuleAssetManifest manifest, IReadOnlyDictionary<string, byte[]> snapshot, string entry, IReadOnlyList<string>? preloadedSchemas, IReadOnlyList<string>? trustedInternalDtdSchemas, IReadOnlyList<string>? declaredDependencies, IReadOnlyDictionary<string, string>? aliases = null)
    {
        var allowed = declaredDependencies is null ? manifest.Assets : manifest.Assets.Where(a => a.Path == entry || declaredDependencies.Contains(a.Path, StringComparer.Ordinal)).ToArray();
        if (declaredDependencies is not null && declaredDependencies.Any(path => !manifest.Assets.Any(a => a.Path == path)))
            throw new ArgumentException("Unknown schema dependency", nameof(declaredDependencies));
        var resolver = new BundleResolver(directory, allowed, snapshot, aliases);
        var schemas = new XmlSchemaSet { XmlResolver = resolver };
        // Some normative schemas import a namespace without schemaLocation.
        // Resolve those explicitly from the same verified bundle, never the network.
        schemas.ValidationEventHandler += (_, e) => throw e.Exception ?? new XmlSchemaException(e.Message);
        var internalDtd = new HashSet<string>(trustedInternalDtdSchemas ?? Array.Empty<string>(), StringComparer.Ordinal);
        if (internalDtd.Any(p => !(preloadedSchemas ?? Array.Empty<string>()).Contains(p, StringComparer.Ordinal)))
            throw new ArgumentException("Internal DTD opt-in is restricted to explicitly preloaded schemas");
        void Add(string path)
        {
            var uri = resolver.ResolveUri(null, path);
            using var stream = (Stream)resolver.GetEntity(uri, null, typeof(Stream));
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = internalDtd.Contains(path) ? DtdProcessing.Parse : DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersFromEntities = 100_000, MaxCharactersInDocument = 20_000_000 }, uri.AbsoluteUri);
            schemas.Add(null, reader);
        }
        foreach (var path in preloadedSchemas ?? Array.Empty<string>())
            Add(path);
        Add(entry);
        using var measuredStage = Timing.StartActivity("schema.compile");
        schemas.Compile();
        schemas.XmlResolver = null;
        return schemas;
    }

    private sealed class BundleResolver : System.Xml.XmlResolver
    {
        private readonly Uri root;
        private readonly Dictionary<string, byte[]> allowed;
        private readonly Dictionary<string, Uri> aliases;
        public BundleResolver(string directory, IReadOnlyList<RuleAsset> assets, IReadOnlyDictionary<string, byte[]> snapshot, IReadOnlyDictionary<string, string>? schemaAliases)
        {
            var full = Path.GetFullPath(directory);
            root = new Uri(Path.TrimEndingDirectorySeparator(full) + Path.DirectorySeparatorChar);
            allowed = assets.ToDictionary(x => new Uri(root, x.Path).AbsoluteUri, x => snapshot[x.Path], StringComparer.Ordinal);
            aliases = new Dictionary<string, Uri>(StringComparer.Ordinal);
            foreach (var (alias, target) in schemaAliases ?? new Dictionary<string, string>())
            {
                var source = new Uri(root, alias);
                var destination = new Uri(root, target);
                if (!source.IsFile || !destination.IsFile || !source.AbsoluteUri.StartsWith(root.AbsoluteUri, StringComparison.Ordinal) ||
                    allowed.ContainsKey(source.AbsoluteUri) || !allowed.ContainsKey(destination.AbsoluteUri) || !aliases.TryAdd(source.AbsoluteUri, destination))
                    throw new ArgumentException("Invalid schema alias", nameof(schemaAliases));
            }
        }
        public override ICredentials? Credentials
        {
            set
            {
            }
        }
        public override Uri ResolveUri(Uri? baseUri, string? relativeUri)
        {
            if (string.IsNullOrWhiteSpace(relativeUri))
                throw new XmlException("Missing schema location");
            var result = new Uri(baseUri ?? root, relativeUri);
            if (aliases.TryGetValue(result.AbsoluteUri, out var canonical)) result = canonical;
            if (!result.IsFile || !allowed.ContainsKey(result.AbsoluteUri))
                throw new XmlException("Schema dependency not in verified bundle");
            return result;
        }
        public override object GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
        {
            if (!allowed.TryGetValue(absoluteUri.AbsoluteUri, out var bytes) || !absoluteUri.IsFile)
                throw new XmlException("Unverified schema dependency");
            if (ofObjectToReturn is not null && ofObjectToReturn != typeof(Stream))
                throw new XmlException("Unsupported schema resource type");
            return new MemoryStream(bytes, false);
        }
    }
}
