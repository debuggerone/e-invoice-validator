// Defines the hybrid invoice model and supporting types.

using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.SDK.Hybrid;

/// <summary>Limits that a PDF backend must enforce while reading and decompressing, not after allocation.</summary>
public sealed record HybridPdfLimits(int MaxPdfBytes = 50_000_000, int MaxAttachments = 32,
    int MaxAttachmentBytes = 20_000_000, int MaxTotalAttachmentBytes = 40_000_000)
{
    /// <summary>Maximum qpdf JSON index bytes, including nested attachment inspection.</summary>
    public int MaxIndexBytes { get; init; } = 8_000_000;
    /// <summary>Limits for reading the extracted invoice XML and its supporting documents.</summary>
    public InvoiceReadLimits InvoiceXmlLimits { get; init; } = new();
}

public sealed record PdfAttachment(string FileName, string? MediaType, string? Relationship, byte[] Content);
public sealed record HybridPdfMetadata(string? FileName, string? ConformanceLevel, string? Version, string? DocumentType = null);
public sealed record HybridPdfContents(IReadOnlyList<PdfAttachment> Attachments, HybridPdfMetadata? Metadata);

/// <summary>
/// A trusted, independently supplied PDF engine. Implementations must reject encrypted, malformed,
/// recursively embedded, oversized or decompression-bomb inputs and enforce all limits during parsing.
/// No path supplied by a document may be used as a filesystem path.
/// </summary>
public interface IHybridPdfBackend
{
    HybridPdfContents Read(byte[] pdf, HybridPdfLimits limits);
}

/// <summary>Independent PDF/A validation result. The implementation must actually execute a validator.</summary>
public sealed record PdfAValidationResult(bool Complete, bool IsConformant, IReadOnlyList<string> Diagnostics);
public interface IPdfAValidator
{
    PdfAValidationResult Validate(byte[] pdf);
}

public sealed record HybridInvoiceResult(byte[]? Xml, InvoiceDocument? Document,
    PdfAValidationResult? PdfA, IReadOnlyList<Issue> Issues)
{
    public bool Succeeded => Xml is not null && Document is not null && PdfA is { Complete: true, IsConformant: true } && Issues.Count == 0;
    public HybridPdfMetadata? Metadata
    {
        get; init;
    }
}

/// <summary>
/// Orchestrates extraction using an explicit trusted PDF backend and independent PDF/A validator.
/// This class does not implement a PDF parser or claim PDF/A or Factur-X conformance by itself.
/// </summary>
public enum HybridInvoiceJurisdiction
{
    FacturX, Germany
}

public sealed class HybridInvoiceReader
{
    private readonly IHybridPdfBackend backend;
    private readonly IPdfAValidator validator;
    private readonly HybridPdfLimits limits;

    private readonly HybridInvoiceJurisdiction jurisdiction;
    public HybridInvoiceReader(IHybridPdfBackend backend, IPdfAValidator validator, HybridPdfLimits? limits = null)
        : this(backend, validator, limits, HybridInvoiceJurisdiction.FacturX) { }

    public HybridInvoiceReader(IHybridPdfBackend backend, IPdfAValidator validator, HybridPdfLimits? limits, HybridInvoiceJurisdiction jurisdiction)
    {
        if (!Enum.IsDefined(jurisdiction))
            throw new ArgumentOutOfRangeException(nameof(jurisdiction));
        this.jurisdiction = jurisdiction;
        this.backend = backend ?? throw new ArgumentNullException(nameof(backend));
        this.validator = validator ?? throw new ArgumentNullException(nameof(validator));
        this.limits = limits ?? new();
        if (this.limits.MaxPdfBytes <= 0 || this.limits.MaxAttachments <= 0 || this.limits.MaxAttachmentBytes <= 0 || this.limits.MaxTotalAttachmentBytes <= 0 || this.limits.MaxIndexBytes is < 1 or > 100_000_000 || this.limits.InvoiceXmlLimits is null)
            throw new ArgumentOutOfRangeException(nameof(limits));
    }

