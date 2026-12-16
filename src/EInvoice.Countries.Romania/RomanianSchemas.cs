// Restrict includes and imports to the pinned UBL 2.1 and UN/CEFACT D16B syntax trees.
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

namespace EInvoice.Countries.Romania;

internal sealed class RomanianSchemas : XmlResolver
{
    private const string Digest = "2530cd107c414511c5d0462ec10f886910395abfca820db82e83d70bf01221a8";
    private const string Ubl = "resources/ubl/2.1/xsd/";
    private const string Cii = "resources/cii/16b/xsd/";
    private readonly Dictionary<string, byte[]> files = new(StringComparer.Ordinal);
    private readonly XmlSchemaSet schemas = new();

    internal RomanianSchemas(string directory)
    {
        using var source = File.OpenRead(Path.Combine(directory, "ro-syntax.zip"));
        if (source.Length != 499607) throw new InvalidDataException("Unexpected syntax archive size.");
        var snapshot = new byte[source.Length];
        source.ReadExactly(snapshot);
        if (!SHA256.HashData(snapshot).AsSpan().SequenceEqual(Convert.FromHexString(Digest)))
            throw new InvalidDataException("Unverified syntax archive.");
        using var archive = new ZipArchive(new MemoryStream(snapshot), ZipArchiveMode.Read);
        foreach (var item in archive.Entries)
        {
            var name = item.FullName;
            if (!(name.StartsWith(Ubl, StringComparison.Ordinal) || name.StartsWith(Cii, StringComparison.Ordinal)) ||
                !name.EndsWith(".xsd", StringComparison.Ordinal)) continue;
            using var stream = item.Open();
            var data = new byte[checked((int)item.Length)];
            stream.ReadExactly(data);
            files.Add("https://schemas.invalid/" + name, data);
        }
        schemas.XmlResolver = this;
        schemas.ValidationEventHandler += (_, error) => throw error.Exception;
        // Preload only the pinned signature schema with its internal DTD. External resolution stays disabled.
        const string signature = Ubl + "common/UBL-xmldsig-core-schema-2.1.xsd";
        foreach (var path in new[] { signature, Ubl + "maindoc/UBL-Invoice-2.1.xsd", Ubl + "maindoc/UBL-CreditNote-2.1.xsd",
            Cii + "CrossIndustryInvoice_100pD16B.xsd" })
        {
            string uri = "https://schemas.invalid/" + path;
            using var reader = XmlReader.Create(new MemoryStream(files[uri]), new XmlReaderSettings
                { DtdProcessing = path == signature ? DtdProcessing.Parse : DtdProcessing.Prohibit,
                  MaxCharactersFromEntities = 8192, XmlResolver = null, CloseInput = true }, uri);
            schemas.Add(null, reader);
        }
        schemas.Compile();
        schemas.XmlResolver = null;
        files.Clear();
    }

    public override ICredentials? Credentials { set { } }
    public override object GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn) =>
        files.TryGetValue(absoluteUri.AbsoluteUri, out var bytes) ? new MemoryStream(bytes, false)
            : throw new XmlException("Unknown syntax dependency.");

    internal void Validate(XDocument xml)
    {
        var name = xml.Root!.Name;
        if (!schemas.GlobalElements.Contains(new XmlQualifiedName(name.LocalName, name.NamespaceName)))
            throw new InvalidDataException("Unregistered syntax.");
        xml.Validate(schemas, (_, e) =>
        {
            if (e.Severity == XmlSeverityType.Error) throw new InvalidDataException(e.Message);
        });
    }
}
