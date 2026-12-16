// Executes trusted Schematron stylesheets using Saxon.

using System.Xml;
using System.Xml.Linq;
using Saxon.Api;

namespace EInvoice.Validation;

/// <summary>Executes precompiled Schematron XSLT from trusted local rule assets only.</summary>
public sealed class SaxonSchematron : IVerifiedSchematron, ISnapshotSchematron, IBoundedSchematron
{
    private sealed class BoundedOutput : MemoryStream
    {
        private readonly long Limit;
        public BoundedOutput(long limit)
        {
            Limit = limit;
        }
        private void Ensure(int count)
        {
            if (count < 0 || Position > Limit - count)
                throw new InvalidDataException("SVRL output exceeds byte limit");
        }
        public override void Write(byte[] buffer, int offset, int count)
        {
            Ensure(count);
            base.Write(buffer, offset, count);
        }
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Ensure(buffer.Length);
            base.Write(buffer);
        }
        public override void WriteByte(byte value)
        {
            Ensure(1);
            base.WriteByte(value);
        }
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Ensure(count);
            return base.WriteAsync(buffer, offset, count, cancellationToken);
        }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Ensure(buffer.Length);
            return base.WriteAsync(buffer, cancellationToken);
        }
        public override void SetLength(long value)
        {
            if (value > Limit)
                throw new InvalidDataException("SVRL output exceeds byte limit");
            base.SetLength(value);
        }
    }
    private sealed record Prepared(Processor Processor, XsltExecutable Stylesheet, Func<Uri, byte[]> Resolve);
    private static readonly System.Diagnostics.ActivitySource Timing = new("EInvoice.Schematron");
    private static readonly object CacheGate = new();
    private static readonly Dictionary<string, Lazy<Prepared>> Cache = new(StringComparer.Ordinal);
    private static readonly LinkedList<string> CacheOrder = new();
    private const int CacheCapacity = 8;
    private static long cacheGeneration;

    private readonly Dictionary<string, (long Generation, Prepared Prepared)>? batchSnapshots;
    private readonly Dictionary<string, Prepared> immutableSnapshots = new(StringComparer.Ordinal);
    // These keys are private package-owned dictionaries, never exposed to
    // callers. Public EvaluateSnapshot continues to copy and hash every call.
    private readonly Dictionary<IReadOnlyDictionary<string, byte[]>, (string Sheet, long Generation, Prepared Prepared)> ownedSnapshots =
        new(System.Collections.Generic.ReferenceEqualityComparer.Instance);
    private readonly object batchGate = new();
    private readonly int maxSvrlBytes = 40_000_000;
    private readonly XmlInputLimits inputLimits = new();
    public SaxonSchematron()
    {
    }
    /// <summary>Set a stricter per-execution SVRL byte limit than the default 40 MB hard cap.</summary>
    public SaxonSchematron(int maxSvrlBytes)
    {
        if (maxSvrlBytes < 1 || maxSvrlBytes > 40_000_000)
            throw new ArgumentOutOfRangeException(nameof(maxSvrlBytes));
        this.maxSvrlBytes = maxSvrlBytes;
    }

    /// <summary>Sets bounded output and XML input limits for this Schematron executor.</summary>
    public SaxonSchematron(int maxSvrlBytes, XmlInputLimits inputLimits) : this(maxSvrlBytes)
    {
        ArgumentNullException.ThrowIfNull(inputLimits);
        inputLimits.Validate();
        this.inputLimits = inputLimits;
    }
    private SaxonSchematron(bool batch)
    {
        if (batch)
            batchSnapshots = new(StringComparer.Ordinal);
    }
    public static SaxonSchematron ForVerifiedBatch() => new(true);

    /// <summary>Discard compiled stylesheets after a trust-policy or package change.</summary>
    public static void InvalidateCache()
    {
        lock (CacheGate)
        {
            cacheGeneration++;
            Cache.Clear();
            CacheOrder.Clear();
        }
    }

    /// <summary>Compile verified stylesheets ahead of validation without creating document state.</summary>
    public void Prewarm(string stylesheet, IReadOnlyDictionary<string, string> verifiedAssets) =>
        _ = Prepare(stylesheet, verifiedAssets);

    // The caller must already have authenticated these bytes against its manifest.
    // Copy them so subsequent mutation cannot change the compiled package.
    internal void PrewarmSnapshot(string stylesheet, IReadOnlyDictionary<string, byte[]> verifiedAssets) =>
        _ = PrepareOwnedSnapshot(stylesheet, verifiedAssets);

    private Prepared PrepareOwnedSnapshot(string stylesheet, IReadOnlyDictionary<string, byte[]> assets)
    {
        var sheet = new Uri(Path.GetFullPath(stylesheet)).AbsoluteUri;
        lock (batchGate)
        {
            long generation;
            lock (CacheGate)
                generation = cacheGeneration;
            if (ownedSnapshots.TryGetValue(assets, out var saved) && saved.Generation == generation && saved.Sheet == sheet)
                return saved.Prepared;
            // PrepareSnapshot owns and hashes a fresh copy. The package-owned
            // input cannot be mutated through public APIs or custom providers.
            var prepared = PrepareSnapshot(stylesheet, assets);
            lock (CacheGate)
            if (generation == cacheGeneration)
            {
                if (ownedSnapshots.Count >= CacheCapacity && !ownedSnapshots.ContainsKey(assets))
                    ownedSnapshots.Remove(ownedSnapshots.Keys.First());
                ownedSnapshots[assets] = (sheet, generation, prepared);
            }
            return prepared;
        }
    }

    private Prepared PrepareSnapshot(string stylesheet, IReadOnlyDictionary<string, byte[]> verifiedAssets)
    {
        var sheet = new Uri(Path.GetFullPath(stylesheet));
        if (verifiedAssets.Count is 0 or > 1024 || !verifiedAssets.ContainsKey(sheet.AbsoluteUri))
            throw new InvalidDataException("Verified stylesheet requires a bounded asset manifest including the principal stylesheet.");
        using var capture = Timing.StartActivity("snapshot.copy-and-hash");
        var bytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        long total = 0;
        foreach (var asset in verifiedAssets)
        {
            var uri = new Uri(asset.Key, UriKind.Absolute);
            if (!uri.IsFile || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.AbsoluteUri != asset.Key)
                throw new InvalidDataException("Canonical local stylesheet assets required.");
            if (asset.Value.Length > 64_000_000 || (total += asset.Value.Length) > 96_000_000)
                throw new InvalidDataException("Stylesheet assets exceed byte limit.");
            var copy = (byte[])asset.Value.Clone();
            bytes.Add(asset.Key, copy);
            hashes.Add(asset.Key, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(copy)).ToLowerInvariant());
        }
        long generation;
        lock (CacheGate)
            generation = cacheGeneration;
        var identity = generation.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + Identity(sheet, hashes);
        capture?.Stop();
        lock (batchGate)
        if (immutableSnapshots.TryGetValue(identity, out var saved))
            return saved;
        // A second SDK in the same process can reuse this exact verified closure.
        // Each validation still creates a fresh transformer and document state.
        var prepared = SharedCompilation("snapshot:" + identity, () =>
        {
            byte[] Resolve(Uri uri) => bytes.TryGetValue(uri.AbsoluteUri, out var file) ? file : throw new InvalidDataException("Resource is not a declared stylesheet dependency");
            var engine = ConfigureProcessor(Resolve);
            using var stream = new MemoryStream(bytes[sheet.AbsoluteUri], false);
            CheckStylesheet(bytes[sheet.AbsoluteUri], sheet, true);
            using var reader = XmlReader.Create(stream, ReaderSettings(), sheet.AbsoluteUri);
            using var compilation = Timing.StartActivity("xslt.compile");
            return new Prepared(engine, engine.NewXsltCompiler().Compile(reader), Resolve);
        });
        lock (batchGate)
        {
            if (immutableSnapshots.Count >= CacheCapacity && !immutableSnapshots.ContainsKey(identity))
                immutableSnapshots.Remove(immutableSnapshots.Keys.First());
            immutableSnapshots[identity] = prepared;
        }
        return prepared;
    }

    private static string Identity(Uri sheet, IReadOnlyDictionary<string, string> assets) =>
        System.Text.Json.JsonSerializer.Serialize(new
        {
            Sheet = sheet.AbsoluteUri,
            Assets = assets.OrderBy(p => p.Key, StringComparer.Ordinal),
            Engine = typeof(Processor).Assembly.FullName,
            Policy = "verified-local-no-dtd-v2"
        });

    private static Processor ConfigureProcessor(Func<Uri, byte[]> resolve)
    {
        var processor = new Processor();
        // Saxon's default collection finder can enumerate directories independently
        // of the resource resolver. No rule package declares collections today.
        processor.CollectionFinder = _ => throw new InvalidDataException("Stylesheet collections are prohibited");
        processor.SetProperty(Feature.DISABLE_XSL_EVALUATE, true);
        processor.SetResourceResolver(request =>
        {
            var uri = request.Uri;
            if (uri is null || !uri.IsAbsoluteUri || !uri.IsFile || uri.Query.Length != 0 || uri.Fragment.Length != 0)
                throw new InvalidDataException("Resource is not a declared stylesheet dependency");
            var bytes = resolve(uri);
            if (request.Nature == ResourceRequest.TEXT_NATURE)
                return request.Encoding is null
                ? new TextResource(new MemoryStream(bytes, false), uri)
                : new TextResource(new MemoryStream(bytes, false), request.Encoding, uri);
            CheckStylesheet(bytes, uri);
            var reader = XmlReader.Create(new MemoryStream(bytes, false), ReaderSettings(), uri.AbsoluteUri);
            return new XmlReaderResource(processor.NewDocumentBuilder(), reader);
        }, false);
        // SaxonCS documents ALLOWED_PROTOCOLS as not applicable. The resolver
        // must never return null, which would invoke direct URI resolution.
        return processor;
    }

    // SaxonCS has no configuration switch for fn:transform. Reject its
    // name and indirect function lookup before any module is compiled. This
    // deliberately conservative check also examines literal text and AVTs.
    // It supplements the runtime resolvers; it is not an XSLT sandbox.
    private static void CheckStylesheet(byte[] bytes, Uri uri, bool principal = false)
    {
        using var reader = XmlReader.Create(new MemoryStream(bytes, false), ReaderSettings(), uri.AbsoluteUri);
        if (reader.MoveToContent() != XmlNodeType.Element)
            throw new InvalidDataException("Invalid XML resource");
        bool stylesheet = reader.NamespaceURI == "http://www.w3.org/1999/XSL/Transform" &&
            reader.LocalName is "stylesheet" or "transform" or "package";
        if (!stylesheet)
        {
            // Simplified stylesheets are not supported, including in imports.
            if (principal || reader.GetAttribute("version", "http://www.w3.org/1999/XSL/Transform") is not null)
                throw new InvalidDataException("Unsupported stylesheet root");
            return;
        }
        // XML parsers may report one logical text node in several chunks,
        // including separate CDATA sections. Inspect their concatenation before
        // Saxon can coalesce and interpret expanded text as an XPath expression.
        var text = new System.Text.StringBuilder();
        void CheckText()
        {
            if (text.Length != 0 && UnsafeStylesheetText(text.ToString()))
                throw new InvalidDataException("Unsupported dynamic stylesheet capability");
            text.Clear();
        }
        do
        {
            if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
            {
                text.Append(reader.Value);
                continue;
            }
            CheckText();
            if (reader.NodeType == XmlNodeType.Element && reader.NamespaceURI == "http://www.w3.org/1999/XSL/Transform" &&
                reader.LocalName is "result-document" or "evaluate" or "use-package" or "import-schema")
                throw new InvalidDataException("Unsupported stylesheet capability");
            if (reader.NodeType == XmlNodeType.Element && reader.HasAttributes)
            {
                while (reader.MoveToNextAttribute())
                {
                    if (reader.Prefix != "xmlns" && reader.Name != "xmlns" && UnsafeStylesheetText(reader.Value))
                        throw new InvalidDataException("Unsupported dynamic stylesheet capability");
                }
                reader.MoveToElement();
            }
        } while (reader.Read());
        CheckText();
    }

    private static bool UnsafeStylesheetText(string value) =>
        System.Text.RegularExpressions.Regex.IsMatch(value,
            @"(?<![\p{L}\p{N}_.-])(transform|function-lookup|load-xquery-module)(?![\p{L}\p{N}_.-])",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static XmlReaderSettings ReaderSettings() => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = 20_000_000
    };

    private static byte[] ReadVerified(string path, string hash)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > 64_000_000)
            throw new InvalidDataException("Stylesheet asset exceeds byte limit");
        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1)
            throw new InvalidDataException("Stylesheet asset changed while reading");
        if (hash.Length != 64 || !hash.All(Uri.IsHexDigit) || !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(System.Security.Cryptography.SHA256.HashData(bytes), Convert.FromHexString(hash)))
            throw new InvalidDataException("Stylesheet asset checksum mismatch");
        return bytes;
    }

    public XDocument Evaluate(byte[] xml, string trustedStylesheet) => EvaluateCore(xml, trustedStylesheet, null);

    public XDocument Evaluate(byte[] xml, string trustedStylesheet, IReadOnlyDictionary<string, string> verifiedAssets) => EvaluateCore(xml, trustedStylesheet, verifiedAssets);

    private Prepared Prepare(string trustedStylesheet, IReadOnlyDictionary<string, string>? verifiedAssets)
    {
        var path = Path.GetFullPath(trustedStylesheet);
        var sheet = new Uri(path);
        if (verifiedAssets is null)
        {
            if (batchSnapshots is not null)
                throw new InvalidDataException("Verified batch requires a bounded asset manifest.");
            byte[] Resolve(Uri _) => throw new InvalidDataException("Resource is not a declared stylesheet dependency");
            var engine = ConfigureProcessor(Resolve);
            using var input = File.OpenRead(path);
            if (input.Length > 64_000_000)
                throw new InvalidDataException("Stylesheet asset exceeds byte limit");
            var bytes = new byte[checked((int)input.Length)];
            input.ReadExactly(bytes);
            if (input.ReadByte() != -1)
                throw new InvalidDataException("Stylesheet asset changed while reading");
            CheckStylesheet(bytes, sheet, true);
            using var stream = new MemoryStream(bytes, false);
            using var reader = XmlReader.Create(stream, ReaderSettings(), sheet.AbsoluteUri);
            return new Prepared(engine, engine.NewXsltCompiler().Compile(reader), Resolve);
        }
        var assets = verifiedAssets.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        if (assets.Count is 0 or > 1024 || !assets.ContainsKey(sheet.AbsoluteUri))
            throw new InvalidDataException("Verified stylesheet requires a bounded asset manifest including the principal stylesheet.");
        var identity = Identity(sheet, assets);
        if (batchSnapshots is not null)
        {
            lock (batchGate)
            {
                long generation;
                lock (CacheGate)
                    generation = cacheGeneration;
                if (batchSnapshots.TryGetValue(identity, out var saved) && saved.Generation == generation)
                    return saved.Prepared;
                var result = PrepareVerified(sheet, assets, identity);
                // If invalidation raced with compilation, do not preserve the old generation.
                lock (CacheGate)
                if (generation == cacheGeneration)
                {
                    if (batchSnapshots.Count >= 3 && !batchSnapshots.ContainsKey(identity))
                        batchSnapshots.Clear();
                    batchSnapshots[identity] = (generation, result);
                }
                return result;
            }
        }
        return PrepareVerified(sheet, assets, identity);
    }

    private static Prepared PrepareVerified(Uri sheet, Dictionary<string, string> assets, string identity)
    {
        long total = 0;
        foreach (var asset in assets)
        {
            var uri = new Uri(asset.Key, UriKind.Absolute);
            if (!uri.IsFile || uri.Query.Length != 0 || uri.Fragment.Length != 0)
                throw new InvalidDataException("Local stylesheet assets required.");
            if (asset.Value.Length != 64 || !asset.Value.All(Uri.IsHexDigit))
                throw new InvalidDataException("Invalid stylesheet digest");
            using var input = File.OpenRead(uri.LocalPath);
            long length = input.Length;
            if (length > 64_000_000)
                throw new InvalidDataException("Stylesheet asset exceeds byte limit");
            total += length;
            if (total > 96_000_000)
                throw new InvalidDataException("Stylesheet assets exceed byte limit.");
            var digest = System.Security.Cryptography.SHA256.HashData(input);
            if (input.Length != length || input.Position != length || !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(digest, Convert.FromHexString(asset.Value)))
                throw new InvalidDataException("Stylesheet asset checksum mismatch");
        }
        return SharedCompilation("file:" + identity, () =>
        {
            var bytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            long snapshotSize = 0;
            foreach (var asset in assets)
            {
                var file = ReadVerified(new Uri(asset.Key).LocalPath, asset.Value);
                snapshotSize += file.Length;
                if (snapshotSize > 96_000_000)
                    throw new InvalidDataException("Stylesheet assets exceed byte limit.");
                bytes.Add(asset.Key, file);
            }
            byte[] Resolve(Uri uri) => bytes.TryGetValue(uri.AbsoluteUri, out var file) ? file : throw new InvalidDataException("Resource is not a declared stylesheet dependency");
            var engine = ConfigureProcessor(Resolve);
            CheckStylesheet(bytes[sheet.AbsoluteUri], sheet, true);
            using var stream = new MemoryStream(bytes[sheet.AbsoluteUri], false);
            using var reader = XmlReader.Create(stream, ReaderSettings(), sheet.AbsoluteUri);
            return new Prepared(engine, engine.NewXsltCompiler().Compile(reader), Resolve);
        });
    }

    private static Prepared SharedCompilation(string identity, Func<Prepared> compile)
    {
        Lazy<Prepared> pending;
        lock (CacheGate)
        {
            var key = cacheGeneration.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + identity;
            if (!Cache.TryGetValue(key, out pending!))
            {
                pending = new Lazy<Prepared>(compile, System.Threading.LazyThreadSafetyMode.ExecutionAndPublication);
                while (Cache.Count >= CacheCapacity)
                {
                    var oldest = CacheOrder.First!.Value;
                    CacheOrder.RemoveFirst();
                    Cache.Remove(oldest);
                }
                Cache.Add(key, pending);
            }
            else
                CacheOrder.Remove(key);
            CacheOrder.AddLast(key);
        }
        try
        {
            return pending.Value;
        }
        catch
        {
            lock (CacheGate)
            {
                foreach (var pair in Cache.Where(p => ReferenceEquals(p.Value, pending)).ToArray())
                    Cache.Remove(pair.Key);
                var live = CacheOrder.Where(Cache.ContainsKey).ToArray();
                CacheOrder.Clear();
                foreach (var key in live)
                    CacheOrder.AddLast(key);
            }
            throw;
        }
    }

    internal XDocument EvaluateForValidation(byte[] xml, string stylesheet, IReadOnlyDictionary<string, string>? assets,
        int findingLimit) => EvaluateCore(xml, stylesheet, assets, findingLimit);

    public XDocument EvaluateSnapshot(byte[] xml, string stylesheet, IReadOnlyDictionary<string, byte[]> assets) =>
        EvaluateCore(xml, stylesheet, null, null, PrepareSnapshot(stylesheet, assets));

    internal XDocument EvaluateForValidationSnapshot(byte[] xml, string stylesheet, IReadOnlyDictionary<string, byte[]> assets,
        int findingLimit) => EvaluateCore(xml, stylesheet, null, findingLimit, PrepareOwnedSnapshot(stylesheet, assets));

    XDocument IBoundedSchematron.EvaluateForValidation(byte[] xml, string stylesheet, IReadOnlyDictionary<string, string>? assets, int findingLimit) =>
        EvaluateForValidation(xml, stylesheet, assets, findingLimit);

    XDocument IBoundedSchematron.EvaluateForValidationSnapshot(byte[] xml, string stylesheet, IReadOnlyDictionary<string, byte[]> assets, int findingLimit) =>
        EvaluateForValidationSnapshot(xml, stylesheet, assets, findingLimit);

    private XDocument EvaluateCore(byte[] xml, string trustedStylesheet,
        IReadOnlyDictionary<string, string>? verifiedAssets, int? findingLimit = null, Prepared? snapshot = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > inputLimits.MaxBytes) throw new InvalidDataException("XML input exceeds byte limit.");
        var prepared = snapshot ?? Prepare(trustedStylesheet, verifiedAssets);
        using var transform = Timing.StartActivity("xslt.evaluate");
        var processor = prepared.Processor;
        using var source = new MemoryStream(xml, writable: false);
        var inputSettings = ReaderSettings();
        inputSettings.MaxCharactersInDocument = inputLimits.MaxCharacters;
        using var inputReader = XmlReader.Create(source, inputSettings);
        var input = processor.NewDocumentBuilder().Build(inputReader);
        var transformer = prepared.Stylesheet.Load30();
        // SaxonCS 13 reported FOUT1170 for a declared XML-named asset through
        // the common resolver. Use the dedicated text resolver and never
        // delegate an unresolved request to direct I/O.
        transformer.TextResolver = request =>
        {
            var uri = request.Uri;
            if (uri is null || !uri.IsAbsoluteUri || !uri.IsFile || uri.Query.Length != 0 || uri.Fragment.Length != 0)
                throw new InvalidDataException("Resource is not a declared stylesheet dependency");
            var resource = prepared.Resolve(uri);
            return request.Encoding is null
                ? new TextResource(new MemoryStream(resource, false), uri)
                : new TextResource(new MemoryStream(resource, false), request.Encoding, uri);
        };
        transformer.ResultDocumentHandler = (_, _) => throw new InvalidDataException("Secondary stylesheet output is prohibited");
        transformer.GlobalContextItem = input;
        using var output = new BoundedOutput(maxSvrlBytes);
        var serializer = processor.NewSerializer();
        serializer.OutputStream = output;
        transformer.ApplyTemplates(input, serializer);

        // A separate read cursor also works when the serializer closes its cursor.
        if (!output.TryGetBuffer(out var bytes))
            throw new InvalidOperationException("SVRL buffer is unavailable");
        using var reportStream = new MemoryStream(bytes.Array!, bytes.Offset, bytes.Count, writable: false);
        using var reader = XmlReader.Create(reportStream, ReaderSettings());
        return findingLimit.HasValue ? ReadFindings(reader, findingLimit.Value) : XDocument.Load(reader);
    }

    private static XDocument ReadFindings(XmlReader reader, int limit)
    {
        const string svrl = "http://purl.oclc.org/dsdl/svrl";
        if (reader.MoveToContent() != XmlNodeType.Element)
            throw new XmlException("Missing SVRL root");
        var root = new XElement(XName.Get(reader.LocalName, reader.NamespaceURI));
        bool validRoot = root.Name == XName.Get("schematron-output", svrl);
        int retained = 0;
        reader.Read();
        while (!reader.EOF)
        {
            if (validRoot && retained < limit && reader.NodeType == XmlNodeType.Element &&
                reader.NamespaceURI == svrl && reader.LocalName is "failed-assert" or "successful-report")
            {
                // Keep the whole finding, including marked-up svrl:text and nested reports.
                root.Add(XNode.ReadFrom(reader));
                retained++;
            }
            else
                reader.Read();
        }
        return new XDocument(root);
    }
}