    public HybridInvoiceResult Read(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        if (pdf.Length > limits.MaxPdfBytes)
            return Failure("PDF exceeds the configured byte limit.");
        var snapshot = (byte[])pdf.Clone();
        try
        {
            var contents = backend.Read((byte[])snapshot.Clone(), limits);
            if (contents.Attachments.Count > limits.MaxAttachments || contents.Attachments.Any(a => a.Content.Length > limits.MaxAttachmentBytes) ||
                contents.Attachments.Sum(a => (long)a.Content.Length) > limits.MaxTotalAttachmentBytes)
                return Failure("PDF attachment limits were exceeded.");
            // Names are compared literally; a sender cannot introduce a path or alternate platform separator.
            if (contents.Attachments.Any(a => string.IsNullOrEmpty(a.FileName) || a.FileName.Contains('/') || a.FileName.Contains('\\') || a.FileName.Contains('\0')))
                return Failure("PDF contains an unsafe attachment name.");
            var candidates = contents.Attachments.Where(a => HybridProfiles.IsInvoiceName(a.FileName)).ToArray();
            if (candidates.Length != 1)
                return Failure("Expected exactly one recognized invoice XML attachment.");
            var attachment = candidates[0];
            if (contents.Metadata is null || !string.Equals(contents.Metadata.FileName, attachment.FileName, StringComparison.Ordinal) ||
                !HybridProfiles.MatchesAttachment(contents.Metadata, attachment.FileName))
                return Failure("Hybrid metadata does not identify the attached invoice XML.");
            if (!string.Equals(attachment.MediaType, "text/xml", StringComparison.OrdinalIgnoreCase))
                return Failure("Invoice attachment has an unsupported media type.");
            if (attachment.Relationship is not ("Alternative" or "Source" or "Data"))
                return Failure("Invoice attachment has an unsupported associated-file relationship.");
            var xml = (byte[])attachment.Content.Clone();
            var invoice = InvoiceXml.Read(xml, limits.InvoiceXmlLimits);
            if (!invoice.Succeeded || invoice.Document?.Syntax != InvoiceSyntax.CrossIndustryInvoice)
                return Failure("Invoice attachment is not a readable CII invoice.");
            var expectedGuideline = HybridProfiles.Guideline(contents.Metadata.ConformanceLevel);
            if (expectedGuideline is null || contents.Metadata.DocumentType != "INVOICE" ||
                !HybridProfiles.Matches(contents.Metadata.ConformanceLevel, invoice.Document.CustomizationId))
                return Failure("Invoice guideline and supported hybrid metadata do not match.");
            if (!HybridProfiles.IsAllowedRelationship(contents.Metadata.ConformanceLevel, attachment.Relationship, jurisdiction))
                return Failure("Associated-file relationship is not supported for the declared hybrid profile.");
            var pdfa = validator.Validate((byte[])snapshot.Clone());
            if (!pdfa.Complete || !pdfa.IsConformant)
                return new(null, null, pdfa, [new Issue("pdfa", "error", pdfa.Complete
                    ? "The PDF failed independent PDF/A validation."
                    : "Independent PDF/A validation is unavailable or incomplete.")]);
            return new(xml, invoice.Document, pdfa, Array.Empty<Issue>())
            {
                Metadata = contents.Metadata
            };
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException or StackOverflowException))
        {
            return Failure("PDF processing failed (" + ex.GetType().Name + ").");
        }
    }

    private static HybridInvoiceResult Failure(string message) => new(null, null, null, [new Issue("hybrid-pdf", "error", message)]);
}

/// <summary>Trusted implementation must create associated-file metadata and enforce limits during processing.</summary>
public interface IHybridPdfWriter
{
    byte[] Embed(byte[] sourcePdf, byte[] invoiceXml, string conformanceLevel, HybridPdfLimits limits);
}

public sealed record HybridInvoiceWriteResult(byte[]? Pdf, IReadOnlyList<Issue> Issues)
{
    public bool Succeeded => Pdf is not null && Issues.Count == 0;
}

/// <summary>Embeds a validated CII invoice and independently checks the generated document.</summary>
public sealed class HybridInvoiceWriter
{
    private readonly IHybridPdfWriter writer;
    private readonly HybridInvoiceReader reader;
    private readonly Func<byte[], Result> validateInvoice;
    private readonly HybridPdfLimits limits;

    public HybridInvoiceWriter(IHybridPdfWriter writer, IHybridPdfBackend backend, IPdfAValidator pdfAValidator,
        Func<byte[], Result> validateInvoice, HybridPdfLimits? limits = null)
    {
        this.writer = writer ?? throw new ArgumentNullException(nameof(writer));
        this.limits = limits ?? new();
        reader = new HybridInvoiceReader(backend, pdfAValidator, this.limits);
        this.validateInvoice = validateInvoice ?? throw new ArgumentNullException(nameof(validateInvoice));
    }

    internal bool WithinInputLimits(int pdfBytes, int xmlBytes) =>
        pdfBytes <= limits.MaxPdfBytes && xmlBytes <= limits.MaxAttachmentBytes && xmlBytes <= limits.MaxTotalAttachmentBytes;

