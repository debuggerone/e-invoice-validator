# EInvoice.Countries.Denmark

**Route Danish invoices by CVR or GLN and handle domestic OIOUBL separately.**

An organisation may receive invoices at several locations. Its eight-digit CVR identifies the legal entity, while a GS1 GLN can identify the receiving location. `DanishBilling` accepts CVR values with or without the DK prefix under 0184 and checks thirteen-digit GLNs under 0088.

## Install

```sh
dotnet add package EInvoice.Countries.Denmark
```

## Validate the endpoint when saving the customer record

Use `DanishBilling.SupportsEndpoint` for immediate field feedback. The two strings below represent the scheme and the value separately. In a real integration take both from the electronic address supplied by the trading partner. Store identifiers as strings, including any leading zeroes.

```csharp
using EInvoice.Countries.Denmark;

var rules = new DanishBilling();
string scheme = "0184";
string value = "DK12345678";
if (!rules.SupportsEndpoint(scheme, value))
{
    Console.Error.WriteLine("Check the recipient scheme and identifier.");
    return;
}

Console.WriteLine($"{scheme}:{value}");
```

The result describes the local identifier checks. It cannot tell you whether the recipient has registered for a particular document type. Use `rules.Participant(buyer, seller: false)` when you have an `InvoiceParty`. This also applies the party checks for a domestic address and returns the combined identifier. Treat an `InvalidDataException` as a request to review the master data.

## From a customer record to a sendable invoice

When a chain supplies a GLN for a particular branch, use that branch’s value even if you have a CVR in your tax master data. Keep the buyer’s ordering reference with the invoice. The separate `OioUbl` entry point handles supported domestic documents. Choose the channel from the buyer’s instructions before selecting its rules.

Validate the final XML against the agreed billing profile. Look up the participant, document type and process through your Peppol discovery service before handing the document to an access point. Store a routing failure separately from the invoice verdict. A missing capability calls for an address or channel check, while an invalid invoice belongs with the billing team.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/europe-integration.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.Countries.Denmark) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
