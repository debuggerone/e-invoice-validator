// Produces a bounded, self-contained printable view of the existing invoice model.

using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using EInvoice.SDK.Hybrid;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.SDK.Rendering;

/// <summary>A rendering and its explicit omissions. Rendering does not validate invoice business rules.</summary>
public sealed record InvoiceHtmlResult(string? Html, IReadOnlyList<string> Omissions, IReadOnlyList<Issue> Issues)
{
    public bool Succeeded => Html is not null && Issues.Count == 0;
}

/// <summary>Renders supported UBL and CII invoices without fetching resources or executing document content.</summary>
public static class InvoiceHtmlRenderer
{
    private const int MaximumHtmlCharacters = 16_000_000, MaximumFieldCharacters = 262_144, MaximumFields = 50_000;

    /// <summary>Parses and renders invoice XML. Unsupported source paths are reported as omissions.</summary>
    public static InvoiceHtmlResult RenderXml(byte[] xml, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var parsed = InvoiceXml.Read(xml);
            if (!parsed.Succeeded || parsed.Document is null) return new(null, [], parsed.Issues);
            return Render(parsed, culture ?? CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OverflowException or System.Xml.XmlException)
        { return Failure("Invoice rendering could not complete within its limits."); }
    }

    /// <summary>Renders the exact XML extracted and independently checked by the supplied hybrid reader.</summary>
    public static InvoiceHtmlResult RenderHybrid(byte[] pdf, HybridInvoiceReader reader, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        ArgumentNullException.ThrowIfNull(reader);
        var hybrid = reader.Read(pdf);
        if (!hybrid.Succeeded || hybrid.Xml is null)
            return new(null, [], hybrid.Issues.Count == 0 ? [new Issue("render", "error", "Hybrid invoice could not be read.")] : hybrid.Issues);
        var result = RenderXml(hybrid.Xml, culture);
        if (!result.Succeeded) return result;
        return result with { Omissions = result.Omissions.Concat(["Original PDF pages and other PDF attachments are not displayed."]).ToArray() };
    }

