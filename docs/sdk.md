# SDK usage and current boundaries

`EInvoiceSdk` is the public .NET entry point. It provides typed invoice read/write operations, profile-package validation, arithmetic diagnostics, and guarded conversion between the supported UBL Invoice, UBL CreditNote and CII model shapes.

The v0.6.0 source places the shared invoice model in `EInvoice.Core`, the XML reader and writer in `EInvoice.Formats.Xml`, and `InvoiceJson` in `EInvoice.Erp`. The umbrella continues to provide the SDK entry point and existing API namespaces. Applications can register `IInvoiceFormatAdapter` implementations in an `InvoiceFormatRegistry`; `XmlInvoiceFormatAdapter` binds the existing XML reader and writer to an explicitly selected UBL invoice, UBL credit note or CII syntax. Registration does not validate business rules. Use `ProfileCatalog` or `ProfileRuleRegistry` with a trusted, separately provisioned rule package and an explicit rule version for that. See [package ownership and migration limits](architecture.md#v060-package-boundaries). The new packages and compatibility forwards still require release verification.

## Bounded batch validation

`EInvoiceSdk.CreateBatchValidator(options)` creates an optional streaming batch validator; the existing `Validate` method remains available. Supply an `IAsyncEnumerable<BatchValidationDocument>` with a caller-provided correlation ID, tenant ID, XML bytes and explicit rule version. Each emitted `BatchValidationResult` carries the input index, IDs, a status and, only for completed validation, the ordinary `Result`. Results can arrive out of input order; use the index or correlation ID to associate them with requests. A completed result is valid only when its `Validation.IsValid` is true; rejected, failed, timed-out, incomplete and cancelled work must not be treated as valid.

```csharp
using EInvoice.SDK.Batch;

var batch = sdk.CreateBatchValidator(new BatchValidationOptions
{
    MaximumWorkers = 4,
    MaximumCpuWorkers = 4,
    QueueCapacity = 32,
    MaximumQueuedBytes = 64 * 1024 * 1024,
    MaximumQueuedPerTenant = 8,
    MaximumWorkersPerTenant = 2,
    ResultCapacity = 8
});

await foreach (var item in batch.ValidateAsync(documents, cancellationToken))
{
    // Match item.Index or item.CorrelationId to the submitted document.
    // Check item.Status and item.Validation before using the result.
}
```

One validator instance permits one active batch enumeration; concurrent enumerations are explicitly rejected so its tenant limits cannot be bypassed through that instance. Create and manage additional instances only when their combined resource budgets are controlled externally. Each instance limits input count and bytes, result buffering, tenant count, queued work per tenant and active workers per tenant. A single pending source read and the caller's source storage are outside the queue byte count. Accepted XML is copied; active documents and validation-engine allocations are additional to the queue budget. Oversized input, a full tenant queue, the tenant limit or a full byte budget produces an individual `Rejected` result. A full input or result queue applies backpressure. Worker admission rotates among tenants with queued documents; it does not guarantee a service-wide tenant quota across independent instances.

For SDK and isolated-worker batches, the default document byte limit follows the selected validator. An explicit batch limit may lower it; values above the validator limit do not increase admission. Queue and memory budgets remain independent. Configure matching limits on the validation engine itself, including the Schematron engine when used.

The worker target grows or shrinks with backlog within configured minimum and maximum values. The maximum is additionally capped by `MaximumCpuWorkers` and the configured worker-memory budget divided by `EstimatedBytesPerWorker`; these are operator-supplied admission estimates, not live CPU or memory measurements. The underlying synchronous validator cannot interrupt an in-flight XML or Saxon operation. Cancellation stops further admission and waits for running calls before cleanup; source iterators must also honor cancellation. `DocumentTimeout` measures execution and marks a late result `TimedOut` after the underlying call returns, with no validation result exposed; it is not a hard execution deadline. Disposing an enumeration cancels its batch. An input-enumerator failure ends the stream with an exception after any results already delivered; individual validation exceptions instead produce `Failed` results without exposing exception contents.

The caller supplies trusted, stable registry configuration. Do not mutate registered schema sets while batches or single validations use them. Benchmarking, cancellation latency and conformance parity remain subject to the central verification work.

## Trusted rule packages

Invoice XML never selects its own schema or Schematron. Load a package from a trusted local directory with `PortableRulePackage.Load`; the loader verifies declared asset hashes before registering the explicit profile and version. Do not load schemas, stylesheets or manifests supplied by an invoice sender.

```csharp
var sdk = EInvoiceSdk.FromRulePackage("/opt/einvoice/rules/peppol");
var result = sdk.Validate(File.ReadAllBytes("invoice.xml"), "2026-Q4");
if (!result.Complete || !result.IsValid)
{
    foreach (var issue in result.Issues) Console.WriteLine($"{issue.Severity}: {issue.Rule}: {issue.Message}");
}
```

The caller supplies the rule version explicitly. Missing, incomplete or unverified bundles fail closed. Arithmetic checks are cross-profile diagnostics only; they do not replace the exact official rule bundle.

## Typed invoice model

`InvoiceXml.Read` rejects DTDs and external entities, applies byte, character and nesting limits, and parses the mapped fields. `InvoiceReadResult.UnsupportedPaths` lists source fields that the model does not preserve. `InvoiceConverter.Convert` refuses conversion when that list is nonempty unless the caller passes `allowLossy: true`; losses remain in the returned result.

Numeric values use .NET `decimal`. When a parsed XML number must be rounded to fit its precision, `UnsupportedPaths` includes the affected element path. Cross-syntax conversion refuses this loss by default; `allowLossy: true` permits conversion and returns the loss in `InvoiceConversionResult.Losses`. Extra trailing zeroes that do not change the numeric value do not count as a loss. If parsing succeeds and the requested target is the source syntax, conversion returns a copy of the original bytes with no conversion losses, preserving the original numeric text.

The implementation keeps the public model in `InvoiceDocument.cs` and conversion checks in `InvoiceConverter.cs`. `InvoiceXml` is a partial class: shared entry points and helpers sit alongside syntax-specific UBL and CII reader, writer and loss-checking files under `src/EInvoice.SDK/Invoices/`.

The model currently covers core header identifiers, dates, currency, delivery dates, parties and postal addresses, payment means and account identifiers, document-level allowances and charges, invoice lines, tax subtotals and monetary totals. It is not a full UBL/CII object model. A successful parse is not a conformance result. Conversion also compares the modeled data against a read-back of its output and reports changes. This guard does not validate the target schema, profile or business rules; callers must run the official target rule package.

For the separately scoped UN/EDIFACT D96A/D22A INVOIC and ORDERS readers and writers and the invoice XML bridge, see [EDIFACT INVOIC](edifact-invoic.md).

## Peppol identifiers

Participant, document-type and process identifiers are represented as separate scheme/value pairs. `SmpPath` builds SMP resource paths and the SML DNS query name for a caller-supplied SML zone. The discovery components provide bounded DNS-over-HTTPS NAPTR lookup and signed SMP retrieval with explicitly supplied trust and identity policies. Supported DNS and SMP forms are limited; configure the resolver and trust anchors for the intended environment and consult the Peppol operational documentation before use.

The current OpenPeppol lookup zones are exposed as `SmpPath.ProductionSmlDomain` and `SmpPath.TestSmlDomain`. Use the production zone only for production participants and the test zone only for test participants.

## Hybrid invoice extraction boundary

`HybridInvoiceReader` orchestrates extraction through caller-supplied `IHybridPdfBackend` and `IPdfAValidator` implementations. It rejects ambiguous attachment names, unsafe names, size-limit violations, unrecognized invoice attachments, inconsistent filename metadata, and failed or incomplete PDF/A validation. The PDF backend must enforce the supplied limits during decompression and must not interpret attachment names as filesystem paths. The returned CII model is a partial parse, not a validation of its invoice rules or the Factur-X profile.

No qpdf or PDF/A validator executable is bundled. `VeraPdfValidator` can invoke a separately installed trusted veraPDF CLI with PDF/A-3b by default or explicitly selected PDF/A-3a/3u; callers must supply an absolute executable path and a private project-local working directory. The CI batch includes independent veraPDF integration; complete hybrid metadata/profile coverage remains open. A caller must supply trusted implementations; the interface itself does not make an untrusted backend safe.

For generated invoices, `ValidatedInvoiceWriter` serializes the model and calls the SDK's explicitly versioned rule-package validation. It returns XML only when validation completes successfully; a partially populated model can still fail schema or business rules. It does not fill missing required fields or infer a profile.

A complete command-line C# integration example is in `examples/ValidateInvoice`. It uses an explicitly configured trusted package, prints diagnostics, and distinguishes invalid invoices from incomplete validation.

UBL account IDs are general identifiers, whereas the CII field mapped by this model is an IBAN. UBL-to-CII conversion reports this interpretation and refuses it unless the caller explicitly permits lossy or ambiguous conversion. The model does not validate account identifiers.

`HybridInvoiceWriter` orchestrates embedding through a caller-supplied trusted writer. It first requires successful invoice-rule validation, then re-extracts the output, checks byte identity and the requested profile metadata, and requires independent PDF/A validation. `QpdfHybridWriter` supplies a constrained writer for a PDF/A-3 template that already contains Factur-X XMP placeholders and its PDF/A extension schema. It adds the invoice as a catalog-associated file; the orchestrator then re-extracts it and requires PDF/A-3b validation. The template must have no existing attachment, associated-file array or signature. Independent PDF/A integration is exercised in CI; complete hybrid-profile metadata coverage remains a separate concern.

For this repository, install the separately downloaded and verified veraPDF CLI under `var/dependencies/verapdf/` and use `var/runtime/verapdf/` for private temporary PDFs. Both paths are ignored by Git. Supply absolute paths derived from the project root, for example:

```csharp
var projectRoot = Path.GetFullPath(projectDirectory);
var veraPdf = Path.Combine(projectRoot, "var", "dependencies", "verapdf", "verapdf");
var privateWork = Path.Combine(projectRoot, "var", "runtime", "verapdf");
var pdfAValidator = new VeraPdfValidator(veraPdf, privateWork);
```

Provision and pin the veraPDF version, its Java runtime and integrity checks in the deployment or test environment; the SDK does not download them. Ensure the working directory is accessible only to the application account, and clean it up under the project's runtime-data policy if a process is interrupted.

`QpdfAttachmentExtractor` provides low-level extraction of a single recognized CII XML attachment through a separately installed qpdf executable, with byte, count and time limits. The low-level extractor does not check PDF/A, XMP, or associated-file relationships; do not treat extraction as hybrid conformance. `QpdfHybridBackend` additionally reads XMP and verifies that the catalog associates the identified file specification with an allowed relationship, and can be supplied to `HybridInvoiceReader`. The independent PDF/A validator is still required. Install pinned qpdf under the project `var/dependencies/` directory, use a private `var/runtime/` working directory, and run it inside an OS resource-limited environment for untrusted PDFs.

With pinned qpdf and veraPDF installations under this project's `var/dependencies/`, the reader can be assembled as follows:

```csharp
var qpdf = Path.Combine(projectRoot, "var", "dependencies", "qpdf", "bin", "qpdf");
var qpdfWork = Path.Combine(projectRoot, "var", "runtime", "qpdf");
var backend = new QpdfHybridBackend(qpdf, qpdfWork);
var reader = new HybridInvoiceReader(backend, pdfAValidator);
var extracted = reader.Read(pdfBytes);
```

This checks the supported XML attachment, catalog association, XMP guideline metadata and independent PDF/A-3 result for the explicitly selected level. It does not replace invoice-profile rule validation, verify every Factur-X packaging rule, or generate a compliant PDF/A template. The qpdf process needs OS-enforced CPU and memory limits in addition to the SDK's timeout and output limits.

The qpdf writer works from an existing PDF/A-3 template with `DocumentType`, `DocumentFileName`, `Version`, and `ConformanceLevel` placeholders already present in Factur-X XMP. It updates those values but does not create the PDF/A extension schema. Construct `HybridInvoiceWriter` with `new QpdfHybridWriter(qpdf, qpdfWork)`, the qpdf reader backend, the veraPDF adapter, and a validator bound to the exact requested invoice profile. OS-enforced disk limits are also required for qpdf temporary and output files. The integration is exercised in the hybrid PDF CI job; profile and deployment-specific coverage limitations still apply.

The qpdf writer declares `Data` for MINIMUM and BASIC WL and `Alternative` for BASIC, EN 16931 and EXTENDED. The caller must ensure the relationship and the visible PDF match the actual invoice content and applicable jurisdiction; the writer does not compare arbitrary visible PDF contents with the XML. `HybridInvoiceComparer` provides an optional field-level comparison using an independent extractor; inconclusive fields and visual equivalence still require separate assessment.

```csharp
var hybridWriter = new HybridInvoiceWriter(
    new QpdfHybridWriter(qpdf, qpdfWork), backend, pdfAValidator,
    xml => sdk.Validate(xml, ruleVersion));
var result = hybridWriter.Write(templateBytes, invoiceBytes, "EN 16931");
if (result.Succeeded)
    File.WriteAllBytes(destinationPath, result.Pdf!);
```

The caller must select a trusted rule package and version for the requested profile, preserve the original template if it is needed, and avoid using signed PDFs as templates.

In `InvoiceLine`, `Description` is the item name for compatibility with the original model; `ItemDetail` is the separate longer item description. Line-level `Adjustments` are distinct from document-level `InvoiceDocument.Adjustments`. Both remain partial mappings: unsupported source fields are returned as losses, and callers should validate the generated syntax and profile before use.

The model carries the tax accounting currency and its separate total tax amount. Extra subtotals in the accounting currency, multiple totals for the same currency and unsupported currency amounts are reported as losses and refused by default.

See [Invoice document model and conversion](invoice-model.md) for the public model fields, serialization behavior, profile boundaries and loss reporting.

See [Hybrid PDF dependencies, licenses and deployment](hybrid-pdf-dependencies.md) for external tool, license and operational boundaries.
