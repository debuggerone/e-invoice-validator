# EInvoice.Validation.Abstractions

**Give queues, APIs and user interfaces one vocabulary for invoice findings.**

A validation service can be maintained separately from a desktop client that displays its results. This package supplies the shared .NET contracts, including `Issue`, `Result` and limits. It lets clients consume the same signal without loading an XML processor or a rule bundle.

## Install

```sh
dotnet add package EInvoice.Validation.Abstractions
```

## Distinguish a rejection from an interrupted run

The following handler uses the result’s own verdict. It also shows how to keep a warning visible on an accepted invoice. Replace the sample with the result returned by your validation service.

```csharp
using EInvoice.Validation;

var warning = new Issue("schematron", "warning", "Check the buyer reference", "DEMO-1");
var report = new Result(new[] { warning }, Complete: true);

string next = !report.Complete ? "Investigate the check"
    : report.IsValid ? "Continue processing" : "Return for correction";
Console.WriteLine(next);
foreach (var issue in report.Issues)
    Console.WriteLine($"{issue.Stage} {issue.Severity} {issue.Rule}");
```

The example continues processing and still displays the warning. `IsValid` requires a complete result and accepts warning and information severities. Counting findings alone would block a valid invoice or let an empty, interrupted result through.

## Design the receiving contract

Keep the effective severity, rule ID and location as separate fields. A schema error can have line and column information where a business rule uses an XML path. Leave missing values empty. If you serialise your own event, decide explicitly which fields it needs and avoid including raw XML or identifying excerpts in operational logs.

Use `EInvoice.Validation.Engine` to execute schema checks or `EInvoice.Validation` for a ready integration with portable rules.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/sdk.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.Validation.Abstractions) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
