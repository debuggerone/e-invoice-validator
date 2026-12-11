// Generates hybrid invoices with embedded XML.

using System.Globalization;
using System.Text;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.SDK.Hybrid;

/// <summary>Selectable presentation styles for the generated PDF.</summary>
public enum HybridInvoiceDesign { Classic, Modern, Compact }

/// <summary>Creates a bounded visual representation and hybrid PDF from the same serialized CII invoice.</summary>
public sealed class HybridInvoiceGenerator
{
    private readonly HybridInvoiceWriter writer;

    public HybridInvoiceGenerator(HybridInvoiceWriter writer) => this.writer = writer ?? throw new ArgumentNullException(nameof(writer));

    public HybridInvoiceWriteResult Create(InvoiceDocument document, byte[] rgbIccProfile, byte[] trueTypeFont, string conformanceLevel) =>
        Create(document, rgbIccProfile, trueTypeFont, conformanceLevel, CultureInfo.InvariantCulture, HybridInvoiceDesign.Classic);

    /// <summary>Renders monetary and date values using the supplied presentation culture.</summary>
    public HybridInvoiceWriteResult Create(InvoiceDocument document, byte[] rgbIccProfile, byte[] trueTypeFont, string conformanceLevel, CultureInfo culture) =>
        Create(document, rgbIccProfile, trueTypeFont, conformanceLevel, culture, HybridInvoiceDesign.Classic);

