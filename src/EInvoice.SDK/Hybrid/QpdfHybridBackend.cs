using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace EInvoice.SDK.Hybrid;

/// <summary>
/// Uses a trusted qpdf installation to inspect embedded files, catalog association and XMP.
/// Run qpdf in an OS resource-limited environment when accepting untrusted input.
/// </summary>
public sealed class QpdfHybridBackend : IHybridPdfBackend
{
    private static readonly HashSet<string> MetadataNamespaces = new(StringComparer.Ordinal)
    {
        "urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#",
        "urn:ferd:pdfa:CrossIndustryDocument:invoice:1p0#"
    };
    private readonly string executable;
    private readonly string workDirectory;
    private readonly TimeSpan timeout;

    public QpdfHybridBackend(string executable, string privateWorkingDirectory, TimeSpan? timeout = null)
    {
        if (!Path.IsPathFullyQualified(executable)) throw new ArgumentException("An absolute qpdf path is required.", nameof(executable));
        if (!Path.IsPathFullyQualified(privateWorkingDirectory)) throw new ArgumentException("An absolute private working directory is required.", nameof(privateWorkingDirectory));
        this.executable = executable;
        workDirectory = privateWorkingDirectory;
        this.timeout = timeout ?? TimeSpan.FromMinutes(2);
    }

    public HybridPdfContents Read(byte[] pdf, HybridPdfLimits limits)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        ArgumentNullException.ThrowIfNull(limits);
        if (pdf.Length > limits.MaxPdfBytes) throw new InvalidDataException("PDF exceeds the configured byte limit.");
        var snapshot = (byte[])pdf.Clone();
        var extractor = new QpdfAttachmentExtractor(executable, workDirectory, limits, timeout);
        var extracted = extractor.Extract(snapshot);
        if (!extracted.Succeeded || extracted.Xml is null) throw new InvalidDataException("Could not extract invoice attachment.");
        string? path = null;
        try
        {
            // Extract() has created and checked the private directory before this file is opened.
            path = Path.Combine(workDirectory, Guid.NewGuid().ToString("N") + ".pdf");
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var file = new FileStream(path, options)) file.Write(snapshot);
            var bytes = extractor.Run(["--json", "--json-key=attachments", "--json-key=qpdf", path], 8_000_000);
            using var index = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 128 });
            var root = index.RootElement;
            var attachments = root.GetProperty("attachments").EnumerateObject().Where(e =>
            {
                var name = e.Value.GetProperty("preferredname").GetString();
                return string.Equals(name, "factur-x.xml", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "zugferd-invoice.xml", StringComparison.OrdinalIgnoreCase);
            }).ToArray();
            if (attachments.Length != 1) throw new InvalidDataException("Ambiguous invoice attachments.");
            var attachment = attachments[0].Value;
            var name = attachment.GetProperty("preferredname").GetString() ?? throw new InvalidDataException("Missing attachment name.");
            var fileSpec = attachment.GetProperty("filespec").GetString() ?? throw new InvalidDataException("Missing attachment reference.");
            if (!IsReference(fileSpec)) throw new InvalidDataException("Attachment is not an indirect file specification.");
            var objects = root.GetProperty("qpdf")[1];
            var trailer = objects.GetProperty("trailer").GetProperty("value");
            var catalog = Resolve(objects, trailer.GetProperty("/Root"));
            var associated = Resolve(objects, catalog.GetProperty("/AF"));
            if (associated.ValueKind != JsonValueKind.Array || associated.EnumerateArray().Count(x => x.ValueKind == JsonValueKind.String && x.GetString() == fileSpec) != 1)
                throw new InvalidDataException("Invoice file must be associated with the PDF catalog exactly once.");
            var fileSpecObject = Resolve(objects, JsonSerializer.SerializeToElement(fileSpec));
            var relationship = fileSpecObject.GetProperty("/AFRelationship").GetString();
            if (relationship is not ("/Alternative" or "/Source" or "/Data")) throw new InvalidDataException("Unsupported associated-file relationship.");
            var streams = attachment.GetProperty("streams").EnumerateObject().ToArray();
            if (streams.Length == 0) throw new InvalidDataException("Attachment stream is missing.");
            var mediaTypes = streams.Select(s => s.Value.GetProperty("mimetype").GetString()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (mediaTypes.Length != 1 || mediaTypes[0] is null) throw new InvalidDataException("Attachment media type is ambiguous.");
            var metadataReference = catalog.GetProperty("/Metadata").GetString() ?? throw new InvalidDataException("Missing XMP reference.");
            if (!IsReference(metadataReference)) throw new InvalidDataException("Invalid XMP reference.");
            var numbers = metadataReference.Split(' ');
            var xmp = extractor.Run(["--show-object=" + numbers[0] + "," + numbers[1], "--filtered-stream-data", path], 1_000_000);
            var metadata = ReadMetadata(xmp);
            return new HybridPdfContents([new PdfAttachment(name, mediaTypes[0], relationship[1..], extracted.Xml)], metadata);
        }
        finally
        {
            if (path is not null) { try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
    }

    private static bool IsReference(string value) => Regex.IsMatch(value, @"^[0-9]{1,10} [0-9]{1,5} R$", RegexOptions.CultureInvariant);

    private static JsonElement Resolve(JsonElement objects, JsonElement value)
    {
        for (var depth = 0; depth < 16 && value.ValueKind == JsonValueKind.String; depth++)
        {
            var reference = value.GetString();
            if (reference is null || !IsReference(reference)) throw new InvalidDataException("Invalid PDF object reference.");
            value = objects.GetProperty("obj:" + reference).GetProperty("value");
        }
        if (value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array)) throw new InvalidDataException("Unexpected PDF object.");
        return value;
    }

    internal static HybridPdfMetadata ReadMetadata(byte[] xml)
    {
        using var stream = new MemoryStream(xml, writable: false);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1_000_000 });
        var xmp = XDocument.Load(reader);
        var fieldNames = new HashSet<string>(StringComparer.Ordinal) { "DocumentFileName", "ConformanceLevel", "Version", "DocumentType" };
        var namespaces = xmp.Descendants().Select(e => e.Name).Concat(xmp.Descendants().Attributes().Select(a => a.Name))
            .Where(n => fieldNames.Contains(n.LocalName) && MetadataNamespaces.Contains(n.NamespaceName))
            .Select(n => n.NamespaceName).Distinct(StringComparer.Ordinal).ToArray();
        if (namespaces.Length != 1) throw new InvalidDataException("Factur-X XMP fields must use one consistent namespace.");
        string Find(string localName)
        {
            var values = xmp.Descendants().Where(e => e.Name.LocalName == localName && e.Name.NamespaceName == namespaces[0]).Select(e => e.Value)
                .Concat(xmp.Descendants().Attributes().Where(a => a.Name.LocalName == localName && a.Name.NamespaceName == namespaces[0]).Select(a => a.Value))
                .ToArray();
            return values.Length == 1 && !string.IsNullOrWhiteSpace(values[0]) ? values[0] : throw new InvalidDataException("Missing or ambiguous XMP " + localName + ".");
        }
        return new HybridPdfMetadata(Find("DocumentFileName"), Find("ConformanceLevel"), Find("Version"), Find("DocumentType"));
    }
}
