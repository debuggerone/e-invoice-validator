# Peppol.Discovery

**Resolve the endpoint for a specific Peppol document and process.**

A receiver may support a billing invoice, a credit note and a self-billing process at different endpoints. A discovery cache keyed only by company would obscure that distinction. Use a typed participant and capability and keep the test and production environments separate.

## Install

```sh
dotnet add package Peppol.Discovery
```

## Look up the self-billing invoice endpoint

Configure `SmpDiscovery` with your SML resolver, signed metadata verifier and the SML domain for the intended environment. The sample is a method for an existing integration. It uses the library’s exact self-billing capability so the caller does not have to compose the identifier by hand.

```csharp
using Peppol.Core;
using Peppol.Discovery;

static async Task<Endpoint> FindAsync(SmpDiscovery discovery,
    Participant receiver, CancellationToken ct)
{
    var capability = PeppolSelfBillingProfile.InvoiceCapability;
    Console.WriteLine(SmpPath.Build(receiver, capability));
    var endpoint = await discovery.ResolveAsync(receiver, capability, ct);
    Console.WriteLine(endpoint.TransportProfile);
    return endpoint;
}
```

The path is useful when comparing a failing lookup with a recipient’s registration. The returned endpoint contains the service address, transport profile and certificate. Keep them together for the sending step. The service group alone does not establish support for this process.

## Act on the right failure

Recheck the registered participant when the service group cannot be located. For a missing capability, ask which exact document and process the recipient accepts. Treat a failed signature check as a trust issue and stop the handover. During a planned metadata update, use `InvalidateMetadata` so a reused discovery instance obtains new evidence. Avoid logging production participant identifiers in public tickets.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/peppol/client.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/Peppol.Discovery) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
