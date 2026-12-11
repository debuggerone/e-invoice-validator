// Reads the request envelope for adding invoice XML to an existing PDF.

using System.Text;
using System.Text.Json;

namespace EInvoice.SDK.Invoices;

public sealed record ExistingPdfJsonInput(byte[] InvoiceJson, byte[] Pdf);

public static class ExistingPdfJson
{
    /// <summary>The invoice property uses the unchanged version 1 invoice contract.</summary>
    public static ExistingPdfJsonInput Read(byte[] json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (json.Length > 40_000_000) throw new JsonException("Request exceeds the byte limit.");
        using var parsed = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 66 });
        if (parsed.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException("An object is required.");
        JsonElement invoice = default, pdf = default;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in parsed.RootElement.EnumerateObject())
        {
            if (!seen.Add(property.Name)) throw new JsonException("Duplicate request property.");
            if (property.NameEquals("invoice")) invoice = property.Value;
            else if (property.NameEquals("pdf")) pdf = property.Value;
            else throw new JsonException("Unknown request property.");
        }
        if (invoice.ValueKind != JsonValueKind.Object || pdf.ValueKind != JsonValueKind.String)
            throw new JsonException("Invoice and base64 PDF are required.");
        var invoiceBytes = Encoding.UTF8.GetBytes(invoice.GetRawText());
        _ = InvoiceJson.Read(invoiceBytes);
        byte[] pdfBytes;
        try { pdfBytes = pdf.GetBytesFromBase64(); }
        catch (FormatException ex) { throw new JsonException("Invalid base64 PDF.", ex); }
        if (pdfBytes.Length is 0 or > 20_000_000) throw new JsonException("PDF exceeds the input limit or is empty.");
        return new(invoiceBytes, pdfBytes);
    }
}
