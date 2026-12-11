# e-invoice-validator for .NET

.NET libraries for electronic invoice validation, invoice models and Peppol integration. The packages target .NET 10 and .NET 11.

Install the package that fits your application:

| Package | Purpose | Installation |
| --- | --- | --- |
| `EInvoice.Validation` | Validate electronic invoices using configured rule packages. | `dotnet add package EInvoice.Validation` |
| `EInvoice.Edifact` | Use the separately packaged EDIFACT subset when available in v0.6.0. | `dotnet add package EInvoice.Edifact` |
| `EInvoice.Validator.SDK` | Use the invoice SDK, models and conversion APIs. | `dotnet add package EInvoice.Validator.SDK` |
| `Peppol.Core` | Use shared Peppol types. | `dotnet add package Peppol.Core` |
| `Peppol.Discovery` | Discover Peppol participants and services. | `dotnet add package Peppol.Discovery` |
| `Peppol.Client` | Integrate with Peppol services. | `dotnet add package Peppol.Client` |

The SDK package retains the `EInvoice.SDK` namespace. Package dependencies are restored by NuGet. Invoice validation also requires separately provisioned validation rule assets; see the [validation documentation](https://github.com/debuggerone/e-invoice-validator/tree/main/docs/validation) and [repository documentation](https://github.com/debuggerone/e-invoice-validator).

The SDK package includes version 1 JSON invoice, batch, existing-PDF and offline-asset inventory schemas under `schemas/`. `InvoiceJson` reads and writes the invoice contract; trusted profile rules must validate prepared XML before issuance. `OfflineAssetInstaller` can install an independently hash-pinned, operator-supplied local asset bundle. Hybrid PDF adapters require separately provisioned tools and independent PDF/A validation. See the [ERP integration documentation](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/erp-json-integration.md).

The project is licensed under [AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE). See [licensing information](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/licensing.md) for third-party terms and commercial licensing.
