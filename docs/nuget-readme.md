# e-invoice-validator for .NET

**[Commercial SDK licence · €250 per company per year, excluding VAT](https://allinvoice.de/en/e-rechnung/lizenz/)**

Embed the validator in your proprietary products and SaaS. Your paid invoice is proof of the annual licence. [Terms, renewal and support](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md). You can also use this package free of charge under [AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE).

.NET libraries for electronic invoice validation, invoice models and Peppol integration. The packages target .NET 10 and .NET 11.

Use **EInvoice.Erp** for 108 international BIS Billing routes. Read and issue invoices and credit notes from JSON v1 with business references, local account checks and settlement diagnostics. [Browse markets and examples](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/international-billing.md).

Install the package that fits your application:

| Package | Purpose | Installation |
| --- | --- | --- |
| `EInvoice.Validation` | Validate electronic invoices using configured rule packages. | `dotnet add package EInvoice.Validation` |
| `EInvoice.KoSIT` | Run official KoSIT scenarios with a local Java runtime and retain the XML assessment. | `dotnet add package EInvoice.KoSIT` |
| `EInvoice.Repair` | Review proposed corrections to UBL amounts and currency attributes, then revalidate the result. | `dotnet add package EInvoice.Repair` |
| `EInvoice.Validation.Abstractions` | Shared validation contracts and diagnostics. | `dotnet add package EInvoice.Validation.Abstractions` |
| `EInvoice.Validation.Engine` | XSD-only validation or XSD and SVRL validation with a caller-supplied Schematron provider. | `dotnet add package EInvoice.Validation.Engine` |
| `EInvoice.Schematron` | Saxon Schematron execution for trusted rule assets. | `dotnet add package EInvoice.Schematron` |
| `EInvoice.Core` | Shared invoice model, arithmetic and adapter contracts. | `dotnet add package EInvoice.Core` |
| `EInvoice.Formats.Xml` | UBL/CII reading, writing and conversion. | `dotnet add package EInvoice.Formats.Xml` |
| `EInvoice.Erp` | Invoice JSON and existing-PDF input contracts. | `dotnet add package EInvoice.Erp` |
| `EInvoice.Profiles` | Explicit standard, country and rule-version selections. | `dotnet add package EInvoice.Profiles` |
| `EInvoice.Testing` | Bounded runner for caller-supplied validation cases. | `dotnet add package EInvoice.Testing` |
| `EInvoice.Pdf` | Hybrid invoice PDF adapters. | `dotnet add package EInvoice.Pdf` |
| `EInvoice.Countries.France` | Selected French invoice, lifecycle and reporting checks. | `dotnet add package EInvoice.Countries.France` |
| `EInvoice.Countries.France.Pdf` | French readable and hybrid PDF integration. | `dotnet add package EInvoice.Countries.France.Pdf` |
| `EInvoice.Countries.Romania` | Generate and check Romanian CIUS-RO invoices in UBL and CII. | `dotnet add package EInvoice.Countries.Romania` |
| `EInvoice.ANAF` | Upload Romanian reports and retrieve status, messages and archives. | `dotnet add package EInvoice.ANAF` |
| `EInvoice.Countries.Switzerland` | Create multilingual Swiss QR payment slips and decode payment data. | `dotnet add package EInvoice.Countries.Switzerland` |
| `EInvoice.Countries.Austria` | Exchange ebInterface 6.1 invoices and credit memos with order references. | `dotnet add package EInvoice.Countries.Austria` |
| `EInvoice.Countries.Netherlands` | Prepare Dutch SI-UBL and CII invoices and route BIS documents using KVK or OIN. | `dotnet add package EInvoice.Countries.Netherlands` |
| `EInvoice.Countries.Belgium` | Generate and check Belgian BIS invoices using enterprise numbers. | `dotnet add package EInvoice.Countries.Belgium` |
| `EInvoice.Countries.Denmark` | Create domestic OIOUBL orders and route BIS documents using CVR or GLN. | `dotnet add package EInvoice.Countries.Denmark` |
| `EInvoice.Countries.Norway` | Route EHF Billing documents with organisation number and VAT checks. | `dotnet add package EInvoice.Countries.Norway` |
| `EInvoice.Countries.Spain` | Generate Facturae documents with corrections and DIR3 routing. | `dotnet add package EInvoice.Countries.Spain` |
| `EInvoice.FACe` | Submit signed invoices and query FACe registrations. | `dotnet add package EInvoice.FACe` |
| `EInvoice.Countries.Hungary` | Generate and check Hungarian NAV 3.0 reports. | `dotnet add package EInvoice.Countries.Hungary` |
| `EInvoice.NAV` | Submit reports, track transactions and retrieve Hungarian invoice data. | `dotnet add package EInvoice.NAV` |
| `EInvoice.Countries.Italy` | Generate FPA12 and FPR12 invoices and credit notes. | `dotnet add package EInvoice.Countries.Italy` |
| `EInvoice.SdI` | Send XML through SdICoop and correlate receipts. | `dotnet add package EInvoice.SdI` |
| `EInvoice.Countries.Poland` | Read, write and validate Polish FA(3) invoices offline. | `dotnet add package EInvoice.Countries.Poland` |
| `EInvoice.KSeF` | Submit encrypted invoices, retrieve documents and collect KSeF receipts. | `dotnet add package EInvoice.KSeF` |
| `EInvoice.Edifact` | Read, write and map EDIFACT INVOIC and ORDERS messages for the supported partner profiles. | `dotnet add package EInvoice.Edifact` |
| `EInvoice.Validator.SDK` | Use the invoice SDK, models and conversion APIs. | `dotnet add package EInvoice.Validator.SDK` |
| `Peppol.Core` | Use shared Peppol types. | `dotnet add package Peppol.Core` |
| `Peppol.Discovery` | Discover Peppol participants and services. | `dotnet add package Peppol.Discovery` |
| `Peppol.Client` | Integrate with Peppol services. | `dotnet add package Peppol.Client` |

For standalone XML validation, install `EInvoice.Validation` and provision the [rule assets](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/rule-package-updates.md) for your profiles. For XSD-only workflows, choose `EInvoice.Validation.Engine`. The SDK combines the invoice model, XML, ERP, profile, French, PDF and Peppol modules. Install EDIFACT independently when needed.

Keep package versions aligned across your application. Review the [dependency matrix](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/release-evidence.md) and [upgrade guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/api-compatibility.md) before upgrading.

The SDK package includes version 1 JSON invoice, batch, existing-PDF and offline-asset inventory schemas under `schemas/`. `InvoiceJson` reads and writes the invoice contract; trusted profile rules must validate prepared XML before issuance. `OfflineAssetInstaller` can install an independently hash-pinned, operator-supplied local asset bundle. Hybrid PDF adapters require separately provisioned tools and independent PDF/A validation. See the [ERP integration documentation](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/erp-json-integration.md).

See [licensing information](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/licensing.md) for third-party terms and commercial licensing.
