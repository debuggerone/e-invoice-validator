// Converts an existing PDF to a checked PDF/A-3b candidate.

using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace EInvoice.SDK.Hybrid;

/// <summary>
/// Converts an unsigned, unencrypted PDF without attachments or interactive forms. The text-layout
/// and page-count checks are evidence, not proof of pixel-for-pixel or semantic equivalence.
/// Tool paths and scratch storage must be operator-controlled. Process limits are not a sandbox.
/// </summary>
public interface IPdfA3Converter
{
    byte[] Convert(byte[] sourcePdf);
}

/// <summary>Checks a source and final PDF for preserved layout evidence; this does not prove visual identity.</summary>
public interface IPdfLayoutVerifier
{
    void VerifyPreservedLayout(byte[] sourcePdf, byte[] resultPdf);
}

public sealed class GhostscriptPdfA3Converter : IPdfA3Converter, IPdfLayoutVerifier
{
    private readonly string ghostscript, qpdf, pdfText, directory;
    private readonly byte[] icc;
    private readonly IPdfAValidator validator;
    private readonly HybridPdfLimits limits;
    private readonly TimeSpan timeout;

    public GhostscriptPdfA3Converter(string ghostscript, string qpdf, string pdfText, string privateWorkingDirectory,
        byte[] rgbIccProfile, IPdfAValidator validator, HybridPdfLimits? limits = null, TimeSpan? timeout = null)
    {
        if (!Path.IsPathFullyQualified(ghostscript) || !Path.IsPathFullyQualified(qpdf) || !Path.IsPathFullyQualified(pdfText) ||
            !Path.IsPathFullyQualified(privateWorkingDirectory)) throw new ArgumentException("Absolute tool and work paths are required.");
        ArgumentNullException.ThrowIfNull(rgbIccProfile);
        if (rgbIccProfile.Length > 4_000_000) throw new ArgumentException("ICC profile exceeds its limit.");
        _ = PdfA3TemplateGenerator.Create(rgbIccProfile, "EN 16931");
        this.ghostscript = ghostscript;
        this.qpdf = qpdf;
        this.pdfText = pdfText;
        directory = privateWorkingDirectory;
        icc = (byte[])rgbIccProfile.Clone();
        this.validator = validator ?? throw new ArgumentNullException(nameof(validator));
        this.limits = limits ?? new();
        this.timeout = timeout ?? TimeSpan.FromMinutes(2);
        if (this.limits.MaxPdfBytes <= 0 || this.limits.MaxPdfBytes > 100_000_000 || this.timeout <= TimeSpan.Zero || this.timeout > TimeSpan.FromHours(1))
            throw new ArgumentOutOfRangeException(nameof(limits));
    }

