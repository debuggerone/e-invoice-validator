# EInvoice.KSeF

**Submit Polish FA(3) documents, reconcile session references and recover the UPO receipt.**

When your ERP submits a Polish invoice, the online session, invoice reference and eventual KSeF number serve different purposes. Keep each in its own column. `Submission` also carries the document hash and whether the session was closed. Those fields give a recovery worker evidence about the exact file and remaining work.

## Install

```sh
dotnet add package EInvoice.KSeF
```

## Resume a filing from your own records

Prepare the FA(3) schema directory as described in the Poland guide. Construct `KsefClient` with a `Fa3` instance. The default environment is Test. Obtain access with `AuthenticateAsync` or your signing integration via `AuthenticateWithSignatureAsync`. The example is an application method. Pass a configured client and references from your filing table. It lets an operator resume work without submitting the document a second time.

```csharp
using EInvoice.KSeF;

static async Task<System.Text.Json.JsonElement> RefreshAsync(KsefClient client,
    string access, Submission saved, CancellationToken ct)
{
    var status = await client.StatusAsync(
        access, saved.Session, saved.Invoice, ct);
    return status;
}
```

Read the returned status before requesting `UpoAsync(access, saved.Session, saved.Invoice, ct)`. Store the resulting receipt with your own copy of the exact submitted XML. Use the assigned KSeF number with `DownloadAsync` to retrieve an invoice. For incoming records use `InboxAsync` with an explicit interval and page.

## Recover from interrupted delivery

If submission was interrupted after a session opened, use the known session with `SessionInvoicesAsync` to reconcile it. Compare the stored hash before resending. Respect `KsefException` retry guidance and close outstanding sessions when required. Keep test credentials isolated from production.

Give each environment its own credentials, endpoint settings and reference store. Save the original document, authority response and relevant timestamps under the access controls of your accounting system. For support requests use synthetic identifiers and remove credentials and invoice contents from traces.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/poland.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.KSeF) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
