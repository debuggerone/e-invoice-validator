using System.Text.Json;
using EInvoice.SDK;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

static int Usage(int exitCode = 64)
{
    var output = exitCode == 0 ? Console.Out : Console.Error;
    output.WriteLine("Usage:");
    output.WriteLine("  einvoice inspect <invoice.xml>");
    output.WriteLine("  einvoice convert <UblInvoice|UblCreditNote|CrossIndustryInvoice> <source.xml> <output.xml> [--allow-lossy]");
    output.WriteLine("  einvoice validate <rule-package-root> <rule-version> <invoice.xml>");
    return exitCode;
}

static byte[] ReadInput(string path)
{
    const int limit = 40_000_000;
    using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    if (input.Length > limit) throw new InvalidDataException("Invoice input exceeds the 40 MB limit.");
    var bytes = new byte[checked((int)input.Length)];
    int filled = 0, read;
    while (filled < bytes.Length && (read = input.Read(bytes, filled, bytes.Length - filled)) != 0) filled += read;
    if (filled < bytes.Length) { Array.Resize(ref bytes, filled); return bytes; }
    int next = input.ReadByte();
    if (next < 0) return bytes;
    if (bytes.Length == limit) throw new InvalidDataException("Invoice input exceeds the 40 MB limit.");
    using var output = new MemoryStream();
    output.Write(bytes);
    output.WriteByte((byte)next);
    var buffer = new byte[65536];
    while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
    {
        if (output.Length + read > limit) throw new InvalidDataException("Invoice input exceeds the 40 MB limit.");
        output.Write(buffer, 0, read);
    }
    return output.ToArray();
}

static async Task WriteOutputAsync(string path, byte[] content)
{
    var destination = Path.GetFullPath(path);
    var directory = Path.GetDirectoryName(destination)!;
    var temporary = Path.Combine(directory, ".einvoice-" + Guid.NewGuid().ToString("N") + ".tmp");
    try
    {
        await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.WriteThrough))
        {
            await stream.WriteAsync(content);
            await stream.FlushAsync();
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, destination, overwrite: true);
    }
    finally { if (File.Exists(temporary)) File.Delete(temporary); }
}

try
{
    if (args.Length == 1 && (args[0] == "--help" || args[0] == "-h")) return Usage(0);
    if (args.Length == 2 && args[0] == "inspect")
    {
        var result = InvoiceXml.Read(ReadInput(args[1]));
        Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        return result.Document is null ? 2 : 0;
    }

    if ((args.Length == 4 || args.Length == 5) && args[0] == "convert")
    {
        if (!Enum.GetNames<InvoiceSyntax>().Contains(args[1], StringComparer.OrdinalIgnoreCase) ||
            !Enum.TryParse<InvoiceSyntax>(args[1], ignoreCase: true, out var syntax)) return Usage();
        var allowLossy = args.Length == 5 && args[4] == "--allow-lossy";
        if (args.Length == 5 && !allowLossy) return Usage();
        var converted = EInvoice.SDK.Invoices.InvoiceConverter.Convert(ReadInput(args[2]), syntax, allowLossy);
        if (!converted.Succeeded)
        {
            Console.Error.WriteLine(JsonSerializer.Serialize(new { converted.Losses, converted.Issues }, new JsonSerializerOptions { WriteIndented = true }));
            return 2;
        }
        await WriteOutputAsync(args[3], converted.Xml!);
        Console.WriteLine(JsonSerializer.Serialize(new { output = Path.GetFullPath(args[3]), converted.Losses }, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }

    if (args.Length == 4 && args[0] == "validate")
    {
        var sdk = EInvoiceSdk.FromRulePackage(args[1]);
        var result = sdk.Validate(ReadInput(args[3]), args[2]);
        Console.WriteLine(JsonSerializer.Serialize(new { result.Complete, result.IsValid, result.Issues }, new JsonSerializerOptions { WriteIndented = true }));
        return result.IsValid ? 0 : 2;
    }

    return Usage();
}
catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is ArgumentException)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}
