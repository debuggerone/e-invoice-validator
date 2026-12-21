# In-process ZUGFeRD and Factur-X

Install `EInvoice.Pdf` to read or embed CII XML entirely in .NET. The opt-in
`ManagedHybridPdf` backend needs neither a child process nor a Java runtime.
It accepts the single-revision PDF 1.7 layout produced by
`PdfA3TemplateGenerator` and the SDK invoice renderer, with classic xref,
direct stream lengths and uncompressed metadata. It writes one associated
invoice. Names, file specifications, relationships and XMP must agree.
Page streams, embedded fonts and the ICC profile remain byte-identical.
Use the qpdf adapters for other producers, compressed objects, supporting
files and more general layouts. Ordinary PDF conversion and visual comparison
still use their existing adapters.

## Read and issue

The raw backend checks the attachment envelope and parses CII. Its return
value carries no PDF/A or tax-rule attestation. Use a configured invoice
validator and an independent PDF/A engine for issuance.

```csharp
using EInvoice.SDK.Hybrid;
using EInvoice.Validation;

static byte[] Issue(byte[] template, byte[] cii, Func<byte[], Result> validateXml,
                    Func<Stream, bool> validatePdfA3B)
{
    var managed = new ManagedHybridPdf();
    var pdfA = new InProcessPdfAValidator(validatePdfA3B);
    var writer = new HybridInvoiceWriter(managed, managed, pdfA, validateXml);
    var issued = writer.Write(template, cii, "EN 16931");
    return issued.Pdf ?? throw new InvalidDataException(string.Join(", ", issued.Issues));
}

static byte[] Extract(byte[] pdf) =>
    new ManagedHybridPdf().Read(pdf, new HybridPdfLimits()).Attachments.Single().Content;
```

Pass a rule-bound delegate such as `xml => sdk.Validate(xml, package.Version)`.
For an in-process PDF/A-3b engine, applications using the separately licensed
[Aspose.PDF.Drawing NuGet package](https://www.nuget.org/packages/Aspose.PDF.Drawing)
can supply the following [validation callback](https://reference.aspose.com/pdf/net/aspose.pdf/document/validate/).

```csharp
static bool ValidatePdfA3B(Stream input)
{
    using var document = new Aspose.Pdf.Document(input);
    return document.Validate(Stream.Null, Aspose.Pdf.PdfFormat.PDF_A_3B);
}
```

Configure the vendor licence before use. This optional library is not bundled.
The managed backend follows the project's AGPL-3.0 or commercial terms.
Use only templates, fonts, profiles and rule assets you are authorised to use.

A missing engine or exception returns incomplete PDF/A validation. A negative
verdict returns nonconformance. Both prevent verified output. Never substitute
a successful XML result or an XMP declaration for PDF/A validation.
For verified reading, use `new HybridInvoiceReader(managed, pdfA).Read(pdf)`
and inspect `PdfA.Diagnostics`. The usual `HybridPdfLimits` apply.

CI runs the raw round trip in a networkless .NET runtime with process creation
blocked. Separate qpdf and veraPDF checks inspect the resulting file on the
host. This verifies the fixture independently of any optional vendor engine.
