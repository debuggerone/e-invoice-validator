# EInvoice.ANAF

**Track Romanian e-Factura uploads through status checks and archive retrieval.**

An upload returns an index before the authority has finished processing the file. Store that index immediately, together with the taxpayer, environment and document identifier. A background worker can use it later to recover the result even if the submitting process has restarted.

## Install

```sh
dotnet add package EInvoice.ANAF
```

## Resume a filing from your own records

Construct `ANAFClient` with the prepared Romanian schema directory. It selects the test environment by default. Supply an authorised token and CIF when calling `UploadAsync`. Use `FilingOptions` for the applicable filing context. The example is an application method. Pass a configured client and references from your filing table. It lets an operator resume work without submitting the document a second time.

```csharp
using EInvoice.ANAF;

static async Task<byte[]?> CollectAsync(ANAFClient client, string token,
    string uploadIndex, CancellationToken ct)
{
    var status = await client.StatusAsync(token, uploadIndex, ct);
    Console.WriteLine(status.State);
    if (string.IsNullOrEmpty(status.DownloadId))
        return null;
    return await client.DownloadAsync(token, status.DownloadId, ct);
}
```

Here `null` means no archive identifier was returned. Persist the actual state before deciding whether to poll again or route the case to an operator. Treat the download as an archive and retain the original bytes. Review its contents for the authority’s outcome before marking the invoice accepted.

## Recover from interrupted delivery

If a response is missing, use `MessagesAsync` for the relevant CIF and time window. Match the authority record to the saved upload index. A failure to authenticate calls for refreshing access, while a business error requires a review of the document in `EInvoice.Countries.Romania`.

Give each environment its own credentials, endpoint settings and reference store. Save the original document, authority response and relevant timestamps under the access controls of your accounting system. For support requests use synthetic identifiers and remove credentials and invoice contents from traces.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/romania-spain.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.ANAF) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
