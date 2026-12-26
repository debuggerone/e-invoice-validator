# EInvoice.Validation

**Decide whether an electronic invoice can enter your accounting workflow.**

The same XML syntax can carry several business profiles. The validator reads the document identity and applies the matching schemas and Schematron rules from a rule package you have selected. A result can carry warnings even when the document is valid. An interrupted check has its own outcome, which matters when a supplier is waiting for a rejection notice.

## Install

```sh
dotnet add package EInvoice.Validation
```

## Validate one invoice against an approved rule version

This console example takes the package directory, approved manifest SHA-256 and invoice filename as arguments in that order. Obtain the expected digest through a trusted channel independent of the downloaded files. The loader verifies the package before the invoice reaches the rules.

```csharp
using EInvoice.Validation;

var bundle = PortableRulePackage.LoadWithTrustedManifestHash(args[0], args[1]);
var engine = new Validator(new SaxonSchematron());
var result = bundle.Registry.Validate(File.ReadAllBytes(args[2]), bundle.Version, engine);

Console.WriteLine($"{bundle.Standard} {bundle.Version} {bundle.ManifestSha256}");
foreach (var issue in result.Issues)
    Console.WriteLine($"{issue.Severity} {issue.Rule} {issue.Location}");

return !result.Complete ? 2 : result.IsValid ? 0 : 1;
```

Here exit code 0 allows the next step, 1 routes a completed rejection to the sender and 2 sends an incomplete run to operations. These are choices made by the sample application. Handle a package-loading exception separately at startup. Never report a missing rule file as a defect in the customer’s invoice.

## Keep the verdict reproducible

Record the document digest, package identity and result together. Reuse an approved registry across a batch. When a new catalogue arrives, validate a representative set with each edition and compare decisions before changing the active version. Keep confidential invoice values out of logs. For externally supplied documents use an isolated worker with resource limits.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/signed-rule-packages.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.Validation) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
