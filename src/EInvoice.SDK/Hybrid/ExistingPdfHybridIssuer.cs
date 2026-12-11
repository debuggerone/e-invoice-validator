// Converts and embeds a validated CII invoice into an existing PDF.

using EInvoice.Validation;

namespace EInvoice.SDK.Hybrid;

/// <summary>Coordinates conversion and the existing independently validated hybrid writer.</summary>
public sealed class ExistingPdfHybridIssuer
{
    private readonly IPdfA3Converter converter;
    private readonly HybridInvoiceWriter writer;

    public ExistingPdfHybridIssuer(IPdfA3Converter converter, HybridInvoiceWriter writer)
    {
        this.converter = converter ?? throw new ArgumentNullException(nameof(converter));
        this.writer = writer ?? throw new ArgumentNullException(nameof(writer));
    }

    public HybridInvoiceWriteResult Issue(byte[] sourcePdf, byte[] invoiceXml, string profile)
    {
        ArgumentNullException.ThrowIfNull(sourcePdf);
        ArgumentNullException.ThrowIfNull(invoiceXml);
        try { return writer.Write(converter.Convert(sourcePdf), invoiceXml, profile); }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or OperationCanceledException))
        { return new(null, [new Issue("hybrid-pdf", "error", "Existing PDF conversion failed (" + ex.GetType().Name + ").")]); }
    }
}
