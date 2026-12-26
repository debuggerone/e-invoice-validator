# EInvoice.Countries.Netherlands

**Prepare Dutch electronic addresses for Peppol billing and distinguish KVK, OIN and VAT identifiers.**

A Dutch company can use a VAT-based endpoint while its legal registration uses the Chamber of Commerce number. Treat the electronic address, legal registration and VAT fields as separate values. This package recognises an eight-digit KVK under 0106, a twenty-digit OIN under 0190 and a Dutch VAT endpoint under 9944.

## Install

```sh
dotnet add package EInvoice.Countries.Netherlands
```

## Validate the endpoint when saving the customer record

Use `DutchBilling.SupportsEndpoint` for immediate field feedback. The two strings below represent the scheme and the value separately. In a real integration take both from the electronic address supplied by the trading partner. Store identifiers as strings, including any leading zeroes.

```csharp
using EInvoice.Countries.Netherlands;

var rules = new DutchBilling();
string scheme = "0106";
string value = "12345678";
if (!rules.SupportsEndpoint(scheme, value))
{
    Console.Error.WriteLine("Check the recipient scheme and identifier.");
    return;
}

Console.WriteLine($"{scheme}:{value}");
```

The result describes the local identifier checks. It cannot tell you whether the recipient has registered for a particular document type. Use `rules.Participant(buyer, seller: false)` when you have an `InvoiceParty`. This also applies the party checks for a domestic address and returns the combined identifier. Treat an `InvalidDataException` as a request to review the master data.

## From a customer record to a sendable invoice

For a Dutch public organisation get the full OIN from the buyer. A truncated spreadsheet value cannot be repaired by inventing zeros. If the recipient requests the Dutch CIUS, use `NlCius.Prepare(document)` or its CII option and validate with the corresponding domestic rules. Keep this choice explicit in the customer record.

Validate the final XML against the agreed billing profile. Look up the participant, document type and process through your Peppol discovery service before handing the document to an access point. Store a routing failure separately from the invoice verdict. A missing capability calls for an address or channel check, while an invalid invoice belongs with the billing team.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/europe-integration.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.Countries.Netherlands) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
