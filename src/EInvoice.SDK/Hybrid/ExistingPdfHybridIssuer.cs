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
        if (!writer.WithinInputLimits(sourcePdf.Length, invoiceXml.Length))
            return new(null, [new Issue("hybrid-pdf", "error", "Input exceeds configured size limits.")]);
        var source = (byte[])sourcePdf.Clone();
        var xml = (byte[])invoiceXml.Clone();
        try
        {
            var result = writer.Write(converter.Convert((byte[])source.Clone()), xml, profile);
            if (result.Succeeded && result.Pdf is not null && converter is IPdfLayoutVerifier layout)
                layout.VerifyPreservedLayout(source, (byte[])result.Pdf.Clone());
            return result;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or OperationCanceledException))
        {
            if (ex is QpdfExecutionException qpdf && Environment.GetEnvironmentVariable("EINVOICE_HYBRID_DEBUG_DIAGNOSTICS") == "1")
                Console.Error.WriteLine($"PDF tool exit {qpdf.ExitCode}: {System.Text.Encoding.UTF8.GetString(qpdf.Diagnostic.AsSpan(0, Math.Min(qpdf.Diagnostic.Length, 2000)))} {System.Text.Encoding.UTF8.GetString(qpdf.Output.AsSpan(0, Math.Min(qpdf.Output.Length, 2000)))}");
            return new(null, [new Issue("hybrid-pdf", "error", "Existing PDF conversion, embedding or layout check failed (" + ex.GetType().Name + ").")]);
        }
    }
}
