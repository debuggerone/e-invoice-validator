using System.Text.Json;
using System.Globalization;
using EInvoice.SDK.Hybrid;
using EInvoice.SDK.Rendering;
using EInvoice.SDK.RuleUpdates;
using static CliFiles;

internal static class DocumentPresentationCommand
{
    internal static async Task<int?> Run(string[] args)
    {
        if (args.Length is >= 4 and <= 7 && args[0] == "render-html")
        {
            if (args[1] is not ("xml" or "pdf") || args[1] == "xml" && args.Length > 5)
                throw new ArgumentException("Select xml or pdf and applicable rendering options.");
            var culture = args.Length >= 5 ? CultureInfo.GetCultureInfo(args[4]) : CultureInfo.InvariantCulture;
            var input = args[2] == "-" ? await ReadStandardInputAsync(40_000_000) : ReadInput(args[2]);
            InvoiceHtmlResult rendered;
            if (args[1] == "xml") rendered = InvoiceHtmlRenderer.RenderXml(input, culture);
            else
            {
                var qpdf = Environment.GetEnvironmentVariable("EINVOICE_QPDF_PATH");
                var vera = Environment.GetEnvironmentVariable("EINVOICE_VERAPDF_PATH");
                var work = Environment.GetEnvironmentVariable("EINVOICE_HYBRID_WORK_PATH");
                if (string.IsNullOrWhiteSpace(qpdf) || string.IsNullOrWhiteSpace(vera) || string.IsNullOrWhiteSpace(work) ||
                    !Path.IsPathFullyQualified(qpdf) || !Path.IsPathFullyQualified(vera) || !Path.IsPathFullyQualified(work))
                    throw new ArgumentException("Hybrid rendering requires absolute qpdf, veraPDF and work-directory paths.");
                var selection = HybridInvoiceReadOptions.Resolve(args.Length >= 6 ? args[5] : null, args.Length >= 7 ? args[6] : null);
                var reader = new PdfTools(qpdf, vera, work).Reader(selection);
                rendered = InvoiceHtmlRenderer.RenderHybrid(input, reader, culture);
            }
            if (!rendered.Succeeded)
            {
                Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "incomplete", rendered.Issues }));
                return 3;
            }
            var html = System.Text.Encoding.UTF8.GetBytes(rendered.Html!);
            if (args[3] == "-") await Console.OpenStandardOutput().WriteAsync(html);
            else await WriteOutputAsync(args[3], html, privateFile: true);
            Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "rendered", rendered.Omissions }));
            return 0;
        }
        if (args.Length is >= 7 and <= 9 && args[0] == "compare-pdf")
        {
            if (args.Skip(3).Take(4).Any(path => !Path.IsPathFullyQualified(path))) throw new ArgumentException("Tool and work paths must be absolute.");
            var selection = HybridInvoiceReadOptions.Resolve(args.Length >= 8 ? args[7] : null, args.Length >= 9 ? args[8] : null);
            var reader = new PdfTools(args[3], args[4], args[6]).Reader(selection);
            var extractor = new PdftotextInvoiceExtractor(args[5], Path.Combine(args[6], "pdf-text"), CultureInfo.GetCultureInfo(args[2]));
            var input = args[1] == "-" ? await ReadStandardInputAsync(40_000_000) : ReadInput(args[1]);
            var comparison = new HybridInvoiceComparer(reader, extractor).Compare(input);
            Console.WriteLine(JsonSerializer.Serialize(comparison));
            return comparison.HasDifferences ? 2 : comparison.HasInconclusiveFields || comparison.Fields.Count == 0 ? 3 : 0;
        }
        if (args.Length is >= 6 and <= 8 && args[0] == "extract-pdf")
        {
            if (!Path.IsPathFullyQualified(args[3]) || !Path.IsPathFullyQualified(args[4]) || !Path.IsPathFullyQualified(args[5]))
                throw new ArgumentException("Tool and work paths must be absolute.");
            var selection = HybridInvoiceReadOptions.Resolve(args.Length >= 7 ? args[6] : null, args.Length >= 8 ? args[7] : null);
            var input = args[1] == "-" ? await ReadStandardInputAsync(40_000_000) : ReadInput(args[1]);
            var reader = new PdfTools(args[3], args[4], args[5]).Reader(selection);
            var extracted = reader.Read(input);
            if (!extracted.Succeeded)
            {
                Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "incomplete", extracted.Issues, extracted.PdfA }));
                return 3;
            }
            if (args[2] == "-") await Console.OpenStandardOutput().WriteAsync(extracted.Xml!);
            else await WriteOutputAsync(args[2], extracted.Xml!);
            Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "valid" }));
            return 0;
        }
        return null;
    }
}
