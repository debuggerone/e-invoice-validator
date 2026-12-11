# v0.6.0 ERP scope self-audit

This audit covers section 3 of the assignment and the source in this worktree. “Implemented” below describes code paths, not a passing build, test, independent validation, released package or conformance result. The user has deferred all builds, tests and CI until the three areas are integrated. France and EDIFACT are outside this worktree's assignment.

## JSON integration contract

| Requirement | Source and remaining work |
| --- | --- |
| Public versioned JSON, JSON Schema and language-independent contract | Version `1` is defined in `schemas/invoice-input-v1.schema.json` and `docs/erp-json-integration.md`; batch and existing-PDF envelopes have separate schemas. The SDK package includes the schemas. Publication of a release and compatibility evidence remain pending. |
| Mapping to the invoice model and reuse of `InvoiceIssuer` and `InvoiceCalculator` | `InvoiceJson` maps to `InvoiceDocument`, calls the calculator only on explicit request and rejects modeled XML round-trip loss. Generated hybrid paths call `InvoiceIssuer.IssueValidated` and the existing writer/generator. |
| Invoices and credit notes | `InvoiceJson.CheckInput` accepts a three-digit document type for invoice, credit-note or CII syntax, preserving it for the selected profile rules to accept or reject. The PDF renderer uses a neutral title for types other than 380/381 rather than inferring a document category. The existing CII-to-UBL converter still conservatively reports unmapped types as ambiguous; profile-specific issuance evidence remains pending. |
| Decimal precision and backwards compatibility | `InvoiceJson` rejects duplicate/unknown fields and JSON numbers which cannot be represented exactly as `decimal`. Version 1 rejects unknown fields, so future additive fields are not forward-compatible with existing readers. Integrated compatibility tests have not run. |
| No invented mandatory business data or altered booked amounts | The contract requires an explicit syntax and a three-digit type; profile validation determines admissible types and other required fields. Calculation rejects pre-existing computed amounts, and `InvoiceIssuer.Issue` refuses changes to supplied line, tax and totals values. Profile-specific applicability and all historical edge cases remain unverified. |

## CLI invoice generation

| Requirement | Source and remaining work |
| --- | --- |
| JSON generation for XRechnung, ZUGFeRD and Peppol BIS Billing | `issue-xml`, `issue-pdf` and `issue-existing-pdf` use the model and an explicitly selected trusted rule package. The profile identifier and syntax are supplied by the caller. `tests/Smoke/erp-cli-profile-matrix.py` prepares a six-case invoice and credit-note probe using operator-supplied fixtures and packages; end-to-end generation across all three profiles and both document types has not been verified. |
| Existing SDK reuse and validation before output | CLI uses `InvoiceJson`, `IsolatedValidator`, `InvoiceIssuer`, `HybridInvoiceWriter` and `HybridInvoiceGenerator`; output is withheld if rule validation is invalid or incomplete. Signed rule-package trust is optional and supported. When activation settings are present, ordinary and shared-mode issuance enforce the existing signed, journaled authorization without advancing it; activated keyed requests require shared mode. Regression evidence is pending. |
| JSON diagnostics, stdin/stdout, exit codes, atomic files and compatibility | Issuance uses stderr JSON, including argument-count errors, `-` for applicable input/output streams, exits 0/2/3/64 and same-directory temporary files with rename. File-input commands leave unrelated stdin unread, and both input paths enforce the same single-invoice JSON size limit. Existing non-ERP command behavior remains separately implemented. Cross-platform compatibility and crash durability of destination-directory metadata remain unverified. |
| Timeouts and resource limits | ERP commands re-execute in a supervised worker with a whole-command deadline. Linux uses process-group termination and hard rlimits, including the per-user process-count limit; a configured cgroup adds aggregate memory, CPU and process limits and is required for root. Without a cgroup, memory is limited per process rather than across the complete tree. Windows uses a Job Object. Standard input and the validation worker have additional deadlines. Host sandboxing, quotas and integration verification remain necessary. |

## REST API

