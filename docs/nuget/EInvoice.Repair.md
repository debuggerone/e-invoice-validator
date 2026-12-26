# EInvoice.Repair

**Offer reviewable UBL corrections with the source and rule edition attached.**

A missing currency attribute and an incorrect amount can look equally simple on screen. Only the person responsible for the document can decide whether a change is appropriate. The repair API separates producing a plan from applying selected changes, then validates the resulting XML.

## Install

```sh
dotnet add package EInvoice.Repair
```

## Display proposals before making a change

Construct `InvoiceRepair` with the rule version, approved manifest SHA-256 and an asynchronous validation delegate for that same bundle. This method requests a plan by passing an empty selection. It returns the plan so an approval screen can bind its decision to the exact input.

```csharp
using EInvoice.Repair;

static async Task<RepairPlan> PreviewAsync(InvoiceRepair repair, byte[] original)
{
    var preview = await repair.RunAsync(original, Array.Empty<string>());
    foreach (var change in preview.Plan.Changes)
    {
        Console.WriteLine($"{change.Id} {change.Path} {change.Reason}");
        Console.WriteLine($"{change.Before} -> {change.After}");
    }
    return preview.Plan;
}
```

Display before and after values only to authorised reviewers. Keep `ReviewOnly` items out of automatic selection and check `Requires` for related changes. An empty plan can still have outstanding findings. Look at the validation result as well as the proposal count.

## Apply only what was approved

Call `repair.RunAsync(original, selectedIds, plan.SourceSha256, plan.ManifestSha256)` using the original bytes and the identifiers the reviewer accepted. A changed input or manifest invalidates the approval. Ask for a fresh plan in that case.

Inspect `Validation.Complete`, `Validation.IsValid` and `Xml` before making the result available. Keep the original and the change record together. Never silently replace a signed supplier document.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/invoice-conversion-mapping.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.Repair) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
