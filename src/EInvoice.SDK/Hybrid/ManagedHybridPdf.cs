// Managed, single-invoice Factur-X and XRechnung envelope for classic PDF/A-3 templates.
using System.Globalization;
using System.Text.RegularExpressions;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.SDK.Hybrid;

/// <summary>In-process attachment I/O for the classic layout emitted by PdfA3TemplateGenerator.
/// Raw I/O never certifies PDF/A. Use HybridInvoiceWriter for validated issuance.</summary>
public sealed class ManagedHybridPdf : IHybridPdfBackend, IHybridPdfWriter
{
    private const string Catalog = "<< /Type /Catalog /Pages 2 0 R /Metadata 3 0 R /OutputIntents [4 0 R]";
    private const string Xmp = "/Type /Metadata /Subtype /XML";

    private static string AssociatedCatalog(int file, string name) =>
        $"{Catalog} /AF [{file} 0 R] /Names << /EmbeddedFiles << /Names [({name}) {file} 0 R] >> >> >>";

    private static string FileSpec(int stream, string name, string relationship) =>
        $"<< /Type /Filespec /F ({name}) /UF ({name}) /Desc (Invoice XML) /AFRelationship /{relationship} /EF << /F {stream} 0 R /UF {stream} 0 R >> >>";

    private static byte[] Metadata(ClassicPdf pdf, HybridPdfLimits limits, int end)
    {
        if (pdf[1].Stream != null || pdf[3].Dictionary != Xmp || pdf[3].Stream is not { } xmp ||
            xmp.Length > Math.Min(limits.MaxIndexBytes, 1_000_000) || end < 8)
            throw new InvalidDataException("Expected bounded, uncompressed PDF/A metadata.");
        for (var i = 2; i < end; i++)
        {
            var dictionary = pdf[i].Dictionary;
            if (dictionary.Contains('#') || dictionary.Contains('%') ||
                Regex.IsMatch(dictionary, @"/(?:AF|Filespec|EF|EmbeddedFile|FileAttachment|Filter|Encrypt|Sig|ObjStm|XRef|AcroForm|Annots|OpenAction|JavaScript|ByteRange)\b", RegexOptions.CultureInvariant))
                throw new InvalidDataException("Unsupported PDF feature or additional attachment.");
        }
        return xmp.ToArray();
    }

    private static void CheckInvoice(ReadOnlyMemory<byte> data, string profile, HybridPdfLimits limits)
    {
        if (data.Length > limits.MaxAttachmentBytes || data.Length > limits.MaxTotalAttachmentBytes)
            throw new InvalidDataException("Invoice attachment exceeds configured limits.");
        var parsed = InvoiceXml.Read(data.ToArray(), limits.InvoiceXmlLimits);
        if (!parsed.Succeeded || parsed.Document?.Syntax != InvoiceSyntax.CrossIndustryInvoice ||
            !HybridProfiles.Matches(profile, parsed.Document.CustomizationId))
            throw new InvalidDataException("Expected CII XML matching the declared profile.");
    }

    public byte[] Embed(byte[] sourcePdf, byte[] invoiceXml, string conformanceLevel, HybridPdfLimits limits)
    {
        ArgumentNullException.ThrowIfNull(invoiceXml);
        ArgumentNullException.ThrowIfNull(sourcePdf);
        ArgumentNullException.ThrowIfNull(limits);
        if (HybridProfiles.Guideline(conformanceLevel) is null)
            throw new InvalidDataException("Unsupported invoice profile.");
        var pdf = ClassicPdf.Parse(sourcePdf, limits);
        if (pdf[1].Dictionary != Catalog + " >>")
            throw new InvalidDataException("Expected a clean PDF/A-3 template without attachments.");
        CheckInvoice(invoiceXml, conformanceLevel, limits);
        int file = pdf.Count;
        var source = Metadata(pdf, limits, file);
        var xmp = QpdfHybridWriter.UpdateMetadata(source, conformanceLevel);
        if (xmp.Length > Math.Min(limits.MaxIndexBytes, 1_000_000))
            throw new InvalidDataException("XMP exceeds configured limits.");
        var name = HybridProfiles.FileName(conformanceLevel);
        var relationship = HybridProfiles.DefaultRelationship(conformanceLevel);
        pdf[1] = new(AssociatedCatalog(file, name));
        pdf[3] = new(Xmp, xmp);
        pdf.Add(new(FileSpec(file + 1, name, relationship)));
        string modified = DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        pdf.Add(new($"/Type /EmbeddedFile /Subtype /text#2Fxml /Params << /Size {invoiceXml.Length} /ModDate (D:{modified}Z) >>", invoiceXml));
        return pdf.Serialize(limits.MaxPdfBytes);
    }

    public HybridPdfContents Read(byte[] pdf, HybridPdfLimits limits)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        ArgumentNullException.ThrowIfNull(limits);
        var document = ClassicPdf.Parse(pdf, limits);
        int file = document.Count - 2;
        var xmp = Metadata(document, limits, file);
        var metadata = QpdfHybridBackend.ReadMetadata(xmp, requireExtension: true);
        if (metadata.ConformanceLevel is not { } profile || HybridProfiles.Guideline(profile) is null ||
            metadata.DocumentType != "INVOICE" || metadata.FileName != HybridProfiles.FileName(profile))
            throw new InvalidDataException("Invalid hybrid metadata.");
        var name = HybridProfiles.FileName(profile);
        var relationship = HybridProfiles.DefaultRelationship(profile);
        if (document[1].Dictionary != AssociatedCatalog(file, name) || document[file].Stream != null ||
            document[file].Dictionary != FileSpec(file + 1, name, relationship) ||
            document[file + 1].Stream is not { } bytes)
            throw new InvalidDataException("Ambiguous invoice attachment or invalid associated-file relationship.");
        var parameters = document[file + 1].Dictionary;
        var prefix = $"/Type /EmbeddedFile /Subtype /text#2Fxml /Params << /Size {bytes.Length} /ModDate (D:";
        if (!parameters.StartsWith(prefix, StringComparison.Ordinal) || parameters.Length != prefix.Length + 19 ||
            !parameters.EndsWith("Z) >>", StringComparison.Ordinal) ||
            !DateTime.TryParseExact(parameters.AsSpan(prefix.Length, 14), "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            throw new InvalidDataException("Invalid embedded invoice stream.");
        CheckInvoice(bytes, profile, limits);
        return new([new PdfAttachment(name, "text/xml", relationship, bytes.ToArray())], metadata);
    }
}
