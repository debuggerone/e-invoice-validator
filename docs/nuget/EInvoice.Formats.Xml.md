# EInvoice.Formats.Xml

**Read UBL invoices, UBL credit notes and CII documents through the same invoice model.**

A supplier portal can receive different XML syntaxes on the same endpoint. Separate the native file, the projected business model and the exported document. You can then show users which source fields require review before a round trip or a format conversion.

## Install

```sh
dotnet add package EInvoice.Formats.Xml
```

## Read a supplier invoice and inspect unmapped fields

This console example reads a single file and writes a new XML document only when the reader produced a model without reporting unmapped paths. It leaves the original file in place.

```csharp
using EInvoice.SDK.Invoices;

var input = File.ReadAllBytes("supplier.xml");
var read = InvoiceXml.Read(input);
foreach (var issue in read.Issues)
    Console.Error.WriteLine(issue.Message);
foreach (var path in read.UnsupportedPaths)
    Console.Error.WriteLine($"Review source field {path}");

if (read.Succeeded && read.UnsupportedPaths.Count == 0)
    File.WriteAllBytes("export.xml", InvoiceXml.Write(read.Document!));
```

Reading and writing can change namespace prefixes, whitespace and ordering. If the sender signed the invoice, verify and retain the original bytes. When a path is unsupported, keep the corresponding data for manual mapping before you export.

## Select a destination deliberately

For cross-syntax work, inspect the conversion loss report. A CII project reference, for instance, can require a decision when the target is UBL. A credit note also has its own schema sequence. Validate the output against the destination profile with its own rule version. Compare amounts separately when the customer expects the conversion to preserve the payable total.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/invoice-conversion-mapping.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.Formats.Xml) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
