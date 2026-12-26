# EInvoice.Schematron

**Execute compiled Schematron stylesheets locally with Saxon and inspect SVRL.**

A finance application may already own the schema-validation step but need to run an invoice network’s business assertions. The adapter runs the compiled XSLT and returns a structured report. This allows you to keep the originating assertion identifier and path for later review.

## Install

```sh
dotnet add package EInvoice.Schematron
```

## Evaluate a verified stylesheet

The helper takes XML, a trusted entry point and the asset map supplied by your rule provisioning layer. The map binds the stylesheet and its dependencies to approved content. Use a compiled stylesheet from the selected edition. A Schematron source file first needs the appropriate compilation step.

```csharp
using EInvoice.Validation;
using System.Xml.Linq;

static void ShowAssertions(byte[] xml, string entryPoint,
    IReadOnlyDictionary<string, string> assets)
{
    var saxon = new SaxonSchematron();
    var report = saxon.Evaluate(xml, entryPoint, assets);
    XNamespace svrl = "http://purl.oclc.org/dsdl/svrl";
    foreach (var assertion in report.Descendants(svrl + "failed-assert"))
        Console.WriteLine($"{assertion.Attribute("id")} {assertion.Attribute("location")}");
}
```

The loop extracts failed assertions for inspection. A full profile decision also depends on schema checks, successful reports, flags and any severity overrides. Use the complete validation pipeline when returning a verdict to a customer.

## Control compilation costs

Call `Prewarm` with the same trusted entry and asset map in the long-lived process that executes the transformations. For a verified batch, use `ForVerifiedBatch` and keep the verified assets immutable. Measure cold and warm runs separately. A short-lived worker cannot reuse a cache compiled in its parent process. Limit output size and handle stylesheet errors as processing failures.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/rule-snapshot-integrity.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.Schematron) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
