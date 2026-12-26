# EInvoice.Testing

**Run a bounded regression corpus through the validator your application actually uses.**

Start with a known-good document, one deliberate rule violation and a processing-failure fixture. Giving each case an expected outcome lets you see whether a new release changes business acceptance or simply stops completing a check.

## Install

```sh
dotnet add package EInvoice.Testing
```

## Run two fixtures in a build job

The sample accepts a validation delegate so your existing profile selection and diagnostic limits remain in force. The files are your own synthetic fixtures. A deliberately broken business rule should produce a completed rejection.

```csharp
using EInvoice.Testing;
using EInvoice.Validation;

static bool RunSuite(Func<byte[], Result> validate)
{
    ValidationCase[] cases = [
        new("accepted", File.ReadAllBytes("good.xml"), ExpectedValidationOutcome.Valid),
        new("wrong-tax", File.ReadAllBytes("wrong-tax.xml"), ExpectedValidationOutcome.Rejected)
    ];
    var results = ValidationCaseRunner.Run(cases, validate);
    foreach (var r in results.Where(x => !x.Matches))
        Console.Error.WriteLine($"{r.Id}: expected {r.Expected}, got {r.Actual} {r.Error}");
    return results.All(r => r.Matches);
}
```

A mismatch includes the case identifier, expected outcome and actual classification. Review diagnostics in a separate protected run if you need to identify the rule. Add a rule-specific assertion for a negative case so an unrelated failure cannot satisfy the test by accident.

## Keep the corpus useful

Use unique, stable IDs and retain the approved manifest digest next to the expected results. The default limits are 1,000 cases and 100,000,000 input bytes. Split larger collections by profile and version. Include a separate `Incomplete` expectation only when you intend to exercise a technical interruption. Keep private invoices and vendor samples outside public test artefacts.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/validation-batch.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.Testing) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
