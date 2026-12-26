# EInvoice.Countries.France

**Interpret French invoice lifecycle events and prepare reporting workflows.**

A French invoice, a report about a transaction and a lifecycle message have different status vocabularies. Store the subject with the code when importing events. This package provides French invoice checks, reporting mappings and lifecycle rules for building an evidence-backed workflow around those records.

## Install

```sh
dotnet add package EInvoice.Countries.France
```

## Look up an incoming invoice status

The sample resolves a code from the invoice status family. In an import worker, derive the subject from the message context and read the code as text. Retain the version of the catalogue that gave the label.

```csharp
using EInvoice.SDK.France;

if (FrenchLifecycleStatusCatalog.TryResolve(
        FrenchStatusSubject.Invoice, "200", out var status) && status is not null)
{
    Console.WriteLine($"{status.Code} {status.Label}");
    Console.WriteLine(status.SourceVersion);
}
```

This lookup returns `Déposée`. It indicates that the identified invoice was deposited. It provides no evidence of settlement. An unknown combination should go to a review queue with the original code and subject. A known code still needs the correct sender, recipient and previous state.

## Keep independent evidence separate

When handling CDAR, correlate the document reference to the original invoice and validate the event against your recorded business context. Supply the actual processing date and routing information where required. For reporting, retain the mapping decisions for amounts, VAT breakdowns, grouped records and corrections.

The integration guide identifies the covered editions and checks that need external evidence. Preserve incomplete results when required facts are missing. Add `EInvoice.Countries.France.Pdf` when the input is a hybrid Factur-X document.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/france-e-invoicing.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.Countries.France) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