    public HybridInvoiceWriteResult Write(byte[] sourcePdf, byte[] invoiceXml, string conformanceLevel)
    {
        ArgumentNullException.ThrowIfNull(sourcePdf);
        ArgumentNullException.ThrowIfNull(invoiceXml);
        if (!WithinInputLimits(sourcePdf.Length, invoiceXml.Length))
            return Failure("Input exceeds configured size limits.");
        if (HybridProfiles.Guideline(conformanceLevel) is null)
            return Failure("Unknown hybrid invoice conformance level.");
        try
        {
            var sourceSnapshot = (byte[])sourcePdf.Clone();
            var xmlSnapshot = (byte[])invoiceXml.Clone();
            var parsed = InvoiceXml.Read(xmlSnapshot, limits.InvoiceXmlLimits);
            if (!parsed.Succeeded || parsed.Document?.Syntax != InvoiceSyntax.CrossIndustryInvoice)
                return Failure("Invoice is not a readable CII invoice.");
            if (!HybridProfiles.Matches(conformanceLevel, parsed.Document.CustomizationId))
                return Failure("Invoice guideline does not match the requested hybrid profile.");
            var validationInput = (byte[])xmlSnapshot.Clone();
            var invoiceValidation = validateInvoice(validationInput);
            if (!xmlSnapshot.AsSpan().SequenceEqual(validationInput))
                return Failure("Invoice validation changed the XML bytes.");
            if (!invoiceValidation.IsValid)
                return new(null, invoiceValidation.Issues.Count > 0 ? invoiceValidation.Issues :
                    [new Issue("hybrid-pdf", "error", "Invoice validation was incomplete.")]);
            var embeddingInput = (byte[])xmlSnapshot.Clone();
            var embedded = writer.Embed(sourceSnapshot, embeddingInput, conformanceLevel, limits);
            if (!xmlSnapshot.AsSpan().SequenceEqual(embeddingInput))
                return Failure("PDF embedding changed the invoice XML bytes.");
            if (embedded.Length > limits.MaxPdfBytes)
                return Failure("Generated PDF exceeds the configured byte limit.");
            var pdf = (byte[])embedded.Clone();
            var extracted = reader.Read(pdf);
            if (!extracted.Succeeded || extracted.Xml is null)
                return new(null, extracted.Issues);
            if (!string.Equals(extracted.Metadata?.ConformanceLevel, conformanceLevel, StringComparison.Ordinal))
                return Failure("Generated hybrid metadata does not match the requested profile.");
            if (!xmlSnapshot.AsSpan().SequenceEqual(extracted.Xml))
                return Failure("Embedded XML differs from the validated invoice.");
            return new(pdf, Array.Empty<Issue>());
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException or StackOverflowException))
        {
            return Failure("Hybrid PDF generation failed (" + ex.GetType().Name + ").");
        }
    }

    private static HybridInvoiceWriteResult Failure(string message) => new(null, [new Issue("hybrid-pdf", "error", message)]);
}

internal static class HybridProfiles
{
    public static string Version(string? level) => level == "XRECHNUNG" ? "3p0" : "1.0";

    public static string FileName(string? level) => level == "XRECHNUNG" ? "xrechnung.xml" : "factur-x.xml";

    public static bool MatchesAttachment(HybridPdfMetadata metadata, string fileName) =>
        metadata.Version == "2p0" ? metadata.ConformanceLevel != "XRECHNUNG" && fileName == "zugferd-invoice.xml" :
        metadata.Version == Version(metadata.ConformanceLevel) && fileName == FileName(metadata.ConformanceLevel);

    public static bool IsInvoiceName(string? value) =>
        string.Equals(value, "factur-x.xml", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(value, "xrechnung.xml", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(value, "zugferd-invoice.xml", StringComparison.OrdinalIgnoreCase);

    public static string DefaultRelationship(string level) => level switch
    {
        "MINIMUM" or "BASIC WL" => "Data",
        "BASIC" or "EN 16931" or "EXTENDED" or "XRECHNUNG" => "Alternative",
        _ => throw new ArgumentOutOfRangeException(nameof(level))
    };

    public static bool IsAllowedRelationship(string? level, string? relationship, HybridInvoiceJurisdiction jurisdiction = HybridInvoiceJurisdiction.FacturX) => level switch
    {
        "MINIMUM" or "BASIC WL" => relationship == "Data",
        "XRECHNUNG" => relationship == "Alternative",
        "BASIC" or "EN 16931" or "EXTENDED" when jurisdiction == HybridInvoiceJurisdiction.Germany => relationship == "Alternative",
        "BASIC" or "EN 16931" or "EXTENDED" => relationship is "Data" or "Source" or "Alternative",
        _ => false
    };

    public static bool Matches(string? level, string? guideline)
    {
        var expected = Guideline(level);
        return expected is not null && string.Equals(expected, guideline, StringComparison.Ordinal);
    }

    public static string? Guideline(string? level) => level switch
    {
        "MINIMUM" => "urn:factur-x.eu:1p0:minimum",
        "BASIC WL" => "urn:factur-x.eu:1p0:basicwl",
        "BASIC" => "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic",
        "EN 16931" => "urn:cen.eu:en16931:2017",
        "XRECHNUNG" => "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0",
        "EXTENDED" => "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended",
        _ => null
    };
}
