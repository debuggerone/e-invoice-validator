// Checks arithmetic relationships in invoice data.

using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

/// <summary>Checks monetary relationships in the invoice model using the requested rounding scale.</summary>
public static class InvoiceArithmetic
{
    public static IReadOnlyList<Issue> Check(InvoiceDocument invoice, int currencyScale = 2)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (currencyScale is < 0 or > 6)
            throw new ArgumentOutOfRangeException(nameof(currencyScale));
        var issues = new List<Issue>();

        void Compare(string rule, string message, decimal actual, Func<decimal> calculate)
        {
            try
            {
                if (decimal.Round(actual, currencyScale, MidpointRounding.AwayFromZero) !=
                    decimal.Round(calculate(), currencyScale, MidpointRounding.AwayFromZero))
                    issues.Add(new Issue("arithmetic", "error", message, rule));
            }
            catch (OverflowException)
            {
                issues.Add(new Issue("arithmetic", "error", "Monetary calculation exceeds the supported decimal range.", rule));
            }
        }

        static decimal AdjustmentSum(IReadOnlyList<InvoiceAdjustment> adjustments, bool charges) =>
            adjustments.Where(item => item.IsCharge == charges).Sum(item => item.Amount!.Value);

        foreach (var line in invoice.Lines)
        {
            if (line.PriceBaseQuantity is <= 0m)
            {
                issues.Add(new Issue("arithmetic", "error", "Price base quantity must be positive.", "INV-ARITH-009"));
                continue;
            }

            var adjustments = line.Adjustments ?? Array.Empty<InvoiceAdjustment>();
            if (line.Quantity is null || line.UnitPrice is null || line.NetAmount is null ||
                (line.PriceBaseUnitCode is not null && line.PriceBaseUnitCode != line.UnitCode) ||
                adjustments.Any(item => item.IsCharge is null || item.Amount is null))
                continue;

            Compare("INV-ARITH-009", "Line net amount does not account for price base, quantity and adjustments.",
                line.NetAmount.Value, () => line.Quantity.Value * line.UnitPrice.Value / (line.PriceBaseQuantity ?? 1m)
                    + AdjustmentSum(adjustments, true) - AdjustmentSum(adjustments, false));
        }

        foreach (var tax in invoice.TaxSubtotals)
        {
            if (tax.CategoryCode == "S" && tax.Percent is not null && tax.TaxableAmount is not null && tax.TaxAmount is not null)
                Compare("INV-ARITH-005", "Standard-rated tax subtotal does not match the stated rate.",
                    tax.TaxAmount.Value, () => tax.TaxableAmount.Value * tax.Percent.Value / 100m);
        }

        var totals = invoice.Totals;
        if (totals is null)
            return issues;
        if (totals.LineExtensionAmount is not null && invoice.Lines.Count > 0 && invoice.Lines.All(line => line.NetAmount is not null))
            Compare("INV-ARITH-001", "Line extension total does not equal the sum of line amounts.",
                totals.LineExtensionAmount.Value, () => invoice.Lines.Sum(line => line.NetAmount!.Value));

        if (totals.TaxAmount is not null && invoice.TaxSubtotals.Count > 0 && invoice.TaxSubtotals.All(tax => tax.TaxAmount is not null))
            Compare("INV-ARITH-002", "Tax total does not equal the sum of tax subtotals.",
                totals.TaxAmount.Value, () => invoice.TaxSubtotals.Sum(tax => tax.TaxAmount!.Value));

        if (invoice.Adjustments.Count > 0 && invoice.Adjustments.All(item => item.IsCharge is not null && item.Amount is not null))
        {
            if (totals.AllowanceTotalAmount is not null)
                Compare("INV-ARITH-007", "Allowance total does not equal the sum of document allowances.",
                    totals.AllowanceTotalAmount.Value, () => AdjustmentSum(invoice.Adjustments, false));
            if (totals.ChargeTotalAmount is not null)
                Compare("INV-ARITH-008", "Charge total does not equal the sum of document charges.",
                    totals.ChargeTotalAmount.Value, () => AdjustmentSum(invoice.Adjustments, true));
        }

        if (totals.LineExtensionAmount is not null && totals.TaxExclusiveAmount is not null)
            Compare("INV-ARITH-006", "Tax exclusive total does not account for allowances and charges.",
                totals.TaxExclusiveAmount.Value, () => totals.LineExtensionAmount.Value - (totals.AllowanceTotalAmount ?? 0m) + (totals.ChargeTotalAmount ?? 0m));

        if (totals.TaxExclusiveAmount is not null && totals.TaxAmount is not null && totals.TaxInclusiveAmount is not null)
            Compare("INV-ARITH-003", "Tax inclusive amount does not equal tax exclusive amount plus tax.",
                totals.TaxInclusiveAmount.Value, () => totals.TaxExclusiveAmount.Value + totals.TaxAmount.Value);

        if (totals.TaxInclusiveAmount is not null && totals.PayableAmount is not null)
            Compare("INV-ARITH-004", "Payable amount does not account for prepayments and rounding.",
                totals.PayableAmount.Value, () => totals.TaxInclusiveAmount.Value - (totals.PrepaidAmount ?? 0m) + (totals.PayableRoundingAmount ?? 0m));
        return issues;
    }
}
