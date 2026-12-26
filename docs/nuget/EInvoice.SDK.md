# EInvoice.Validator.SDK

**Build an invoice workflow from ERP data to validated XML and hybrid documents.**

Choose this package when one application needs several stages of invoice processing. You can read supplier documents, calculate amounts on new invoices, convert between supported XML syntaxes and issue from JSON. The SDK keeps the invoice model and selected rule version available across those steps.

## Install

```sh
dotnet add package EInvoice.Validator.SDK
```

## Issue an invoice from a JSON v1 export

Prepare the selected rule package separately. In this example the first two arguments are the package location and an independently trusted manifest digest. The third is a JSON file following the included invoice-input-v1 schema. Preserve customer references, line prices and payment information when preparing it.

```csharp
using EInvoice.SDK;
using EInvoice.Validation;

var rules = PortableRulePackage.LoadWithTrustedManifestHash(args[0], args[1]);
var sdk = new EInvoiceSdk(rules.Registry);
var issued = sdk.IssueJson(File.ReadAllBytes(args[2]), rules.Version);
foreach (var issue in issued.Validation.Issues)
    Console.Error.WriteLine($"{issue.Rule} {issue.Message}");

if (!issued.Succeeded)
    return issued.Validation.Complete ? 1 : 2;
File.WriteAllBytes("issued.xml", issued.Xml!);
return 0;
```

The file saved on success contains the XML returned by the validating writer. If validation did not complete, investigate the configured environment. For a completed rejection use the rule and field information to correct the input. Save the original export, issued file and rule identity together in your own system.

## Choose the entry point for the next job

Use `Read` for incoming XML, `CheckArithmetic` for declared totals and `Calculate` when creating amounts from business data. Inspect `Convert` losses when changing syntax. For repeated work, reuse the SDK instance and consider `Prewarm` in the process doing the transformations. Use bounded batch APIs for a queue of invoices.

For a validation-only worker install `EInvoice.Validation` directly. For ERP mapping see the [JSON integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/erp-json-integration.md).

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/sdk.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.SDK) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
