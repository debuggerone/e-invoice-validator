using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace EInvoice.SDK.Hybrid;

/// <summary>
/// Embeds XML into an existing PDF/A-3 template containing the Factur-X XMP extension schema.
/// The existing XMP profile and filename placeholders are updated for the invoice. The caller must pass the result through HybridInvoiceReader
/// and an independent PDF/A validator; use HybridInvoiceWriter for this orchestration.
/// qpdf must run under operating-system CPU, memory and disk limits for untrusted input.
/// </summary>
public sealed class QpdfHybridWriter : IHybridPdfWriter
{
    private readonly string executable;
    private readonly string workDirectory;
    private readonly TimeSpan timeout;

    public QpdfHybridWriter(string executable, string privateWorkingDirectory, TimeSpan? timeout = null)
    {
        if (!Path.IsPathFullyQualified(executable)) throw new ArgumentException("An absolute qpdf path is required.", nameof(executable));
        if (!Path.IsPathFullyQualified(privateWorkingDirectory)) throw new ArgumentException("An absolute private working directory is required.", nameof(privateWorkingDirectory));
        this.executable = executable;
        workDirectory = privateWorkingDirectory;
        this.timeout = timeout ?? TimeSpan.FromMinutes(2);
    }

    public byte[] Embed(byte[] sourcePdf, byte[] invoiceXml, string conformanceLevel, HybridPdfLimits limits)
    {
        ArgumentNullException.ThrowIfNull(sourcePdf);
        ArgumentNullException.ThrowIfNull(invoiceXml);
        ArgumentNullException.ThrowIfNull(limits);
        if (HybridProfiles.Guideline(conformanceLevel) is null) throw new ArgumentException("Unsupported Factur-X profile.", nameof(conformanceLevel));
        if (sourcePdf.Length > limits.MaxPdfBytes || invoiceXml.Length > limits.MaxAttachmentBytes || invoiceXml.Length > limits.MaxTotalAttachmentBytes)
            throw new InvalidDataException("Input exceeds configured limits.");
        EnsurePrivateDirectory();
        var name = Guid.NewGuid().ToString("N");
        var source = Path.Combine(workDirectory, name + "-source.pdf");
        var xml = Path.Combine(workDirectory, name + "-invoice.xml");
        var intermediate = Path.Combine(workDirectory, name + "-intermediate.pdf");
        var patch = Path.Combine(workDirectory, name + "-patch.json");
        var output = Path.Combine(workDirectory, name + "-output.pdf");
        try
        {
            WritePrivate(source, sourcePdf);
            WritePrivate(xml, invoiceXml);
            var qpdf = new QpdfAttachmentExtractor(executable, workDirectory, limits, timeout);
            var initialJson = qpdf.Run(["--json", "--json-key=attachments", "--json-key=encrypt", "--json-key=qpdf", source], 8_000_000);
            var initial = JsonNode.Parse(initialJson) ?? throw new InvalidDataException("Missing template index.");
            if (initial["encrypt"]?["encrypted"]?.GetValue<bool>() != false) throw new InvalidDataException("Encrypted template is not accepted.");
            if (initial["attachments"]?.AsObject().Count != 0) throw new InvalidDataException("Template must not contain existing attachments.");
            var initialObjects = initial["qpdf"]?[1] as JsonObject ?? throw new InvalidDataException("Missing template objects.");
            if (ContainsSignature(initialObjects)) throw new InvalidDataException("Signed or certified templates are not supported.");
            var initialCatalogRef = initialObjects["trailer"]?["value"]?["/Root"]?.GetValue<string>() ?? throw new InvalidDataException("Missing template catalog.");
            if (!Reference(initialCatalogRef)) throw new InvalidDataException("Invalid template catalog reference.");
            var initialCatalog = initialObjects["obj:" + initialCatalogRef]?["value"]?.AsObject() ?? throw new InvalidDataException("Invalid template catalog.");
            if (initialCatalog.ContainsKey("/AF") || initialCatalog.ContainsKey("/Perms")) throw new InvalidDataException("Associated-file or certified templates are not supported.");
            // qpdf refuses an existing attachment with this key; no attachment is silently replaced.
            qpdf.Run([source, "--add-attachment", xml, "--key=factur-x.xml", "--filename=factur-x.xml", "--mimetype=text/xml", "--", intermediate], 100_000);
            if (new FileInfo(intermediate).Length > limits.MaxPdfBytes) throw new InvalidDataException("Intermediate PDF exceeds the configured limit.");
            var json = qpdf.Run(["--json", "--json-key=attachments", "--json-key=encrypt", "--json-key=qpdf", intermediate], 8_000_000);
            var document = JsonNode.Parse(json) ?? throw new InvalidDataException("Missing qpdf object index.");
            if (document["encrypt"]?["encrypted"]?.GetValue<bool>() != false) throw new InvalidDataException("Encrypted PDF is not accepted.");
            var attachmentIndex = document["attachments"]?.AsObject() ?? throw new InvalidDataException("Missing attachment index.");
            if (attachmentIndex.Count != 1 || !attachmentIndex.TryGetPropertyValue("factur-x.xml", out var attachment) || attachment is null)
                throw new InvalidDataException("Template must not contain existing attachments.");
            var fileSpec = attachment["filespec"]?.GetValue<string>() ?? throw new InvalidDataException("Missing file specification.");
            if (!Reference(fileSpec)) throw new InvalidDataException("Invalid file specification reference.");
            var qpdfData = document["qpdf"]?.AsArray() ?? throw new InvalidDataException("Missing qpdf object data.");
            if (qpdfData.Count != 2 || qpdfData[0] is null || qpdfData[1] is not JsonObject objects) throw new InvalidDataException("Invalid qpdf object data.");
            if (ContainsSignature(objects)) throw new InvalidDataException("Signed or certified templates are not supported.");
            var catalogReference = objects["trailer"]?["value"]?["/Root"]?.GetValue<string>() ?? throw new InvalidDataException("Missing PDF catalog.");
            if (!Reference(catalogReference)) throw new InvalidDataException("Invalid PDF catalog reference.");
            var catalogEntry = objects["obj:" + catalogReference]?.DeepClone() ?? throw new InvalidDataException("Missing catalog object.");
            var catalog = catalogEntry["value"]?.AsObject() ?? throw new InvalidDataException("Invalid catalog object.");
            // This constrained writer does not rewrite existing associated-file arrays or signatures.
            if (catalog.ContainsKey("/AF")) throw new InvalidDataException("Template already contains associated files.");
            if (catalog.ContainsKey("/Perms")) throw new InvalidDataException("Signed or certified templates are not supported.");
            catalog["/AF"] = new JsonArray(JsonValue.Create(fileSpec));
            var fileEntry = objects["obj:" + fileSpec]?.DeepClone() ?? throw new InvalidDataException("Missing file specification object.");
            var fileValue = fileEntry["value"]?.AsObject() ?? throw new InvalidDataException("Invalid file specification object.");
            fileValue["/AFRelationship"] = "/" + HybridProfiles.DefaultRelationship(conformanceLevel);
            var metadataReference = catalog["/Metadata"]?.GetValue<string>() ?? throw new InvalidDataException("Template XMP is missing.");
            if (!Reference(metadataReference)) throw new InvalidDataException("Invalid template XMP reference.");
            var numbers = metadataReference.Split(' ');
            var sourceXmp = qpdf.Run(["--show-object=" + numbers[0] + "," + numbers[1], "--filtered-stream-data", intermediate], 1_000_000);
            var targetXmp = UpdateMetadata(sourceXmp, conformanceLevel);
            var metadataEntry = objects["obj:" + metadataReference]?.DeepClone() ?? throw new InvalidDataException("Missing XMP object.");
            var metadataStream = metadataEntry["stream"]?.AsObject() ?? throw new InvalidDataException("XMP is not a PDF stream.");
            var metadataDictionary = metadataStream["dict"]?.AsObject() ?? throw new InvalidDataException("Missing XMP stream dictionary.");
            metadataDictionary.Remove("/Filter");
            metadataDictionary.Remove("/DecodeParms");
            metadataStream.Remove("datafile");
            metadataStream["data"] = Convert.ToBase64String(targetXmp);
            var updates = new JsonObject { ["obj:" + catalogReference] = catalogEntry, ["obj:" + fileSpec] = fileEntry, ["obj:" + metadataReference] = metadataEntry };
            var update = new JsonObject { ["qpdf"] = new JsonArray(qpdfData[0]!.DeepClone(), updates) };
            WritePrivate(patch, System.Text.Encoding.UTF8.GetBytes(update.ToJsonString()));
            qpdf.Run([intermediate, output, "--update-from-json=" + patch], 100_000);
            var outputInfo = new FileInfo(output);
            if (!outputInfo.Exists || outputInfo.Length > limits.MaxPdfBytes) throw new InvalidDataException("Generated PDF exceeds configured limit or is missing.");
            return File.ReadAllBytes(output);
        }
        finally
        {
            foreach (var path in new[] { source, xml, intermediate, patch, output })
                try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    internal static byte[] UpdateMetadata(byte[] source, string profile)
    {
        var namespaces = new HashSet<string>(StringComparer.Ordinal)
        {
            "urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#",
            "urn:ferd:pdfa:CrossIndustryDocument:invoice:1p0#"
        };
        using var input = new MemoryStream(source, writable: false);
        using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1_000_000 });
        var xmp = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        var fieldNames = new HashSet<string>(StringComparer.Ordinal) { "DocumentFileName", "ConformanceLevel", "Version", "DocumentType" };
        var usedNamespaces = xmp.Descendants().Select(e => e.Name).Concat(xmp.Descendants().Attributes().Select(a => a.Name))
            .Where(n => fieldNames.Contains(n.LocalName) && namespaces.Contains(n.NamespaceName))
            .Select(n => n.NamespaceName).Distinct(StringComparer.Ordinal).ToArray();
        if (usedNamespaces.Length != 1) throw new InvalidDataException("Factur-X XMP fields must use one consistent namespace.");
        void Set(string name, string value)
        {
            var elements = xmp.Descendants().Where(e => e.Name.LocalName == name && e.Name.NamespaceName == usedNamespaces[0]).ToArray();
            var attributes = xmp.Descendants().Attributes().Where(a => a.Name.LocalName == name && a.Name.NamespaceName == usedNamespaces[0]).ToArray();
            if (elements.Length + attributes.Length != 1) throw new InvalidDataException("Missing or ambiguous XMP " + name + " placeholder.");
            if (elements.Length == 1) elements[0].Value = value;
            else attributes[0].Value = value;
        }
        Set("DocumentType", "INVOICE");
        Set("DocumentFileName", "factur-x.xml");
        Set("Version", "1.0");
        Set("ConformanceLevel", profile);
        using var output = new MemoryStream();
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new System.Text.UTF8Encoding(false), CloseOutput = false })) xmp.Save(writer);
        if (output.Length > 1_000_000) throw new InvalidDataException("Updated XMP exceeds configured limit.");
        return output.ToArray();
    }

    private static bool ContainsSignature(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            if (obj.ContainsKey("/ByteRange") || obj["/Type"]?.ToJsonString() == "\"/Sig\"" || obj["/FT"]?.ToJsonString() == "\"/Sig\"") return true;
            return obj.Any(property => ContainsSignature(property.Value));
        }
        return node is JsonArray array && array.Any(ContainsSignature);
    }

    private static bool Reference(string value) => Regex.IsMatch(value, @"^[0-9]{1,10} [0-9]{1,5} R$", RegexOptions.CultureInvariant);

    private void EnsurePrivateDirectory()
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(workDirectory);
        else
        {
            Directory.CreateDirectory(workDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var forbidden = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
            if ((File.GetUnixFileMode(workDirectory) & forbidden) != 0) throw new InvalidOperationException("qpdf working directory must be private.");
        }
    }

    private static void WritePrivate(string path, byte[] content)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var file = new FileStream(path, options);
        file.Write(content);
    }
}
