# e-invoice-validator for .NET

.NET libraries for electronic invoice validation, invoice models and Peppol integration. The packages target .NET 10 and .NET 11.

Install the package that fits your application:

| Package | Purpose | Installation |
| --- | --- | --- |
| `EInvoice.Validation` | Validate electronic invoices using configured rule packages. | `dotnet add package EInvoice.Validation` |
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
| `EInvoice.Edifact` | Use the separately packaged EDIFACT subset when available in v0.6.0. | `dotnet add package EInvoice.Edifact` |
| `EInvoice.Validator.SDK` | Use the invoice SDK, models and conversion APIs. | `dotnet add package EInvoice.Validator.SDK` |
| `Peppol.Core` | Use shared Peppol types. | `dotnet add package Peppol.Core` |
| `Peppol.Discovery` | Discover Peppol participants and services. | `dotnet add package Peppol.Discovery` |
| `Peppol.Client` | Integrate with Peppol services. | `dotnet add package Peppol.Client` |

The v0.6.0 modules are in development and must pass package and compatibility checks before release. Existing API namespaces remain unchanged. The SDK umbrella references the core, XML, ERP, profile, French and PDF modules as well as the existing Peppol packages; EDIFACT remains independently selectable. Core and Validation.Engine do not depend on Saxon; the existing Validation compatibility package does. French coverage is partial. Invoice validation requires separately provisioned rule assets; see the [validation documentation](https://github.com/debuggerone/e-invoice-validator/tree/main/docs/validation) and [repository documentation](https://github.com/debuggerone/e-invoice-validator).

The SDK package includes version 1 JSON invoice, batch, existing-PDF and offline-asset inventory schemas under `schemas/`. `InvoiceJson` reads and writes the invoice contract; trusted profile rules must validate prepared XML before issuance. `OfflineAssetInstaller` can install an independently hash-pinned, operator-supplied local asset bundle. Hybrid PDF adapters require separately provisioned tools and independent PDF/A validation. See the [ERP integration documentation](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/erp-json-integration.md).

The project is licensed under [AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE). See [licensing information](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/licensing.md) for third-party terms and commercial licensing.
