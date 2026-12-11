// Test doubles for French readable-PDF evidence orchestration.

using EInvoice.SDK.France;
using EInvoice.SDK.Hybrid;

internal static class FrenchReadablePdfCases
{
    public static bool RunsValidatorsOnCapturedBytes()
    {
        var pdf = new byte[] { 42, 17 };
        var a = new PdfA(bytes => { bytes[0] = 0; return new(true, false, []); });
        var u = new PdfA(bytes => new(true, bytes[0] == 42, []));
        var ua = new PdfUa(bytes => new(true, bytes[0] == 42));
        var result = FrenchReadablePdfCompliance.Validate(pdf, new DateOnly(2028, 7, 1), true, a, u, ua);
        return result.Complete && result.Issues.Count == 0 && pdf[0] == 42;
    }

    public static bool ValidatorFailureIsIncomplete()
    {
        var broken = new PdfA(_ => throw new InvalidOperationException());
        var rejected = new PdfA(_ => new(true, false, []));
        var result = FrenchReadablePdfCompliance.Validate([42], new DateOnly(2027, 9, 1), true, broken, rejected, null);
        return !result.Complete && result.Issues.All(issue => issue.Severity != "error");
    }

    public static bool HybridReadFailureDoesNotBecomeAValidInvoice()
    {
        var pdfA = new PdfA(_ => new(true, true, []));
        var reader = new HybridInvoiceReader(new BrokenBackend(), pdfA);
        var validator = new FrenchHybridInvoiceValidator(reader, (_, _) => throw new InvalidOperationException("Invoice extraction must succeed first."));
        var result = validator.Check([42], new DateOnly(2026, 12, 1), null, null, null);
        return result.Outcome == "incomplete" && result.Invoice is null && !result.Pdf.Complete;
    }

    private sealed class PdfA(Func<byte[], PdfAValidationResult> check) : IPdfAValidator
    {
        public PdfAValidationResult Validate(byte[] pdf) => check(pdf);
    }

    private sealed class PdfUa(Func<byte[], FrenchPdfUaEvidence> check) : IFrenchPdfUaValidator
    {
        public FrenchPdfUaEvidence Validate(byte[] pdf) => check(pdf);
    }

    private sealed class BrokenBackend : IHybridPdfBackend
    {
        public HybridPdfContents Read(byte[] pdf, HybridPdfLimits limits) => throw new InvalidDataException();
    }
}
