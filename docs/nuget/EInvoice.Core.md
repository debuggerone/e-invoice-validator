# EInvoice.Core

**Calculate invoice amounts from business data and check totals received from another system.**

The package owns the shared invoice model and arithmetic. Use it between your ledger and the XML, ERP or national adapters. You can apply the same monetary checks to several output formats without duplicating tax calculations in each writer.

## Install

```sh
dotnet add package EInvoice.Core
```

## Review an incoming invoice without replacing its values

This method takes an `InvoiceDocument` that your adapter has already populated. Work from the amounts supplied by the sender. Calculate a separate candidate only if your workflow calls for a new outgoing document.

```csharp
using EInvoice.SDK.Invoices;

static bool CheckAmounts(InvoiceDocument invoice)
{
    var issues = InvoiceArithmetic.Check(invoice);
    foreach (var issue in issues)
        Console.WriteLine($"{issue.Rule}: {issue.Message}");
    return issues.Count == 0;
}
```

An empty list means no discrepancy was found by these arithmetic checks. For an incoming invoice preserve the declared totals and send any differences to review. `InvoiceArithmetic.Explain(invoice, issues)` lets a reviewer see the calculations behind findings rather than just the rule number.

## Issue from quantities and prices

For a new invoice, build the model with the agreed quantities, price basis, allowances, charges and VAT categories. Call `InvoiceCalculator.Calculate(invoice)` and pass the returned model to your selected writer. For example, eight units at €95 before discounts give a €760 taxable base. At 19% VAT this yields €144.40 tax and €904.40 gross.

Perform the final profile check on the serialized document. The shared model also supports `IInvoiceFormatAdapter` and `InvoiceFormatRegistry` for applications with several import channels.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/invoice-calculation.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.Core) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
