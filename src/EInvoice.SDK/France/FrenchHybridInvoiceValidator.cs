// Combines hybrid extraction, French invoice validation and readable-PDF requirements.

using System.Security.Cryptography;
using EInvoice.SDK.Hybrid;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Combined French hybrid-invoice result bound to the captured PDF and extracted invoice.</summary>
public sealed record FrenchHybridInvoiceResult(string Outcome, string PdfSha256,
    French15CompositeResult? Invoice, FrenchReadablePdfResult Pdf, IReadOnlyList<Issue> Issues);

/// <summary>Coordinates the French invoice and readable-PDF checks without treating incomplete checks as success.</summary>
public sealed class FrenchHybridInvoiceValidator
{
    private readonly HybridInvoiceReader reader;
    private readonly Func<byte[], DateOnly, French15CompositeResult> validateInvoice;

    /// <param name="reader">Trusted hybrid reader configured for Factur-X and independently verified PDF/A.</param>
    /// <param name="validateInvoice">French composite validation with the supplied processing date and authenticated business context.</param>
    public FrenchHybridInvoiceValidator(HybridInvoiceReader reader, Func<byte[], DateOnly, French15CompositeResult> validateInvoice)
    {
        this.reader = reader ?? throw new ArgumentNullException(nameof(reader));
        this.validateInvoice = validateInvoice ?? throw new ArgumentNullException(nameof(validateInvoice));
    }

    /// <summary>Validates one captured hybrid PDF with independent dated PDF/A and PDF/UA validators.</summary>
    public FrenchHybridInvoiceResult Check(byte[] pdf, DateOnly processingDate,
        IPdfAValidator? pdfA3A, IPdfAValidator? pdfA3U, IFrenchPdfUaValidator? pdfUa)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        if (pdf.Length == 0 || pdf.Length > 100_000_000)
        {
            var failure = new Issue("france-hybrid", "information", "The PDF is empty or exceeds the supported size.");
            return new("incomplete", "", null, new(false, [failure]), [failure]);
        }
        var snapshot = (byte[])pdf.Clone();
        var hash = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
        var hybrid = reader.Read((byte[])snapshot.Clone());
        // A successful hybrid read establishes that the PDF itself is the readable representation of the embedded XML.
        var pdfResult = FrenchReadablePdfCompliance.Validate(snapshot, processingDate, hybrid.Succeeded ? true : null, pdfA3A, pdfA3U, pdfUa);
        var issues = new List<Issue>(pdfResult.Issues);
        if (!hybrid.Succeeded || hybrid.Xml is null)
        {
            issues.AddRange(hybrid.Issues);
            return new(pdfResult.Issues.Any(i => i.Severity == "error") ? "rejected" : "incomplete", hash, null, pdfResult, issues.AsReadOnly());
        }
        var xml = (byte[])hybrid.Xml.Clone();
        var xmlHash = Convert.ToHexString(SHA256.HashData(xml));
        var invoice = validateInvoice((byte[])xml.Clone(), processingDate);
        if (invoice is null || !string.Equals(invoice.InputSha256, xmlHash, StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(new Issue("france-hybrid", "information", "Invoice validation did not identify the extracted XML bytes."));
            return new(pdfResult.Issues.Any(i => i.Severity == "error") ? "rejected" : "incomplete", hash, null, pdfResult, issues.AsReadOnly());
        }
        issues.AddRange(invoice.Issues);
        var outcome = invoice.Outcome == "rejected" || pdfResult.Issues.Any(i => i.Severity == "error") ? "rejected" : "incomplete";
        // The current invoice composite explicitly does not establish full French coverage.
        return new(outcome, hash, invoice, pdfResult, issues.AsReadOnly());
    }
}
