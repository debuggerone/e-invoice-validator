# E-Invoice Validator for .NET

[![Validation batch](https://github.com/debuggerone/e-invoice-validator/actions/workflows/validation-batch.yml/badge.svg?branch=main)](https://github.com/debuggerone/e-invoice-validator/actions/workflows/validation-batch.yml)
[![.NET SDK 10.0.405](https://img.shields.io/badge/.NET_SDK-10.0.405-512BD4)](global.json)
[![License AGPL v3](https://img.shields.io/badge/license-AGPL_v3-blue)](LICENSE)
[![Commercial licensing](https://img.shields.io/badge/commercial_licensing-available-356650)](COMMERCIAL-LICENSING.md)

A supplier sends an XRechnung. The XML opens, the totals look right, and the receiving system rejects it. In the example below, the entire problem fits in three letters. The supplier entered `ZZZ` as the invoice currency. Rule `BR-CL-04` tells the developer which field to fix before resubmitting the invoice.

This C# SDK runs invoice validation locally. It reads the declared profile, selects the matching versioned rule package, validates the XML against its schema and runs the business rules with Saxon. The CLI, .NET SDK and HTTP API expose the validation result, including rule IDs and severity. [Architecture](docs/architecture.md)

## Try it with an XRechnung

You need Git, Python 3 and the .NET SDK version in [global.json](global.json). These Bash commands fetch the pinned CEN and KoSIT packages, verify their hashes and prepare the XRechnung rules. The downloaded files live under `var/`.

```bash
git clone --recurse-submodules https://github.com/debuggerone/e-invoice-validator.git
cd e-invoice-validator

python3 scripts/fetch-rule-packages.py
python3 scripts/extract-rule-packages.py
rules=var/ci/extracted/xrechnung-3.0.2-validator-configuration-2026-08-31
python3 scripts/prepare-xrechnung-package.py "$rules"

samples=tests/Conformance/generated/xrechnung-ubl-invoice
dotnet run --project src/EInvoice.Cli -- validate "$rules" 2026-08-31 "$samples/positive-complete.xml"
dotnet run --project src/EInvoice.Cli -- validate "$rules" 2026-08-31 "$samples/invalid-currency-with-contact.xml"
```

The second command is an intentional failure. Look for `BR-CL-04` in the JSON `Issues` array. The CLI exits with `0` for a valid invoice and `2` for a rejected invoice or an execution error. Use `Complete` to distinguish a completed business-rule evaluation from an early stop, such as a schema error. [Example invoice](tests/Conformance/generated/xrechnung-ubl-invoice/invalid-currency-with-contact.xml) · [Rule package setup](docs/rule-package-updates.md)

## Install packages

The packages target .NET 10. Install the standalone validation engine when you want to supply your own trusted schemas and rule stylesheets:

```bash
dotnet add package EInvoice.Validation
```

For the higher-level invoice SDK used in the example below, install `EInvoice.SDK` instead. Packages are available from the configured NuGet source once published; signed release assets are also provided through [GitHub Releases](https://github.com/debuggerone/e-invoice-validator/releases).

| Package | Purpose |
| --- | --- |
| `EInvoice.Validation` | Standalone XML Schema and Schematron validation engine; depends on SaxonCS-HE. |
| `EInvoice.SDK` | Invoice SDK, profile selection, models and conversion; depends on the validation and Peppol packages. |
| `Peppol.Core` | Shared Peppol types. |
| `Peppol.Discovery` | Peppol service and participant discovery. |
| `Peppol.Client` | Peppol client and transport integration. |

Install and configure trusted rule assets separately; a NuGet package alone does not supply every profile's rules. See [rule package setup](docs/rule-package-updates.md) and [third-party licensing](docs/licensing.md).

## Use it in C#

Load the trusted package once and reuse the SDK instance across invoices. The version below selects the same KoSIT configuration as the CLI example.

```csharp
using EInvoice.SDK;

var sdk = EInvoiceSdk.FromRulePackage(
    "var/ci/extracted/xrechnung-3.0.2-validator-configuration-2026-08-31");
var result = sdk.Validate(File.ReadAllBytes("invoice.xml"), "2026-08-31");

foreach (var issue in result.Issues)
    Console.WriteLine($"{issue.Severity} {issue.Rule ?? issue.Stage}  {issue.Message}");
```

## Formats and integrations

| Task | Where to start |
| --- | --- |
| Validate EN 16931, XRechnung, Peppol BIS Billing or one of the five ZUGFeRD 2.5.2 profiles | [Supported rule packages and coverage](docs/validation/ISSUE-33-CROSS-PROFILE-INVENTORY.md) |
| Read, generate or convert UBL Invoice, UBL CreditNote and CII while tracking fields a conversion would lose | [SDK guide](docs/sdk.md) · [Conversion mapping](docs/invoice-conversion-mapping.md) |
| Extract or embed invoice XML in a hybrid PDF and check PDF/A | [Hybrid PDF integration](docs/hybrid-pdf-integration.md) |
| Integrate validation into a service or subscribe to events | [HTTP API](docs/api.md) · [Webhooks](docs/webhooks.md) |
| Send or receive over Peppol, configure discovery, and prepare certificates | [Peppol client](docs/peppol/client.md) · [Access Point onboarding](docs/peppol/access-point-onboarding.md) |

## License

The project's own contributions are available under AGPL-3.0-only. Organizations that need other terms can request a paid commercial agreement covering the SDK, the rules repository or both. [Public license](LICENSE) · [Commercial licensing](COMMERCIAL-LICENSING.md) · [Third-party terms](docs/licensing.md)

Diese Software ist eine Anwendung der ZUGFeRD-Veröffentlichung. Die hier für die Implementierung wiedergegebenen Profilkennungen und technischen Zuordnungen erfolgen mit der von FeRD beschriebenen Erlaubnis von CEN und DIN. Die originalen FeRD-Schemata, Schematron-Dateien und das Herstellerarchiv werden nicht mit diesem Repository oder den Projektpaketen verteilt; sie sind vom Betreiber nach den [FeRD-Nutzungsbedingungen](https://www.ferd-net.de/ueber-uns/ressourcen-1/veroeffentlichungen/haftungsausschluss-und-nutzungsrechte) gesondert zu beziehen.
