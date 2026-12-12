# Hybrid PDF dependencies, licenses and deployment

The hybrid PDF workflow runs separately installed qpdf and veraPDF executables. Neither is included in the SDK or NuGet package, and the SDK does not download tools, PDF templates or Java. The application supplies absolute executable paths and private work directories. A caller-supplied trusted invoice rule package is also required to validate the embedded XML. The writer accepts an unsigned PDF/A-3 candidate with an RDF metadata graph and adds or updates the required Factur-X extension; the optional generator creates a candidate with a limited visual summary.

## Components and source licensing

| Component | Role | Upstream license information | Distribution boundary |
| --- | --- | --- | --- |
| SDK hybrid orchestration and adapters | Invoke tools, check supported attachment metadata and pass results to the caller | See this repository's `LICENSE`. | The SDK source does not bundle the executables or their rule/validation resources. |
| qpdf | Read attachment/object structure and apply constrained attachment/XMP changes | [qpdf license](https://qpdf.readthedocs.io/en/stable/license.html): Apache License 2.0. | If distributing qpdf, retain the applicable license and notices for that exact build and its included dependencies. |
| veraPDF CLI and validation model | Independent PDF/A-3 validation | [veraPDF licensing](https://github.com/veraPDF/veraPDF-apps#licensing) describes GPLv3+ and MPLv2+ options for the validation library; verify the terms and notices of the exact CLI distribution and its components. | veraPDF is a separate operator-provided executable. The presence of an adapter does not authorize redistribution of a particular bundle. |
| Java runtime | Runtime required by a typical veraPDF installation | For the optional Temurin candidate, [Adoptium's FAQ](https://adoptium.net/docs/faq/) states GPLv2 with the Classpath Exception; other runtimes have their own terms. | Supply a compatible trusted runtime and preserve all notices applicable to the selected build and its components. |
| Ghostscript and Poppler `pdftotext` | Existing PDF conversion and independent text extraction | Ghostscript and Poppler have separate upstream licenses and may have commercial licensing options; inspect the exact versions and their dependencies. | Operator-provided tools, not included in the portable package. Determine the applicable terms and notices before redistributing them. |
| PDF template and embedded XML | Human-readable source PDF and invoice data | Rights depend on the exact source. A source must permit the intended use and any redistribution. | The project does not ship a verified generic template. Test fixtures and production invoices require separate provenance and rights decisions. |
| Validation rule packages | XSD/Schematron assets for the requested invoice profile | Package-specific; see their manifests, notices and upstream sources. | External rule files are not relicensed by this project and are separate from PDF/A validation. |

These pointers describe upstream terms and boundaries; they are not a completed license audit of an operator's assembled bundle. Do not copy tools, rule assets or templates into a distributable artifact without identifying the exact component versions, transitive notices and permitted terms. The CI dependency inputs are described in [hybrid PDF integration](hybrid-pdf-integration.md).

## Provisioning and runtime

For this repository place pinned, integrity-verified dependencies under `var/dependencies/`; place private transient PDFs and tool output under separate directories in `var/runtime/`. Both are excluded from Git. On Unix the adapters create/check private work directories and create input files with owner-only permissions. They remove their temporary input files on normal completion and handled failures; an operator must manage retention and cleanup after interruption or process failure. The runtime account must have exclusive access to these directories. On Windows, configure equivalent filesystem ACLs explicitly; Unix mode checks do not establish Windows ACL privacy.

On hosts with a Ghostscript AppArmor profile, the operator must permit the Ghostscript process to read and write its configured private working directory. Scope the rule to that directory and the service account; keep the rest of the profile and Ghostscript SAFER mode enabled. A denied temporary-file operation causes conversion to fail closed.

Supply `QpdfHybridBackend` and `VeraPdfValidator` to `HybridInvoiceReader`. The backend extracts a recognized CII invoice, checks the catalog-associated file relation and supported Factur-X XMP, and applies attachment count, individual size and total decompressed size limits. The veraPDF adapter requests PDF/A-3b by default, or explicitly selected PDF/A-3a/3u, and requires a complete, internally consistent report for that exact level. `HybridInvoiceWriter` additionally requires successful caller-provided invoice validation, embeds with `QpdfHybridWriter`, reads the output back, compares the XML bytes and requested profile, and requires PDF/A validation before returning the PDF. The writer rejects encrypted, signed/certified or already-invoice-bearing templates and preserves unrelated attachments. Refer to [SDK usage](sdk.md) for assembly and invocation examples.

The caller must select and verify exact qpdf, veraPDF, Java, rule-package and template versions. Hashes or signatures establish integrity only relative to the trusted expected value or key; they do not prove a file's license, safety or conformance. The integration workflow supports pinned defaults or explicit source URLs and expected hashes and stores files under project `var/`.

## Security and conformance boundaries

Use qpdf and veraPDF as trusted executables from trusted local paths, not paths or parameters taken from an invoice. Run them with OS-enforced CPU, memory, process and disk limits for untrusted PDFs; SDK stream and timeout limits are not a process-wide memory or disk guarantee. Do not use shared or world-readable runtime directories, follow invoice-supplied file paths, or accept untrusted validation rules. Limit concurrency separately at the deployment boundary.

A successful `HybridInvoiceReader` result establishes only the implemented extraction, association, XMP and independent PDF/A-3 checks at the configured level. It is not complete Factur-X/ZUGFeRD conformance or invoice-rule validation. Invoice and PDF/A validation are distinct, and the visible PDF must match the XML; `HybridInvoiceReader` itself does not compare the visual invoice with XML. The optional `HybridInvoiceComparer` reports selected field comparisons using an independent extractor, without proving visual equivalence. Profiles, metadata fields, attachments, PDF/A levels and PDF structures outside the explicitly implemented subset remain open. `HybridInvoiceWriter` returns no PDF if its configured rule check, read-back or PDF/A validation fails; callers should expose the returned diagnostics and preserve the original source/template.

`GhostscriptPdfA3Converter` accepts unsigned, unencrypted PDFs without attachments, associated files or interactive forms. It requires unchanged page count and byte-identical `pdftotext -layout` output after conversion and a complete conforming veraPDF result. `ExistingPdfHybridIssuer` also invokes its layout verifier against the final embedded PDF and withholds output on failure; custom converters can implement `IPdfLayoutVerifier` to provide their own check. Image-only documents cannot pass its text check. Text extraction does not detect all changes to images, fonts, color, positioning, hidden text or annotations. Preserve the source and independently review the visual result and business data. Ghostscript, qpdf and pdftotext run under the same process resource-limiting mechanism as the existing PDF tools; this does not sandbox filesystem or network access. Use a separately enforced sandbox for untrusted PDFs and apply filesystem quotas. The conversion and layout checks require post-integration testing with the exact deployed tool versions.

The adapter defaults to PDF/A-3b. To require a different PDF/A-3 level, construct `new VeraPdfValidator(executable, workDirectory, level: PdfA3Level.A)` or select `PdfA3Level.U`. The adapter rejects a report for a different level. The prepared manual integration job currently exercises only 3b; selection of a level is not evidence that the file or a Factur-X profile conforms.

For supported profiles and the selected German or French jurisdiction, the reader and writer apply the relationship and metadata rules listed below. The invoice attachment media type must be `text/xml`. Invoice business-rule validation and comparison of the visual representation with XML remain separate.

`PdfA3TemplateGenerator.Create` can construct a deterministic, blank PDF/A-3b **candidate** with a caller-provided RGB ICC profile and Factur-X XMP placeholders, without an existing PDF template. Its input requires a correctly sized RGB ICC header; this is not an ICC conformance check. The result has no visible invoice and must be independently validated with veraPDF. It must not be used as an invoice until the visible content has been rendered and checked against the XML. The separate `HybridInvoiceGenerator` below provides a limited summary; no independently validated generated template is provided yet.


```csharp
// rgbIccBytes must be an operator-supplied, integrity-verified RGB output profile.
var template = PdfA3TemplateGenerator.CreateValidated(rgbIccBytes, "MINIMUM", pdfAValidator);
// template has an empty page: render the real invoice before treating it as an invoice.
```

`CreateValidated` fails closed when the caller-supplied independent validator fails or returns an incomplete result. A successful PDF/A result does not establish that the empty page is an invoice or that a later modified PDF still conforms; validate the final hybrid output separately. The candidate generator and its ICC/profile edge cases have not yet been executed in CI.

## Generating a visible hybrid invoice from a model

`HybridInvoiceGenerator` builds a bounded multipage visual representation from the CII XML serialized from the supplied model, constructs a PDF/A-3b candidate with the supplied RGB ICC profile, and passes both to an existing `HybridInvoiceWriter`. The writer requires the caller's trusted invoice-rule validation, embeds the same XML, extracts it again and requires independent PDF/A validation of the finished PDF. Supply a trusted `QpdfHybridWriter`, `QpdfHybridBackend`, `VeraPdfValidator` and invoice validation delegate as described above; the ICC bytes are operator-supplied and their integrity and suitability must be checked separately.

```csharp
var hybridWriter = new HybridInvoiceWriter(qpdfWriter, qpdfBackend, pdfAValidator, validateInvoice);
var generator = new HybridInvoiceGenerator(hybridWriter);
HybridInvoiceWriteResult result = generator.Create(ciiInvoice, rgbIccBytes, trueTypeFontBytes, "EN 16931");
```

The generated document includes invoice and credit-note details, a line-item table, tax breakdown and payment information, followed by additional modeled fields. `Classic`, `Modern` and `Compact` designs are available. Values are wrapped by font advance width across lines and pages, up to 100 pages. The font must be a standalone TrueType outline font with a Unicode cmap and embeddable outlines; the operator supplies the exact font bytes and must verify the license and provenance. The generator embeds the complete font, maps Unicode characters to glyph IDs and widths, and writes a ToUnicode map so extractors can recover the original characters. It preserves case; an overload accepts a culture for numeric and date formatting, while the default uses invariant formatting. It checks the source model against a read-back of its XML and rejects modeled changes.

This text renderer handles simple left-to-right characters in Latin, Greek, Cyrillic and selected punctuation and currency ranges. It rejects missing glyphs, combining marks, bidirectional and complex-script text, supplementary-plane characters and unsupported controls with a code-point diagnostic. Newlines split lines. It does not implement shaping, ligatures or accessibility structure. Unmapped CII data, PDF/A profile coverage and independent PDF/A validation remain separate concerns; a trusted final validation is mandatory. CI exercises invoice and credit-note generation with each design, XML read-back and independent veraPDF validation. Comprehensive Unicode text-extraction parity across fonts and scripts has not been established.

### Profile selection for generation

Select the invoice rule package and version from trusted application configuration, then bind `validateInvoice` to that exact selection. The CII model must carry the exact guideline identifier for the chosen `conformanceLevel` below. The generator and writer reject a mismatch; neither upgrades a profile nor fills mandatory fields. The registry detects syntax, specification and process from the generated XML and matches them against registered trusted bundles at the explicitly supplied version. It does not infer a safe rule version from the invoice. An `EN 16931` Factur-X packaging level is not by itself proof that an arbitrary EN 16931 bundle covers all hybrid packaging rules.

| `conformanceLevel` | Exact CII guideline identifier |
| --- | --- |
| `MINIMUM` | `urn:factur-x.eu:1p0:minimum` |
| `BASIC WL` | `urn:factur-x.eu:1p0:basicwl` |
| `BASIC` | `urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic` |
| `EN 16931` | `urn:cen.eu:en16931:2017` |
| `XRECHNUNG` | `urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0` |
| `EXTENDED` | `urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended` |

## ZUGFeRD 2.5.2 / Factur-X 1.09.2

The PDF adapter checks the catalog association, consistent F/UF filenames, a unique embedded invoice stream, the RDF extension property declarations and the matching CII guideline. It retains unrelated catalog attachments when adding the invoice to an unsigned template. A plain PDF/A template with an RDF graph can acquire the required extension automatically. The name tree is resolved by qpdf, including nested Kids. PDF/A validation runs on the final bytes.

| Profile | Invoice filename | Allowed association |
| --- | --- | --- |
| MINIMUM, BASIC WL | factur-x.xml | Data |
| BASIC, EN 16931, EXTENDED | factur-x.xml | Alternative in Germany. The French profile also permits Source and Data according to the relationship of the visual invoice to the XML. |
| XRECHNUNG, CII 3.0 | xrechnung.xml | Alternative, XMP version 3p0 |

Use the jurisdiction overload of HybridInvoiceReader for German association rules. Legacy ZUGFeRD 2.0 metadata uses the zugferd namespace, version 2p0, and zugferd-invoice.xml. Current output uses the Factur-X namespace. [FeRD German 2.5.2 publication, chapters 6 and 7.7](https://www.ferd-net.de/publikationen-produkte/publikationen/detailseite/zugferd-252-deutsch)

Linux qpdf and veraPDF subprocesses run through util-linux `prlimit` with CPU, virtual-address-space and per-file size limits. On macOS a fixed shell wrapper sets CPU, address-space, file-size and core limits before starting the trusted executable; failure to set a limit fails the operation. CPU limits on Unix are per process. On Windows build or publish the project-owned `EInvoice.Hybrid.Limiter` executable and set `EINVOICE_HYBRID_LIMITER` to its absolute trusted path. The launcher assigns itself to a Job Object before starting the PDF tool, restricting aggregate job memory, CPU time and process count and killing remaining children when the job closes. Windows Job Objects do not enforce disk quota; place the private working directory on a volume with an appropriate quota. Supply trusted executable wrappers for tools distributed only as batch scripts. The SDK also bounds wall time, stdout/stderr, inputs and returned attachment bytes. PDF/A-3a and 3u require appropriately prepared source documents and their respective veraPDF flavours; the native template generator produces 3b candidates.

### Field-level comparison with an independent extractor

`HybridInvoiceComparer` validates and reads the hybrid document using the configured `HybridInvoiceReader`, then asks the separately supplied `IHybridInvoiceVisualExtractor` for independently extracted field candidates. The extractor must not derive its output from the embedded XML. One candidate produces a match or mismatch; missing, multiple, malformed or overly precise candidates are inconclusive. An empty comparison is inconclusive. The result includes lowercase SHA-256 digests of the exact input PDF and, after successful hybrid and PDF/A checks, extracted XML. These allow evidence to be associated with retained bytes but do not authenticate origin; record the extractor, rules and tool versions separately. `CompareFields`, which receives a model rather than a PDF, does not populate digests. The result is field-level evidence, not proof that arbitrary PDF content is visible or semantically equivalent. Text extraction, OCR, document layout interpretation and the choice of trusted extraction service remain the caller's responsibility. The comparer does not bundle an OCR engine.

Keys are `invoice.id`, `invoice.issueDate`, `invoice.dueDate`, `invoice.currency`, `seller.name`, `buyer.name`, `payment.account`, `totals.net`, `totals.tax`, `totals.gross`, `totals.payable`, zero-based `lines[N].id`, `.description`, `.quantity`, `.net` and `tax[N].category`, `.rate`, `.basis`, `.amount`. Provide dates as `yyyy-MM-dd` and decimal values in invariant notation without grouping. CII IBANs are compared without case or whitespace; proprietary and UBL account identifiers are compared as text. Line and tax indices must be mapped independently by the extractor; do not guess an association. Results may contain invoice data and must be handled accordingly.

`HybridInvoiceTextExtractor` is a conservative adapter for an independently supplied, resource-limited PDF-to-text function. It recognizes a small set of explicit German or English labels, takes a caller-selected culture for numeric and date normalization, and reports repeated labels as ambiguous. It can also parse explicitly labeled line fields such as `Position L1 Nettobetrag: 99,00` and uniquely keyed tax fields such as `Steuer S 19% Betrag: 19,00`. It does not infer arbitrary tabular layouts, run PDF extraction itself, perform OCR, or determine whether extracted text was visible; unrecognized or ambiguous fields remain inconclusive. Use a trustworthy extractor and sandbox appropriate for untrusted PDFs.

For labeled text PDFs, `PdftotextInvoiceExtractor` invokes a separately installed trusted Poppler `pdftotext` executable. Supply its absolute path, an access-restricted project-local working directory and the document locale. The subprocess has time, output and platform resource limits; provision OS-level isolation separately. No PDF text extractor can establish that text is visually present, and scanned/image-only invoices require another independent extractor.

The hybrid integration job also checks that a trusted `pdftotext` installation can recover the invoice number from each generated design; other extracted fields and layouts retain their own coverage limits.

### Docker Compose

The base Compose configuration provides XML validation and issuance. To enable
hybrid PDF issuance, provision the pinned qpdf, veraPDF, Java runtime and ICC
profile using the documented upstream sources and hashes. Place a legally
usable TrueType font at `font.ttf` in the same provisioned tools directory.
The expected paths under that directory are `qpdf/bin/qpdf`, `qpdf/lib/`,
`verapdf/verapdf`, `jre/bin/java`, `downloads/srgb.icc` and `font.ttf`.
The directory is mounted read-only and must be readable and executable by the
container user. The container also needs `/usr/bin/prlimit` for the Linux
subprocess limits. Configure the rule package and key as for the base service,
then set `EINVOICE_HYBRID_TOOLS_PATH` to the absolute tools directory and run:

```sh
docker compose -f compose.yaml -f compose.hybrid.yaml up --build
```

Send a CII JSON-v1 invoice to `/v1/invoices/issue-pdf?profile=EN%2016931`.
The API validates the invoice and then checks the generated hybrid PDF using
veraPDF. PDF tools and rule assets are provisioned by the operator under their
own license terms; they are not included in the container image.
