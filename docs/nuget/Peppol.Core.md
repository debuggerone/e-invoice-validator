# Peppol.Core

**Give each Peppol participant, process and document type a precise identity.**

Invoices and credit notes can use the same participant while requiring different document capabilities. Keep the identifier scheme, participant value, document type and process in separate fields. A routing table built from these types can be shared by discovery, transport and audit services.

## Install

```sh
dotnet add package Peppol.Core
```

## Construct a participant and a self-billing capability

The example uses a sample Belgian identifier. The outer identifier scheme describes the participant naming system. The first four digits inside the value identify the issuing scheme. Keep the complete value as text.

```csharp
using Peppol.Core;

var buyer = new Participant("iso6523-actorid-upis", "0208:0123456749");
var invoice = PeppolSelfBillingProfile.InvoiceCapability;
var credit = PeppolSelfBillingProfile.CreditNoteCapability;

Console.WriteLine(PeppolIdentifiers.ParticipantId(buyer));
Console.WriteLine(PeppolIdentifiers.DocumentTypeId(invoice));
Console.WriteLine(PeppolIdentifiers.DocumentTypeId(credit));
```

These calls construct identifiers locally. The two document identifiers differ even though both belong to the self-billing process. For self-billing the buyer issues the document on the seller’s behalf. Keep that relationship explicit when selecting sender and receiver.

## Before submitting a document

Check the participant against the applicable scheme rules and look up the exact capability in service metadata. Use the matching validation profile for the XML, including the correct process identifier. A participant string by itself cannot establish that the party is registered for a particular document.

Add `Peppol.Discovery` to resolve service metadata and `Peppol.Client` for message exchange. The identifier contract stays the same as your integration moves from a local check to the network.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/peppol/identifier-rules.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/Peppol.Core) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
