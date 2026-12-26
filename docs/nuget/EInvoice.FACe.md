# EInvoice.FACe

**Follow a Spanish public-sector invoice from submission to its registration status.**

FACe registration, processing and cancellation are separate stages. Give accounts receivable a durable registration reference so staff can answer a supplier enquiry without looking for a SOAP trace or asking the sender to resubmit.

## Install

```sh
dotnet add package EInvoice.FACe
```

## Resume a filing from your own records

Create `FACeClient` with the schema directory, service endpoint and an authorised envelope-signing callback. `SubmitAsync` accepts a contact address, filename and signed Facturae XML. Signing the SOAP envelope and signing the invoice are separate operations. The example is an application method. Pass a configured client and references from your filing table. It lets an operator resume work without submitting the document a second time.

```csharp
using EInvoice.FACe;

static async Task<FACeResult> RefreshAsync(FACeClient client,
    string registration, CancellationToken ct)
{
    FACeResult result = await client.StatusAsync(registration, ct);
    Console.WriteLine($"{result.Code} {result.Description}");
    Console.WriteLine($"Processing: {result.ProcessingCode}");
    Console.WriteLine($"Cancellation: {result.CancellationCode}");
    return result;
}
```

Store the original response code and description alongside the two optional status codes. An empty cancellation code provides no evidence that the invoice was cancelled. Interpret each value against the service specification used by the endpoint.

## Recover from interrupted delivery

If a submission returns a registration, keep it attached to the signed invoice. If the registration is missing after an interruption, reconcile with the receiver before retrying. Check the three DIR3 roles and the signing identity separately. Use `EInvoice.Countries.Spain` for the document step.

Give each environment its own credentials, endpoint settings and reference store. Save the original document, authority response and relevant timestamps under the access controls of your accounting system. For support requests use synthetic identifiers and remove credentials and invoice contents from traces.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/romania-spain.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.FACe) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