| Requirement | Source and remaining work |
| --- | --- |
| Shared JSON contract; XML and hybrid output | `issue-xml`, `issue-pdf` and `issue-existing-pdf` accept the versioned input and use the existing rule validation boundary. Hybrid extraction and comparison routes are also present. Tests are written but not run. |
| SDK/CLI/REST parity | All three expose XML issuance, generated or existing-PDF hybrid processing, extraction, comparison, batch XML issuance and capability information through their respective abstractions. CLI and REST accept the same PDF presentation, read and comparison selections; comparison can be configured without conversion. Opt-in shared idempotency binds canonical output and the verified validation context across CLI and HTTP, including activated rules; legacy records remain interface-specific. Configuration remains host-specific, offline installation is a local administration operation, and Peppol SDK transport is not exposed through CLI/REST. Full parity evidence remains open. |
| OpenAPI and structured errors | `docs/openapi-erp-v1.yaml` documents invoice, health and metrics routes, accepted XML media types, response diagnostics, selection parameters and idempotency headers. OpenAPI 3.1 links the published JSON Schema 2020-12 contracts; the SDK package and release distribution include the specification and schemas. Source-to-contract and endpoint checks are written, but validation against actual endpoints and independent OpenAPI tooling is pending. |
| Idempotency | Optional `FileIssuanceIdempotency` stores keyed successful responses and detects conflicting request bytes; the API applies it to single and batch issuance. Retention, encryption, filesystem lock/durability guarantees and backups are operator responsibilities. It does not give distributed exactly-once semantics across independent stores. |
| Existing security architecture | API issuance uses bearer authentication, request admission and the configured isolated or activated validator; keyed activated issuance requires the context-bound shared record format. Responses are not cacheable and validated bytes are checked for mutation. PDF external processes use existing resource-limiter machinery. JSON parsing and PDF orchestration run in the API process, and the PDF tool wrappers are not filesystem/network sandboxes. Deployment must enforce the documented OS isolation and quotas. Regression evidence is pending. |

## ZUGFeRD and hybrid PDF

| Requirement | Source and remaining work |
| --- | --- |
| Structured generation, existing PDF, PDF/A-3 conversion and layout | `HybridInvoiceGenerator`, `GhostscriptPdfA3Converter` and `ExistingPdfHybridIssuer` implement these flows. Existing PDFs with signatures, encryption, forms or attachments are rejected; image-only PDFs without extractable text are rejected. Page-count and extracted-text checks cover conversion and the final embedded PDF, but do not prove visual layout preservation. Full ZUGFeRD coverage and real-world layout acceptance remain open. |
| Profile XMP, Associated Files and CII embedding | `QpdfHybridWriter`, `HybridProfiles` and `HybridInvoiceReader` implement the supported profiles, associated-file metadata, re-extraction and exact XML byte comparison. Official profile coverage and independent integration evidence are pending. |
| Independent veraPDF validation | `VeraPdfValidator` is called before and after existing-PDF embedding and after generated-PDF embedding. It requires separately provisioned tools; no new veraPDF execution has been performed. |
| Traceable PDF/XML consistency | `HybridInvoiceComparer`, `compare-pdf` and `hybrid/compare` report selected matches, mismatches and inconclusive fields, and bind the report to exact PDF and extracted XML bytes with SHA-256 digests. Empty comparisons are inconclusive. They cannot prove actual visibility, page appearance or full business equivalence; retain the original bytes and tool/version context for independent review. The new checks are untested pending integration. |
| Reuse existing generator and writer | Both are reused by the issuance paths; external tool and ICC/font provisioning remains operator controlled. |

## Distribution and installation

