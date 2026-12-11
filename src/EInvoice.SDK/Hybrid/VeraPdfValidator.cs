// Interprets veraPDF validation results for hybrid invoices.

using System.Diagnostics;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace EInvoice.SDK.Hybrid;

/// <summary>PDF/A-3 validation levels supported by the veraPDF adapter.</summary>
public enum PdfA3Level
{
    A, B, U
}

/// <summary>Adapter for a separately installed, trusted veraPDF CLI. The caller manages its version and runtime.</summary>
public sealed class VeraPdfValidator : IPdfAValidator
{
    private readonly int maxPdfBytes;
    private const int MaxOutputCharacters = 2_000_000;
    private readonly string executable;
    private readonly string workingDirectory;
    private readonly TimeSpan timeout;
    private readonly string flavour;

    public VeraPdfValidator(string executable, string privateWorkingDirectory, TimeSpan? timeout = null, PdfA3Level level = PdfA3Level.B)
        : this(executable, privateWorkingDirectory, timeout, level, 50_000_000) { }

    /// <summary>Creates a validator with an explicit bounded PDF size limit.</summary>
    public VeraPdfValidator(string executable, string privateWorkingDirectory, TimeSpan? timeout, PdfA3Level level, int maxPdfBytes)
    {
        if (maxPdfBytes is < 1 or > 100_000_000) throw new ArgumentOutOfRangeException(nameof(maxPdfBytes));
        this.maxPdfBytes = maxPdfBytes;
        if (!Path.IsPathFullyQualified(executable))
            throw new ArgumentException("An absolute trusted executable path is required.", nameof(executable));
        if (!Path.IsPathFullyQualified(privateWorkingDirectory))
            throw new ArgumentException("An absolute private working directory is required.", nameof(privateWorkingDirectory));
        this.executable = executable;
        workingDirectory = privateWorkingDirectory;
        this.timeout = timeout ?? TimeSpan.FromMinutes(2);
        flavour = level switch
        {
            PdfA3Level.A => "3a",
            PdfA3Level.B => "3b",
            PdfA3Level.U => "3u",
            _ => throw new ArgumentOutOfRangeException(nameof(level))
        };
        if (this.timeout <= TimeSpan.Zero || this.timeout > TimeSpan.FromHours(1))
            throw new ArgumentOutOfRangeException(nameof(timeout));
    }

    public PdfAValidationResult Validate(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        if (pdf.Length > maxPdfBytes)
            return Failed("PDF exceeds the validator byte limit.");
        string? path = null;
        try
        {
            if (OperatingSystem.IsWindows())
                Directory.CreateDirectory(workingDirectory);
            else
            {
                Directory.CreateDirectory(workingDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                var mode = File.GetUnixFileMode(workingDirectory);
                var sharedAccess = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
                if ((mode & sharedAccess) != 0)
                    return Failed("veraPDF working directory must be private to the application account.");
            }
            path = Path.Combine(workingDirectory, Guid.NewGuid().ToString("N") + ".pdf");
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var file = new FileStream(path, options))
                file.Write(pdf);
            var start = HybridPdfProcess.Command(executable, timeout, maxPdfBytes, java: true);
            foreach (var arg in new[] { "--format", "xml", "--flavour", flavour, "--maxfailuresdisplayed", "1", path })
                start.ArgumentList.Add(arg);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start validator.");
            using var cancellation = new CancellationTokenSource(timeout);
            try
            {
                var output = ReadBoundedAsync(process.StandardOutput, cancellation.Token);
                var errors = ReadBoundedAsync(process.StandardError, cancellation.Token);
                process.WaitForExitAsync(cancellation.Token).GetAwaiter().GetResult();
                var report = output.GetAwaiter().GetResult();
                var errorOutput = errors.GetAwaiter().GetResult();
                if (process.ExitCode is not (0 or 1) || report.Truncated || errorOutput.Truncated)
                    return Failed("veraPDF exited unsuccessfully or exceeded its output limit.");
                var parsed = ParseReport(report.Value, flavour);
                // Exit 1 denotes nonconformance, but may also occur on some
                // execution failures. Never accept it as a compliant document.
                if (process.ExitCode == 1 && (!parsed.Complete || parsed.IsConformant))
                    return Failed("veraPDF exit code disagrees with a complete nonconformance report.");
                return parsed;
            }
            catch
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit();
                }
                throw;
            }
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            return Failed("veraPDF execution failed (" + ex.GetType().Name + ").");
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

    private static async Task<(string Value, bool Truncated)> ReadBoundedAsync(StreamReader reader, CancellationToken cancellation)
    {
        var result = new StringBuilder();
        var buffer = new char[4096];
        bool truncated = false;
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), cancellation)) != 0)
        {
            var remaining = MaxOutputCharacters - result.Length;
            if (read > remaining)
                truncated = true;
            if (remaining > 0)
                result.Append(buffer, 0, Math.Min(read, remaining));
        }
        return (result.ToString(), truncated);
    }

    internal static PdfAValidationResult ParseReport(string xml, string flavour = "3b")
    {
        if (flavour is not ("3a" or "3b" or "3u"))
            return Failed("Unsupported PDF/A validation level.");
        try
        {
            using var input = new StringReader(xml);
            using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxOutputCharacters });
            var document = XDocument.Load(reader);
            var jobs = document.Root?.Element("jobs")?.Elements("job").ToArray();
            var summary = document.Root?.Element("batchSummary");
            var report = jobs is { Length: 1 } ? jobs[0].Element("validationReport") : null;
            var reports = summary?.Element("validationReports");
            if (summary is null || (string?)summary.Attribute("totalJobs") != "1" ||
                new[] { "failedToParse", "encrypted", "outOfMemory", "veraExceptions" }.Any(a => (string?)summary.Attribute(a) != "0") ||
                reports is null || (string?)reports.Attribute("failedJobs") != "0" || reports.Value != "1" ||
                report is null || !string.Equals((string?)report.Attribute("profileName"), "PDF/A-" + flavour + " validation profile", StringComparison.OrdinalIgnoreCase))
                return Failed("veraPDF report is incomplete or does not contain the expected PDF/A-" + flavour + " result.");
            return (string?)report.Attribute("isCompliant") switch
            {
                "true" when (string?)reports.Attribute("compliant") == "1" && (string?)reports.Attribute("nonCompliant") == "0" => new(true, true, Array.Empty<string>()),
                "false" when (string?)reports.Attribute("compliant") == "0" && (string?)reports.Attribute("nonCompliant") == "1" => new(true, false, ["PDF/A-" + flavour + " validation failed."]),
                _ => Failed("veraPDF report has no conformance result.")
            };
        }
        catch (XmlException) { return Failed("veraPDF returned an invalid XML report."); }
    }

    private static PdfAValidationResult Failed(string message) => new(false, false, [message]);
}
