// Calculates invoice amounts from the modeled business data.

namespace EInvoice.SDK.Invoices;

/// <summary>
/// Calculates EN 16931 monetary amounts. Amounts are rounded to two decimal places;
/// invoices and credit notes use the signs supplied by the caller.
/// Unsupported or incomplete tax data is rejected instead of being guessed.
/// The result must still be validated against its selected rule package.
/// </summary>
public static class InvoiceCalculator
{
    public static InvoiceDocument Calculate(InvoiceDocument invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (invoice.Lines.Count is < 1 or > 10000 || invoice.Adjustments.Count > 10000)
            throw new ArgumentException("Between one and 10000 lines and at most 10000 document adjustments are supported.", nameof(invoice));

        static void QuantityOrPrice(decimal value)
        {
            // Bound input precision and magnitude so decimal multiplication cannot
            // silently discard significant digits before the monetary rounding step.
            if (value is < -10000000m or > 10000000m || value != decimal.Round(value, 6))
                throw new ArgumentException("Quantity, price and price base must have at most six decimals and magnitude at most 10000000.");
        }

        // XPath round(), used by EN 16931 rules, resolves exact midpoint ties towards positive infinity.
        static decimal Round(decimal value) => InvoiceRounding.Round(value, 2);
        static InvoiceAdjustment CalculateAdjustment(InvoiceAdjustment adjustment)
        {
            if (adjustment.IsCharge is null)
                throw new ArgumentException("Every adjustment needs a charge indicator.");
            if ((adjustment.BaseAmount is null) != (adjustment.Percent is null))
                throw new ArgumentException("Adjustment base and percentage must be provided together.");
            decimal? derived = null;
            if (adjustment.BaseAmount is decimal basis && adjustment.Percent is decimal percent)
            {
                if (basis < 0 || basis > 1_000_000_000_000m || basis != Round(basis) || percent < 0 || percent > 1000 || percent != decimal.Round(percent, 6))
                    throw new ArgumentException("Invalid adjustment base or percentage.");
                derived = Round(basis * percent / 100m);
            }
            var amount = adjustment.Amount ?? derived ?? throw new ArgumentException("Adjustment requires an amount or a base and percentage.");
            if (amount < 0 || amount > 1_000_000_000_000m || amount != Round(amount))
                throw new ArgumentException("Adjustment amounts must be non-negative and have at most two decimal places.");
            if (derived is not null && amount != derived)
                throw new ArgumentException("Adjustment amount conflicts with its base and percentage.");
            return adjustment with { Amount = amount };
        }
        static (string Category, decimal Rate, string Scheme) Key(string? category, decimal? rate, string? scheme)
        {
            if (string.IsNullOrWhiteSpace(category) || rate is null || rate < 0)
                throw new ArgumentException("Each line and document adjustment needs a tax category and non-negative tax rate.");
            if (rate > 1000 || rate != decimal.Round(rate.Value, 6))
                throw new ArgumentException("The VAT rate must have at most six decimals and be at most 1000 percent.");
            var taxScheme = string.IsNullOrWhiteSpace(scheme) ? "VAT" : scheme;
            if (!string.Equals(taxScheme, "VAT", StringComparison.Ordinal))
                throw new ArgumentException("Only VAT calculations are supported.");
            if (category != "S" && category is not ("Z" or "E" or "AE" or "K" or "G"))
                throw new ArgumentException("Unsupported VAT category: " + category);
            if ((category == "S" && rate <= 0) || (category != "S" && rate != 0))
                throw new ArgumentException("The tax rate does not match the VAT category.");
            return (category, rate.Value, taxScheme);
        }

        var taxable = new Dictionary<(string Category, decimal Rate, string Scheme), decimal>();
        var lines = new List<InvoiceLine>(invoice.Lines.Count);
        foreach (var line in invoice.Lines)
        {
            if (line.Quantity is null || line.UnitPrice is null || line.UnitPrice < 0 || line.PriceBaseQuantity is <= 0 ||
                (line.PriceBaseUnitCode is not null && line.PriceBaseUnitCode != line.UnitCode))
                throw new ArgumentException("Each line needs a quantity, non-negative price and compatible positive price base.", nameof(invoice));
            QuantityOrPrice(line.Quantity.Value);
            QuantityOrPrice(line.UnitPrice.Value);
            if (line.PriceBaseQuantity is decimal priceBase) QuantityOrPrice(priceBase);
            var adjustments = (line.Adjustments ?? Array.Empty<InvoiceAdjustment>()).Select(CalculateAdjustment).ToArray();
            if (adjustments.Length > 10000) throw new ArgumentException("Too many line adjustments.", nameof(invoice));
            var amount = line.Quantity.Value * line.UnitPrice.Value / (line.PriceBaseQuantity ?? 1m);
            foreach (var adjustment in adjustments)
                amount += adjustment.IsCharge == true ? adjustment.Amount!.Value : -adjustment.Amount!.Value;
            if (amount is < -1_000_000_000_000m or > 1_000_000_000_000m)
                throw new ArgumentException("Line amount exceeds the supported calculation range.", nameof(invoice));
            amount = Round(amount);
            var key = Key(line.TaxCategoryCode, line.TaxPercent, line.TaxSchemeCode);
            taxable[key] = taxable.GetValueOrDefault(key) + amount;
            lines.Add(line with { NetAmount = amount, Adjustments = line.Adjustments is null ? null : adjustments });
        }

        decimal allowances = 0, charges = 0;
        var documentAdjustments = invoice.Adjustments.Select(CalculateAdjustment).ToArray();
        foreach (var adjustment in documentAdjustments)
        {
            var amount = adjustment.Amount!.Value;
            var key = Key(adjustment.TaxCategoryCode, adjustment.TaxPercent, adjustment.TaxSchemeCode);
            if (!taxable.ContainsKey(key))
                throw new ArgumentException("A document adjustment must refer to an existing line tax group.", nameof(invoice));
            if (adjustment.IsCharge == true)
            {
                charges += amount;
                taxable[key] += amount;
            }
            else
            {
                allowances += amount;
                taxable[key] -= amount;
            }
        }

        var existing = new Dictionary<(string Category, decimal Rate, string Scheme), InvoiceTaxSubtotal>();
        foreach (var tax in invoice.TaxSubtotals)
        {
            var key = Key(tax.CategoryCode, tax.Percent, tax.TaxSchemeCode);
            if (!taxable.ContainsKey(key) || !existing.TryAdd(key, tax))
                throw new ArgumentException("Existing tax details must uniquely match a calculated tax group.", nameof(invoice));
        }
        var subtotals = taxable.Select(pair =>
        {
            existing.TryGetValue(pair.Key, out var metadata);
            return (metadata ?? new InvoiceTaxSubtotal(pair.Key.Category, pair.Key.Rate, null, null, pair.Key.Scheme)) with
            {
                TaxableAmount = pair.Value,
                TaxAmount = Round(pair.Value * pair.Key.Rate / 100m)
            };
        }).ToArray();
        var net = lines.Sum(line => line.NetAmount!.Value);
        var exclusive = net - allowances + charges;
        var taxTotal = subtotals.Sum(tax => tax.TaxAmount!.Value);
        var inclusive = exclusive + taxTotal;
        var prepaid = invoice.Totals?.PrepaidAmount;
        var rounding = invoice.Totals?.PayableRoundingAmount;
        if ((prepaid is not null && prepaid != Round(prepaid.Value)) || (rounding is not null && rounding != Round(rounding.Value)))
            throw new ArgumentException("Prepayment and rounding amounts must have at most two decimal places.", nameof(invoice));
        var totals = new InvoiceTotals(net, exclusive, taxTotal, inclusive,
            documentAdjustments.Any(a => a.IsCharge == false) ? allowances : null,
            documentAdjustments.Any(a => a.IsCharge == true) ? charges : null,
            prepaid, rounding, inclusive - (prepaid ?? 0m) + (rounding ?? 0m));
        return invoice with { Lines = lines.ToArray(), Adjustments = documentAdjustments, TaxSubtotals = subtotals, Totals = totals };
    }
}
