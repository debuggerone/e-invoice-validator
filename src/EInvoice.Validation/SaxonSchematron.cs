using System.Xml;
using System.Xml.Linq;
using Saxon.Api;

namespace EInvoice.Validation;

/// <summary>Executes precompiled Schematron XSLT from trusted local rule assets only.</summary>
public sealed class SaxonSchematron : IVerifiedSchematron
{
    private sealed class BoundedOutput : MemoryStream
    {
        private const long Limit=40_000_000;
        private void Ensure(int count) { if(count<0 || Position>Limit-count) throw new InvalidDataException("SVRL output exceeds byte limit"); }
        public override void Write(byte[] buffer,int offset,int count) { Ensure(count); base.Write(buffer,offset,count); }
        public override void Write(ReadOnlySpan<byte> buffer) { Ensure(buffer.Length); base.Write(buffer); }
        public override void WriteByte(byte value) { Ensure(1); base.WriteByte(value); }
        public override Task WriteAsync(byte[] buffer,int offset,int count,CancellationToken cancellationToken) { Ensure(count); return base.WriteAsync(buffer,offset,count,cancellationToken); }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer,CancellationToken cancellationToken=default) { Ensure(buffer.Length); return base.WriteAsync(buffer,cancellationToken); }
        public override void SetLength(long value) { if(value>Limit) throw new InvalidDataException("SVRL output exceeds byte limit"); base.SetLength(value); }
    }
    private readonly object gate = new();
    private sealed record Prepared(Processor Processor, XsltExecutable Stylesheet);
    private readonly Dictionary<string, Prepared>? snapshots;
    public SaxonSchematron() { }
    private SaxonSchematron(bool batch) { if (batch) snapshots = new(StringComparer.Ordinal); }

    /// <summary>Retain immutable, hash-verified stylesheet inputs for repeated validation of one trusted batch.</summary>
    public static SaxonSchematron ForVerifiedBatch() => new(true);

    private static Processor ConfigureProcessor(Func<Uri, byte[]> resolve)
    {
        var processor = new Processor();
        processor.SetResourceResolver(request => {
            var uri = request.Uri;
            if (uri is null || !uri.IsAbsoluteUri || !uri.IsFile || uri.Query.Length != 0 || uri.Fragment.Length != 0)
                throw new InvalidDataException("Resource is not a declared stylesheet dependency");
            var bytes = resolve(uri);
            if(request.Nature==ResourceRequest.TEXT_NATURE) return request.Encoding is null
                ? new TextResource(new MemoryStream(bytes,false),uri)
                : new TextResource(new MemoryStream(bytes,false),request.Encoding,uri);
            var reader=XmlReader.Create(new MemoryStream(bytes,false),ReaderSettings(),uri.AbsoluteUri);
            return new XmlReaderResource(processor.NewDocumentBuilder(),reader);
        }, false);
        processor.SetProperty("http://saxon.sf.net/feature/allowedProtocols", "file");
        return processor;
    }

    private static XmlReaderSettings ReaderSettings() => new()
    {
        DtdProcessing=DtdProcessing.Prohibit, XmlResolver=null, MaxCharactersInDocument=20_000_000
    };

    private static byte[] ReadVerified(string path,string hash)
    {
        using var stream=File.OpenRead(path);
        if(stream.Length>64_000_000) throw new InvalidDataException("Stylesheet asset exceeds byte limit");
        var bytes=new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        if(stream.ReadByte()!=-1) throw new InvalidDataException("Stylesheet asset changed while reading");
        if(hash.Length!=64 || !hash.All(Uri.IsHexDigit) || !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(System.Security.Cryptography.SHA256.HashData(bytes),Convert.FromHexString(hash)))
            throw new InvalidDataException("Stylesheet asset checksum mismatch");
        return bytes;
    }

    public XDocument Evaluate(byte[] xml, string trustedStylesheet) => EvaluateCore(xml,trustedStylesheet,null);

    public XDocument Evaluate(byte[] xml, string trustedStylesheet, IReadOnlyDictionary<string,string> verifiedAssets) => EvaluateCore(xml,trustedStylesheet,verifiedAssets);

    private XDocument EvaluateCore(byte[] xml, string trustedStylesheet, IReadOnlyDictionary<string,string>? verifiedAssets)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var path = Path.GetFullPath(trustedStylesheet);
        var sheet = new Uri(path);
        lock (gate)
        {
            var assets = verifiedAssets?.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            if (assets is not null && !assets.ContainsKey(sheet.AbsoluteUri))
                throw new InvalidDataException("Principal stylesheet is not verified");
            Prepared prepared;
            if (snapshots is not null)
            {
                if (assets is null || assets.Count is 0 or > 1024) throw new InvalidDataException("Verified batch requires a bounded asset manifest.");
                var key = System.Text.Json.JsonSerializer.Serialize(new { Sheet = sheet.AbsoluteUri, Assets = assets.OrderBy(p => p.Key, StringComparer.Ordinal) });
                if (!snapshots.TryGetValue(key, out var cached))
                {
                    var bytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                    long total = 0;
                    foreach (var asset in assets)
                    {
                        var uri = new Uri(asset.Key, UriKind.Absolute);
                        if (!uri.IsFile || uri.Query.Length != 0 || uri.Fragment.Length != 0) throw new InvalidDataException("Local batch assets required.");
                        var file = ReadVerified(uri.LocalPath, asset.Value);
                        total += file.Length;
                        if (total > 96_000_000) throw new InvalidDataException("Batch stylesheet assets exceed byte limit.");
                        bytes.Add(asset.Key, file);
                    }
                    var engine = ConfigureProcessor(uri => bytes.TryGetValue(uri.AbsoluteUri, out var file) ? file :
                        throw new InvalidDataException("Resource is not a declared stylesheet dependency"));
                    using var stream = new MemoryStream(bytes[sheet.AbsoluteUri], false);
                    using var reader = XmlReader.Create(stream, ReaderSettings(), sheet.AbsoluteUri);
                    cached = new Prepared(engine, engine.NewXsltCompiler().Compile(reader));
                    if (snapshots.Count >= 3) snapshots.Clear();
                    snapshots.Add(key, cached);
                }
                prepared = cached;
            }
            else
            {
                var engine = ConfigureProcessor(uri => assets is not null && assets.TryGetValue(uri.AbsoluteUri, out var hash)
                    ? ReadVerified(uri.LocalPath, hash) : throw new InvalidDataException("Resource is not a declared stylesheet dependency"));
                using Stream stream = assets is null ? File.OpenRead(path) : new MemoryStream(ReadVerified(path, assets[sheet.AbsoluteUri]), false);
                using var sheetReader = XmlReader.Create(stream, ReaderSettings(), sheet.AbsoluteUri);
                prepared = new Prepared(engine, engine.NewXsltCompiler().Compile(sheetReader));
            }
            var processor = prepared.Processor;
            using var source = new MemoryStream(xml, writable: false);
            using var inputReader = XmlReader.Create(source, ReaderSettings());
            var input = processor.NewDocumentBuilder().Build(inputReader);
            var transformer = prepared.Stylesheet.Load30();
            transformer.ResultDocumentHandler = (_,_) => throw new InvalidDataException("Secondary stylesheet output is prohibited");
            // ApplyTemplates does not set the global context used by stylesheet variables.
            transformer.GlobalContextItem = input;
            using var output = new BoundedOutput();
            var serializer = processor.NewSerializer();
            serializer.OutputStream = output;
            transformer.ApplyTemplates(input, serializer);
            using var reportStream = new MemoryStream(output.ToArray(), writable: false);
            using var reportReader = XmlReader.Create(reportStream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 20_000_000
            });
            return XDocument.Load(reportReader);
        }
    }
}
