// Bound the document before loading its tree. Only pinned, local schemas participate in validation.
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

namespace EInvoice.Erp;

public sealed class NationalXml
{
    public const int Limit = 10_000_000;
    private readonly XmlSchemaSet schemas = new() { XmlResolver = null };

    public NationalXml(string directory, params (string Name, string Sha256)[] files)
    {
        if (files.Length == 0) throw new ArgumentException("Expected a pinned schema graph.");
        schemas.ValidationEventHandler += (_, error) => throw error.Exception;
        foreach (var (name, hash) in files)
        {
            using var file = File.OpenRead(Path.Combine(directory, name));
            if (file.Length > 2_000_000) throw new InvalidDataException(name);
            var bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            if (!SHA256.HashData(bytes).AsSpan().SequenceEqual(Convert.FromHexString(hash)))
                throw new InvalidDataException("Unverified schema " + name);
            // The pinned W3C signature schema includes an obsolete external DTD.
            using var reader = XmlReader.Create(new MemoryStream(bytes), new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = 2_000_000
            });
            var schema = XmlSchema.Read(reader, (_, e) => throw e.Exception)!;
            foreach (var import in schema.Includes.OfType<XmlSchemaImport>())
            {
                import.SchemaLocation = null;
                if (!schemas.Contains(import.Namespace!)) throw new InvalidDataException("Missing dependency for " + name);
            }
            schemas.Add(schema);
        }
        schemas.Compile();
    }

    public static XDocument Parse(byte[] bytes)
    {
        if (bytes.Length is 0 or > Limit) throw new InvalidDataException("Invalid document size.");
        var settings = new XmlReaderSettings { XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit,
            MaxCharactersInDocument = Limit };
        using var stream = new MemoryStream(bytes);
        using (var scan = XmlReader.Create(stream, settings))
        {
            int nodes = 0;
            while (scan.Read())
                if (scan.Depth > 64 || (nodes += 1 + scan.AttributeCount) > 300_000)
                    throw new InvalidDataException("Document complexity limit exceeded.");
        }
        stream.Position = 0;
        using var reader = XmlReader.Create(stream, settings);
        return XDocument.Load(reader, LoadOptions.SetLineInfo | LoadOptions.PreserveWhitespace);
    }

    public void Validate(XDocument xml)
    {
        if (xml.Root == null || !schemas.GlobalElements.Contains(new XmlQualifiedName(xml.Root.Name.LocalName, xml.Root.Name.NamespaceName)))
            throw new InvalidDataException("Unexpected root element.");
        xml.Validate(schemas, (_, e) =>
        {
            if (e.Severity == XmlSeverityType.Error) throw new InvalidDataException(e.Message);
        });
    }

    public static byte[] Serialize(XDocument document)
    {
        using var output = new MemoryStream();
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new System.Text.UTF8Encoding(false) }))
            document.Save(writer);
        return output.ToArray();
    }
}
