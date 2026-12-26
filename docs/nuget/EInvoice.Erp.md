# EInvoice.Erp

**Connect an existing invoicing application to the shared invoice model using JSON v1.**

An ERP can usually export a customer, line items and amounts even when it cannot produce an XRechnung. Map these business fields once into the versioned JSON input. This package reads the contract and exposes the model consumed by the calculators and writers.

## Install

```sh
dotnet add package EInvoice.Erp
```

## Read an export and check the arithmetic

Start with the invoice input schema included under `schemas/` in the package. Match property names and types exactly. Pass the UTF-8 bytes from your export directly to the reader to avoid locale-dependent transformations.

```csharp
using EInvoice.SDK.Invoices;

var input = InvoiceJson.Read(File.ReadAllBytes("invoice.json"));
var document = input.Document;
var differences = InvoiceArithmetic.Check(document);
foreach (var issue in differences)
    Console.Error.WriteLine($"{issue.Rule}: {issue.Message}");

if (differences.Count == 0)
    Console.WriteLine("Ready for the selected output profile.");
```

A malformed export and an arithmetic discrepancy are separate integration errors. Handle a reader failure at the import boundary. Show arithmetic differences alongside the source order so the operator can correct the original records before another export.

## Model the handover to the writer

Preserve leading zeroes in identifiers and use the schema’s numeric representation for money and quantities. A buyer reference comes from the order or the recipient’s instructions. A tax identifier cannot replace it. Pass the model to `EInvoice.Formats.Xml` or select `EInvoice.Validator.SDK` when you also need issuance and validation.

Use the separate existing-PDF input schema when a visual invoice already exists. Save the finished document and validation record in your accounting archive.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/erp-json-integration.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.Erp) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