    public byte[] Convert(byte[] sourcePdf)
    {
        ArgumentNullException.ThrowIfNull(sourcePdf);
        if (sourcePdf.Length is 0 || sourcePdf.Length > limits.MaxPdfBytes) throw new InvalidDataException("Source PDF exceeds the limit or is empty.");
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
        else
        {
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var shared = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
            if ((File.GetUnixFileMode(directory) & shared) != 0) throw new InvalidOperationException("PDF conversion directory must be private.");
        }
        var work = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(work);
        else Directory.CreateDirectory(work, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var source = Path.Combine(work, "source.pdf");
        var target = Path.Combine(work, "converted.pdf");
        var profile = Path.Combine(work, "output.icc");
        var definition = Path.Combine(work, "pdfa.ps");
        var clock = Stopwatch.StartNew();
        try
        {
            WritePrivate(source, sourcePdf);
            WritePrivate(profile, icc);
            // Hex strings avoid interpreting a trusted filesystem path as PostScript source.
            var profileHex = System.Convert.ToHexString(Encoding.UTF8.GetBytes(profile));
            var ps = "%!PS\n[/_objdef {icc_PDFA} /type /stream /OBJ pdfmark\n" +
                "[{icc_PDFA} << /N 3 >> /PUT pdfmark\n[{icc_PDFA} <" + profileHex + "> (r) file /PUT pdfmark\n" +
                "[/_objdef {OutputIntent_PDFA} /type /dict /OBJ pdfmark\n" +
                "[{OutputIntent_PDFA} << /Type /OutputIntent /S /GTS_PDFA1 /DestOutputProfile {icc_PDFA} /OutputConditionIdentifier (sRGB) >> /PUT pdfmark\n" +
                "[{Catalog} << /OutputIntents [ {OutputIntent_PDFA} ] >> /PUT pdfmark\n";
            WritePrivate(definition, Encoding.ASCII.GetBytes(ps));
            var q = new QpdfAttachmentExtractor(qpdf, work, limits, timeout);
            var index = JsonNode.Parse(q.Run(["--json", "--json-key=attachments", "--json-key=encrypt", "--json-key=qpdf", source], limits.MaxIndexBytes, HybridPdfProcess.Remaining(clock, timeout)))
                ?? throw new InvalidDataException("Missing source PDF index.");
            var objects = index["qpdf"]?[1] as JsonObject ?? throw new InvalidDataException("Missing PDF objects.");
            var catalogId = objects["trailer"]?["value"]?["/Root"]?.GetValue<string>() ?? throw new InvalidDataException("Missing PDF catalog.");
            var catalog = objects["obj:" + catalogId]?["value"] as JsonObject ?? throw new InvalidDataException("Invalid PDF catalog.");
            if (index["encrypt"]?["encrypted"]?.GetValue<bool>() != false || index["attachments"] is not JsonObject attachments || attachments.Count != 0 ||
                catalog.ContainsKey("/AcroForm") || catalog.ContainsKey("/Perms") || catalog.ContainsKey("/AF") || QpdfHybridWriter.ContainsSignature(objects))
                throw new InvalidDataException("Encrypted, signed, interactive or attachment-bearing PDFs cannot be converted safely.");
            byte[] Run(string executable, string[] arguments, int max) => new QpdfAttachmentExtractor(executable, work, limits, timeout)
                .Run(arguments, max, HybridPdfProcess.Remaining(clock, timeout));
            var beforePages = Run(qpdf, ["--show-npages", source], 128);
            var beforeText = Run(pdfText, ["-enc", "UTF-8", "-layout", source, "-"], 10_000_000);
            if (beforeText.All(b => b is 9 or 10 or 12 or 13 or 32)) throw new InvalidDataException("Source PDF has no extractable text for conversion comparison.");
            _ = Run(ghostscript, ["-dSAFER", "-dBATCH", "-dNOPAUSE", "-dPDFA=3", "-dPDFACompatibilityPolicy=2",
                "-sDEVICE=pdfwrite", "-sColorConversionStrategy=RGB", "-dEmbedAllFonts=true", "-dSubsetFonts=true",
                "--permit-file-read=" + profile, "-sOutputFile=" + target, definition, source], 100_000);
            var info = new FileInfo(target);
            if (!info.Exists || info.Length <= 0 || info.Length > limits.MaxPdfBytes) throw new InvalidDataException("Converted PDF exceeds the limit or is empty.");
            if (!beforePages.AsSpan().SequenceEqual(Run(qpdf, ["--show-npages", target], 128)) ||
                !beforeText.AsSpan().SequenceEqual(Run(pdfText, ["-enc", "UTF-8", "-layout", target, "-"], 10_000_000)))
                throw new InvalidDataException("PDF page count or extracted text layout changed during conversion.");
            var result = File.ReadAllBytes(target);
            if (result.Length != info.Length || result.Length > limits.MaxPdfBytes) throw new InvalidDataException("Converted PDF changed while reading.");
            var checkedPdf = validator.Validate(result);
            if (!checkedPdf.Complete || !checkedPdf.IsConformant) throw new InvalidDataException("Converted PDF failed independent PDF/A-3 validation.");
            return result;
        }
        finally { try { Directory.Delete(work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    /// <summary>Requires matching page counts and extracted text layout after final embedding.</summary>
    public void VerifyPreservedLayout(byte[] sourcePdf, byte[] resultPdf)
    {
        ArgumentNullException.ThrowIfNull(sourcePdf);
        ArgumentNullException.ThrowIfNull(resultPdf);
        if (sourcePdf.Length is 0 || resultPdf.Length is 0 || sourcePdf.Length > limits.MaxPdfBytes || resultPdf.Length > limits.MaxPdfBytes)
            throw new InvalidDataException("PDF exceeds the layout-check limit or is empty.");
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
        else
        {
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var shared = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
            if ((File.GetUnixFileMode(directory) & shared) != 0) throw new InvalidOperationException("PDF conversion directory must be private.");
        }
        var work = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(work);
        else Directory.CreateDirectory(work, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try
        {
            var source = Path.Combine(work, "source.pdf");
            var target = Path.Combine(work, "final.pdf");
            WritePrivate(source, sourcePdf);
            WritePrivate(target, resultPdf);
            var clock = Stopwatch.StartNew();
            byte[] Run(string executable, string[] arguments, int max) => new QpdfAttachmentExtractor(executable, work, limits, timeout)
                .Run(arguments, max, HybridPdfProcess.Remaining(clock, timeout));
            var sourceText = Run(pdfText, ["-enc", "UTF-8", "-layout", source, "-"], 10_000_000);
            if (sourceText.All(b => b is 9 or 10 or 12 or 13 or 32) ||
                !sourceText.AsSpan().SequenceEqual(Run(pdfText, ["-enc", "UTF-8", "-layout", target, "-"], 10_000_000)) ||
                !Run(qpdf, ["--show-npages", source], 128).AsSpan().SequenceEqual(Run(qpdf, ["--show-npages", target], 128)))
                throw new InvalidDataException("Final PDF page count or extracted text layout changed.");
        }
        finally { try { Directory.Delete(work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    private static void WritePrivate(string path, byte[] bytes)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var file = new FileStream(path, options);
        file.Write(bytes);
    }
}