    /// <summary>Selects a presentation design and culture without changing the embedded XML.</summary>
    public HybridInvoiceWriteResult Create(InvoiceDocument document, byte[] rgbIccProfile, byte[] trueTypeFont, string conformanceLevel, CultureInfo culture, HybridInvoiceDesign design)
    {
        ArgumentNullException.ThrowIfNull(culture);
        if (!Enum.IsDefined(design)) throw new ArgumentOutOfRangeException(nameof(design));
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
            return CreateFromXml(xml, rgbIccProfile, trueTypeFont, conformanceLevel, culture, design);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException or OverflowException)
        {
            return Failure("Invoice rendering failed: " + ex.Message);
        }
    }

    /// <summary>Renders and embeds the exact supplied XML, subject to the writer's validation.</summary>
    public HybridInvoiceWriteResult CreateFromXml(byte[] invoiceXml, byte[] rgbIccProfile, byte[] trueTypeFont,
        string conformanceLevel, CultureInfo culture, HybridInvoiceDesign design)
    {
        ArgumentNullException.ThrowIfNull(invoiceXml);
        ArgumentNullException.ThrowIfNull(rgbIccProfile);
        ArgumentNullException.ThrowIfNull(trueTypeFont);
        ArgumentNullException.ThrowIfNull(culture);
        if (!Enum.IsDefined(design)) throw new ArgumentOutOfRangeException(nameof(design));
        var xml = (byte[])invoiceXml.Clone();
        try
        {
            var parsed = InvoiceXml.Read(xml);
            if (!parsed.Succeeded || parsed.Document is null || parsed.UnsupportedPaths.Count != 0 ||
                parsed.Document.Syntax != InvoiceSyntax.CrossIndustryInvoice || !HybridProfiles.Matches(conformanceLevel, parsed.Document.CustomizationId))
                return Failure("The CII invoice must be fully representable and match the requested hybrid profile.");
            var font = new EmbeddedTrueTypeFont(trueTypeFont);
            var pages = RenderSummary(parsed.Document, font, culture, design);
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
    private static IReadOnlyList<byte[]> RenderSummary(InvoiceDocument invoice, EmbeddedTrueTypeFont font, CultureInfo culture, HybridInvoiceDesign design)
    {
        string Value(object? value) => value switch
        {
            null => "-",
            DateOnly date => date.ToString("d", culture),
            IFormattable formattable => formattable.ToString(null, culture) ?? "-",
            _ => value.ToString() ?? "-"
        };
        var lines = new List<string>
        {
            invoice.TypeCode switch { "380" => "INVOICE", "381" => "CREDIT NOTE", _ => "INVOICE DOCUMENT (" + Value(invoice.TypeCode) + ")" },
            "NUMBER: " + Value(invoice.Id),
            "ISSUED: " + Value(invoice.IssueDate) + "  DUE: " + Value(invoice.DueDate),
            "SELLER: " + Value(invoice.Seller?.Name),
            "SELLER ADDRESS: " + Value(invoice.Seller?.Street) + ", " + Value(invoice.Seller?.PostalCode) + " " + Value(invoice.Seller?.City) + ", " + Value(invoice.Seller?.CountryCode),
            "BUYER: " + Value(invoice.Buyer?.Name),
            "BUYER ADDRESS: " + Value(invoice.Buyer?.Street) + ", " + Value(invoice.Buyer?.PostalCode) + " " + Value(invoice.Buyer?.City) + ", " + Value(invoice.Buyer?.CountryCode),
            "CURRENCY: " + Value(invoice.CurrencyCode),
            "ITEMS:"
        };
        var table = new Dictionary<int, string[]>();
        void TableRow(params string[] cells)
        {
            table.Add(lines.Count, cells);
            lines.Add("");
        }
        TableRow("ITEM / DESCRIPTION", "QUANTITY", "UNIT PRICE", "NET AMOUNT");
        foreach (var item in invoice.Lines)
            TableRow(Value(item.Id) + "  " + Value(item.Description), Value(item.Quantity) + " " + Value(item.UnitCode),
                Value(item.UnitPrice), Value(item.NetAmount));
        lines.Add("TAX BREAKDOWN:");
        foreach (var tax in invoice.TaxSubtotals)
            lines.Add("CATEGORY: " + Value(tax.CategoryCode) + "  RATE: " + Value(tax.Percent) + "%  TAXABLE: " + Value(tax.TaxableAmount) + "  TAX: " + Value(tax.TaxAmount));
        lines.Add("LINE TOTAL: " + Value(invoice.Totals?.LineExtensionAmount));
        if (invoice.Totals?.AllowanceTotalAmount is not null)
            lines.Add("ALLOWANCES: " + Value(invoice.Totals?.AllowanceTotalAmount));
        if (invoice.Totals?.ChargeTotalAmount is not null)
            lines.Add("CHARGES: " + Value(invoice.Totals?.ChargeTotalAmount));
        lines.Add("NET: " + Value(invoice.Totals?.TaxExclusiveAmount));
        lines.Add("TAX: " + Value(invoice.Totals?.TaxAmount));
        lines.Add("GROSS: " + Value(invoice.Totals?.TaxInclusiveAmount));
        if (invoice.Totals?.PrepaidAmount is not null)
            lines.Add("PREPAID: " + Value(invoice.Totals?.PrepaidAmount));
        if (invoice.Totals?.PayableRoundingAmount is not null)
            lines.Add("ROUNDING: " + Value(invoice.Totals?.PayableRoundingAmount));
        lines.Add("PAYABLE: " + Value(invoice.Totals?.PayableAmount));
        lines.Add("PAYMENT ACCOUNT: " + Value(invoice.Payment?.AccountId));
        lines.Add("PAYMENT INSTITUTION: " + Value(invoice.Payment?.FinancialInstitutionId));
        lines.Add("PAYMENT REFERENCE: " + Value(invoice.PaymentReference));
        lines.Add("PAYMENT TERMS: " + Value(invoice.PaymentTerms));
        lines.Add("ADDITIONAL INVOICE DETAILS:");
        AppendFields(invoice, "", 0);
        // Each cell is wrapped independently and kept inside its column. Long rows
        // continue on following lines/pages rather than clipping invoice values.
        var wrapped = new List<(int X, string Text)[]>();
        List<string> Wrap(string text, int limit)
        {
            var result = new List<string>();
            var current = new StringBuilder();
            var width = 0;
            foreach (var c in text)
            {
                if (c == '\n')
                {
                    result.Add(current.ToString());
                    current.Clear();
                    width = 0;
                    continue;
                }
                var advance = font.Add(c);
                if (advance > limit)
                    throw new ArgumentException($"Glyph U+{(int)c:X4} exceeds column width.");
                if (width + advance > limit && current.Length > 0)
                {
                    result.Add(current.ToString());
                    current.Clear();
                    width = 0;
                }
                current.Append(c);
                width += advance;
            }
            result.Add(current.ToString());
            return result;
        }
        for (var index = 0; index < lines.Count; index++)
        {
            if (table.TryGetValue(index, out var cells))
            {
                int[] x = [40, 295, 365, 460];
                int[] widths = [24500, 6000, 8500, 9500];
                var columns = cells.Select((cell, column) => Wrap(cell, widths[column])).ToArray();
                for (var row = 0; row < columns.Max(column => column.Count); row++)
                    wrapped.Add(columns.Select((column, i) => (x[i], row < column.Count ? column[row] : "")).ToArray());
            }
            else
                wrapped.AddRange(Wrap(lines[index], 51500).Select(text => new[] { (40, text) }));
            if (wrapped.Count > 4200)
                throw new ArgumentException("Invoice exceeds the page limit.");
        }
        var pages = new List<byte[]>();
        var rowsPerPage = design == HybridInvoiceDesign.Compact ? 50 : 42;
        var rowHeight = design == HybridInvoiceDesign.Compact ? 15 : 18;
        var fontSize = design == HybridInvoiceDesign.Compact ? 9 : 10;
        for (var first = 0; first < wrapped.Count; first += rowsPerPage)
        {
            var output = new StringBuilder("0 0 0 rg\n");
            if (design == HybridInvoiceDesign.Modern && first == 0)
                output.Append("0.15 0.30 0.43 rg 35 791 525 22 re f\n");
            for (var row = 0; row < Math.Min(rowsPerPage, wrapped.Count - first); row++)
            {
                output.Append(design == HybridInvoiceDesign.Modern && first == 0 && row == 0 ? "1 1 1 rg\n" : "0 0 0 rg\n");
                foreach (var segment in wrapped[first + row])
                {
                    output.Append("BT /F1 ").Append(fontSize).Append(" Tf ").Append(segment.X).Append(' ').Append(800 - row * rowHeight).Append(" Td <");
                    foreach (var c in segment.Text)
                        output.Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                    output.Append("> Tj ET\n");
                }
            }
            pages.Add(Encoding.ASCII.GetBytes(output.ToString()));
        }
        return pages;

        static string HumanLabel(string name)
        {
            var label = new StringBuilder();
            for (var i = 0; i < name.Length; i++)
            {
                if (i > 0 && char.IsUpper(name[i]) && (char.IsLower(name[i - 1]) || char.IsDigit(name[i - 1])))
                    label.Append(' ');
                label.Append(name[i]);
            }
            return label.ToString();
        }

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
                AppendFields(property.GetValue(value), path.Length == 0 ? HumanLabel(property.Name) : path + " / " + HumanLabel(property.Name), depth + 1);
        }
    }

}
