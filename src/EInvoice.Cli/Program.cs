using System.Text.Json;
using EInvoice.SDK;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

static int Usage()
{
    Console.Error.WriteLine("Usage:");
    Console.Error.WriteLine("  einvoice inspect <invoice.xml>");
    Console.Error.WriteLine("  einvoice convert <UblInvoice|UblCreditNote|CrossIndustryInvoice> <source.xml> <output.xml> [--allow-lossy]");
    Console.Error.WriteLine("  einvoice validate <rule-package-root> <rule-version> <invoice.xml>");
    return 64;
}

static byte[] ReadInput(string path)
{
    var file = new FileInfo(path);
    if (!file.Exists) throw new FileNotFoundException("Invoice input was not found.", path);
    if (file.Length > 40_000_000) throw new InvalidDataException("Invoice input exceeds the 40 MB limit.");
    return File.ReadAllBytes(path);
}

try
{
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
        await File.WriteAllBytesAsync(args[3], converted.Xml!);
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
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}
