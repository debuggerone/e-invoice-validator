# EInvoice.Countries.Spain

**Prepare Spanish Facturae documents with public-sector routing and correction details.**

An invoice for a public administration may need three DIR3 office identifiers. The accounting office, managing body and processing unit describe different roles even when the recipient supplies the same code for two of them. Store the roles separately so the document can be routed and corrected independently.

## Install

```sh
dotnet add package EInvoice.Countries.Spain
```

The package uses local Facturae 3.2.2 assets. From the [repository](https://github.com/debuggerone/e-invoice-validator) at the matching release, run the provisioning command on a connected machine. Copy the resulting directory into your deployment as read-only data. Keep the source edition and the library version with your validation records.

```sh
python3 scripts/prepare-national.py var/national --country spain
```

## Check an incoming document before importing it

The example reads the file once so that validation and import see identical bytes. Supply the directory prepared above when creating `Facturae`. Keep the original file under its own identifier so you can examine fields that fall outside the shared invoice model.

```csharp
using EInvoice.Countries.Spain;

var adapter = new Facturae("var/national");
var source = File.ReadAllBytes("invoice.xml");
var findings = adapter.Validate(source);
if (findings.Count > 0)
{
    foreach (var finding in findings)
        Console.Error.WriteLine(finding);
    return;
}

var invoice = adapter.Read(source);
foreach (var path in invoice.UnsupportedPaths)
    Console.Error.WriteLine($"Review before mapping: {path}");
```

An empty list means the document passed this adapter’s checks. `Read` projects it into an `InvoiceDocument`. Review `UnsupportedPaths` before sending the model to another format. If the task is to inspect or amend Facturae 3.2.2 directly, use `ReadNative` and `WriteNative` to keep the XML structure. Re-serialization can change the bytes, so retain the original for any signature checks.

## Generate from your ledger and review the result

Pass a model with buyer, seller, invoice date, lines, tax breakdown and totals to `FromModel`. The adapter reads the generated document back and compares it with the original model. If `Content` is null, use `Losses` to identify the differences before releasing an invoice.

Supply `SpanishOptions` with `Dir3(AccountingOffice, ManagingBody, ProcessingUnit)` from the purchase order. For a correction supply the reason, method and affected dates in `SpanishCorrection`. Sign the final XML using your organisation’s signing process. For FACe, store the signed bytes before passing them to `EInvoice.FACe`. Editing the XML after signing requires a new signature.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/romania-spain.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.Countries.Spain) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
