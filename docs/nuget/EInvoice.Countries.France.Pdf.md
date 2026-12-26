# EInvoice.Countries.France.Pdf

**Review a Factur-X PDF and its embedded invoice in one French workflow.**

The visible document, its accessibility evidence and the embedded invoice answer different questions. This adapter brings their results together and records a hash of the submitted PDF. A review team can then establish which exact file an assessment concerns.

## Install

```sh
dotnet add package EInvoice.Countries.France.Pdf
```

## Run a dated assessment

Construct `FrenchHybridInvoiceValidator` with a configured Factur-X reader and your French invoice-validation delegate. The application supplies the applicable processing date and independent PDF validators. The method below keeps the combined result intact for the caller.

```csharp
using EInvoice.SDK.France;
using EInvoice.SDK.Hybrid;

static FrenchHybridInvoiceResult Assess(
    FrenchHybridInvoiceValidator validator, byte[] pdf, DateOnly processed,
    IPdfAValidator levelA, IPdfAValidator levelU, IFrenchPdfUaValidator accessibility)
{
    var result = validator.Check(pdf, processed, levelA, levelU, accessibility);
    Console.WriteLine($"{result.PdfSha256} {result.Outcome}");
    foreach (var finding in result.Issues)
        Console.Error.WriteLine($"{finding.Stage}: {finding.Message}");
    return result;
}
```

Inspect `Pdf`, `Invoice` and the overall `Outcome`. If extraction fails there may be no invoice result at all. Route that case to document intake rather than showing the user an empty list of business-rule errors. Keep the declared processing date with the result.

## Build a replayable case file

Retain the original PDF under your own access controls. Record the rule manifest identity, validator editions and supplied business context next to the returned PDF digest. A new processing date can select different obligations. During a replay keep it fixed unless date changes are the purpose of the comparison. Use the France package alone for XML-only intake.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/france-e-invoicing.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.Countries.France.Pdf) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
