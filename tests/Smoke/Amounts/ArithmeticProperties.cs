// Checks monetary arithmetic across currencies, signs and payable discrepancies.

using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace SmokeCases.Amounts;

internal static class ArithmeticProperties
{
    internal static void Run()
    {
        RepairChecks.Run().GetAwaiter().GetResult();
        // Generate reproducible values in minor units. Keep the independent oracle in integers.
        var random = new Random(16931);
        foreach (var (currency, scale, divisor) in new[] { ("JPY", 0, 1m), ("EUR", 2, 100m), ("KWD", 3, 1000m) })
            foreach (var sign in new[] { 1, -1 })
            {
                for (var index = 0; index < 64; index++)
                {
                    int units = sign * random.Next(1, 21), unitPrice = random.Next(1, 10000);
                    int line = units * unitPrice, allowance = random.Next(0, 10), charge = random.Next(0, 10);
                    int basis = line - allowance + charge;
                    int rawVat = basis * 19;
                    int vat = rawVat >= 0 ? (rawVat + 50) / 100 : -((-rawVat + 49) / 100);
                    int gross = basis + vat, paid = random.Next(0, 20), rounding = random.Next(-1, 2);
                    var totals = new InvoiceTotals(line / divisor, basis / divisor, vat / divisor, gross / divisor,
                        allowance / divisor, charge / divisor, paid / divisor, rounding / divisor, (gross - paid + rounding) / divisor);
                    var invoice = new InvoiceDocument
                    {
                        Syntax = sign > 0 ? InvoiceSyntax.UblInvoice : InvoiceSyntax.UblCreditNote,
                        CurrencyCode = currency,
                        Lines = [new InvoiceLine("1", "Item", units, "C62", unitPrice / divisor, line / divisor, "S", 19)],
                        Adjustments = [new(false, allowance / divisor, null, null, null, null, "S", 19, "VAT"),
                                   new(true, charge / divisor, null, null, null, null, "S", 19, "VAT")],
                        TaxSubtotals = [new("S", 19, basis / divisor, vat / divisor)],
                        Totals = totals
                    };
                    if (InvoiceArithmetic.Check(invoice, scale).Count != 0)
                        throw new Exception($"Rejected consistent monetary relationships: {currency}, sign {sign}, case {index}.");
                    var wrong = invoice with
                    {
                        Totals = totals with
                        {
                            PayableAmount = totals.PayableAmount + 1m / divisor
                        }
                    };
                    if (scale == 2)
                    {
                        var trace = InvoiceArithmetic.Explain(wrong, [new Issue("schematron", "error", "synthetic", "BR-CO-16")]);
                        if (trace.Count != 1 || trace[0].Difference != 0.01m || trace[0].Expected != totals.PayableAmount ||
                            InvoiceArithmetic.Explain(wrong, []).Count != 0)
                            throw new Exception("Payable calculation must match the independent minor-unit oracle.");
                    }
                    if (!InvoiceArithmetic.Check(wrong, scale).Any(issue => issue.Rule == "INV-ARITH-004"))
                        throw new Exception($"Missed one-minor-unit payable difference: {currency}, sign {sign}, case {index}.");
                }
            }

        var large = new InvoiceLine("1", null, null, null, null, decimal.MaxValue, null, null);
        var overflow = new InvoiceDocument { Lines = [large, large], Totals = new(0, null, null, null, null, null, null, null, null) };
        if (!InvoiceArithmetic.Check(overflow).Any(issue => issue.Rule == "INV-ARITH-001"))
            throw new Exception("A line total outside the decimal range must report an arithmetic diagnostic.");
    }
}
