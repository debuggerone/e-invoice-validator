# Peppol.Client

**Send a Peppol message with durable delivery state and receipt verification.**

A connection can close after the receiving access point has accepted a document. Sending it again immediately risks duplicate delivery. The durable sender records an attempt and delegates verification of the returned receipt to the configured trust policy.

## Install

```sh
dotnet add package Peppol.Client
```

## Put receipt checking on the delivery path

Create a `DurablePeppolSender` with a configured `Client`, durable state store and `IReceiptTrustPolicy`. Construct the message from a stable message ID, sender, receiver, agreed capability and the original payload. This example returns the receipt to the calling queue worker.

```csharp
using Peppol.Client;
using Peppol.Core;

static async Task<Receipt> DeliverAsync(DurablePeppolSender sender,
    Message outbound, CancellationToken ct)
{
    var receipt = await sender.SendAsync(outbound, ct);
    if (receipt.MessageId != outbound.Id)
        throw new InvalidDataException("Unexpected receipt correlation.");
    return receipt;
}
```

Save the receipt evidence under access controls and advance the queue only after the send and trust checks have completed. An AS4 transport receipt describes message handling. The recipient’s subsequent acceptance or dispute of an invoice belongs to the business workflow.

## Plan for interrupted sends

If the outcome is uncertain, reconcile durable state and remote evidence before arranging a retry. Preserve the message ID and original bytes. A fresh identifier conceals the relationship to the first attempt.

Configure the transport, certificates, discovery policy and inbound verification for the target network. For self-billing, verify document direction and capability before transmission. See [access point onboarding](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/peppol/access-point-onboarding.md) for the operator steps.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/peppol/client.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/Peppol.Client) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
