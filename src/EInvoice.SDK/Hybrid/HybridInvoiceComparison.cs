// Compares independently extracted invoice fields with the embedded invoice model.

using System.Globalization;
using System.Security.Cryptography;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.SDK.Hybrid;

/// <summary>
/// Independently extracts visible invoice field candidates. Implementations must not use the embedded XML
/// to produce values and must return ambiguous or unreadable fields without guessing. Dates use ISO 8601;
/// numbers use invariant decimal notation without grouping. Keys are documented in docs/hybrid-pdf-dependencies.md.
/// Extraction of text from a PDF alone cannot establish that the text was actually visible to a human.
/// </summary>
public interface IHybridInvoiceVisualExtractor
{
    IReadOnlyDictionary<string, IReadOnlyList<string>> Extract(byte[] pdf);
}

public enum HybridFieldComparisonStatus { Match, Mismatch, Inconclusive }

/// <summary>One field comparison; values may contain sensitive invoice data.</summary>
public sealed record HybridFieldComparison(string Field, string Expected, string? Observed, HybridFieldComparisonStatus Status);

/// <summary>Field-level evidence; matching selected fields never proves visual or complete semantic equivalence.</summary>
public sealed record HybridInvoiceComparisonResult(IReadOnlyList<HybridFieldComparison> Fields, string? Error)
{
    public bool HasDifferences => Fields.Any(item => item.Status == HybridFieldComparisonStatus.Mismatch);
    public bool HasInconclusiveFields => Error is not null || Fields.Count == 0 || Fields.Any(item => item.Status == HybridFieldComparisonStatus.Inconclusive);
    /// <summary>SHA-256 of the exact PDF bytes examined, when a bounded PDF was supplied.</summary>
    public string? PdfSha256 { get; init; }
    /// <summary>SHA-256 of the exact extracted XML, after successful hybrid reading and PDF/A checks.</summary>
    public string? XmlSha256 { get; init; }
}

/// <summary>Compares a separately extracted visual invoice with a validated hybrid document.</summary>
public sealed class HybridInvoiceComparer
{
    private readonly HybridInvoiceReader reader;
    private readonly IHybridInvoiceVisualExtractor extractor;
    private readonly int maxPdfBytes;

    public HybridInvoiceComparer(HybridInvoiceReader reader, IHybridInvoiceVisualExtractor extractor, int maxPdfBytes = 50_000_000)
    {
        this.reader = reader ?? throw new ArgumentNullException(nameof(reader));
        this.extractor = extractor ?? throw new ArgumentNullException(nameof(extractor));
        if (maxPdfBytes <= 0 || maxPdfBytes > 100_000_000) throw new ArgumentOutOfRangeException(nameof(maxPdfBytes));
        this.maxPdfBytes = maxPdfBytes;
    }

