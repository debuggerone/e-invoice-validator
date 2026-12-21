using System.Text.Json;
using EInvoice.SDK.Invoices;
using EInvoice.SDK.RuleUpdates;
using EInvoice.SDK.France;
using EInvoice.Validation;
using static CliOutput;
using static CliFiles;

internal static class ConversionCommand
{
    internal static async Task<int?> Run(string[] args)
    {
        if ((args.Length == 2 || args.Length == 3 && args[2] == "--large-input") && args[0] == "inspect")
        {
            var large = args.Length == 3;
            var result = large ? InvoiceXml.Read(ReadInput(args[1], XmlInputLimits.HardMaxBytes), FrenchInvoiceIntakePolicy.DefaultInvoiceReadLimits)
                : InvoiceXml.Read(ReadInput(args[1]));
            Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
            return result.Document is null ? 2 : 0;
        }

        if (args.Length is >= 4 and <= 6 && args[0] == "convert")
        {
            if (!Enum.GetNames<InvoiceSyntax>().Contains(args[1], StringComparer.OrdinalIgnoreCase) ||
                !Enum.TryParse<InvoiceSyntax>(args[1], ignoreCase: true, out var syntax))
                return Usage();
            var options = args.Skip(4).ToArray();
            if (options.Any(option => option is not ("--allow-lossy" or "--large-input")) || options.Distinct(StringComparer.Ordinal).Count() != options.Length)
                return Usage();
            var allowLossy = options.Contains("--allow-lossy", StringComparer.Ordinal);
            var large = options.Contains("--large-input", StringComparer.Ordinal);
            var converted = large ? EInvoice.SDK.Invoices.InvoiceConverter.Convert(ReadInput(args[2], XmlInputLimits.HardMaxBytes), syntax, allowLossy, FrenchInvoiceIntakePolicy.DefaultInvoiceReadLimits)
                : EInvoice.SDK.Invoices.InvoiceConverter.Convert(ReadInput(args[2]), syntax, allowLossy);
            if (!converted.Succeeded)
            {
                Console.Error.WriteLine(JsonSerializer.Serialize(new
                {
                    converted.Losses,
                    converted.Issues
                }, new JsonSerializerOptions { WriteIndented = true }));
                return 2;
            }
            await WriteOutputAsync(args[3], converted.Xml!);
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                output = Path.GetFullPath(args[3]),
                converted.Losses
            }, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        return null;
    }
}
