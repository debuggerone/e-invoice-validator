using EInvoice.SDK.Hybrid;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

// Keep extraction and nested XML limits within the configured HTTP input budget.
internal static class ApiHybridReadLimits
{
    internal static HybridPdfLimits Create(int maxBytes, int maxAttachments, int maxIndexBytes, int standardRequestBytes)
    {
        if (maxBytes is < 1 or > XmlInputLimits.HardMaxBytes || maxAttachments is < 1 or > 10_000 ||
            maxIndexBytes is < 1 or > XmlInputLimits.HardMaxBytes || standardRequestBytes is < 1 or > XmlInputLimits.HardMaxBytes)
            throw new ArgumentOutOfRangeException(nameof(maxBytes));
        if (maxBytes > standardRequestBytes)
            return new HybridPdfLimits(maxBytes, maxAttachments, maxBytes, maxBytes)
            {
                MaxIndexBytes = maxIndexBytes,
                InvoiceXmlLimits = new InvoiceReadLimits(maxBytes, maxBytes, maxBytes, maxBytes)
                    { MaxNodes = XmlInputLimits.HardMaxNodes }
            };
        var pdf = new HybridPdfLimits();
        var xml = new InvoiceReadLimits();
        return new HybridPdfLimits(Math.Min(pdf.MaxPdfBytes, maxBytes), maxAttachments,
            Math.Min(pdf.MaxAttachmentBytes, maxBytes), Math.Min(pdf.MaxTotalAttachmentBytes, maxBytes))
        {
            MaxIndexBytes = maxIndexBytes,
            InvoiceXmlLimits = new InvoiceReadLimits(Math.Min(xml.MaxBytes, maxBytes), Math.Min(xml.MaxCharacters, maxBytes),
                Math.Min(xml.MaxSupportingDocumentBytes, maxBytes), Math.Min(xml.MaxSupportingDocumentTotalBytes, maxBytes))
        };
    }
}
