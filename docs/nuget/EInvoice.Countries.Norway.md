# EInvoice.Countries.Norway

**Verify Norwegian organisation numbers and EHF Billing addresses.**

Use the Norwegian adapter when a customer supplies a nine-digit organisation number for routing. The local check applies the weighted modulus-11 calculation, rejects an all-zero value and also recognises GS1 GLNs under scheme 0088. These checks are useful at customer onboarding, before there is an invoice to validate.

## Install

```sh
dotnet add package EInvoice.Countries.Norway
```

## Validate the endpoint when saving the customer record

Use `NorwegianBilling.SupportsEndpoint` for immediate field feedback. The two strings below represent the scheme and the value separately. In a real integration take both from the electronic address supplied by the trading partner. Store identifiers as strings, including any leading zeroes.

```csharp
using EInvoice.Countries.Norway;

var rules = new NorwegianBilling();
string scheme = "0192";
string value = "974760673";
if (!rules.SupportsEndpoint(scheme, value))
{
    Console.Error.WriteLine("Check the recipient scheme and identifier.");
    return;
}

Console.WriteLine($"{scheme}:{value}");
```

The result describes the local identifier checks. It cannot tell you whether the recipient has registered for a particular document type. Use `rules.Participant(buyer, seller: false)` when you have an `InvoiceParty`. This also applies the party checks for a domestic address and returns the combined identifier. Treat an `InvalidDataException` as a request to review the master data.

## From a customer record to a sendable invoice

For a domestic seller, keep the organisation number distinct from the VAT representation. When a Norwegian VAT value is supplied with the NO prefix, the party check expects the nine digits followed by MVA. Correct the field in which the problem occurred. An EHF recipient may also need a purchase reference on the invoice itself.

Validate the final XML against the agreed billing profile. Look up the participant, document type and process through your Peppol discovery service before handing the document to an access point. Store a routing failure separately from the invoice verdict. A missing capability calls for an address or channel check, while an invalid invoice belongs with the billing team.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/europe-integration.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.Countries.Norway) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
