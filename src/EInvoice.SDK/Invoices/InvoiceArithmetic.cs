// Checks arithmetic relationships in invoice data.

using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

public sealed record InvoiceCalculation(string Rule, string Currency, string Formula,
    IReadOnlyList<decimal> Operands, decimal Actual, decimal Expected, decimal Difference, int Scale, string Rounding);

/// <summary>Checks monetary relationships in the invoice model using the requested rounding scale.</summary>
public static class InvoiceArithmetic
{
    public static IReadOnlyList<Issue> Check(InvoiceDocument invoice, int currencyScale = 2) =>
        Evaluate(invoice, currencyScale, null);

    public static IReadOnlyList<InvoiceCalculation> Explain(InvoiceDocument invoice, IReadOnlyList<Issue> findings)
    {
        var calculations = new List<InvoiceCalculation>();
        var totals = invoice.Totals;
        if (totals == null || string.IsNullOrWhiteSpace(invoice.CurrencyCode) ||
            invoice.Lines.Count > 256 || invoice.TaxSubtotals.Count > 256 || invoice.Adjustments.Count > 256)
            return calculations;
        var reported = findings.Where(x => x.Stage == "schematron").Select(x => x.Rule).ToHashSet();
        Evaluate(invoice, 2, (rule, actual, expected) =>
        {
            (string Id, string Formula, decimal[] Values)? data = rule switch
            {
                "INV-ARITH-001" => ("BR-CO-10", "sum(BT-131)", invoice.Lines.Select(x => x.NetAmount!.Value).ToArray()),
                "INV-ARITH-002" => ("BR-CO-14", "sum(BT-117)", invoice.TaxSubtotals.Select(x => x.TaxAmount!.Value).ToArray()),
                "INV-ARITH-003" => ("BR-CO-15", "BT-109 + BT-110", new[] { totals.TaxExclusiveAmount!.Value, totals.TaxAmount!.Value }),
                "INV-ARITH-004" => ("BR-CO-16", "BT-112 - BT-113 + BT-114", new[] { totals.TaxInclusiveAmount!.Value, totals.PrepaidAmount ?? 0m, totals.PayableRoundingAmount ?? 0m }),
                "INV-ARITH-006" => ("BR-CO-13", "BT-106 - BT-107 + BT-108", new[] { totals.LineExtensionAmount!.Value, totals.AllowanceTotalAmount ?? 0m, totals.ChargeTotalAmount ?? 0m }),
                "INV-ARITH-007" => ("BR-CO-11", "sum(BT-92)", invoice.Adjustments.Where(x => x.IsCharge == false).Select(x => x.Amount!.Value).ToArray()),
                "INV-ARITH-008" => ("BR-CO-12", "sum(BT-99)", invoice.Adjustments.Where(x => x.IsCharge == true).Select(x => x.Amount!.Value).ToArray()),
                _ => null
            };
            if (data is { } d && reported.Contains(d.Id))
                calculations.Add(new(d.Id, invoice.CurrencyCode, d.Formula, d.Values, actual, expected, actual - expected, 2, "XPath round, ties toward positive infinity"));
        });
        return calculations;
    }

    private static IReadOnlyList<Issue> Evaluate(InvoiceDocument invoice, int currencyScale,
        Action<string,decimal,decimal>? observe)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (currencyScale is < 0 or > 6)
            throw new ArgumentOutOfRangeException(nameof(currencyScale));
        var issues = new List<Issue>();

        void Compare(string rule, string message, decimal actual, Func<decimal> calculate)
        {
            try
            {
                decimal expected = InvoiceRounding.Round(calculate(), currencyScale);
                if (InvoiceRounding.Round(actual, currencyScale) != expected)
                {
                    issues.Add(new Issue("arithmetic", "error", message, rule));
                    observe?.Invoke(rule, actual, expected);
                }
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