| Requirement | Source and remaining work |
| --- | --- |
| Usable portable/self-contained CLI; Windows silent installer | `scripts/build-erp-distribution.py`, `installer/einvoice.iss` and the local workflow definitions stage Linux x64 and Windows x64 self-contained CLI/worker bundles, checksums, notices, schema and SBOM, and compile/test a silent installer. `scripts/build-offline-kit.py` can locally combine a verified portable distribution, its Windows installer when applicable, and independently pinned operator-supplied assets. No new artifacts have been built or installed in this turn, so usable delivery is not established here. |
| NativeAOT and managed-worker architecture; no customer development environment | The existing NativeAOT validation frontend remains available and the new CLI bundle includes a self-contained managed worker. Packaging can include an already built NativeAOT frontend. The new release workflow currently publishes the NativeAOT bundles separately rather than combining them with ERP bundles. Customer deployment does not require the SDK once verified artifacts are supplied. |
| Offline operation and licensed rule packages | `OfflineAssetInstaller` and `provision-offline` install operator-supplied hash-pinned bundles without network access, require per-asset license notice references and verify declared portable rule packages. `OfflineRuntime.Load` and the supervised `offline` CLI wrapper recheck the installed inventory and resolve a versioned profile into the existing issuance commands. The builder stages locally obtained assets and prints a bundle digest. The distribution intentionally does not bundle third-party rules or PDF tools; operators must establish actual rights and independently authenticate their assets. No zero-setup bundle covering all profiles is claimed. |
| 32-bit legacy integration | `examples/Legacy32/Issue-Invoice.ps1` and `tests/Smoke/erp-distribution-windows.ps1` exercise the intended out-of-process integration on 64-bit Windows. No test has been run, and a supported native 32-bit OS/runtime combination is not established. |
| Signed artifacts, checksums and SBOM | Workflow definitions add ERP artifacts to the existing successful-validation and release-attestation gates. The builder emits hashes and includes a CycloneDX inventory and reviewed dependency notices. No new artifact, test report or signature exists yet; GitHub provenance attestation is not an Authenticode signature. A Windows signing certificate is not assumed. |

## Batch processing

| Requirement | Source and remaining work |
| --- | --- |
| Batch creation and reuse of existing infrastructure | SDK `InvoiceBatchIssuer` and CLI/API `JsonInvoiceBatch` reuse `InvoiceBatchValidator`. The latter supplies the host's asynchronous validation boundary and checks that validation does not change the XML bytes. Integration evidence remains pending. |
| Bounded parallelism, resources, individual results and failure isolation | JSON batches accept at most 100 entries, 40 MB input and aggregate XML, 1 MB validation diagnostics and default concurrency two; they return independent indexed outcomes. SDK batch exposes queue/tenant limits and an isolated-worker constructor with a host-selected package and version. Per-document deadlines cancel cooperative workers, without abandoning callbacks that ignore cancellation. CLI supervision bounds the complete command; API and SDK JSON preparation remain in process without a hard per-item CPU deadline. Process-tree memory limits depend on the configured OS boundary. Load, cancellation and worker termination behavior require integration verification. |

## Runtime capability discovery

| Requirement | Source and remaining work |
| --- | --- |
| Available profiles, rule versions and formats | `EInvoiceSdk.GetCapabilities` and CLI `doctor` expose registered identities, versions, syntaxes and process-independent registrations. API discovery filters startup registrations to its selected version; activated API and CLI discovery report the exact current authorized profile. Format lists describe operations across each interface, not every conversion or complete mapping. |
| Available PDF functions and transport | SDK capabilities list adapters requiring host configuration. API reports configured hybrid features and no API transport; CLI reports configured PDF asset existence and no CLI transport. These are configuration/inventory reports, not executable, service or network health probes. The SDK Peppol adapter requires independent host configuration and is not an API/CLI sending endpoint. |
| CLI `doctor` | The command reads trusted rule registration and reports worker and configured tool-file presence. It does not execute the worker or PDF tools, validate licenses or establish usability. |

## Integration blockers

1. The coordinator must integrate this work with the France and EDIFACT changes, then run the required build, unit, integration, security, conformance, PDF/A, distribution and compatibility suites. The new workflow definitions and all new tests in this worktree are unexecuted.
2. Resolve redistribution rights and supply trusted, appropriately licensed rule packages, PDF tools, ICC profiles and fonts for each target deployment. The current portable archive is not a fully provisioned offline bundle.
3. Obtain actual interoperability evidence for XRechnung, ZUGFeRD and Peppol invoice/credit-note issuance, existing ERP PDF appearance, installation, 32-bit callers and target runtime combinations. Page/text checks do not prove appearance or business equivalence.
4. Complete the existing release gates, artifact attestation and any required platform code signing. Neither a signing certificate nor an external reviewer is assumed available.
5. Verify CLI resource isolation, legacy and shared idempotent replay (including activation changes), and the offline installer on supported platforms. The validation workflows contain cross-interface and activation checks, but none has run. Transport exposure still differs, and the OpenAPI contract needs independent validation against the integrated API before claiming complete parity.
