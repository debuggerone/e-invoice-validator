# EInvoice.Countries.Switzerland

**Turn Swiss QR payment data into a printable payment part and receipt.**

When the ledger already holds a Swiss payment request, start with the QR payload. The package decodes its contents and validates the bill before rendering it. When starting from an invoice instead, the same component can derive a bill from the parties, account and payable amount.

## Install

```sh
dotnet add package EInvoice.Countries.Switzerland
```

## Render a payment part in the recipient’s language

Save the decoded payload as text with its original line boundaries. Supply the QR contents themselves, without a scanner-generated URL or an image wrapper. This example writes a French-language PDF and a QR payload for another renderer.

```csharp
using EInvoice.Countries.Switzerland;

string payload = File.ReadAllText("payment.txt");
var bill = SwissQr.Read(payload);
var checkedBill = SwissQr.Validate(bill);
File.WriteAllBytes("payment-fr.pdf", SwissQr.Render(checkedBill, "fr"));
File.WriteAllText("payment-checked.txt", SwissQr.Encode(checkedBill));
```

The PDF is the payment part, suitable for incorporation into your outgoing document. Inspect the decoded account, amounts and reference before printing. If the account and reference disagree, correct the source data. Removing the reference may prevent automatic reconciliation.

## Start from an invoice instead

Use `SwissQr.FromInvoice(invoice, creditorHouse: "12", debtorHouse: "7")` with the actual house numbers from your structured addresses. The conversion expects an invoice with a positive payable amount in CHF or EUR, a single account and complete party addresses. Confirm that the amount due reflects prepayments.

Render in the intended language and print at the intended scale. For a regression test, decode the QR payload and compare its payment values to the ledger. A visually unchanged document can carry different payment instructions.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/europe-integration.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.Countries.Switzerland) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
