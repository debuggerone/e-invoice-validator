# Calculating invoice amounts

`InvoiceCalculator.Calculate` returns a new invoice model with calculated line amounts, VAT breakdown and totals. The caller supplies quantities, unit prices, price bases, adjustment amounts or adjustment bases and percentages, VAT categories and rates. Existing prepayment and payable-rounding amounts are retained. The calculation does not mutate the input or issue an invoice.

```csharp
InvoiceDocument calculated = InvoiceCalculator.Calculate(businessData);
InvoiceWriteResult result = new ValidatedInvoiceWriter(sdk).Write(calculated, ruleVersion);
if (!result.Succeeded)
{
    // Present result.Validation.Issues; no validated XML is returned.
}
```

The calculator uses two decimal places and VAT tax groups S, Z, E, AE, K and G. Quantity, unit price and price base are bounded to six fractional digits and a magnitude of 10,000,000; VAT rates are bounded to six fractional digits and 1,000 percent. Line and adjustment amounts and adjustment bases are limited to a magnitude of 1,000,000,000,000; the calculator accepts at most 10,000 lines and 10,000 adjustments per level. It does not select tax rates or exemption reasons, infer whether a credit note changes signs, or determine currency-specific rounding. Provide exemption metadata in matching `TaxSubtotals`; the calculator retains it. Unsupported, ambiguous or incomplete inputs are rejected. Profile validation remains mandatory: calculating internally consistent amounts does not establish tax or legal compliance.

`HybridInvoiceGenerator` can render the resulting CII model using an explicitly supplied presentation culture. The generated representation includes an item table and an appendix of modeled details. It uses the same serialized invoice for visible content and the attached XML; its writer requires independent PDF/A and invoice validation.

For visual presentation, select a design and culture explicitly:

```csharp
var hybrid = generator.Create(calculated, rgbIccProfile, trueTypeFont,
    "EN 16931", CultureInfo.GetCultureInfo("de-DE"), HybridInvoiceDesign.Modern);
```

Available designs are `Classic`, `Modern` and `Compact`. They use the same serialized CII input; the design does not alter its embedded XML. The current renderer wraps table cells and paginates modeled details, and refuses characters not represented by the supplied font. Production layout fitness, official profile validity and independent PDF/A validation are subject to the centralized verification in #81.
