// Implements hybrid PDF inspection using qpdf.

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
        "urn:zugferd:pdfa:CrossIndustryDocument:invoice:1p0#",
        "urn:ferd:pdfa:CrossIndustryDocument:invoice:1p0#"
    };
    private readonly string executable;
    private readonly string workDirectory;
    private readonly TimeSpan timeout;

    public QpdfHybridBackend(string executable, string privateWorkingDirectory, TimeSpan? timeout = null)
    {
        if (!Path.IsPathFullyQualified(executable))
            throw new ArgumentException("An absolute qpdf path is required.", nameof(executable));
        if (!Path.IsPathFullyQualified(privateWorkingDirectory))
            throw new ArgumentException("An absolute private working directory is required.", nameof(privateWorkingDirectory));
        this.executable = executable;
        workDirectory = privateWorkingDirectory;
        this.timeout = timeout ?? TimeSpan.FromMinutes(2);
    }

    public HybridPdfContents Read(byte[] pdf, HybridPdfLimits limits)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        ArgumentNullException.ThrowIfNull(limits);
        if (pdf.Length > limits.MaxPdfBytes)
            throw new InvalidDataException("PDF exceeds the configured byte limit.");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var snapshot = (byte[])pdf.Clone();
        var extractor = new QpdfAttachmentExtractor(executable, workDirectory, limits, timeout);
        var extracted = extractor.Extract(snapshot);
        if (!extracted.Succeeded || extracted.Xml is null)
            throw new InvalidDataException("Could not extract invoice attachment.");
        string? path = null;
        try
        {
            // Extract() has created and checked the private directory before this file is opened.
            path = Path.Combine(workDirectory, Guid.NewGuid().ToString("N") + ".pdf");
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var file = new FileStream(path, options))
                file.Write(snapshot);
            var bytes = extractor.Run(["--json", "--json-key=attachments", "--json-key=qpdf", path], limits.MaxIndexBytes, HybridPdfProcess.Remaining(clock, timeout));
            using var index = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 128 });
            var root = index.RootElement;
            var attachments = root.GetProperty("attachments").EnumerateObject().Where(e =>
            {
                var name = e.Value.GetProperty("preferredname").GetString();
                return HybridProfiles.IsInvoiceName(name);
            }).ToArray();
            if (attachments.Length != 1)
                throw new InvalidDataException("Ambiguous invoice attachments.");
            var attachment = attachments[0].Value;
            var name = attachment.GetProperty("preferredname").GetString() ?? throw new InvalidDataException("Missing attachment name.");
            var fileSpec = attachment.GetProperty("filespec");
            var objects = root.GetProperty("qpdf")[1];
            var trailer = objects.GetProperty("trailer").GetProperty("value");
            var catalog = Resolve(objects, trailer.GetProperty("/Root"));
            var associated = Resolve(objects, catalog.GetProperty("/AF"));
            if (associated.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("Invalid associated-file array.");
            var fileSpecObject = Resolve(objects, fileSpec);
            var invoiceEmbedded = Resolve(objects, fileSpecObject.GetProperty("/EF"));
            var invoiceRefs = invoiceEmbedded.EnumerateObject().Select(x => ResolveStreamReference(objects, x.Value)).Distinct(StringComparer.Ordinal).ToArray();
            if (invoiceRefs.Length != 1)
                throw new InvalidDataException("Invoice file specification refers to different attachment streams.");
            var associationCount = 0;
            foreach (var other in associated.EnumerateArray())
            {
                var spec = Resolve(objects, other);
                if (spec.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Invalid associated-file specification.");
                var matchingName = new[] { "/F", "/UF" }.Any(key => spec.TryGetProperty(key, out var item) &&
                    PdfFileName(ResolveScalar(objects, item)) is string otherName && HybridProfiles.IsInvoiceName(otherName));
                if (!matchingName)
                    continue;
                if (!spec.TryGetProperty("/F", out var associatedName) || PdfFileName(ResolveScalar(objects, associatedName)) != name ||
                    spec.TryGetProperty("/UF", out var associatedUnicodeName) && PdfFileName(ResolveScalar(objects, associatedUnicodeName)) != name ||
                    !spec.TryGetProperty("/AFRelationship", out var associatedRelationship) ||
                    ResolveScalar(objects, associatedRelationship).GetString() != ResolveScalar(objects, fileSpecObject.GetProperty("/AFRelationship")).GetString())
                    throw new InvalidDataException("Associated invoice file specification is inconsistent.");
                if (!spec.TryGetProperty("/EF", out var otherEmbedded))
                    throw new InvalidDataException("Associated invoice stream is missing.");
                var refs = Resolve(objects, otherEmbedded).EnumerateObject().Select(x => ResolveStreamReference(objects, x.Value)).Distinct(StringComparer.Ordinal).ToArray();
                if (refs.Length != 1 || refs[0] != invoiceRefs[0])
                    throw new InvalidDataException("A second invoice file is associated with the catalog.");
                associationCount++;
            }
            if (associationCount != 1)
                throw new InvalidDataException("Invoice file must be associated with the PDF catalog exactly once.");
            var relationship = ResolveScalar(objects, fileSpecObject.GetProperty("/AFRelationship")).GetString();
            if (relationship is not ("/Alternative" or "/Source" or "/Data"))
                throw new InvalidDataException("Unsupported associated-file relationship.");
            var streams = attachment.GetProperty("streams").EnumerateObject().ToArray();
            if (streams.Length == 0)
                throw new InvalidDataException("Attachment stream is missing.");
            var mediaTypes = streams.Select(s => s.Value.GetProperty("mimetype").GetString()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (mediaTypes.Length != 1 || mediaTypes[0] is null)
                throw new InvalidDataException("Attachment media type is ambiguous.");
            var metadataReference = catalog.GetProperty("/Metadata").GetString() ?? throw new InvalidDataException("Missing XMP reference.");
            if (!IsReference(metadataReference))
                throw new InvalidDataException("Invalid XMP reference.");
            var numbers = metadataReference.Split(' ');
            var xmp = extractor.Run(["--show-object=" + numbers[0] + "," + numbers[1], "--filtered-stream-data", path], 1_000_000, HybridPdfProcess.Remaining(clock, timeout));
            var metadata = ReadMetadata(xmp, requireExtension: true);
            // The invoice's PDF file specification, name tree and all EF keys must identify the same bytes.
            var f = PdfFileName(ResolveScalar(objects, fileSpecObject.GetProperty("/F")));
            if (f != name || (fileSpecObject.TryGetProperty("/UF", out var unicodeName) && PdfFileName(ResolveScalar(objects, unicodeName)) != f))
                throw new InvalidDataException("Invoice file specification has inconsistent names.");
            var all = new List<PdfAttachment> { new(name, mediaTypes[0], relationship[1..], extracted.Xml) };
            long total = extracted.Xml.Length;
            foreach (var entry in root.GetProperty("attachments").EnumerateObject())
            {
                if (entry.Name == attachments[0].Name)
                    continue;
                if (entry.Name.Length > 1024 || entry.Name.Contains('\0'))
                    throw new InvalidDataException("Invalid attachment key.");
                var otherName = entry.Value.GetProperty("preferredname").GetString() ?? throw new InvalidDataException("Missing attachment name.");
                if (string.IsNullOrEmpty(otherName) || otherName.Contains('/') || otherName.Contains('\\') || otherName.Contains('\0'))
                    throw new InvalidDataException("Unsafe attachment name.");
                var remaining = limits.MaxTotalAttachmentBytes - total;
                if (remaining < 0)
                    throw new InvalidDataException("Total attachment limit exceeded.");
                var otherBytes = extractor.Run(["--show-attachment=" + entry.Name, path], (int)Math.Min(limits.MaxAttachmentBytes, remaining), HybridPdfProcess.Remaining(clock, timeout));
                total += otherBytes.Length;
                RejectNestedPdf(otherBytes, extractor, clock, limits.MaxIndexBytes);
                var spec = Resolve(objects, entry.Value.GetProperty("filespec"));
                var otherRelationship = spec.TryGetProperty("/AFRelationship", out var rel) ? ResolveScalar(objects, rel).GetString()?.TrimStart('/') : null;
                var streamMetadata = entry.Value.GetProperty("streams").EnumerateObject().Select(x => x.Value.GetProperty("mimetype").GetString())
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if (streamMetadata.Length > 1)
                    throw new InvalidDataException("Ambiguous attachment media type.");
                all.Add(new PdfAttachment(otherName, streamMetadata.FirstOrDefault(), otherRelationship, otherBytes));
            }
            if (all.Count > limits.MaxAttachments || total > limits.MaxTotalAttachmentBytes)
                throw new InvalidDataException("Attachment limits exceeded.");
            return new HybridPdfContents(all.AsReadOnly(), metadata);
        }
        finally
        {
            if (path is not null)
            {
                try
                {
                    File.Delete(path);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private void RejectNestedPdf(byte[] bytes, QpdfAttachmentExtractor extractor, System.Diagnostics.Stopwatch clock, int maxIndexBytes)
    {
        if (bytes.AsSpan(0, Math.Min(bytes.Length, 1024)).IndexOf("%PDF-"u8) < 0)
            return;
        var path = Path.Combine(workDirectory, Guid.NewGuid().ToString("N") + "-attachment.pdf");
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(path, options))
                stream.Write(bytes);
            var json = extractor.Run(["--json", "--json-key=attachments", "--json-key=encrypt", "--json-key=qpdf", path], maxIndexBytes, HybridPdfProcess.Remaining(clock, timeout));
            using var index = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 128 });
            if (index.RootElement.GetProperty("encrypt").GetProperty("encrypted").ValueKind != JsonValueKind.False ||
                index.RootElement.GetProperty("attachments").EnumerateObject().Any() ||
                HasNestedFile(index.RootElement.GetProperty("qpdf")[1]))
                throw new InvalidDataException("Encrypted or recursively embedded PDF attachments are not accepted.");
        }
        finally { try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    private static bool HasNestedFile(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            if (value.TryGetProperty("/Type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "/EmbeddedFile")
                return true;
            foreach (var property in value.EnumerateObject())
                if (property.Name == "/EmbeddedFiles" || property.Name == "/AF" && property.Value.ValueKind != JsonValueKind.Null &&
                    (property.Value.ValueKind != JsonValueKind.Array || property.Value.GetArrayLength() != 0) || HasNestedFile(property.Value))
                    return true;
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray())
            if (HasNestedFile(item))
                return true;
        return false;
    }

    internal static string? PdfFileName(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String || value.GetString() is not string text)
            return null;
        if (text.StartsWith("u:", StringComparison.Ordinal))
            return text[2..];
        if (!text.StartsWith("b:", StringComparison.Ordinal))
            return null;
        var bytes = Convert.FromHexString(text.AsSpan(2));
        if (bytes.AsSpan().StartsWith(System.Text.Encoding.BigEndianUnicode.Preamble))
            return System.Text.Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        return System.Text.Encoding.Latin1.GetString(bytes);
    }

    private static bool IsReference(string value) => Regex.IsMatch(value, @"^[0-9]{1,10} [0-9]{1,5} R$", RegexOptions.CultureInvariant);

    private static string ResolveStreamReference(JsonElement objects, JsonElement value)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var depth = 0; depth < 16; depth++)
        {
            if (value.ValueKind != JsonValueKind.String || value.GetString() is not string reference || !IsReference(reference) || !seen.Add(reference))
                throw new InvalidDataException("Invalid or cyclic embedded stream reference.");
            var entry = objects.GetProperty("obj:" + reference);
            if (entry.TryGetProperty("stream", out var stream) && stream.ValueKind == JsonValueKind.Object)
                return reference;
            if (!entry.TryGetProperty("value", out value))
                throw new InvalidDataException("Embedded stream object is missing.");
        }
        throw new InvalidDataException("Overly nested embedded stream reference.");
    }

    private static JsonElement ResolveScalar(JsonElement objects, JsonElement value)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var depth = 0; depth < 16 && value.ValueKind == JsonValueKind.String; depth++)
        {
            var reference = value.GetString();
            if (reference is null || !IsReference(reference))
                return value;
            if (!seen.Add(reference))
                throw new InvalidDataException("Cyclic PDF scalar reference.");
            value = objects.GetProperty("obj:" + reference).GetProperty("value");
        }
        if (value.ValueKind != JsonValueKind.String || value.GetString() is string unresolved && IsReference(unresolved))
            throw new InvalidDataException("Invalid or overly nested PDF string reference.");
        return value;
    }

    private static JsonElement Resolve(JsonElement objects, JsonElement value)
    {
        for (var depth = 0; depth < 16 && value.ValueKind == JsonValueKind.String; depth++)
        {
            var reference = value.GetString();
            if (reference is null || !IsReference(reference))
                throw new InvalidDataException("Invalid PDF object reference.");
            value = objects.GetProperty("obj:" + reference).GetProperty("value");
        }
        if (value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
            throw new InvalidDataException("Unexpected PDF object.");
        return value;
    }

    internal static HybridPdfMetadata ReadMetadata(byte[] xml, bool requireExtension = false)
    {
        using var stream = new MemoryStream(xml, writable: false);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1_000_000 });
        var xmp = XDocument.Load(reader);
        var fieldNames = new HashSet<string>(StringComparer.Ordinal) { "DocumentFileName", "ConformanceLevel", "Version", "DocumentType" };
        var namespaces = xmp.Descendants().Select(e => e.Name).Concat(xmp.Descendants().Attributes().Select(a => a.Name))
            .Where(n => fieldNames.Contains(n.LocalName) && MetadataNamespaces.Contains(n.NamespaceName))
            .Select(n => n.NamespaceName).Distinct(StringComparer.Ordinal).ToArray();
        if (namespaces.Length != 1)
            throw new InvalidDataException("Factur-X XMP fields must use one consistent namespace.");
        string Find(string localName)
        {
            var values = xmp.Descendants().Where(e => e.Name.LocalName == localName && e.Name.NamespaceName == namespaces[0]).Select(e => e.Value)
                .Concat(xmp.Descendants().Attributes().Where(a => a.Name.LocalName == localName && a.Name.NamespaceName == namespaces[0]).Select(a => a.Value))
                .ToArray();
            return values.Length == 1 && !string.IsNullOrWhiteSpace(values[0]) ? values[0] : throw new InvalidDataException("Missing or ambiguous XMP " + localName + ".");
        }
        if (requireExtension)
        {
            ValidateExtension(xmp, namespaces[0], fieldNames);
            var expectedVersion = namespaces[0].StartsWith("urn:zugferd:", StringComparison.Ordinal) ? "2p0" : HybridProfiles.Version(Find("ConformanceLevel"));
            if (Find("Version") != expectedVersion)
                throw new InvalidDataException("Unexpected hybrid schema version.");
        }
        return new HybridPdfMetadata(Find("DocumentFileName"), Find("ConformanceLevel"), Find("Version"), Find("DocumentType"));
    }
    private static void ValidateExtension(XDocument xmp, string schemaUri, HashSet<string> required)
    {
        XNamespace rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
        XNamespace ext = "http://www.aiim.org/pdfa/ns/extension/";
        XNamespace schema = "http://www.aiim.org/pdfa/ns/schema#";
        XNamespace prop = "http://www.aiim.org/pdfa/ns/property#";
        static string? Field(XElement element, XName name)
        {
            var values = element.Elements(name).Select(e => e.Value).Concat(element.Attributes(name).Select(a => a.Value)).ToArray();
            return values.Length == 1 ? values[0] : null;
        }
        var entries = xmp.Descendants(ext + "schemas").Elements(rdf + "Bag").Elements(rdf + "li")
            .Select(e => e.Element(rdf + "Description") ?? e).Where(e => Field(e, schema + "namespaceURI") == schemaUri).ToArray();
        if (entries.Length != 1 || string.IsNullOrWhiteSpace(Field(entries[0], schema + "schema")) ||
            string.IsNullOrWhiteSpace(Field(entries[0], schema + "prefix")))
            throw new InvalidDataException("Missing or ambiguous PDF/A extension schema for the embedded invoice.");
        var definitions = entries[0].Elements(schema + "property").Elements(rdf + "Seq").Elements(rdf + "li")
            .Select(e => e.Element(rdf + "Description") ?? e).ToArray();
        foreach (var name in required)
        {
            var matches = definitions.Where(e => Field(e, prop + "name") == name).ToArray();
            if (matches.Length != 1 || Field(matches[0], prop + "valueType") != "Text" ||
                Field(matches[0], prop + "category") != "external" || string.IsNullOrWhiteSpace(Field(matches[0], prop + "description")))
                throw new InvalidDataException("Missing or invalid PDF/A extension property: " + name);
        }
    }

}
