// Compiles the official FA(3) graph once, entirely from authenticated local bytes.
using System.Net;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

namespace EInvoice.Countries.Poland;

public sealed record Fa3Finding(string Code, string Path, string Message);

public sealed partial class Fa3
{
    public const string Namespace = "http://crd.gov.pl/wzor/2025/06/25/13775/";
    public const int MaximumBytes = 10_000_000;
    private static readonly XNamespace N = Namespace;
    private readonly XmlSchemaSet schemas = new();

    public Fa3(string directory)
    {
        var resolver = new SchemaFiles(directory);
        schemas.XmlResolver = resolver;
        schemas.ValidationEventHandler += (_, e) => throw e.Exception;
        using var root = XmlReader.Create(resolver.Open(Namespace + "schemat.xsd"),
            new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CloseInput = true },
            Namespace + "schemat.xsd");
        schemas.Add(Namespace, root);
        schemas.Compile();
        schemas.XmlResolver = null;
    }

    private sealed class SchemaFiles : XmlResolver
    {
        private const string Types = "http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2022/01/05/eD/DefinicjeTypy/";
        private readonly Dictionary<string, byte[]> files = new(StringComparer.Ordinal);

        public SchemaFiles(string root)
        {
            Load(Namespace, "schemat.xsd", "b646b6b525f51adf1bb2545f111fc8ca6e7aa6dd2f98948f1667d3695c06d958");
            Load(Types, "StrukturyDanych_v10-0E.xsd", "1137ce6e3c11c2b9ef3f05e4e72d6dcd6b4fa94908ea558f2ba15de0259bb2aa");
            Load(Types, "ElementarneTypyDanych_v10-0E.xsd", "8a531cb181d3e298d11b28766655ae91fee2d7851440095932ffc82137ed2be1");
            Load(Types, "KodyKrajow_v10-0E.xsd", "1d41a1b3184188f2d20a51d3afde26204dda182ec5dacf018204dcc9870dc644");

            void Load(string prefix, string name, string hash)
            {
                using var input = File.OpenRead(Path.Combine(root, name));
                if (input.Length > 2_000_000) throw new InvalidDataException(name);
                var bytes = new byte[input.Length];
                input.ReadExactly(bytes);
                if (!SHA256.HashData(bytes).AsSpan().SequenceEqual(Convert.FromHexString(hash)))
                    throw new InvalidDataException($"Unverified FA(3) schema {name}");
                files.Add(prefix + name, bytes);
            }
        }

        public override ICredentials? Credentials { set { } }
        public Stream Open(string uri) => files.TryGetValue(uri, out var bytes)
            ? new MemoryStream(bytes, writable: false) : throw new XmlException("Unknown schema dependency.");
        public override object GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn) => Open(absoluteUri.AbsoluteUri);
    }

    private XDocument Parse(byte[] xml, List<Fa3Finding> findings)
    {
        if (xml.Length is 0 or > MaximumBytes) throw new InvalidDataException("Invalid FA(3) input size.");
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaximumBytes,
            ValidationType = ValidationType.Schema, Schemas = schemas,
            ValidationFlags = XmlSchemaValidationFlags.ProcessIdentityConstraints
        };
        settings.ValidationEventHandler += (_, e) =>
        {
            if (findings.Count >= 100) throw new XmlException("Too many schema errors.");
            findings.Add(new("PL-XSD", $"line {e.Exception.LineNumber}", e.Message));
        };
        using (var reader = XmlReader.Create(new MemoryStream(xml), settings))
        {
            var nodes = 0;
            while (reader.Read())
            {
                nodes += 1 + reader.AttributeCount;
                if (reader.Depth > 64 || nodes > 300_000) throw new XmlException("FA(3) structure limit exceeded.");
                if (reader.Depth == 0 && reader.NodeType == XmlNodeType.Element &&
                    (reader.NamespaceURI != Namespace || reader.LocalName != "Faktura"))
                    throw new XmlException("Expected a Ministry FA(3) Faktura root.");
            }
        }
        using var second = XmlReader.Create(new MemoryStream(xml), new XmlReaderSettings
            { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaximumBytes });
        return XDocument.Load(second, LoadOptions.SetLineInfo);
    }

    public IReadOnlyList<Fa3Finding> Validate(byte[] xml)
    {
        var findings = new List<Fa3Finding>();
        try
        {
            var doc = Parse(xml, findings);
            if (findings.Count == 0) CheckBusiness(doc.Root!, findings);
        }
        catch (Exception e) when (e is XmlException or XmlSchemaException or InvalidDataException or FormatException or OverflowException)
        {
            findings.Add(new("PL-INPUT", "/", e.Message));
        }
        return findings;
    }

    public XDocument Read(byte[] xml)
    {
        var errors = new List<Fa3Finding>();
        var document = Parse(xml, errors);
        if (errors.Count != 0) throw new InvalidDataException(errors[0].Message);
        return document;
    }

    public byte[] Write(XDocument document)
    {
        using var output = new MemoryStream();
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new System.Text.UTF8Encoding(false) }))
            document.Save(writer);
        var bytes = output.ToArray();
        var errors = Validate(bytes);
        if (errors.Count != 0) throw new InvalidDataException(errors[0].Message);
        return bytes;
    }
}
