# EInvoice.SdI

**Send Italian invoices and correlate asynchronous notifications with the original file.**

The Italian exchange returns a transmission receipt first. Later notifications can describe a rejection or another delivery outcome. Persist the exact submitted filename and the receipt identifier as a pair, so an incoming notification cannot silently update a different transmission.

## Install

```sh
dotnet add package EInvoice.SdI
```

## Resume a filing from your own records

Create `SdIClient` with the prepared schema directory, service endpoint and client certificate. Supply final XML and the agreed filename to `SendAsync`. Check the returned `SdIReceipt.Error` and save the identifier and receipt time. The example is an application method. Pass a configured client and references from your filing table. It lets an operator resume work without submitting the document a second time.

```csharp
using EInvoice.SdI;

static SdINotification ReadUpdate(SdIClient client, byte[] notificationXml,
    string receiptId, string originalFileName)
{
    var update = client.ReadNotification(
        notificationXml, receiptId, originalFileName);
    Console.WriteLine(update.Kind);
    foreach (var error in update.Errors)
        Console.Error.WriteLine(error);
    return update;
}
```

The reader takes both expected values explicitly. Use values loaded from your transmission record. Route uncorrelated messages to an exception queue and keep their original bytes for reconciliation. Map the notification kind and each reported error into the transmission history.

## Recover from interrupted delivery

Duplicate callbacks can arrive after state has advanced. De-duplicate by notification identity and apply transitions in business order. When a document needs correction, use `EInvoice.Countries.Italy` to generate it and allocate a transmission sequence independently from the legal invoice number.

Give each environment its own credentials, endpoint settings and reference store. Save the original document, authority response and relevant timestamps under the access controls of your accounting system. For support requests use synthetic identifiers and remove credentials and invoice contents from traces.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/hungary-italy.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.SdI) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
