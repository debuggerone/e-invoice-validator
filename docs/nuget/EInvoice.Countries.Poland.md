# EInvoice.Countries.Poland

**Check Polish FA(3) invoices offline and map them into a shared invoice workflow.**

Use this package at the point where a supplier file enters your ERP. It parses FA(3), resolves the pinned schema dependencies locally and identifies findings by code and path. An import can therefore fail with an actionable explanation before your application opens a KSeF session.

## Install

```sh
dotnet add package EInvoice.Countries.Poland
```

## Prepare the schema and inspect an invoice

From the matching repository checkout, run `python3 scripts/prepare-poland.py var/poland/fa3` on a connected machine. Deploy that directory read-only alongside your service. In this example the schema is opened once and the file is checked before mapping.

```csharp
using EInvoice.Countries.Poland;

var fa = new Fa3("var/poland/fa3");
byte[] input = File.ReadAllBytes("invoice-fa3.xml");
var findings = fa.Validate(input);
foreach (var finding in findings)
    Console.Error.WriteLine($"{finding.Code} {finding.Path} {finding.Message}");

if (findings.Count == 0)
{
    var model = fa.ToModel(input);
    foreach (var path in model.UnsupportedPaths)
        Console.Error.WriteLine($"Keep source data for {path}");
}
```

An empty finding list is the local FA(3) result. `ToModel` then projects the XML into the common representation. Keep the original XML when a downstream system needs information outside that projection. `Read` and `Write` work with the native XML tree when you need the original structure.

## Generate and file a correction

Use `FromModel` to generate FA(3) and inspect `Losses` and `Content` before filing. For a correction, determine whether the original was issued outside KSeF or has an assigned KSeF number. Pass the corresponding evidence in `Fa3Options`. Never substitute the seller’s invoice number for the authority-assigned number.

For electronic filing, install `EInvoice.KSeF` separately. Retain the session, invoice reference and receipt in your own system. A local validation result and an official registration are separate records.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/poland.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.Countries.Poland) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
