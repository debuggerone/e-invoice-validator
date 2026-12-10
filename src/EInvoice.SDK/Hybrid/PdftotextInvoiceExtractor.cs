// Runs a separately installed PDF text extractor with bounded output and private scratch files.

using System.Globalization;
using System.Text;

namespace EInvoice.SDK.Hybrid;

/// <summary>
/// Uses a trusted Poppler pdftotext installation and parses conservative labeled fields.
/// Process resource limits do not provide filesystem or network isolation; use OS isolation
/// appropriate to the input. Extracted text may be hidden or incomplete.
/// </summary>
public sealed class PdftotextInvoiceExtractor : IHybridInvoiceVisualExtractor
{
    private readonly string executable;
    private readonly string workDirectory;
    private readonly HybridPdfLimits limits;
    private readonly TimeSpan timeout;
    private readonly CultureInfo culture;

    public PdftotextInvoiceExtractor(string executable, string privateWorkingDirectory, CultureInfo culture,
        HybridPdfLimits? limits = null, TimeSpan? timeout = null)
    {
        if (!Path.IsPathFullyQualified(executable)) throw new ArgumentException("An absolute executable path is required.", nameof(executable));
        if (!Path.IsPathFullyQualified(privateWorkingDirectory)) throw new ArgumentException("An absolute private working directory is required.", nameof(privateWorkingDirectory));
        this.executable = executable;
        workDirectory = privateWorkingDirectory;
        this.culture = CultureInfo.ReadOnly((CultureInfo)(culture ?? throw new ArgumentNullException(nameof(culture))).Clone());
        this.limits = limits ?? new();
        this.timeout = timeout ?? TimeSpan.FromMinutes(2);
        if (this.limits.MaxPdfBytes <= 0 || this.timeout <= TimeSpan.Zero || this.timeout > TimeSpan.FromHours(1))
            throw new ArgumentOutOfRangeException(nameof(limits));
    }

    public IReadOnlyDictionary<string, IReadOnlyList<string>> Extract(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        if (pdf.Length > limits.MaxPdfBytes) throw new InvalidDataException("PDF exceeds the configured byte limit.");
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(workDirectory);
        else
        {
            Directory.CreateDirectory(workDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var shared = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
            if ((File.GetUnixFileMode(workDirectory) & shared) != 0)
                throw new InvalidOperationException("PDF text working directory must be private.");
        }
        var path = Path.Combine(workDirectory, Guid.NewGuid().ToString("N") + ".pdf");
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var file = new FileStream(path, options)) file.Write(pdf);
            var runner = new QpdfAttachmentExtractor(executable, workDirectory, limits, timeout);
            var bytes = runner.Run(["-enc", "UTF-8", "-layout", path, "-"], 10_000_000);
            var text = new UTF8Encoding(false, true).GetString(bytes);
            return new HybridInvoiceTextExtractor(_ => text, culture).Extract(pdf);
        }
        finally
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
