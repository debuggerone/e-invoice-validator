// NativeAOT frontend for the existing framed, managed validation worker.

using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

const int MaxXml = 40_000_000;
const int MaxMetadata = 16_384;
const int MaxOutput = 8_000_000;

if (args.Length == 1 && (args[0] is "--help" or "-h"))
{
    Console.WriteLine("Usage: einvoice-native validate <absolute-worker> <package-root> <version> <invoice.xml> [public-key.pem signature-file]");
    return 0;
}
if (args.Length is not (5 or 7) || args[0] != "validate")
{
    Console.Error.WriteLine("Usage: einvoice-native validate <absolute-worker> <package-root> <version> <invoice.xml> [public-key.pem signature-file]");
    return 64;
}
try
{
    if (!Path.IsPathFullyQualified(args[1]) || !File.Exists(args[1]))
        throw new InvalidDataException("An available absolute worker executable is required.");
    var packageRoot = Path.GetFullPath(args[2]);
    if (string.IsNullOrWhiteSpace(args[3]) || args[3].Length > 256 || args[3].Any(char.IsControl))
        throw new InvalidDataException("An explicit bounded rule version is required.");
    byte[] invoice;
    await using (var file = new FileStream(args[4], FileMode.Open, FileAccess.Read, FileShare.Read))
    {
        if (file.Length > MaxXml) throw new InvalidDataException("Invoice exceeds the input byte limit.");
        invoice = new byte[checked((int)file.Length)];
        await file.ReadExactlyAsync(invoice);
        if (file.ReadByte() != -1) throw new InvalidDataException("Invoice changed while reading.");
    }
    using var metadata = new MemoryStream();
    using (var json = new Utf8JsonWriter(metadata))
    {
        json.WriteStartObject();
        json.WriteString("PackageRoot", packageRoot);
        json.WriteString("Version", args[3]);
        json.WriteNumber("XmlLength", invoice.Length);
        json.WriteEndObject();
    }
    if (metadata.Length is <= 0 or > MaxMetadata) throw new InvalidDataException("Worker metadata exceeds its limit.");
    var start = new ProcessStartInfo(args[1])
    {
        UseShellExecute = false,
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        CreateNoWindow = true
    };
    var systemRoot = Environment.GetEnvironmentVariable("SystemRoot");
    var temporary = Environment.GetEnvironmentVariable(OperatingSystem.IsWindows() ? "TEMP" : "TMPDIR");
    start.Environment.Clear();
    if (OperatingSystem.IsWindows() && !string.IsNullOrEmpty(systemRoot)) start.Environment["SystemRoot"] = systemRoot;
    if (!string.IsNullOrEmpty(temporary)) start.Environment[OperatingSystem.IsWindows() ? "TEMP" : "TMPDIR"] = temporary;
    if (args.Length == 7)
    {
        await using var publicFile = new FileStream(args[5], FileMode.Open, FileAccess.Read, FileShare.Read);
        var pem = new System.Text.UTF8Encoding(false, true).GetString(await ReadLimitedAsync(publicFile, 16384, CancellationToken.None));
        if (pem.Contains("PRIVATE KEY", StringComparison.Ordinal))
            throw new InvalidDataException("Expected a bounded public RSA key.");
        using var key = RSA.Create();
        key.ImportFromPem(pem);
        if (key.KeySize < 2048) throw new InvalidDataException("RSA trust key must be at least 2048 bits.");
        await using var signatureFile = new FileStream(args[6], FileMode.Open, FileAccess.Read, FileShare.Read);
        var signature = await ReadLimitedAsync(signatureFile, 8192, CancellationToken.None);
        if (signature.Length is 0 or > 8192) throw new InvalidDataException("Invalid signature size.");
        start.Environment["EINVOICE_WORKER_RULE_TRUST_REQUIRED"] = "true";
        start.Environment["EINVOICE_WORKER_RULE_PUBLIC_KEY"] = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        start.Environment["EINVOICE_WORKER_RULE_SIGNATURE"] = Convert.ToBase64String(signature);
    }
    using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start validation worker.");
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    try
    {
        var stdout = ReadLimitedAsync(process.StandardOutput.BaseStream, MaxOutput, deadline.Token);
        var stderr = ReadLimitedAsync(process.StandardError.BaseStream, 1_000_000, deadline.Token);
        var write = WriteRequestAsync(process.StandardInput.BaseStream, metadata.ToArray(), invoice, deadline.Token);
        var tasks = new List<Task> { stdout, stderr, write };
        while (tasks.Count > 0)
        {
            var completed = await Task.WhenAny(tasks);
            tasks.Remove(completed);
            await completed;
            if (ReferenceEquals(completed, write)) process.StandardInput.Close();
        }
        await process.WaitForExitAsync(deadline.Token);
        if (process.ExitCode != 0) throw new InvalidDataException("Validation worker failed.");
        using var response = JsonDocument.Parse(await stdout, new JsonDocumentOptions { MaxDepth = 128 });
        var root = response.RootElement;
        if (!root.TryGetProperty("Error", out var error) || error.ValueKind != JsonValueKind.Null ||
            !root.TryGetProperty("Result", out var result) || result.ValueKind != JsonValueKind.Object ||
            !result.TryGetProperty("Complete", out var complete) || complete.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            !result.TryGetProperty("IsValid", out var valid) || valid.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            !result.TryGetProperty("Outcome", out var outcome) || outcome.ValueKind != JsonValueKind.String ||
            !result.TryGetProperty("Issues", out var issues) || issues.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Validation worker response is incomplete.");
        var outcomeText = outcome.GetString();
        if (outcomeText is not ("valid" or "rejected" or "incomplete") ||
            (outcomeText == "valid") != valid.GetBoolean() || (outcomeText == "valid" && !complete.GetBoolean()) ||
            (outcomeText == "incomplete" && complete.GetBoolean()))
            throw new InvalidDataException("Validation worker outcome is inconsistent.");
        Console.WriteLine(result.GetRawText());
        return outcomeText switch { "valid" => 0, "rejected" => 2, _ => 3 };
    }
    catch
    {
        if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
        throw;
    }
}
catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or CryptographicException or JsonException or OperationCanceledException or System.ComponentModel.Win32Exception)
{
    Console.Error.WriteLine("Validation could not be completed (" + ex.GetType().Name + ").");
    return 3;
}

static async Task WriteRequestAsync(Stream stream, byte[] metadata, byte[] invoice, CancellationToken token)
{
    var header = new byte[4];
    BinaryPrimitives.WriteInt32BigEndian(header, metadata.Length);
    await stream.WriteAsync(header, token);
    await stream.WriteAsync(metadata, token);
    await stream.WriteAsync(invoice, token);
    await stream.FlushAsync(token);
}

static async Task<byte[]> ReadLimitedAsync(Stream stream, int maximum, CancellationToken token)
{
    using var result = new MemoryStream();
    var buffer = new byte[8192];
    int count;
    while ((count = await stream.ReadAsync(buffer, token)) != 0)
    {
        if (result.Length + count > maximum) throw new InvalidDataException("Worker output exceeds its limit.");
        result.Write(buffer, 0, count);
    }
    return result.ToArray();
}
