# JSON invoice input and issuance

The version 1 input is described by [invoice-input-v1.schema.json](../schemas/invoice-input-v1.schema.json). Its `document` maps directly to the SDK `InvoiceDocument`: property names are camel case, dates use ISO 8601 dates, binary supporting documents are base64, and enum values are strings. The caller explicitly supplies `syntax`, a three-digit `typeCode`, profile identifiers and all required business information. Types `380` and `381` remain supported; additional types are preserved and their validity and relationship to the selected syntax are determined by the chosen rule package. Rule packages are trusted operator configuration and are never selected from a request.

`version` is the string `1`. Unknown properties, duplicate keys, unknown versions, nonrepresentable decimal numbers and malformed document types are rejected. JSON numbers must be exactly representable as .NET decimal values; producers must use decimal arithmetic and must not round through binary floating point. Keep the JSON numeric literal intact when passing it between languages. JSON Schema cannot enforce decimal range, exactness, uniqueness of object names or all cross-field conditions; the parser and invoice validation apply additional checks. Version 1 readers reject unknown fields, so senders must use only fields understood by the receiver. A future incompatible change requires a new contract version.

With `calculate` omitted or `false`, supplied amounts are preserved. With `calculate: true`, calculation is explicit and refuses existing line net amounts, tax amounts, taxable amounts and calculated totals, so it cannot replace booked values. Prepayments and payable rounding may be supplied. Calculation has the SDK calculator's currency and VAT limitations and does not replace rule validation. Preparation serializes to XML, reads it back and refuses unrepresentable or changed modeled fields. Some valid XML constructs are outside the model and cannot be issued through this contract.

`InvoiceJson.Read` and `InvoiceJson.PrepareXml` are SDK entry points; preparation is **not validation**. Validate the returned bytes with the trusted rule version before distributing them. `CreateBatchIssuer` applies the same preparation and existing `InvoiceBatchValidator`: at most 100 inputs, 10 MB JSON per invoice, 40 MB total JSON, 40 MB total prepared XML and 1 MB aggregate serialized validation diagnostics per call by default, with per-document results and configured worker/queue limits. The byte budget covers validation diagnostic arrays; bounded failure messages and result framing are additional. `CreateBatchIssuer` uses the SDK's in-process validator. Its timeout cannot terminate synchronous validation. A cooperative asynchronous validator receives a cancellation token when its document deadline expires; a callback that ignores cancellation retains its slot until it returns. Timeouts greater than 4,294,967,294 milliseconds are checked only after validation returns. Preparation itself is synchronous and is outside this timeout.

`BatchValidationOptions.MaximumJsonDocumentBytes`, `MaximumBatchJsonBytes` and `MaximumBatchXmlBytes` can each be set up to 100 MB. Also set `InvoiceProcessingLimits` to bounded XML and attachment limits, `MaximumDocumentBytes` and `MaximumQueuedBytes` high enough for the intended document, and configure the selected validator with matching limits. `JsonInvoiceBatch.IssueAsync` accepts the same options. `InvoiceJson.Read`, `Write` and `PrepareXml` have corresponding explicit-limit overloads. XML output and its round-trip are checked against the supplied limits; preparation and model construction still require a supervised host with a suitable memory and CPU budget.

For a per-document process boundary, construct `new InvoiceBatchIssuer(isolatedValidator, absolutePackageRoot, ruleVersion, options)`. Each input's `RuleVersion` must equal that host-selected version. Configure `ValidationWorkerOptions` with the trusted worker, rule signature or independently protected unsigned package, timeout and applicable sandbox and OS limits. Set `ExpectedManifestSha256` and `ExpectedEngineIdentity` when the batch must bind to a particular captured rules and engine context. The worker terminates on its own deadline or cancellation; queueing and cleanup add time, and its memory monitoring alone is not a hard process-tree limit. Use a delegated cgroup or Windows Job Object where required. This overload isolates validation, not JSON preparation or the calling SDK process; use a supervised host process with OS limits to bound the entire issuance operation.

## CLI

Provision a separately published validation worker executable and set `EINVOICE_VALIDATION_WORKER` to its absolute path. A portable distribution locates its adjacent worker automatically. For example:

```sh
einvoice issue-xml /trusted/rules 2026-08-31 invoice.json invoice.xml
einvoice issue-xml /trusted/rules 2026-08-31 - - < invoice.json > invoice.xml
einvoice issue-pdf /trusted/rules 2026-08-31 invoice.json invoice.pdf "EN 16931" /trusted/sRGB.icc /trusted/font.ttf /trusted/qpdf /trusted/verapdf /private/hybrid-work
einvoice issue-xml-batch /trusted/rules 2026-08-31 batch.json results.json
einvoice issue-xml-batch /trusted/rules 2026-08-31 batch.json results.json --large-input
einvoice issue-existing-pdf /trusted/rules 2026-08-31 invoice.json source.pdf result.pdf "EN 16931" /trusted/sRGB.icc /trusted/gs /trusted/qpdf /trusted/verapdf /trusted/pdftotext /private/hybrid-work
einvoice embed-pdf /trusted/rules 2026-08-31 invoice.json template.pdf result.pdf "EN 16931" /trusted/qpdf /trusted/verapdf /private/hybrid-work
einvoice compare-pdf result.pdf de-DE /trusted/qpdf /trusted/verapdf /trusted/pdftotext /private/hybrid-work
einvoice extract-pdf result.pdf embedded.xml /trusted/qpdf /trusted/verapdf /private/hybrid-work
einvoice doctor /trusted/rules
```

For batch issuance, `--large-input` opts into 100 MB JSON, prepared XML and worker input limits within the existing supervised CLI process. Standard output is bounded to 150 MB for that option. With an idempotency key, `EINVOICE_MAX_IDEMPOTENCY_CONTENT_BYTES` may explicitly increase the stored-result bound up to 150 MB; otherwise it remains 55 MB. The CLI's `inspect` and `convert` commands also accept `--large-input`; those opt-in operations run under the CLI supervisor. Their default remains 40 MB.

`issue-xml` and `issue-pdf` validate before output. PDF generation uses the existing hybrid generator, embeds the validated CII bytes and checks the resulting PDF/A-3b through veraPDF. Diagnostics are JSON on stderr; stdout is reserved for document bytes when output is `-`. Exit codes are 0 for success, 2 for a rule rejection, 3 for incomplete processing and 64 for usage. File output is staged in the destination directory and atomically renamed only after the supervised child finishes and its bounded streams are collected. Batch results can be published with exit 2 or 3 to preserve individual outcomes. A forced termination can leave temporary files; the operator must protect and clean the destination directory. A failure delivering diagnostics after the final rename can still leave a completed file with an incomplete exit. The validation worker has a 30-second deadline, bounded IPC and memory monitoring; use OS resource limits for hard limits. To authenticate a signed rule package set absolute `EINVOICE_RULE_PUBLIC_KEY_PATH` and `EINVOICE_RULE_SIGNATURE_PATH` to the externally provisioned public key and detached RSA-PSS signature. The key must be outside the package; protect its path and storage independently. With neither setting, the worker accepts a trusted local unsigned package. If activation settings are provided, ordinary and shared-mode CLI issuance restore and enforce only the current already authorized journal entry; the CLI does not activate updates or advance the journal. An idempotency key with activated CLI issuance requires `shared-v1` so a legacy record cannot bypass the active policy. ICC profile, font, tools, work directory and rule assets must be provisioned and licensed by the operator. See [hybrid PDF dependencies](hybrid-pdf-dependencies.md).

ERP CLI commands run in a supervised child with a 300-second whole-command deadline. Set `EINVOICE_CLI_TIMEOUT_SECONDS` (1–900), `EINVOICE_CLI_MEMORY_MIB` (1024–16384) and `EINVOICE_CLI_HEAP_MIB` (128–4096, below the memory limit) to change its limits. On Linux, `setsid` and `prlimit` impose per-process address-space, CPU, file-size, descriptor and process-count limits; the supervisor terminates the process group on timeout. Process-count limits are per user, so other processes under that user can affect admission. For a hard aggregate process-tree memory and process limit set `EINVOICE_CLI_CGROUP_ROOT` to an operator-delegated cgroup v2 root with memory, pids and CPU controllers; running as root requires that setting. On Windows the supplied Job Object limiter bounds the entire child job. Both platforms include parent-death handling. The CLI refuses to silently run an ERP command without its supported limiter; this boundary is not a filesystem/network sandbox. File-system quotas and OS sandboxing remain deployment responsibilities. Internal worker entry points are implementation details and are not a protection boundary against a user who can directly execute arbitrary local commands.

