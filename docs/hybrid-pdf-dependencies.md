# Hybrid PDF dependencies, licenses and deployment

The currently implemented hybrid PDF workflow runs separately installed qpdf and veraPDF executables. Neither is included in the SDK or NuGet package, and the SDK does not download tools, PDF templates or Java. The application supplies absolute executable paths and private work directories. A caller-supplied trusted invoice rule package is also required to validate the embedded XML. The qpdf writer takes a PDF/A-3 candidate with Factur-X XMP extension schema and placeholders. The optional generator described below creates such a candidate with a limited visual summary.

## Components and source licensing

| Component | Role | Upstream license information | Distribution boundary |
| --- | --- | --- | --- |
| SDK hybrid orchestration and adapters | Invoke tools, check supported attachment metadata and pass results to the caller | See this repository's `LICENSE`. | The SDK source does not bundle the executables or their rule/validation resources. |
| qpdf | Read attachment/object structure and apply constrained attachment/XMP changes | [qpdf license](https://qpdf.readthedocs.io/en/stable/license.html): Apache License 2.0. | If distributing qpdf, retain the applicable license and notices for that exact build and its included dependencies. |
| veraPDF CLI and validation model | Independent PDF/A-3 validation | [veraPDF licensing](https://github.com/veraPDF/veraPDF-apps#licensing) describes GPLv3+ and MPLv2+ options for the validation library; verify the terms and notices of the exact CLI distribution and its components. | veraPDF is a separate operator-provided executable. The presence of an adapter does not authorize redistribution of a particular bundle. |
| Java runtime | Runtime required by a typical veraPDF installation | For the optional Temurin candidate, [Adoptium's FAQ](https://adoptium.net/docs/faq/) states GPLv2 with the Classpath Exception; other runtimes have their own terms. | Supply a compatible trusted runtime and preserve all notices applicable to the selected build and its components. |
| PDF template and embedded XML | Human-readable source PDF and invoice data | Rights depend on the exact source. A source must permit the intended use and any redistribution. | The project does not ship a verified generic template. Test fixtures and production invoices require separate provenance and rights decisions. |
| Validation rule packages | XSD/Schematron assets for the requested invoice profile | Package-specific; see their manifests, notices and upstream sources. | External rule files are not relicensed by this project and are separate from PDF/A validation. |

These pointers describe upstream terms and boundaries; they are not a completed license audit of an operator's assembled bundle. Do not copy tools, rule assets or templates into a distributable artifact without identifying the exact component versions, transitive notices and permitted terms. The optional CI bundle described in [hybrid PDF integration](hybrid-pdf-integration.md) has no approved canonical package or template yet.

## Provisioning and runtime

For this repository place pinned, integrity-verified dependencies under `var/dependencies/`; place private transient PDFs and tool output under separate directories in `var/runtime/`. Both are excluded from Git. On Unix the adapters create/check private work directories and create input files with owner-only permissions. They remove their temporary input files on normal completion and handled failures; an operator must manage retention and cleanup after interruption or process failure. The runtime account must have exclusive access to these directories. On Windows, configure equivalent filesystem ACLs explicitly; Unix mode checks do not establish Windows ACL privacy.

Supply `QpdfHybridBackend` and `VeraPdfValidator` to `HybridInvoiceReader`. The backend extracts a recognized CII invoice, checks the catalog-associated file relation and supported Factur-X XMP, and observes SDK input/output/time limits. The veraPDF adapter requests PDF/A-3b by default, or explicitly selected PDF/A-3a/3u, and requires a complete, internally consistent report for that exact level. `HybridInvoiceWriter` additionally requires successful caller-provided invoice validation, embeds with `QpdfHybridWriter`, reads the output back, compares the XML bytes and requested profile, and requires PDF/A validation before returning the PDF. The writer rejects encrypted, signed/certified or already-associated/attached templates and updates existing Factur-X metadata placeholders; it does not create their PDF/A extension schema. Refer to [SDK usage](sdk.md) for assembly and invocation examples.

The caller must select and verify exact qpdf, veraPDF, Java, rule-package and template versions. Hashes or signatures establish integrity only relative to the trusted expected value or key; they do not prove a file's license, safety or conformance. The optional test workflow accepts explicit source URLs, expected hashes and versions and stores files under project `var/`. Candidate upstream locations and the remaining unverified bundle/template prerequisites are listed in [hybrid PDF integration](hybrid-pdf-integration.md).

## Security and conformance boundaries

Use qpdf and veraPDF as trusted executables from trusted local paths, not paths or parameters taken from an invoice. Run them with OS-enforced CPU, memory, process and disk limits for untrusted PDFs; SDK stream and timeout limits are not a process-wide memory or disk guarantee. Do not use shared or world-readable runtime directories, follow invoice-supplied file paths, or accept untrusted validation rules. Limit concurrency separately at the deployment boundary.

A successful `HybridInvoiceReader` result establishes only the implemented extraction, association, XMP and independent PDF/A-3 checks at the configured level. It is not complete Factur-X/ZUGFeRD conformance or invoice-rule validation. Invoice and PDF/A validation are distinct, and the visible PDF must match the XML; the implementation does not compare the visual invoice with XML. Profiles, metadata fields, attachments, PDF/A levels and PDF structures outside the explicitly implemented subset remain open. `HybridInvoiceWriter` returns no PDF if its configured rule check, read-back or PDF/A validation fails; callers should expose the returned diagnostics and preserve the original source/template.

The adapter defaults to PDF/A-3b. To require a different PDF/A-3 level, construct `new VeraPdfValidator(executable, workDirectory, level: PdfA3Level.A)` or select `PdfA3Level.U`. The adapter rejects a report for a different level. The prepared manual integration job currently exercises only 3b; selection of a level is not evidence that the file or a Factur-X profile conforms.

For the implemented profiles, the writer selects `Data` for MINIMUM and BASIC WL and `Alternative` for BASIC, EN 16931 and EXTENDED. The reader rejects non-`Data` relationships for the two reduced profiles, accepts `Data`, `Source` or `Alternative` for the other modeled profiles, and requires the invoice attachment media type `text/xml`. These defaults follow the relationship table and MIME requirements in the published [Factur-X 1.07.2 specification](https://easyfirma.net/wp-content/uploads/2024/12/1.-FACTUR-X-1.07.2-DE.pdf), sections 6.2–6.2.2. Country-specific and newer-version requirements have not been independently inventoried or fully enforced; acceptance by the reader is not a complete hybrid-profile conformance result.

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

The first page begins with a summary, followed by the non-null fields of the parsed model with their model paths. Values are wrapped by font advance width across lines and pages, up to 100 pages. The font must be a standalone TrueType outline font with a Unicode cmap and embeddable outlines; the operator supplies the exact font bytes and must verify the license and provenance. The generator embeds the complete font, maps Unicode characters to glyph IDs and widths, and writes a ToUnicode map so extractors can recover the original characters. It preserves case and uses invariant numeric and date formatting. It checks the source model against a read-back of its XML and rejects modeled changes.

This text renderer handles simple left-to-right characters in Latin, Greek, Cyrillic and selected punctuation and currency ranges. It rejects missing glyphs, combining marks, bidirectional and complex-script text, supplementary-plane characters and unsupported controls with a code-point diagnostic. Newlines split lines. It does not implement shaping, ligatures, accessibility structure or a complete visual design. Unmapped CII data, PDF/A profile coverage and independent PDF/A validation remain separate concerns; a trusted final validation is mandatory. The generator and its Unicode extraction have not been verified in CI. A CI integration can use an operator-licensed font and ICC profile under `var/`, generate a hybrid PDF with the existing validation dependencies, extract text with a trusted PDF text extractor, and compare the Unicode content to the source alongside the existing XML and veraPDF checks.

### Profile selection for generation

Select the invoice rule package and version from trusted application configuration, then bind `validateInvoice` to that exact selection. The CII model must carry the exact guideline identifier for the chosen `conformanceLevel` below. The generator and writer reject a mismatch; neither upgrades a profile nor fills mandatory fields. The registry detects syntax, specification and process from the generated XML and matches them against registered trusted bundles at the explicitly supplied version. It does not infer a safe rule version from the invoice. An `EN 16931` Factur-X packaging level is not by itself proof that an arbitrary EN 16931 bundle covers all hybrid packaging rules.

| `conformanceLevel` | Exact CII guideline identifier |
| --- | --- |
| `MINIMUM` | `urn:factur-x.eu:1p0:minimum` |
| `BASIC WL` | `urn:factur-x.eu:1p0:basicwl` |
| `BASIC` | `urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic` |
| `EN 16931` | `urn:cen.eu:en16931:2017` |
| `EXTENDED` | `urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended` |

## ZUGFeRD 2.5.2 / Factur-X 1.09.2

The PDF adapter checks the catalog association, consistent F/UF filenames, a unique embedded invoice stream, the RDF extension property declarations and the matching CII guideline. It retains unrelated catalog attachments when adding the invoice to an unsigned template. A plain PDF/A template with an RDF graph can acquire the required extension automatically. The name tree is resolved by qpdf, including nested Kids. PDF/A validation runs on the final bytes.

| Profile | Invoice filename | Allowed association |
| --- | --- | --- |
| MINIMUM, BASIC WL | factur-x.xml | Data |
| BASIC, EN 16931, EXTENDED | factur-x.xml | Alternative in Germany. The French profile also permits Source and Data according to the relationship of the visual invoice to the XML. |
| XRECHNUNG, CII 3.0 | xrechnung.xml | Alternative, XMP version 3p0 |

Use the jurisdiction overload of HybridInvoiceReader for German association rules. Legacy ZUGFeRD 2.0 metadata uses the zugferd namespace, version 2p0, and zugferd-invoice.xml. Current output uses the Factur-X namespace. [FeRD German 2.5.2 publication, chapters 6 and 7.7](https://www.ferd-net.de/publikationen-produkte/publikationen/detailseite/zugferd-252-deutsch)

Linux qpdf and veraPDF subprocesses run through util-linux prlimit with hard CPU, virtual-address-space and output-file limits. The SDK also bounds wall time, stdout/stderr, inputs and returned attachment bytes. Windows deployments supply OS job or container resource limits when executing these external tools. PDF/A-3a and 3u use appropriately prepared source documents and their respective veraPDF flavours. The native template generator produces 3b candidates.
