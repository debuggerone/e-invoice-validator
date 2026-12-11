# Reading and printing an invoice

The renderer presents the supported invoice model as self-contained English HTML. It reads UBL Invoice, UBL CreditNote and CII XML, or the CII XML extracted from a supported hybrid PDF. The view contains line items, tax breakdowns, totals, adjustments, references and supporting-document metadata, followed by all other modeled details and an omissions section. Print from a browser using its print command; the page has print styling and repeated table headings. Locale selection changes date and decimal formatting, not the English labels. An omitted culture uses invariant formatting.

SDK callers can use `InvoiceHtmlRenderer.RenderXml(xml, culture)` or `RenderHybrid(pdf, reader, culture)` (also exposed by `EInvoiceSdk`). Check `Succeeded` and `Issues` before using `Html`, and inspect `Omissions`. Configure the hybrid reader with the existing PDF backend and PDF/A validator. The exact extracted XML is rendered; the original PDF page layout is not reproduced.

The supervised CLI accepts:

```text
einvoice render-html xml invoice.xml invoice.html de-DE
einvoice render-html xml - - < invoice.xml > invoice.html
einvoice render-html pdf invoice.pdf invoice.html de-DE 3b factur-x
```

For PDF input set absolute `EINVOICE_QPDF_PATH`, `EINVOICE_VERAPDF_PATH` and `EINVOICE_HYBRID_WORK_PATH` paths to the configured tools and private work directory. PDF/A level defaults to `3b` and jurisdiction to `factur-x`; other selections are `3a` or `3u`, and `germany`. The offline wrapper can supply these paths from a verified runtime profile. The CLI writes diagnostics and omissions as JSON to stderr, uses exit 0 for rendered, 3 for incomplete processing or invalid options, and 64 for invalid argument counts, and writes output files atomically with owner-only permissions on Unix. Standard output and its redirection are controlled by the caller.

The authenticated `POST /v1/invoices/render-html` accepts invoice XML (`application/xml`, `text/xml`, or an `application/*+xml` subtype) or `application/pdf`. Query parameters `culture`, `level`, and `jurisdiction` correspond to the CLI options; `level` and `jurisdiction` apply only to PDF. It returns `text/html` with a restrictive content security policy, `nosniff`, and `no-store`, or structured failure diagnostics. The API needs the same configured PDF tools for hybrid input. See [OpenAPI](openapi-erp-v1.yaml).

Rendering parses data; it does not validate invoice business rules or establish legal compliance. Validate separately with the appropriate trusted rules. Reader-reported unsupported XML paths and preserved extension content are listed as omissions. Embedded binary attachments, original hybrid PDF pages and other PDF attachments are not displayed. Locations are text only: no links or external resources are opened. Control and bidirectional formatting characters are shown as U+ codes. Review omissions and the original invoice before making decisions. Output may contain sensitive invoice and bank details; protect files, browser history, printouts and API access accordingly.

The XML reader limits input to 40 MB and 20 million XML characters, with additional limits for nesting and embedded documents. HTML rendering limits output to 16 million characters, individual fields to 262,144 characters and traversal to 50,000 fields; exceeding a limit produces a failure rather than a partial view. Identical inputs and formatting culture produce identical output within the same runtime and globalization data; locale data and rendering can differ across platforms or updates. The complete modeled-details appendix uses reflection; the supplied managed distribution is untrimmed, and trimmed or NativeAOT SDK applications have not been verified. Printable HTML is not a tagged PDF or PDF/UA conformance claim. Browser printing, assistive technology behavior, and pagination require verification in the target environment.