For commands reading `-`, stdin additionally has a 30-second deadline; set `EINVOICE_STDIN_TIMEOUT_SECONDS` to an integer from 1 to 300 to change it. File-input commands leave stdin unread. Single-invoice JSON is limited to 10,000,000 bytes from either source. Issuance argument-count errors produce a JSON `usage` error on stderr with exit 64; `--help` retains the human-readable command list. Invalid options and operational failures produce exit 3. The supervision and timeout behavior requires verification on each target runtime and OS. Existing non-ERP CLI commands retain their previous execution behavior.

`doctor` emits a JSON inventory without paths, credentials or secret values. `profiles` identifies the loaded package registrations, including version and process-independent matching. For activated issuance it instead reports the current exact authorized profile and sequence; the separate `validate` command has its own rule selection. `validationWorkerConfigured` checks that an absolute worker file exists. `pdfTools` checks the existence of absolute paths supplied through `EINVOICE_QPDF_PATH`, `EINVOICE_VERAPDF_PATH`, `EINVOICE_GHOSTSCRIPT_PATH`, `EINVOICE_PDFTOTEXT_PATH`, `EINVOICE_HYBRID_ICC_PATH`, `EINVOICE_HYBRID_FONT_PATH` and `EINVOICE_HYBRID_WORK_PATH`. `hybridHtmlRenderingConfigured` checks only that qpdf, veraPDF and work directory settings are nonempty absolute paths, as required by `render-html pdf`; it does not check existence. PDF issuance, embedding, comparison and extraction take explicit tool arguments, so these environment settings do not configure those commands. The `offline` wrapper can supply them from its runtime profile. An empty `transport` means the CLI has no sending interface. `doctor` does not run the worker or PDF tools or verify their usability, permissions, licenses or network access.

`inputFormats` and `outputFormats` describe formats supported by at least one operation: version-1 invoice JSON, invoice XML and PDF as inputs; JSON, invoice XML, hybrid PDF and HTML as outputs. CLI and REST additionally list EDIFACT, implemented in the separate `EInvoice.Edifact` assembly. JSON output includes operation results and models, not necessarily the version-1 input contract. The lists do not promise every input/output conversion, profile, document field or PDF operation. PDF operations require their documented dependencies; EDIFACT support is a restricted bilateral subset, and directory checking requires independently supplied data. See [EDIFACT](edifact-directories.md) for incomplete validation and mapping limits.

