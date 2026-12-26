# EInvoice.Validation.Engine

**Run a schema gate in a .NET service or supply your own business-rule processor.**

Imagine an import queue that accepts one agreed XML vocabulary and sends structurally sound documents to a second business-validation stage. The first stage needs an explicit schema decision. `SchemaOnlyValidator` gives you that decision without requiring a Saxon runtime.

## Install

```sh
dotnet add package EInvoice.Validation.Engine
```

## Check a document against a compiled schema set

The example takes a preconfigured `XmlSchemaSet` from your composition root. Resolve schema imports from trusted local assets, compile the set at startup and pass it to the worker. Use the complete schema graph for the root document type.

```csharp
using System.Xml.Schema;
using EInvoice.Validation;

static bool CanEnterBusinessChecks(XmlSchemaSet schemas, byte[] xml)
{
    var gate = new SchemaOnlyValidator();
    var report = gate.Check(xml, schemas);
    foreach (var issue in report.Issues)
        Console.Error.WriteLine($"{issue.Line}:{issue.Column} {issue.Message}");
    if (!report.Complete)
        throw new InvalidOperationException("Schema processing did not finish.");
    return report.SchemaConformant;
}
```

A true return value allows the document into the next stage. A valid date and a permitted sequence of XML elements tell you little about whether tax subtotals reconcile. Pass the same bytes on to the required business rules.

## When to add Schematron

Use `Validator` with an `ISchematron` provider when you control the stylesheet sequence and SVRL processing. Keep the chosen schemas and stylesheets from the same release. Supply input and diagnostic limits consistently across workers. If your deployment needs profile selection, manifest verification and a packaged processor together, use `EInvoice.Validation`.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/rule-snapshot-integrity.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.Validation.Engine) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