    public HybridInvoiceComparisonResult Compare(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        if (pdf.Length > maxPdfBytes) return new([], "PDF exceeds the configured comparison byte limit.");
        var snapshot = (byte[])pdf.Clone();
        var pdfHash = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
        var invoice = reader.Read(snapshot);
        if (!invoice.Succeeded || invoice.Document is null || invoice.Xml is null)
            return new([], "Hybrid invoice could not be read and independently validated.") { PdfSha256 = pdfHash };
        var xmlHash = Convert.ToHexString(SHA256.HashData(invoice.Xml)).ToLowerInvariant();
        try
        {
            var observed = extractor.Extract((byte[])snapshot.Clone());
            if (observed is null || observed.Count > 10_000)
                return new([], "Visual invoice extraction was incomplete.") { PdfSha256 = pdfHash, XmlSha256 = xmlHash };
            return CompareFields(invoice.Document, observed) with { PdfSha256 = pdfHash, XmlSha256 = xmlHash };
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or OperationCanceledException))
        {
            return new([], "Visual invoice extraction failed (" + ex.GetType().Name + ").") { PdfSha256 = pdfHash, XmlSha256 = xmlHash };
        }
    }

    /// <summary>Compares normalized extracted candidates; a missing, repeated or malformed candidate is inconclusive.</summary>
    public static HybridInvoiceComparisonResult CompareFields(InvoiceDocument invoice,
        IReadOnlyDictionary<string, IReadOnlyList<string>> observed)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(observed);
        if ((long)invoice.Lines.Count + invoice.TaxSubtotals.Count > 10_000 || observed.Count > 10_000)
            return new([], "Invoice comparison exceeds the field limit.");
        var fields = new List<HybridFieldComparison>();
        void Add(string name, string? expected, string kind = "text", string? alternate = null)
        {
            if (expected is null) return;
            var found = observed.TryGetValue(name, out var primaryValues);
            IReadOnlyList<string>? values = found ? primaryValues : null;
            if (alternate is not null && observed.TryGetValue(alternate, out var alternateValues))
                values = found ? null : alternateValues;
            if (values is null || values.Count != 1 ||
                values[0] is null || values[0].Length > 4096 || string.IsNullOrWhiteSpace(values[0]))
            {
                fields.Add(new(name, expected, null, HybridFieldComparisonStatus.Inconclusive));
                return;
            }
            var actual = values[0].Trim();
            bool? same = kind switch
            {
                "amount" => actual.Count(char.IsAsciiDigit) <= 28 && decimal.TryParse(actual, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out var amount) ? amount == decimal.Parse(expected, CultureInfo.InvariantCulture) : null,
                "date" => DateOnly.TryParseExact(actual, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                    ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) == expected : null,
                "iban" => string.Equals(string.Concat(actual.Where(c => !char.IsWhiteSpace(c))),
                    string.Concat(expected.Where(c => !char.IsWhiteSpace(c))), StringComparison.OrdinalIgnoreCase),
                _ => string.Equals(actual, expected.Trim(), StringComparison.Ordinal)
            };
            fields.Add(new(name, expected, actual, same is null ? HybridFieldComparisonStatus.Inconclusive :
                same.Value ? HybridFieldComparisonStatus.Match : HybridFieldComparisonStatus.Mismatch));
        }
        static string? Number(decimal? value) => value?.ToString(CultureInfo.InvariantCulture);
        Add("invoice.id", invoice.Id);
        Add("invoice.issueDate", invoice.IssueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), "date");
        Add("invoice.dueDate", invoice.DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), "date");
        Add("invoice.currency", invoice.CurrencyCode);
        Add("seller.name", invoice.Seller?.Name);
        Add("buyer.name", invoice.Buyer?.Name);
        Add("payment.account", invoice.Payment?.AccountId,
            invoice.Syntax == InvoiceSyntax.CrossIndustryInvoice && !invoice.PaymentAccountIsProprietary ? "iban" : "text");
        Add("totals.net", Number(invoice.Totals?.TaxExclusiveAmount), "amount");
        Add("totals.tax", Number(invoice.Totals?.TaxAmount), "amount");
        Add("totals.gross", Number(invoice.Totals?.TaxInclusiveAmount), "amount");
        Add("totals.payable", Number(invoice.Totals?.PayableAmount), "amount");
        var lineCounts = invoice.Lines.Where(item => !string.IsNullOrEmpty(item.Id))
            .GroupBy(item => item.Id!, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        for (var i = 0; i < invoice.Lines.Count; i++)
        {
            var line = invoice.Lines[i];
            var prefix = "lines[" + i.ToString(CultureInfo.InvariantCulture) + "].";
            var lineKey = !string.IsNullOrEmpty(line.Id) && lineCounts[line.Id!] == 1
                ? "lineId[" + Uri.EscapeDataString(line.Id!) + "]." : null;
            Add(prefix + "id", line.Id);
            Add(prefix + "description", line.Description, alternate: lineKey is null ? null : lineKey + "description");
            Add(prefix + "quantity", Number(line.Quantity), "amount", lineKey is null ? null : lineKey + "quantity");
            Add(prefix + "net", Number(line.NetAmount), "amount", lineKey is null ? null : lineKey + "net");
        }
        var taxCounts = invoice.TaxSubtotals.Where(item => !string.IsNullOrEmpty(item.CategoryCode) && item.Percent is not null)
            .GroupBy(item => (Category: item.CategoryCode!.ToUpperInvariant(), item.Percent))
            .ToDictionary(group => group.Key, group => group.Count());
        for (var i = 0; i < invoice.TaxSubtotals.Count; i++)
        {
            var tax = invoice.TaxSubtotals[i];
            var prefix = "tax[" + i.ToString(CultureInfo.InvariantCulture) + "].";
            var taxKey = !string.IsNullOrEmpty(tax.CategoryCode) && tax.Percent is not null &&
                taxCounts[(tax.CategoryCode!.ToUpperInvariant(), tax.Percent)] == 1
                ? "taxKey[" + tax.CategoryCode!.ToUpperInvariant() + ":" + tax.Percent!.Value.ToString("G29", CultureInfo.InvariantCulture) + "]." : null;
            Add(prefix + "category", tax.CategoryCode);
            Add(prefix + "rate", Number(tax.Percent), "amount");
            Add(prefix + "basis", Number(tax.TaxableAmount), "amount", taxKey is null ? null : taxKey + "basis");
            Add(prefix + "amount", Number(tax.TaxAmount), "amount", taxKey is null ? null : taxKey + "amount");
        }
        return new(fields.AsReadOnly(), null);
    }
}