The SDK `GetCapabilities` reports its registry snapshot and adapters that callers can configure, not configured or healthy integrations; `Peppol.Client` is an SDK adapter requiring independent host setup. The authenticated REST capability endpoint reports only profiles matching its configured rule version, or the exact current authorization under live activation. An unregistered configured version produces an empty profile list. It reports loaded EDIFACT directory archives and PDF configuration, while `transport` is empty because REST exposes no sending endpoint. These reports are not health checks. See [API capability discovery](api.md#capability-discovery).

An installed offline asset bundle can also supply those paths through the `offline` CLI wrapper and a versioned runtime profile. See [offline assets](erp-distribution.md#offline-assets); each wrapped command uses the same supervised issuance and validation paths as the explicit commands above.

After integration, `tests/Smoke/erp-cli-profile-matrix.py <cli.dll> <worker> <matrix.json>` can exercise all three profile families with invoices and credit notes. Its JSON array must contain six objects named `xrechnung-380`, `xrechnung-381`, `peppol-380`, `peppol-381`, `zugferd-380` and `zugferd-381`; each object supplies `rulePackage`, `ruleVersion` and `invoice` paths to a trusted package and a known-valid version-1 JSON fixture with a booked payable amount and no calculation request. ZUGFeRD fixtures use CII, and Peppol fixtures use the matching UBL invoice or credit-note syntax. Supply assets and versions with established provenance and redistribution rights. The probe checks that the configured worker accepts each document and that the emitted XML retains its supplied identifier, type, profile identifier, payable amount and booked line amounts; it does not independently establish package provenance or PDF conformance.

## Existing PDFs and batch input

`issue-existing-pdf` converts an unsigned, unencrypted, noninteractive PDF without attachments to PDF/A-3b using separately provisioned Ghostscript, qpdf, pdftotext, an RGB ICC profile and veraPDF. It compares page count and extracted text layout before and after conversion, then embeds the exact validated XML and independently validates the final PDF. This preserves the converted PDF pages rather than replacing the ERP layout, but text and page-count comparisons cannot prove visual equivalence: review layout and business fields. The separate `compare-pdf` command reports selected PDF/XML field comparisons and exits 2 for mismatches and 3 for inconclusive results. It cannot prove that extracted text is visible or that every field matches. Apply the process, disk, filesystem and network isolation described in [hybrid PDF dependencies](hybrid-pdf-dependencies.md) to all PDF tools, including Ghostscript and pdftotext.

`embed-pdf` accepts a suitable unsigned PDF/A-3 template with a metadata graph and uses the existing writer without conversion. It still validates invoice rules, checks the embedded bytes and requires independent validation of the finished PDF. It does not compare the template's visual fields with the invoice.

Both `compare-pdf` and `extract-pdf` accept optional PDF/A level and jurisdiction arguments, defaulting to `3b` and `factur-x`; `compare-pdf` can also read a PDF from stdin using `-`. The SDK exposes the same selections through `HybridInvoiceReadOptions.Resolve`, and the HTTP comparison and extraction routes accept corresponding `level` and `jurisdiction` parameters. These selections affect independent PDF validation and associated-file policy, not the invoice rules.

`issue-xml-batch` uses [the batch schema](../schemas/invoice-batch-v1.schema.json), validates up to two documents concurrently in bounded workers and emits JSON results with base64 XML only for valid documents. A malformed invoice does not stop its neighbors. Exit codes indicate whether any document was rejected or incomplete. The API provides the same batch input with its own configured security boundary.

For durable CLI retries, provision a private existing directory and set `EINVOICE_IDEMPOTENCY_PATH` and `EINVOICE_IDEMPOTENCY_KEY` before a single or batch issuance command. The SDK store preserves the exact artifact, diagnostic JSON and exit code. Reusing the key for different request bytes, rule selection, presentation options or source PDF/font/ICC bytes returns exit 2 with an `idempotency-conflict` diagnostic. Changing only the output path is allowed. Failed single-document operations are not stored; a completed batch result, including per-document failures, is stored. Existing requests use the original interface-specific formats. These records contain invoice data and require the same protected storage, retention and filesystem guarantees as the API idempotency store.

To share a key between the CLI and HTTP API, explicitly set `EINVOICE_IDEMPOTENCY_MODE=shared-v1` for the CLI and send `Idempotency-Mode: shared-v1` alongside `Idempotency-Key` in the API request. Both must use the same protected store. The versioned record contains output bytes, CLI diagnostics and exit code. Its length-delimited fingerprint binds the operation, exact JSON bytes, profile and presentation selections, applicable source PDF, ICC and font bytes, verified rule manifest and version, rule trust public key, validator and SDK assembly identities, runtime version, operating-system family and process architecture, and any active authorization and authority identities. Existing-PDF HTTP input uses the exact UTF-8 bytes of the nested `invoice` JSON value; use those same bytes in the CLI file without surrounding whitespace. Identical semantic JSON with different bytes conflicts. Inputs and configuration outside the fingerprint, such as PDF tool versions, do not cause regeneration on replay.

The verified package and any active authorization are rechecked under the store lock before replay and before committing a newly issued output. Validation workers must confirm the expected manifest and engine identities; an older worker that cannot confirm them fails closed. Activated deployments must provide the CLI with the current `EINVOICE_ACTIVATION_SCOPE`, `EINVOICE_ACTIVATION_METADATA_PATH`, `EINVOICE_ACTIVATION_SIGNATURE_PATH`, `EINVOICE_ACTIVATION_KEY_PATH` and `EINVOICE_ACTIVATION_STATE_PATH`, as well as the signed rule trust settings. The CLI restores only the already authorized journal entry and does not advance the activation state. CLI and API must use the same valid authorization, package and authority; expired, superseded or mismatched contexts cannot replay. Protect the activation journal and trust files as described in [api.md](api.md). Shared mode does not authenticate unsigned rule packages and does not turn local process isolation into a filesystem or network sandbox.

## Distribution and 32-bit integration

The [distribution instructions](erp-distribution.md) describe self-contained portable staging, checksum and SBOM requirements, the Windows installer and silent installation. Rule packages and PDF tools remain independently provisioned where their redistribution terms are not established. The packaging and installer inputs have not yet undergone the shared post-integration verification or release signing.

On 64-bit Windows, a 32-bit legacy application can start the 64-bit CLI as a separate process and exchange UTF-8 files or standard streams. This does not require loading a 64-bit library in the 32-bit process. The packaging script can attempt a `win-x86` build for investigation, but that combination and SaxonCS support must be verified on an actual 32-bit Windows system before it is offered. No 32-bit interoperability result is claimed.

## Syntax-independent input (v2 foundation)

`InvoiceJsonV2.Read` accepts the version 2 business-data envelope described by
`schemas/invoice-input-v2.schema.json`. `InvoiceJsonV2.SelectTarget` maps the
supplied fields to the existing model; the caller explicitly supplies the output
syntax and any profile identifiers. Calculation remains opt-in and the existing
preparation and profile validation steps still apply. The schema's
`x-en16931` object records a business-term identifier and its core cardinality;
these annotations are metadata, not an assertion that the input satisfies a
profile. Version 1 remains unchanged. This first set of fields is not a complete
EN 16931 model; unknown input fields are rejected rather than discarded.

The API accepts the same envelope at `POST /v2/invoices?format=xrechnung-ubl&calculate=true`.
Currently supported format names are `xrechnung-ubl`, `xrechnung-ubl-creditnote`,
`xrechnung-cii` and `zugferd-en16931`. The bearer token, request bounds, trusted
validation and idempotency settings are shared with the v1 issuance endpoint.
The format and calculation choice are included in the idempotency identity.

For the CLI, `einvoice issue-xml-v2 <rule-package-root> <rule-version> <invoice.json> <output.xml> <format> [--calculate]` uses the same named formats and isolated validation. The corresponding `offline` command accepts the input, output, format and optional calculation flag after `issue-xml-v2`.

`InvoiceJsonV2.MigrateFromV1` returns the v2 business document, the original
syntax and profile identifiers separately, and model paths for fields that v2
cannot yet represent. A v1 calculation request is also reported because v2
selects calculation outside the business document. Callers must inspect the loss
list before discarding the original. `InvoiceJsonV2.Write` serializes the
resulting envelope with the same size, precision and duplicate-key protections
as the reader.

The generated [semantic field inventory](validation/en16931-json-v2-coverage.json)
records the currently annotated v2 properties and their SDK mappings. Regenerate
it with `python3 tools/semantic-coverage/generate.py`. Its scope is the fields
present in the schema; missing terms, normative wording, rule associations,
profile-specific mappings and per-field test evidence still require independent
source-backed work. It is not a completeness or conformance claim.

## Integrating an existing ERP system

1. Configure the API, bearer key and trusted validation rules as described in
   [API deployment](api.md). The API chooses validation rules from its own
   configuration, not from arbitrary files supplied in a request.
2. Have the ERP produce the business-data envelope illustrated in
   [`examples/erp/invoice-v2.json`](../examples/erp/invoice-v2.json). Supply
   the actual seller, buyer, payment and line data from the originating system.
3. Send it as `application/json` with a bearer key to
   `/v2/invoices?format=xrechnung-ubl&calculate=true`. Set `calculate=false`
   when supplying booked amounts; the API will not replace them.
4. On HTTP 200, consume the returned `application/xml` bytes in the ERP. On
   HTTP 422, inspect the rule findings; on HTTP 503, handle an incomplete
   validation as a technical failure. Other errors describe the request or
   configuration problem.

The caller owns the returned document and its subsequent processing. The
[Python example](../examples/erp/create_invoice.py) demonstrates this exchange
against a local API; it writes the result only after a successful XML response.

## Reading invoice XML in an existing system

Send the original XML to `POST /v1/invoices/inspect` with an XML content type
and the configured bearer token. A successful response contains the parsed
`document`, `unsupportedPaths`, and `issues`. Preserve the original XML and
check unsupported paths before relying on a complete extraction. Inspection
does not validate the document against a rule package; use the existing
`/v1/invoices/validate` endpoint when validation is also required. For a hybrid
PDF, extract the embedded XML using `/v1/invoices/hybrid/extract` first, then
inspect the resulting XML. These endpoints use the existing model response;
no new invoicing standard is required.