    private static InvoiceHtmlResult Render(InvoiceReadResult parsed, CultureInfo culture)
    {
        var invoice = parsed.Document!;
        // Freeze caller-selected formatting so later mutations cannot alter a render in progress.
        var format = CultureInfo.ReadOnly((CultureInfo)culture.Clone());
        var output = new StringBuilder();
        var omissions = new List<string>();
        var fields = 0;
        var changedControls = false;
        void Add(string value)
        {
            if (value.Length > MaximumHtmlCharacters - output.Length) throw new InvalidOperationException("HTML output exceeds its limit.");
            output.Append(value);
        }
        string Safe(string? value)
        {
            if (value is null) return "";
            if (value.Length > MaximumFieldCharacters) throw new InvalidOperationException("A rendered field exceeds its limit.");
            var safe = new StringBuilder(value.Length);
            foreach (var c in value)
            {
                if ((char.IsControl(c) && c is not ('\n' or '\t')) || c is '\u061c' or '\u200e' or '\u200f' or >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u206f')
                {
                    safe.Append("[U+").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture)).Append(']');
                    changedControls = true;
                }
                else safe.Append(c);
            }
            return HtmlEncoder.Default.Encode(safe.ToString());
        }
        string Value(object? value) => value switch
        {
            null => "",
            DateOnly date => date.ToString("d", format),
            decimal amount => amount.ToString(null, format),
            bool flag => flag ? "Yes" : "No",
            IFormattable item => item.ToString(null, format) ?? "",
            _ => value.ToString() ?? ""
        };
        void Cell(object? value) { Add("<td><bdi dir=\"auto\">"); Add(Safe(Value(value))); Add("</bdi></td>"); }
        void Item(string label, object? value)
        {
            if (value is null) return;
            Add("<dt>"); Add(Safe(label)); Add("</dt><dd><bdi dir=\"auto\">"); Add(Safe(Value(value))); Add("</bdi></dd>");
        }
        void Omit(string message)
        {
            if (message.Length > MaximumFieldCharacters || omissions.Count >= MaximumFields) throw new InvalidOperationException("Omission list exceeds its limit.");
            omissions.Add(message);
        }
        string title = invoice.TypeCode switch { "380" => "Invoice", "381" => "Credit note", null when invoice.Syntax == InvoiceSyntax.UblCreditNote => "Credit note", _ => "Invoice document" };
        Add("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>");
        Add(Safe(title)); Add("</title><meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'\"><style>body{font:16px/1.45 system-ui,sans-serif;color:#111;background:#fff;margin:2rem}main{max-width:72rem;margin:auto}h1,h2{line-height:1.2}dl{display:grid;grid-template-columns:minmax(10rem,1fr) 3fr;gap:.25rem 1rem}dt{font-weight:700}dd{margin:0}table{border-collapse:collapse;width:100%;margin:1rem 0}caption{text-align:left;font-weight:700}th,td{border:1px solid #555;padding:.35rem;text-align:left;vertical-align:top}bdi,dd,td,li{white-space:pre-wrap;overflow-wrap:anywhere}.notice{border-left:.3rem solid #333;padding:.5rem 1rem}@media print{body{margin:0;font-size:10pt}main{max-width:none}thead{display:table-header-group}tr{break-inside:avoid}h2{break-after:avoid}}</style></head><body><main><h1>");
        Add(Safe(title)); Add("</h1><p class=\"notice\">This view is not invoice validation. Review omissions and the original document.</p><section aria-labelledby=\"invoice-details\"><h2 id=\"invoice-details\">Invoice details</h2><dl>");
        Item("Number", invoice.Id); Item("Document type code", invoice.TypeCode); Item("Issue date", invoice.IssueDate); Item("Due date", invoice.DueDate); Item("Currency", invoice.CurrencyCode);
        Item("Seller", invoice.Seller?.Name); Item("Buyer", invoice.Buyer?.Name); Item("Buyer reference", invoice.BuyerReference);
        Item("Purchase order", invoice.PurchaseOrderReference); Item("Payment reference", invoice.PaymentReference); Item("Payment terms", invoice.PaymentTerms);
        Add("</dl></section><section aria-labelledby=\"items\"><h2 id=\"items\">Invoice lines</h2><table><caption>Invoice lines and amounts</caption><thead><tr><th scope=\"col\">Line</th><th scope=\"col\">Description</th><th scope=\"col\">Quantity</th><th scope=\"col\">Unit</th><th scope=\"col\">Unit price</th><th scope=\"col\">Net amount</th><th scope=\"col\">Tax category</th><th scope=\"col\">Tax rate (%)</th></tr></thead><tbody>");
        foreach (var line in invoice.Lines)
        {
            if (++fields > MaximumFields) throw new InvalidOperationException("Invoice contains too many fields.");
            Add("<tr>"); Cell(line.Id); Cell(line.Description); Cell(line.Quantity); Cell(line.UnitCode); Cell(line.UnitPrice); Cell(line.NetAmount); Cell(line.TaxCategoryCode); Cell(line.TaxPercent); Add("</tr>");
        }
        Add("</tbody></table></section><section aria-labelledby=\"taxes\"><h2 id=\"taxes\">Tax breakdown</h2><table><caption>Tax categories and amounts</caption><thead><tr><th scope=\"col\">Category</th><th scope=\"col\">Rate (%)</th><th scope=\"col\">Taxable amount</th><th scope=\"col\">Tax amount</th><th scope=\"col\">Exemption reason</th></tr></thead><tbody>");
        foreach (var tax in invoice.TaxSubtotals)
        {
            if (++fields > MaximumFields) throw new InvalidOperationException("Invoice contains too many fields.");
            Add("<tr>"); Cell(tax.CategoryCode); Cell(tax.Percent); Cell(tax.TaxableAmount); Cell(tax.TaxAmount); Cell(tax.ExemptionReason); Add("</tr>");
        }
        Add("</tbody></table></section><section aria-labelledby=\"adjustments\"><h2 id=\"adjustments\">Allowances and charges</h2><table><caption>Document and line adjustments</caption><thead><tr><th scope=\"col\">Scope</th><th scope=\"col\">Type</th><th scope=\"col\">Amount</th><th scope=\"col\">Reason</th><th scope=\"col\">Tax category</th><th scope=\"col\">Tax rate (%)</th></tr></thead><tbody>");
        void Adjustment(string scope, InvoiceAdjustment adjustment)
        {
            if (++fields > MaximumFields) throw new InvalidOperationException("Invoice contains too many fields.");
            Add("<tr>"); Cell(scope); Cell(adjustment.IsCharge is null ? "Unspecified" : adjustment.IsCharge.Value ? "Charge" : "Allowance");
            Cell(adjustment.Amount); Cell(adjustment.Reason); Cell(adjustment.TaxCategoryCode); Cell(adjustment.TaxPercent); Add("</tr>");
        }
        foreach (var adjustment in invoice.Adjustments) Adjustment("Document", adjustment);
        for (var index = 0; index < invoice.Lines.Count; index++)
            foreach (var adjustment in invoice.Lines[index].Adjustments ?? [])
                Adjustment("Line " + (index + 1).ToString(CultureInfo.InvariantCulture), adjustment);
        Add("</tbody></table></section><section aria-labelledby=\"totals\"><h2 id=\"totals\">Totals</h2><dl>");
        Item("Line total", invoice.Totals?.LineExtensionAmount); Item("Allowances", invoice.Totals?.AllowanceTotalAmount); Item("Charges", invoice.Totals?.ChargeTotalAmount);
        Item("Tax exclusive", invoice.Totals?.TaxExclusiveAmount); Item("Tax", invoice.Totals?.TaxAmount); Item("Tax inclusive", invoice.Totals?.TaxInclusiveAmount);
        Item("Prepaid", invoice.Totals?.PrepaidAmount); Item("Rounding", invoice.Totals?.PayableRoundingAmount); Item("Payable", invoice.Totals?.PayableAmount);
        Add("</dl></section><section aria-labelledby=\"references\"><h2 id=\"references\">References</h2><dl>");
        Item("Buyer reference", invoice.BuyerReference); Item("Purchase order", invoice.PurchaseOrderReference); Item("Sales order", invoice.SalesOrderReference);
        Item("Contract", invoice.ContractReference); Item("Project", invoice.ProjectReference); Item("Tender", invoice.TenderReference);
        Item("Previous invoice", invoice.ReferencedInvoiceId); Item("Previous invoice date", invoice.ReferencedInvoiceDate);
        Add("</dl></section><section aria-labelledby=\"attachments\"><h2 id=\"attachments\">Supporting documents</h2><table><caption>Attachment and reference metadata; locations are not opened</caption><thead><tr><th scope=\"col\">Identifier</th><th scope=\"col\">Description</th><th scope=\"col\">Filename</th><th scope=\"col\">Media type</th><th scope=\"col\">Location</th></tr></thead><tbody>");
        foreach (var attachment in invoice.SupportingDocuments)
        {
            if (++fields > MaximumFields) throw new InvalidOperationException("Invoice contains too many fields.");
            Add("<tr>"); Cell(attachment.Id); Cell(attachment.Description); Cell(attachment.FileName); Cell(attachment.MimeType); Cell(attachment.Uri); Add("</tr>");
        }
        Add("</tbody></table></section><section aria-labelledby=\"modeled\"><h2 id=\"modeled\">All modeled details</h2><p>Additional references, adjustments, payment information and attachment metadata are listed below. Locations are text and are never opened.</p><dl>");
        static string HumanLabel(string name)
        {
            var label = new StringBuilder();
            for (var i = 0; i < name.Length; i++)
            {
                if (i > 0 && char.IsUpper(name[i]) && (char.IsLower(name[i - 1]) || char.IsDigit(name[i - 1]))) label.Append(' ');
                label.Append(name[i]);
            }
            return label.ToString();
        }
        void Walk(object? value, string path, int depth)
        {
            if (value is null) return;
            if (depth > 12 || ++fields > MaximumFields) throw new InvalidOperationException("Invoice contains too many fields.");
            if (value is byte[] bytes)
            {
                Omit(path + ": binary content (" + bytes.Length.ToString(CultureInfo.InvariantCulture) + " bytes)");
                return;
            }
            if (value is string or decimal or DateOnly or bool || value.GetType().IsEnum)
            { Item(path, value); return; }
            if (value is IEnumerable sequence)
            {
                var index = 0;
                foreach (var element in sequence) Walk(element, path + " [" + (++index).ToString(CultureInfo.InvariantCulture) + "]", depth + 1);
                return;
            }
            foreach (var property in value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                if (property.GetIndexParameters().Length != 0) continue;
                if (value is InvoiceDocument && property.Name == nameof(InvoiceDocument.Extensions)) continue;
                var label = HumanLabel(property.Name);
                Walk(property.GetValue(value), path.Length == 0 ? label : path + " / " + label, depth + 1);
            }
        }
        Walk(invoice, "", 0);
        Add("</dl></section>");
        foreach (var path in parsed.UnsupportedPaths.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal)) Omit("Unmodeled source: " + path);
        foreach (var extension in invoice.Extensions.OrderBy(x => x.SourcePath, StringComparer.Ordinal)) Omit("Preserved extension content: " + extension.SourcePath);
        foreach (var omission in omissions) _ = Safe(omission);
        if (changedControls) Omit("Control or bidirectional formatting characters are displayed as U+ codes.");
        Add("<section aria-labelledby=\"omissions\"><h2 id=\"omissions\">Omissions and limitations</h2>");
        if (omissions.Count == 0) Add("<p>No omitted modeled fields were reported.</p>");
        else
        {
            Add("<ul>");
            foreach (var omission in omissions) { Add("<li><bdi dir=\"auto\">"); Add(Safe(omission)); Add("</bdi></li>"); }
            Add("</ul>");
        }
        Add("<p>Binary attachments are not displayed. For hybrid PDFs, original pages and other PDF attachments are not displayed. This view does not validate the invoice or prove the original PDF appearance.</p></section></main></body></html>");
        return new(output.ToString(), omissions.AsReadOnly(), []);
    }

    private static InvoiceHtmlResult Failure(string message) => new(null, [], [new Issue("render", "error", message)]);
}
