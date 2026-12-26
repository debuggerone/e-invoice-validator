# e-invoice-validator for .NET

**[Commercial SDK licence · €250 per company per year, excluding VAT](https://allinvoice.de/en/e-rechnung/lizenz/)**

Embed the validator in your proprietary products and SaaS. Your paid invoice is proof of the annual licence. [Terms, renewal and support](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md). You can also use this package free of charge under [AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE).

.NET libraries for electronic invoice validation, invoice models and Peppol integration. The packages target .NET 10 and .NET 11.

Use **EInvoice.Erp** for 108 international BIS Billing routes. Read and issue invoices and credit notes from JSON v1 with business references, local account checks and settlement diagnostics. [Browse markets and examples](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/international-billing.md).

Choose a package to open its integration guide, including installation, C# examples and error handling.

| Package | Purpose | Installation |
| --- | --- | --- |
| [`EInvoice.Validation`](nuget/EInvoice.Validation.md) | Validate electronic invoices using configured rule packages. | `dotnet add package EInvoice.Validation` |
| [`EInvoice.KoSIT`](nuget/EInvoice.KoSIT.md) | Run official KoSIT scenarios with a local Java runtime and retain the XML assessment. | `dotnet add package EInvoice.KoSIT` |
| [`EInvoice.Repair`](nuget/EInvoice.Repair.md) | Review proposed corrections to UBL amounts and currency attributes, then revalidate the result. | `dotnet add package EInvoice.Repair` |
| [`EInvoice.Validation.Abstractions`](nuget/EInvoice.Validation.Abstractions.md) | Shared validation contracts and diagnostics. | `dotnet add package EInvoice.Validation.Abstractions` |
| [`EInvoice.Validation.Engine`](nuget/EInvoice.Validation.Engine.md) | XSD-only validation or XSD and SVRL validation with a caller-supplied Schematron provider. | `dotnet add package EInvoice.Validation.Engine` |
| [`EInvoice.Schematron`](nuget/EInvoice.Schematron.md) | Saxon Schematron execution for trusted rule assets. | `dotnet add package EInvoice.Schematron` |
| [`EInvoice.Core`](nuget/EInvoice.Core.md) | Shared invoice model, arithmetic and adapter contracts. | `dotnet add package EInvoice.Core` |
| [`EInvoice.Formats.Xml`](nuget/EInvoice.Formats.Xml.md) | UBL/CII reading, writing and conversion. | `dotnet add package EInvoice.Formats.Xml` |
| [`EInvoice.Erp`](nuget/EInvoice.Erp.md) | Invoice JSON and existing-PDF input contracts. | `dotnet add package EInvoice.Erp` |
| [`EInvoice.Profiles`](nuget/EInvoice.Profiles.md) | Explicit standard, country and rule-version selections. | `dotnet add package EInvoice.Profiles` |
| [`EInvoice.Testing`](nuget/EInvoice.Testing.md) | Bounded runner for caller-supplied validation cases. | `dotnet add package EInvoice.Testing` |
| [`EInvoice.Pdf`](nuget/EInvoice.Pdf.md) | Hybrid invoice PDF adapters. | `dotnet add package EInvoice.Pdf` |
| [`EInvoice.Countries.France`](nuget/EInvoice.Countries.France.md) | Selected French invoice, lifecycle and reporting checks. | `dotnet add package EInvoice.Countries.France` |
| [`EInvoice.Countries.France.Pdf`](nuget/EInvoice.Countries.France.Pdf.md) | French readable and hybrid PDF integration. | `dotnet add package EInvoice.Countries.France.Pdf` |
| [`EInvoice.Countries.Romania`](nuget/EInvoice.Countries.Romania.md) | Generate and check Romanian CIUS-RO invoices in UBL and CII. | `dotnet add package EInvoice.Countries.Romania` |
| [`EInvoice.ANAF`](nuget/EInvoice.ANAF.md) | Upload Romanian reports and retrieve status, messages and archives. | `dotnet add package EInvoice.ANAF` |
| [`EInvoice.Countries.Switzerland`](nuget/EInvoice.Countries.Switzerland.md) | Create multilingual Swiss QR payment slips and decode payment data. | `dotnet add package EInvoice.Countries.Switzerland` |
| [`EInvoice.Countries.Austria`](nuget/EInvoice.Countries.Austria.md) | Exchange ebInterface 6.1 invoices and credit memos with order references. | `dotnet add package EInvoice.Countries.Austria` |
| [`EInvoice.Countries.Netherlands`](nuget/EInvoice.Countries.Netherlands.md) | Prepare Dutch SI-UBL and CII invoices and route BIS documents using KVK or OIN. | `dotnet add package EInvoice.Countries.Netherlands` |
| [`EInvoice.Countries.Belgium`](nuget/EInvoice.Countries.Belgium.md) | Generate and check Belgian BIS invoices using enterprise numbers. | `dotnet add package EInvoice.Countries.Belgium` |
| [`EInvoice.Countries.Denmark`](nuget/EInvoice.Countries.Denmark.md) | Create domestic OIOUBL orders and route BIS documents using CVR or GLN. | `dotnet add package EInvoice.Countries.Denmark` |
| [`EInvoice.Countries.Norway`](nuget/EInvoice.Countries.Norway.md) | Route EHF Billing documents with organisation number and VAT checks. | `dotnet add package EInvoice.Countries.Norway` |
| [`EInvoice.Countries.Spain`](nuget/EInvoice.Countries.Spain.md) | Generate Facturae documents with corrections and DIR3 routing. | `dotnet add package EInvoice.Countries.Spain` |
| [`EInvoice.FACe`](nuget/EInvoice.FACe.md) | Submit signed invoices and query FACe registrations. | `dotnet add package EInvoice.FACe` |
| [`EInvoice.Countries.Hungary`](nuget/EInvoice.Countries.Hungary.md) | Generate and check Hungarian NAV 3.0 reports. | `dotnet add package EInvoice.Countries.Hungary` |
| [`EInvoice.NAV`](nuget/EInvoice.NAV.md) | Submit reports, track transactions and retrieve Hungarian invoice data. | `dotnet add package EInvoice.NAV` |
| [`EInvoice.Countries.Italy`](nuget/EInvoice.Countries.Italy.md) | Generate FPA12 and FPR12 invoices and credit notes. | `dotnet add package EInvoice.Countries.Italy` |
| [`EInvoice.SdI`](nuget/EInvoice.SdI.md) | Send XML through SdICoop and correlate receipts. | `dotnet add package EInvoice.SdI` |
| [`EInvoice.Countries.Poland`](nuget/EInvoice.Countries.Poland.md) | Read, write and validate Polish FA(3) invoices offline. | `dotnet add package EInvoice.Countries.Poland` |
| [`EInvoice.KSeF`](nuget/EInvoice.KSeF.md) | Submit encrypted invoices, retrieve documents and collect KSeF receipts. | `dotnet add package EInvoice.KSeF` |
| [`EInvoice.Edifact`](nuget/EInvoice.Edifact.md) | Read, write and map EDIFACT INVOIC and ORDERS messages for the supported partner profiles. | `dotnet add package EInvoice.Edifact` |
| [`EInvoice.Validator.SDK`](nuget/EInvoice.SDK.md) | Use the invoice SDK, models and conversion APIs. | `dotnet add package EInvoice.Validator.SDK` |
| [`Peppol.Core`](nuget/Peppol.Core.md) | Use shared Peppol types. | `dotnet add package Peppol.Core` |
| [`Peppol.Discovery`](nuget/Peppol.Discovery.md) | Discover Peppol participants and services. | `dotnet add package Peppol.Discovery` |
| [`Peppol.Client`](nuget/Peppol.Client.md) | Integrate with Peppol services. | `dotnet add package Peppol.Client` |

For standalone XML validation, install `EInvoice.Validation` and provision the [rule assets](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/rule-package-updates.md) for your profiles. For XSD-only workflows, choose `EInvoice.Validation.Engine`. The SDK combines the invoice model, XML, ERP, profile, French, PDF and Peppol modules. Install EDIFACT independently when needed.

Keep package versions aligned across your application. Review the [dependency matrix](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/release-evidence.md) and [upgrade guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/api-compatibility.md) before upgrading.

The SDK package includes version 1 JSON invoice, batch, existing-PDF and offline-asset inventory schemas under `schemas/`. `InvoiceJson` reads and writes the invoice contract; trusted profile rules must validate prepared XML before issuance. `OfflineAssetInstaller` can install an independently hash-pinned, operator-supplied local asset bundle. Hybrid PDF adapters require separately provisioned tools and independent PDF/A validation. See the [ERP integration documentation](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/erp-json-integration.md).

See [licensing information](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/licensing.md) for third-party terms and commercial licensing.
