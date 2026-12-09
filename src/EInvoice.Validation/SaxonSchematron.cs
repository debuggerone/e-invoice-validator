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
    private Processor processor = new();
    private readonly object gate = new();
    private IReadOnlyDictionary<string,string> activeAssets = new Dictionary<string,string>();

    private void ConfigureProcessor()
    {
        // Never return null: Saxon otherwise falls back to direct URI access.
        processor.SetResourceResolver(request => {
            var uri=request.Uri;
            if(uri is null || !uri.IsAbsoluteUri || !uri.IsFile || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || !activeAssets.TryGetValue(uri.AbsoluteUri,out var hash))
                throw new InvalidDataException("Resource is not a declared stylesheet dependency");
            var bytes=ReadVerified(uri.LocalPath,hash);
            if(request.Nature==ResourceRequest.TEXT_NATURE) return request.Encoding is null
                ? new TextResource(new MemoryStream(bytes,false),uri)
                : new TextResource(new MemoryStream(bytes,false),request.Encoding,uri);
            var reader=XmlReader.Create(new MemoryStream(bytes,false),new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit, XmlResolver=null, MaxCharactersInDocument=20_000_000 },uri.AbsoluteUri);
            return new XmlReaderResource(processor.NewDocumentBuilder(),reader);
        }, false);
        processor.SetProperty("http://saxon.sf.net/feature/allowedProtocols", "file");
    }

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
        if (!File.Exists(path)) throw new FileNotFoundException("Rule stylesheet missing", path);
        lock (gate)
        {
            // Avoid reusing Saxon's document cache across packages or requests.
            processor=new Processor();
            ConfigureProcessor();
            // Snapshot the allowlist so a caller cannot change it during evaluation.
            activeAssets=verifiedAssets is null ? new Dictionary<string,string>() : verifiedAssets.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
            try {
            using var source = new MemoryStream(xml, writable: false);
            using var reader = XmlReader.Create(source, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 20_000_000
            });
            var input = processor.NewDocumentBuilder().Build(reader);
            var sheetUri=new Uri(path);
            if(verifiedAssets is not null && !activeAssets.ContainsKey(sheetUri.AbsoluteUri)) throw new InvalidDataException("Principal stylesheet is not verified");
            using Stream sheetStream = verifiedAssets is null ? File.OpenRead(path) : new MemoryStream(ReadVerified(path,activeAssets[sheetUri.AbsoluteUri]),false);
            using var sheetReader = XmlReader.Create(sheetStream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 20_000_000
            }, new Uri(path).AbsoluteUri);
            var transformer = processor.NewXsltCompiler().Compile(sheetReader).Load30();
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
            } finally { activeAssets=new Dictionary<string,string>(); }
        }
    }
}
