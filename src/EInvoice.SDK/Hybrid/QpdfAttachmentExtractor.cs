// Extracts embedded invoice attachments using qpdf.

using System.Diagnostics;
using System.Text.Json;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.SDK.Hybrid;

public sealed record QpdfExtractionResult(byte[]? Xml, IReadOnlyList<Issue> Issues)
{
    public bool Succeeded => Xml is not null && Issues.Count == 0;
}

// Diagnostic bytes are available only to the project integration runner. The
// exception message intentionally contains no document or filesystem content.
internal sealed class QpdfExecutionException(int exitCode, byte[] diagnostic, byte[] output) : InvalidOperationException("qpdf did not complete successfully.")
{
    internal int ExitCode { get; } = exitCode;
    internal byte[] Diagnostic { get; } = diagnostic;
    internal byte[] Output { get; } = output;
}

/// <summary>
/// Extracts a single named CII attachment using a separately installed trusted qpdf executable.
/// This low-level extractor does not check PDF/A, associated-file relations or XMP metadata.
/// Execute qpdf in an OS resource-limited environment for untrusted PDFs.
/// </summary>
public sealed class QpdfAttachmentExtractor
{
    private readonly string executable;
    private readonly string workDirectory;
    private readonly HybridPdfLimits limits;
    private readonly TimeSpan timeout;

    public QpdfAttachmentExtractor(string executable, string privateWorkingDirectory, HybridPdfLimits? limits = null, TimeSpan? timeout = null)
    {
        if (!Path.IsPathFullyQualified(executable))
            throw new ArgumentException("An absolute qpdf path is required.", nameof(executable));
        if (!Path.IsPathFullyQualified(privateWorkingDirectory))
            throw new ArgumentException("An absolute private working directory is required.", nameof(privateWorkingDirectory));
        this.executable = executable;
        workDirectory = privateWorkingDirectory;
        this.limits = limits ?? new();
        if (this.limits.MaxPdfBytes <= 0 || this.limits.MaxAttachments <= 0 || this.limits.MaxAttachmentBytes <= 0 || this.limits.MaxTotalAttachmentBytes <= 0 || this.limits.MaxIndexBytes is < 1 or > 100_000_000)
            throw new ArgumentOutOfRangeException(nameof(limits));
        this.timeout = timeout ?? TimeSpan.FromMinutes(2);
        if (this.timeout <= TimeSpan.Zero || this.timeout > TimeSpan.FromHours(1))
            throw new ArgumentOutOfRangeException(nameof(timeout));
    }

    public QpdfExtractionResult Extract(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        if (pdf.Length > limits.MaxPdfBytes)
            return Failed("PDF exceeds the configured byte limit.");
        var clock = Stopwatch.StartNew();
        string? path = null;
        try
        {
            if (OperatingSystem.IsWindows())
                Directory.CreateDirectory(workDirectory);
            else
            {
                Directory.CreateDirectory(workDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                var shared = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
                if ((File.GetUnixFileMode(workDirectory) & shared) != 0)
                    return Failed("qpdf working directory must be private.");
            }
            path = Path.Combine(workDirectory, Guid.NewGuid().ToString("N") + ".pdf");
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var file = new FileStream(path, options))
                file.Write(pdf);
            var json = Run(["--json", "--json-key=attachments", "--json-key=encrypt", path], limits.MaxIndexBytes, HybridPdfProcess.Remaining(clock, timeout));
            using var index = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
            var root = index.RootElement;
            if (!root.TryGetProperty("encrypt", out var encryption) || !encryption.TryGetProperty("encrypted", out var encrypted) || encrypted.ValueKind != JsonValueKind.False)
                return Failed("Encrypted or unrecognized PDF is not accepted.");
            if (!root.TryGetProperty("attachments", out var attachments) || attachments.ValueKind != JsonValueKind.Object)
                return Failed("Attachment index is unavailable.");
            var entries = attachments.EnumerateObject().ToArray();
            if (entries.Length > limits.MaxAttachments)
                return Failed("Too many attachments.");
            var matches = entries.Where(e => e.Value.TryGetProperty("preferredname", out var name) && name.ValueKind == JsonValueKind.String &&
                HybridProfiles.IsInvoiceName(name.GetString())).ToArray();
            if (matches.Length != 1)
                return Failed("Expected exactly one recognized invoice attachment.");
            var key = matches[0].Name;
            if (key.Length > 1024 || key.Contains('\0'))
                return Failed("Invalid attachment key.");
            var xml = Run(["--show-attachment=" + key, path], Math.Min(limits.MaxAttachmentBytes, limits.MaxTotalAttachmentBytes), HybridPdfProcess.Remaining(clock, timeout));
            var parsed = InvoiceXml.Read(xml, limits.InvoiceXmlLimits);
            if (!parsed.Succeeded || parsed.Document?.Syntax != InvoiceSyntax.CrossIndustryInvoice)
                return Failed("Attachment is not readable CII invoice XML.");
            return new(xml, Array.Empty<Issue>());
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            return Failed("qpdf extraction failed (" + ex.GetType().Name + ").");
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

    internal byte[] Run(string[] arguments, int maxBytes, TimeSpan? budget = null)
    {
        var effective = budget ?? timeout;
        if (effective <= TimeSpan.Zero || effective > timeout)
            throw new ArgumentOutOfRangeException(nameof(budget));
        var start = HybridPdfProcess.Command(executable, effective, limits.MaxPdfBytes);
        // PDF tools must use the private operation directory for temporary files.
        start.Environment["TMPDIR"] = workDirectory;
        start.Environment["TMP"] = workDirectory;
        start.Environment["TEMP"] = workDirectory;
        foreach (var arg in arguments)
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start qpdf.");
        using var cancellation = new CancellationTokenSource(effective);
        try
        {
            var stdout = ReadLimitedAsync(process.StandardOutput.BaseStream, maxBytes, cancellation.Token);
            var stderr = ReadLimitedAsync(process.StandardError.BaseStream, 100_000, cancellation.Token);
            // Stop the child as soon as either pipe exceeds its cap, rather than waiting for its exit.
            var first = Task.WhenAny(stdout, stderr).GetAwaiter().GetResult();
            first.GetAwaiter().GetResult();
            Task.WhenAll(stdout, stderr).GetAwaiter().GetResult();
            process.WaitForExitAsync(cancellation.Token).GetAwaiter().GetResult();
            if (process.ExitCode != 0)
                throw new QpdfExecutionException(process.ExitCode, stderr.Result, stdout.Result);
            return stdout.Result;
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

    private static async Task<byte[]> ReadLimitedAsync(Stream stream, int maxBytes, CancellationToken cancellation)
    {
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellation)) != 0)
        {
            if (output.Length + read > maxBytes)
                throw new InvalidDataException("qpdf output limit exceeded.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private static QpdfExtractionResult Failed(string message) => new(null, [new Issue("hybrid-pdf", "error", message)]);
}
