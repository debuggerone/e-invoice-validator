# EInvoice.Countries.Belgium

**Check Belgian CBE/KBO enterprise numbers before issuing Peppol invoices.**

A registration number copied from a printed letterhead can lose its first digit when a spreadsheet treats it as a number. The Belgian adapter checks the ten-digit value under scheme 0208, the initial digit and the modulo-97 check digits. The example uses a synthetic value to show the expected shape.

## Install

```sh
dotnet add package EInvoice.Countries.Belgium
```

## Validate the endpoint when saving the customer record

Use `BelgianBilling.SupportsEndpoint` for immediate field feedback. The two strings below represent the scheme and the value separately. In a real integration take both from the electronic address supplied by the trading partner. Store identifiers as strings, including any leading zeroes.

```csharp
using EInvoice.Countries.Belgium;

var rules = new BelgianBilling();
string scheme = "0208";
string value = "0123456749";
if (!rules.SupportsEndpoint(scheme, value))
{
    Console.Error.WriteLine("Check the recipient scheme and identifier.");
    return;
}

Console.WriteLine($"{scheme}:{value}");
```

The result describes the local identifier checks. It cannot tell you whether the recipient has registered for a particular document type. Use `rules.Participant(buyer, seller: false)` when you have an `InvoiceParty`. This also applies the party checks for a domestic address and returns the combined identifier. Treat an `InvalidDataException` as a request to review the master data.

## From a customer record to a sendable invoice

Separate any display punctuation from the stored participant identifier when importing an enterprise number. Keep the original value alongside the normalised one for review. A VAT identifier with a BE prefix belongs in the VAT field. If the checksum fails, request the authoritative enterprise number before generating a new route.

Validate the final XML against the agreed billing profile. Look up the participant, document type and process through your Peppol discovery service before handing the document to an access point. Store a routing failure separately from the invoice verdict. A missing capability calls for an address or channel check, while an invalid invoice belongs with the billing team.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/europe-integration.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.Countries.Belgium) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
