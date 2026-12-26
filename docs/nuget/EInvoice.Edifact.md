# EInvoice.Edifact

**Connect an EDIFACT interchange to the invoice and purchase-order workflow.**

An EDI partner sends an envelope, a message type and a directory release. Your accounting system needs the business document and enough envelope data to reconcile the interchange. The typed INVOIC and ORDERS readers keep these concerns separate and expose mapping differences for review.

## Install

```sh
dotnet add package EInvoice.Edifact
```

## Read an INVOIC message before converting it

Use the original interchange bytes. A partner can choose service characters and represent decimal values differently from the machine running the import. Splitting on an apostrophe in application code risks losing escaped text and miscounting segments.

```csharp
using EInvoice.SDK.Edifact;

var incoming = EdifactInvoic.Read(File.ReadAllBytes("supplier.edi"));
foreach (var finding in incoming.Issues)
    Console.Error.WriteLine(finding.Message);
foreach (var loss in incoming.Losses)
    Console.Error.WriteLine(loss);

if (incoming.Succeeded && incoming.Losses.Count == 0)
    Console.WriteLine(incoming.Envelope?.InterchangeReference);
```

The model is available on `Document`. Preserve `Envelope` and review any losses before asking an XML writer to create a new invoice. Read purchase orders through `EdifactOrders.Read`. An order describes commercial intent and can supply references for later invoicing, but cannot prove delivery.

## Agree the partner profile before writing

Select the agreed directory such as D96A or D22A and use the exact association code for profiles that require one. Keep interchange and message references unique within the partner relationship. Validate the output using the partner’s agreed subset and re-read it to compare prices, allowances, taxes and references.

Keep network acknowledgements separate from an invoice validation report. See the [directory inventory](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/edifact-directories.md) for distinctions between syntax support and typed mappings.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/edifact-invoic.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.Edifact) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
