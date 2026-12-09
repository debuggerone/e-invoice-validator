using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

/// <summary>
/// Checks arithmetic relationships that are independent of a particular rulebook.
/// Profile-specific rules remain the responsibility of the registered XSD/Schematron bundle.
/// </summary>
public static class InvoiceArithmetic
{
    public static IReadOnlyList<Issue> Check(InvoiceDocument invoice, int currencyScale = 2)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (currencyScale is < 0 or > 6) throw new ArgumentOutOfRangeException(nameof(currencyScale));
        var issues = new List<Issue>();
        var totals = invoice.Totals;
        if (totals is null) return issues;

        if (invoice.Lines.Count > 0 && invoice.Lines.All(x => x.NetAmount is not null) && totals.LineExtensionAmount is not null)
        {
            var sum = invoice.Lines.Sum(x => x.NetAmount!.Value);
            CheckEqual("INV-ARITH-001", "Line extension total does not equal the sum of line amounts.", totals.LineExtensionAmount.Value, sum);
        }

        if (invoice.TaxSubtotals.Count > 0 && invoice.TaxSubtotals.All(x => x.TaxAmount is not null) && totals.TaxAmount is not null)
        {
            var sum = invoice.TaxSubtotals.Sum(x => x.TaxAmount!.Value);
            CheckEqual("INV-ARITH-002", "Tax total does not equal the sum of tax subtotals.", totals.TaxAmount.Value, sum);
        }

        if (totals.TaxExclusiveAmount is not null && totals.TaxAmount is not null && totals.TaxInclusiveAmount is not null)
            CheckEqual("INV-ARITH-003", "Tax inclusive amount does not equal tax exclusive amount plus tax.",
                totals.TaxInclusiveAmount.Value, totals.TaxExclusiveAmount.Value+totals.TaxAmount.Value);

        if (totals.TaxInclusiveAmount is not null && totals.PayableAmount is not null)
        {
            var expected = totals.TaxInclusiveAmount.Value - (totals.PrepaidAmount ?? 0m) + (totals.PayableRoundingAmount ?? 0m);
            CheckEqual("INV-ARITH-004", "Payable amount does not account for prepayments and rounding.", totals.PayableAmount.Value, expected);
        }

        foreach (var subtotal in invoice.TaxSubtotals.Where(x => x.CategoryCode == "S" && x.Percent is not null && x.TaxableAmount is not null && x.TaxAmount is not null))
        {
            var expected = decimal.Round(subtotal.TaxableAmount!.Value*subtotal.Percent!.Value/100m, currencyScale, MidpointRounding.AwayFromZero);
            CheckEqual("INV-ARITH-005", "Standard-rated tax subtotal does not match the stated rate.", subtotal.TaxAmount!.Value, expected);
        }

        return issues;

        void CheckEqual(string rule, string message, decimal actual, decimal expected)
        {
            var roundedActual = decimal.Round(actual, currencyScale, MidpointRounding.AwayFromZero);
            var roundedExpected = decimal.Round(expected, currencyScale, MidpointRounding.AwayFromZero);
            if (roundedActual != roundedExpected) issues.Add(new Issue("arithmetic", "error", message, rule));
        }
    }
}
