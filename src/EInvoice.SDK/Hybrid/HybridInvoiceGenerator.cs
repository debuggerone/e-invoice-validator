// Generates hybrid invoices with embedded XML.

using System.Globalization;
using System.Text;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.SDK.Hybrid;

/// <summary>Creates a bounded visual representation and hybrid PDF from the same serialized CII invoice.</summary>
public sealed class HybridInvoiceGenerator
{
    private readonly HybridInvoiceWriter writer;

    public HybridInvoiceGenerator(HybridInvoiceWriter writer) => this.writer = writer ?? throw new ArgumentNullException(nameof(writer));

    public HybridInvoiceWriteResult Create(InvoiceDocument document, byte[] rgbIccProfile, byte[] trueTypeFont, string conformanceLevel)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(rgbIccProfile);
        ArgumentNullException.ThrowIfNull(trueTypeFont);
        try
        {
            if (document.Syntax != InvoiceSyntax.CrossIndustryInvoice || !HybridProfiles.Matches(conformanceLevel, document.CustomizationId))
                return Failure("The CII invoice guideline must match the requested hybrid profile.");
            // Render the parsed serialization, not the input object, so the visible values originate
            // from the exact XML that is sent to the validation and embedding pipeline.
            var xml = InvoiceXml.Write(document);
            var parsed = InvoiceXml.Read(xml);
            if (!parsed.Succeeded || parsed.Document is null || parsed.UnsupportedPaths.Count != 0)
                return Failure("The generated CII cannot be represented by the supported invoice model.");
            var losses = InvoiceConverter.CompareModel(document, parsed.Document);
            if (losses.Count != 0)
                return Failure("CII serialization changed modeled fields: " + string.Join(", ", losses));
            var font = new EmbeddedTrueTypeFont(trueTypeFont);
            var pages = RenderSummary(parsed.Document, font);
            var template = PdfA3TemplateGenerator.CreateWithPages(rgbIccProfile, conformanceLevel, pages, font);
            return writer.Write(template, xml, conformanceLevel);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException or OverflowException)
        {
            return Failure("Invoice rendering failed: " + ex.Message);
        }
    }

    private static HybridInvoiceWriteResult Failure(string message) => new(null, [new Issue("hybrid-pdf", "error", message)]);

    // Unsupported characters and overflow fail instead of replacing invoice data.
    private static IReadOnlyList<byte[]> RenderSummary(InvoiceDocument invoice, EmbeddedTrueTypeFont font)
    {
        static string Value(object? value) => value switch
        {
            null => "-",
            DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture) ?? "-",
            _ => value.ToString() ?? "-"
        };
        var lines = new List<string>
        {
            "INVOICE SUMMARY - SEE EMBEDDED XML FOR FULL DETAILS",
            "NUMBER: " + Value(invoice.Id),
            "ISSUED: " + Value(invoice.IssueDate) + "  DUE: " + Value(invoice.DueDate),
            "SELLER: " + Value(invoice.Seller?.Name),
            "BUYER: " + Value(invoice.Buyer?.Name),
            "CURRENCY: " + Value(invoice.CurrencyCode),
            "ITEMS:"
        };
        foreach (var item in invoice.Lines)
        {
            lines.Add("ID: " + Value(item.Id) + "  " + Value(item.Description));
            lines.Add("QTY: " + Value(item.Quantity) + " " + Value(item.UnitCode) + "  PRICE: " + Value(item.UnitPrice) + "  NET: " + Value(item.NetAmount));
        }
        lines.Add("NET: " + Value(invoice.Totals?.TaxExclusiveAmount));
        lines.Add("TAX: " + Value(invoice.Totals?.TaxAmount));
        lines.Add("GROSS: " + Value(invoice.Totals?.TaxInclusiveAmount));
        lines.Add("PAYABLE: " + Value(invoice.Totals?.PayableAmount));
        lines.Add("MODELED DETAILS:");
        AppendFields(invoice, "", 0);
        var wrapped = new List<string>();
        foreach (var line in lines)
        {
            var current = new StringBuilder();
            var width = 0;
            foreach (var c in line)
            {
                if (c == '\n')
                {
                    wrapped.Add(current.ToString());
                    current.Clear();
                    width = 0;
                    continue;
                }
                var advance = font.Add(c);
                if (width + advance > 51500 && current.Length > 0)
                {
                    wrapped.Add(current.ToString());
                    current.Clear();
                    width = 0;
                }
                if (advance > 51500)
                    throw new ArgumentException($"Glyph U+{(int)c:X4} exceeds page width.");
                current.Append(c);
                width += advance;
            }
            wrapped.Add(current.ToString());
            if (wrapped.Count > 4200)
                throw new ArgumentException("Invoice exceeds the page limit.");
        }
        var pages = new List<byte[]>();
        for (var first = 0; first < wrapped.Count; first += 42)
        {
            var output = new StringBuilder("0 0 0 rg\n");
            for (var row = 0; row < Math.Min(42, wrapped.Count - first); row++)
            {
                output.Append("BT /F1 10 Tf 40 ").Append(800 - row * 18).Append(" Td <");
                foreach (var c in wrapped[first + row])
                    output.Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                output.Append("> Tj ET\n");
            }
            pages.Add(Encoding.ASCII.GetBytes(output.ToString()));
        }
        return pages;

        void AppendFields(object? value, string path, int depth)
        {
            if (value is null)
                return;
            if (depth > 8 || lines.Count > 4200)
                throw new ArgumentException("Invoice exceeds the rendering limit.");
            if (value is string or decimal or DateOnly or bool || value.GetType().IsEnum)
            {
                lines.Add(path + ": " + Value(value));
                return;
            }
            if (value is byte[] bytes)
            {
                lines.Add(path + ": BINARY CONTENT (" + bytes.Length.ToString(CultureInfo.InvariantCulture) + " BYTES), SEE EMBEDDED XML");
                return;
            }
            if (value is System.Collections.IEnumerable collection)
            {
                var index = 0;
                foreach (var item in collection)
                    AppendFields(item, path + " " + (++index).ToString(CultureInfo.InvariantCulture), depth + 1);
                return;
            }
            foreach (var property in value.GetType().GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public))
                AppendFields(property.GetValue(value), path.Length == 0 ? property.Name : path + "/" + property.Name, depth + 1);
        }
    }

}
