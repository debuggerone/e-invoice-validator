# EInvoice.Pdf

**Extract invoice XML from a hybrid PDF and keep PDF/A evidence with the result.**

A hybrid invoice has two representations. An accounts-payable system typically needs the structured invoice for posting and the original PDF for people. This package coordinates attachment extraction, metadata checks, PDF/A validation and the invoice reader so those representations can travel together.

## Install

```sh
dotnet add package EInvoice.Pdf
```

## Read a PDF through your configured backends

Implement or configure `IHybridPdfBackend` and `IPdfAValidator` using the integration guide. The first inspects embedded files and metadata. The second performs an independent PDF/A check. Set time, output and memory limits for the processes you run.

```csharp
using EInvoice.SDK.Hybrid;

static byte[] Extract(byte[] pdf, IHybridPdfBackend backend, IPdfAValidator pdfA)
{
    var reader = new HybridInvoiceReader(backend, pdfA);
    var result = reader.Read(pdf);
    if (!result.Succeeded)
    {
        foreach (var issue in result.Issues)
            Console.Error.WriteLine(issue.Message);
        throw new InvalidDataException("Review the hybrid invoice.");
    }
    return result.Xml!;
}
```

The successful branch supplies extracted XML. Run the required business rules on these bytes before posting. For a failed read, distinguish an incomplete PDF/A check from a finding about the file itself. A regular scanned PDF without an invoice attachment needs an extraction workflow of its own.

## Produce a hybrid invoice

Configure `HybridInvoiceWriter` and pass a prepared source PDF, invoice XML and conformance level to `Write`. Use the same model for rendering and XML generation. Check the returned findings before saving the output. Keep the final file and compare visible values with structured amounts when processing third-party invoices.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/hybrid-pdf-integration.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.Pdf) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
