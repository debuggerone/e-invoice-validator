// Projects the VAT breakdown fields specified by the FNFE 1.4 annex and Flux 10 XSD.
using System.Globalization;
using System.Xml.Linq;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Selected 1.4 invoice VAT fragments; completeness concerns projection only, not report conformance.</summary>
public sealed record FrenchReporting14VatProjectionResult(bool Complete, IReadOnlyList<string> TaxSubTotals, IReadOnlyList<Issue> Issues);

/// <summary>Maps invoice VAT breakdowns to the published FNFE 1.4 Flux 10.1 structure.</summary>
public static class FrenchReporting14VatProjection
{
    /// <summary>Reads a UBL or CII invoice and returns serialized TaxSubTotal fragments in source order.</summary>
    public static FrenchReporting14VatProjectionResult Create(byte[] invoiceXml)
    {
        ArgumentNullException.ThrowIfNull(invoiceXml);
        var parsed = InvoiceXml.Read(invoiceXml);
        if (!parsed.Succeeded || parsed.Document is null || parsed.UnsupportedPaths.Count != 0 || parsed.Document.Extensions.Count != 0)
            return Incomplete("The source invoice contains unreadable or unsupported data; VAT projection cannot be established.");
        var taxes = parsed.Document.TaxSubtotals;
        if (taxes.Count is 0 or > 10000)
            return Incomplete("The invoice VAT breakdown is missing or exceeds the projection limit.");
        var fragments = new List<string>(taxes.Count);
        foreach (var tax in taxes)
        {
            // BT-116..121 map to TT-54..59. The reporting breakdown has no
            // individual tax-point slot; never discard one from the source.
            if (tax is null || tax.TaxSchemeCode != "VAT" || tax.TaxableAmount is null || tax.TaxAmount is null || tax.Percent is null ||
                tax.TaxPointDate is not null || tax.TaxPointDateCode is not null)
                return Incomplete("A VAT breakdown has missing, unsupported or unrepresentable source fields.");
            var category = new XElement("TaxCategory");
            if (!string.IsNullOrEmpty(tax.CategoryCode)) category.Add(new XElement("Code", tax.CategoryCode));
            category.Add(new XElement("Percent", Number(tax.Percent.Value)));
            if (!string.IsNullOrEmpty(tax.ExemptionReason)) category.Add(new XElement("TaxExemptionReason", tax.ExemptionReason));
            if (!string.IsNullOrEmpty(tax.ExemptionReasonCode)) category.Add(new XElement("TaxExemptionReasonCode", tax.ExemptionReasonCode));
            var subtotal = new XElement("TaxSubTotal", new XElement("TaxableAmount", Number(tax.TaxableAmount.Value)),
                new XElement("TaxAmount", Number(tax.TaxAmount.Value)), category);
            fragments.Add(subtotal.ToString(SaveOptions.DisableFormatting));
        }
        return new(true, fragments.AsReadOnly(), []);
    }

    private static string Number(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
    private static FrenchReporting14VatProjectionResult Incomplete(string message) =>
        new(false, [], [new Issue("france-invoice-reporting-1.4", "information", message)]);
}
