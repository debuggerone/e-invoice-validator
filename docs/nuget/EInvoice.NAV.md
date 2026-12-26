# EInvoice.NAV

**Submit Hungarian Online Számla reports and retrieve transaction results.**

A submitted batch can contain a document that still needs attention. Persist the NAV transaction identifier together with the operation and original invoice number. Processing workers can then interpret the response at transaction and invoice level.

## Install

```sh
dotnet add package EInvoice.NAV
```

## Resume a filing from your own records

Supply the prepared NAV schema directory, `NavCredentials` and `NavSoftware` to `NAVClient`. Its default environment is test. Produce report XML with `EInvoice.Countries.Hungary` and store the identifier returned by `SubmitAsync` before scheduling status retrieval. The example is an application method. Pass a configured client and references from your filing table. It lets an operator resume work without submitting the document a second time.

```csharp
using EInvoice.NAV;

static async Task<System.Xml.Linq.XElement> RefreshAsync(NAVClient client,
    string transactionId, CancellationToken ct)
{
    var response = await client.StatusAsync(transactionId, ct);
    foreach (var state in response.Descendants()
        .Where(e => e.Name.LocalName == "invoiceStatus"))
        Console.WriteLine(state.Value);
    return response;
}
```

The client returns XML. The loop gives a concise view of invoice statuses while the returned element retains validation messages and transaction context. Keep that context when two entries in the same submission have different outcomes.

## Recover from interrupted delivery

For an invoice enquiry, `DownloadAsync` accepts the number and an optional incoming supplier. Scope the query by taxpayer and direction. Keep the NAV technical user and the software registration separate from invoice master data. A transport retry and a business modification must follow different paths.

Give each environment its own credentials, endpoint settings and reference store. Save the original document, authority response and relevant timestamps under the access controls of your accounting system. For support requests use synthetic identifiers and remove credentials and invoice contents from traces.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/hungary-italy.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.NAV) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
