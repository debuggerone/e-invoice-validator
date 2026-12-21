// Positional CLI arguments end here. Each external tool owns its working directory.
using EInvoice.SDK.Hybrid;
using EInvoice.Validation;

internal sealed record PdfTools(string Qpdf, string VeraPdf, string Work, string? Ghostscript = null, string? PdfText = null)
{
    internal static PdfTools Generated(string[] args) => new PdfTools(args[8], args[9], args[10]).Checked();
    internal static PdfTools Embedded(string[] args) => new PdfTools(args[7], args[8], args[9]).Checked();
    internal static PdfTools Existing(string[] args) => new PdfTools(args[9], args[10], args[12], args[8], args[11]).Checked();

    private PdfTools Checked()
    {
        if (new[] { Qpdf, VeraPdf, Work, Ghostscript, PdfText }.Any(path => path is not null && !Path.IsPathFullyQualified(path)))
            throw new ArgumentException("Hybrid executables and working directory must be absolute paths.");
        return this;
    }

    private string QpdfWork => Path.Combine(Work, "qpdf");
    private string VeraWork => Path.Combine(Work, "verapdf");

    internal HybridInvoiceReader Reader(HybridInvoiceReadOptions selection) =>
        new(new QpdfHybridBackend(Qpdf, QpdfWork), new VeraPdfValidator(VeraPdf, VeraWork, level: selection.Level),
            null, selection.Jurisdiction);

    internal static Func<byte[], Result> Bind(byte[] validated, Result result)
    {
        var snapshot = validated.ToArray();
        return candidate => candidate.AsSpan().SequenceEqual(snapshot) ? result :
            new Result([new Issue("validation", "error", "Invoice bytes changed.")], false);
    }

    internal HybridInvoiceWriter Writer(byte[] xml, Result result) =>
        Writer(xml, result, new VeraPdfValidator(VeraPdf, VeraWork));

    private HybridInvoiceWriter Writer(byte[] xml, Result result, VeraPdfValidator validator) =>
        new(new QpdfHybridWriter(Qpdf, QpdfWork), new QpdfHybridBackend(Qpdf, QpdfWork), validator, Bind(xml, result));

    internal (GhostscriptPdfA3Converter Converter, HybridInvoiceWriter Writer) ExistingWriter(byte[] xml, Result result, byte[] icc)
    {
        var validator = new VeraPdfValidator(VeraPdf, VeraWork);
        return (new GhostscriptPdfA3Converter(Ghostscript!, Qpdf, PdfText!, Path.Combine(Work, "convert"), icc, validator),
            Writer(xml, result, validator));
    }
}
