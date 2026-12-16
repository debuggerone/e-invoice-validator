// Optional, bounded explanations for document totals. Never infer line or tax
// operands from an ambiguous conversion or expose amounts by default.
using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

public static partial class InvoiceXml
{
    public static IReadOnlyList<InvoiceCalculation> ExplainCalculations(byte[] xml, Result result)
    {
        if (!result.Complete || result.IsValid || !result.Issues.Any(i =>
                i.Stage == "schematron" && i.Rule?.StartsWith("BR-CO-1", StringComparison.Ordinal) == true))
            return [];
        var read = Read(xml);
        if (!read.Succeeded || read.UnsupportedPaths.Count != 0 || read.Document is not { } doc ||
            string.IsNullOrWhiteSpace(doc.CurrencyCode) || doc.TaxAccountingCurrencyCode != null)
            return [];
        return InvoiceArithmetic.Explain(doc, result.Issues);
    }
}
