// Checks the dated French requirements for an invoice's readable PDF representation.

using System.Security.Cryptography;
using EInvoice.SDK.Hybrid;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Independent PDF/UA validation result supplied by a trusted validator.</summary>
public sealed record FrenchPdfUaEvidence(bool Complete, bool IsConformant);

/// <summary>Independent PDF/UA validator supplied and maintained by the application.</summary>
public interface IFrenchPdfUaValidator
{
    FrenchPdfUaEvidence Validate(byte[] pdf);
}

/// <summary>Independent validation results bound to the exact readable PDF bytes by SHA-256.</summary>
public sealed record FrenchReadablePdfEvidence(string PdfSha256, bool? AttachedToInvoice,
    PdfAValidationResult? PdfA3A, PdfAValidationResult? PdfA3U, FrenchPdfUaEvidence? PdfUa);

/// <summary>Outcome of the selected French readable-PDF requirements.</summary>
public sealed record FrenchReadablePdfResult(bool Complete, IReadOnlyList<Issue> Issues);

/// <summary>Applies the readable-PDF transition dates in the supplied French standard.</summary>
/// <remarks>Callers must obtain the individual results from trusted validators against the same PDF. This class does not validate PDF/A or PDF/UA itself.</remarks>
public static class FrenchReadablePdfCompliance
{
    /// <summary>Runs independent validators against the same captured bytes and evaluates the applicable dated requirements.</summary>
    /// <remarks>The PDF/A validators must respectively validate PDF/A-3a and PDF/A-3u. A validator failure leaves its evidence incomplete.</remarks>
    public static FrenchReadablePdfResult Validate(byte[] pdf, DateOnly processingDate, bool? attachedToInvoice,
        IPdfAValidator? pdfA3A, IPdfAValidator? pdfA3U, IFrenchPdfUaValidator? pdfUa)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        if (pdf.Length == 0 || pdf.Length > 100_000_000)
            return Incomplete("The readable PDF is empty or exceeds the supported size.");
        var snapshot = (byte[])pdf.Clone();
        var hash = Convert.ToHexString(SHA256.HashData(snapshot));
        PdfAValidationResult? a = null;
        PdfAValidationResult? u = null;
        FrenchPdfUaEvidence? ua = null;
        if (processingDate >= new DateOnly(2027, 9, 1))
        {
            a = RunPdfA(pdfA3A, snapshot);
            if (a is not { Complete: true, IsConformant: true })
                u = RunPdfA(pdfA3U, snapshot);
        }
        if (processingDate >= new DateOnly(2028, 7, 1) && pdfUa is not null)
        {
            try { ua = pdfUa.Validate((byte[])snapshot.Clone()); }
            catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException or StackOverflowException)) { }
        }
        return Check(snapshot, processingDate, new FrenchReadablePdfEvidence(hash, attachedToInvoice, a, u, ua));
    }

    private static PdfAValidationResult? RunPdfA(IPdfAValidator? validator, byte[] snapshot)
    {
        if (validator is null) return null;
        try { return validator.Validate((byte[])snapshot.Clone()); }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException or StackOverflowException)) { return null; }
    }

    public static FrenchReadablePdfResult Check(byte[] pdf, DateOnly processingDate, FrenchReadablePdfEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        ArgumentNullException.ThrowIfNull(evidence);
        if (pdf.Length == 0 || pdf.Length > 100_000_000) return Incomplete("The readable PDF is empty or exceeds the supported size.");
        var digest = Convert.ToHexString(SHA256.HashData((byte[])pdf.Clone()));
        if (evidence.PdfSha256 is null || evidence.PdfSha256.Length != 64 ||
            !string.Equals(digest, evidence.PdfSha256, StringComparison.OrdinalIgnoreCase))
            return Incomplete("Readable-PDF evidence does not match the supplied document.");
        var issues = new List<Issue>();
        var complete = true;
        if (evidence.AttachedToInvoice is null)
        {
            complete = false;
            issues.Add(new Issue("france-readable-pdf", "information", "Whether the readable PDF is attached was not established."));
        }
        else if (evidence.AttachedToInvoice == false)
            issues.Add(new Issue("france-readable-pdf", "error", "The readable PDF must be attached to the exchanged invoice.", "AFNOR-READABLE-ATTACHMENT"));

        if (processingDate >= new DateOnly(2027, 9, 1))
        {
            var a = evidence.PdfA3A;
            var u = evidence.PdfA3U;
            if (a is { Complete: true, IsConformant: true } || u is { Complete: true, IsConformant: true }) { }
            else if (a is { Complete: true, IsConformant: false } && u is { Complete: true, IsConformant: false })
                issues.Add(new Issue("france-readable-pdf", "error", "The readable PDF conforms to neither PDF/A-3a nor PDF/A-3u.", "AFNOR-READABLE-PDFA"));
            else
            {
                complete = false;
                issues.Add(new Issue("france-readable-pdf", "information", "Independent PDF/A-3a or PDF/A-3u evidence is incomplete."));
            }
        }
        if (processingDate >= new DateOnly(2028, 7, 1))
        {
            if (evidence.PdfUa is not { Complete: true } ua)
            {
                complete = false;
                issues.Add(new Issue("france-readable-pdf", "information", "Independent PDF/UA evidence is incomplete."));
            }
            else if (!ua.IsConformant)
                issues.Add(new Issue("france-readable-pdf", "error", "The readable PDF does not conform to PDF/UA.", "AFNOR-READABLE-PDFUA"));
        }
        return new(complete, issues.AsReadOnly());
    }

    private static FrenchReadablePdfResult Incomplete(string message) =>
        new(false, [new Issue("france-readable-pdf", "information", message)]);
}
