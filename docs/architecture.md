# Architecture and acceptance gates

Applications can embed individual libraries or use the SDK, CLI and HTTP API. The package graph below shows direct dependencies between the published modules. External packages and versions are listed in the [compatibility baseline](../resources/compatibility/packages.json).

## v0.6.0 package boundaries

The modular split shipped in v0.6.0. The [v0.6.1 validation batch](https://github.com/debuggerone/e-invoice-validator/actions/runs/48981393269) includes clean package rebuilds and installation tests. `EInvoice.Validator.SDK` retains the public namespaces and forwards moved types. Update those declarations with `python3 scripts/manage-sdk-type-forwards.py --write` and `python3 scripts/manage-validation-type-forwards.py --write` when moving public APIs. Upgrade the selected modules together. Test assembly-qualified serialization, trimming and application-specific reflection before deploying. See [migration guidance](api-compatibility.md).

```mermaid
graph TD
    SDK[EInvoice.Validator.SDK] --> CORE[EInvoice.Core]
    SDK --> ERP[EInvoice.Erp]
    SDK --> PROFILES[EInvoice.Profiles]
    SDK --> PDF[EInvoice.Pdf]
    SDK --> FR[EInvoice.Countries.France]
    SDK --> FRPDF[EInvoice.Countries.France.Pdf]
    SDK --> PC[Peppol.Client]
    SDK --> XML
    SDK --> V
    SDK --> PD
    V --> A
    FRPDF --> FR
    FRPDF --> PDF
    FR --> XML[EInvoice.Formats.Xml]
    FR --> V[EInvoice.Validation]
    ERP --> XML
    PDF --> XML
    EDI[EInvoice.Edifact] --> XML
    XML --> CORE
    CORE --> A[EInvoice.Validation.Abstractions]
    PROFILES --> V
    V --> ENGINE[EInvoice.Validation.Engine]
    V --> SCH[EInvoice.Schematron]
    ENGINE --> A
    SCH --> A
    TEST[EInvoice.Testing] --> A
    PC --> PD[Peppol.Discovery]
    PC --> V
    PC --> PK[Peppol.Core]
    PD --> PK
```

| Owner | Code and direct dependencies |
| --- | --- |
| `EInvoice.Validation.Abstractions` | Shared `InvoiceSyntax`, diagnostics, bounded input limits and Schematron provider contracts; no third-party dependencies. |
| `EInvoice.Validation.Engine` | Bounded XSD-only validation and SVRL diagnostics with a caller-provided Schematron implementation; references Abstractions, with no Saxon or Peppol dependency. `SchemaOnlyValidator` reports schema conformance only. |
| `EInvoice.Schematron` | The existing bounded SaxonCS-HE executor; references Abstractions and SaxonCS-HE. |
| `EInvoice.Validation` | Compatibility package for profile detection, registration, trusted rule loading and worker execution; references Abstractions, Engine and Schematron. It forwards the public types moved to those assemblies. |
| `EInvoice.Core` | Shared invoice records, calculation and format adapter contracts; references Abstractions only. |
| `EInvoice.Formats.Xml` | Existing bounded UBL invoice, UBL credit note and CII reader, writer and loss-aware conversion; references Core. |
| `EInvoice.Erp` | Versioned invoice JSON and existing-PDF request contracts; references Formats.Xml and includes their JSON schemas. |
| `EInvoice.Profiles` | Explicit caller-labelled standard, country, format and rule-version selection over trusted, separately provisioned packages; references Validation. |
| `EInvoice.Testing` | Bounded runner for caller-supplied validation cases and expected outcomes; references Abstractions and contains no normative fixtures. |
| `EInvoice.Pdf` | Hybrid PDF readers, writers, presentation and external tool adapters; references Formats.Xml. PDF/A still needs separately configured validation. |
| `EInvoice.Countries.France` | French invoice, CDAR and reporting checks, evidence and document builders; references Formats.Xml and Validation. Current AFNOR coverage is partial. |
| `EInvoice.Countries.France.Pdf` | French readable and hybrid PDF integration; references France and Pdf. |
| `EInvoice.Edifact` | Existing bounded EDIFACT INVOIC/ORDERS subsets and conversion; references Formats.Xml and EDI.Net, not the SDK umbrella. Directory and external code-list assets remain separately provisioned. |
| `EInvoice.Validator.SDK` | Existing `EInvoiceSdk`, validated issuance, batches, HTML rendering, persistence, rule updates, provisioning and webhooks; references Core, Formats.Xml, Erp, Profiles, Pdf, France, France.Pdf, Validation and existing Peppol packages. Existing schemas remain in the umbrella. |
| `Peppol.Core`, `Peppol.Discovery`, `Peppol.Client` | Existing Peppol identifiers, discovery and client/transport boundaries; client references Discovery, Core and Validation. |

The implementation files remain in their existing source directories and are compiled once by their owning projects. UBL and CII share the partial `InvoiceXml` implementation and conversion loss analysis, so Formats.Xml owns both; separate UBL and CII packages would either duplicate that implementation or require a further refactor. CDAR shares French lifecycle and evidence logic and stays in France. The compatibility Validation package intentionally still brings Saxon; use Engine with an independently supplied executor for validation without that dependency. The split changes the validation worker's engine identity to include each participating assembly, so mixed old/new workers fail the existing identity comparison.

`InvoiceFormatRegistry` provides explicit application-owned adapter registration, with an `XmlInvoiceFormatAdapter` for the existing UBL and CII implementations. Unknown or duplicate identifiers do not fall back. EDIFACT needs its envelope and remains accessible through its existing API; it can be adapted by the caller. `ProfileCatalog` binds caller-assigned standard, country, profile and rule-version labels to one exact `ProfileRuleRegistry` registration; an explicitly selected process-independent registration cannot be replaced by a more specific registration. Callers authenticate the assets and the labels. Software package versions do not select rule versions. These registries do not imply a complete jurisdiction implementation.

### Country package decisions

| Proposed country | Decision and existing functionality |
| --- | --- |
| Germany | XRechnung and ZUGFeRD use separately prepared rule bundles with Validation; hybrid PDF code is in Pdf. No Germany NuGet wrapper is introduced until it owns distinct implementation. |
| France | `EInvoice.Countries.France` and its optional Pdf integration own the existing selected checks and builders; full French compliance is not established. |
| Japan | Existing separately provisioned PINT-JP bundle and Validation registry; no country NuGet wrapper. |
| Australia | Existing separately provisioned PINT A-NZ bundle and Validation registry; no country NuGet wrapper. |
| New Zealand | The same A-NZ bundle; no duplicate or independent national rule claim. |
| Singapore | Existing separately provisioned PINT-SG bundle and Validation registry; no country NuGet wrapper. |
| Malaysia | Existing separately provisioned PINT-MY bundle and Validation registry; no country NuGet wrapper. |
| United Arab Emirates | Existing separately provisioned PINT-AE billing and self-billing bundles; no country NuGet wrapper. |
| Oman | Existing separately provisioned PINT-OM billing and self-billing bundles; no country NuGet wrapper. |

PINT scope and versions are listed in [PINT profiles](pint-profiles.md); these bundles are not a general national compliance claim. Third-party rule assets are obtained separately under their own terms and are not packaged with the SDK. CI restores locked dependencies and checks package boundaries. The [publishing policy](release.md) covers the 17 released IDs. Review the policy whenever an ID changes.

The implementation includes native XSD validation, SaxonCS Schematron execution, SVRL diagnostics, secure XML parsing with DTD rejection, UBL/CII profile identity detection and explicit profile/version selection. Registered exact process identities take priority; packages that explicitly select by syntax and specification alone can delegate process checks to their rule steps. Rule asset manifests verify declared file hashes against trusted metadata; they do not authenticate the metadata itself or establish that all dependencies are listed. The caller must provide trusted local stylesheets and schema sets; do not accept them from invoice senders. Peppol discovery and AS4 transport are implemented; their security and interoperability boundaries are described in [AS4 security](peppol/as4-security-status.md). Never treat incomplete validation as success.
Compare results against official KoSIT fixtures before comparison with competing .NET libraries.

## Validation security and benchmark (#6)

The validator rejects input above 40,000,000 bytes, limits XML parsing to 20,000,000 characters, 500,000 reader nodes and attributes, and reader depth 128, including during profile detection. It stops with an incomplete result if more than 1,000 XSD or Schematron diagnostics would be collected. DTD processing is prohibited and the invoice XML reader has no external resolver. For portable packages, Saxon loads only the principal stylesheet and its declared dependencies after verifying their hashes, while other resource requests fail closed. Direct stylesheet execution has no external dependencies. Missing rule bundles and failed or malformed Schematron execution produce incomplete validation, never success. A conclusively malformed or schema-invalid invoice is reported as rejected; resource limits and other technical failures remain incomplete. These controls are not a process-wide memory or execution-time guarantee; operational isolation remains a separate requirement. Compatibility with every official package remains to be demonstrated in CI.

Saxon denies collection and URI-collection requests and disables `xsl:evaluate`. Before compilation, the principal stylesheet and resolved stylesheet modules undergo a conservative XML-aware check that rejects `xsl:result-document`, `xsl:evaluate`, `xsl:use-package`, `xsl:import-schema`, and occurrences of the XPath names `transform`, `function-lookup`, and `load-xquery-module` in attributes or text. XML character references are expanded before inspection, and adjacent text and CDATA chunks are checked together; false positives are possible. This protects the nested compilation and secondary output paths in addition to the runtime resource resolver and result handler, but is not a general-purpose sandbox for arbitrary XSLT. Saxonica documents reflexive .NET extension functions as unavailable in SaxonCS; this application registers no custom extensions. The runtime resolver must throw instead of returning null because null permits direct resolution. Saxonica marks `ALLOWED_PROTOCOLS`, `ALLOW_EXTERNAL_FUNCTIONS` and the configuration-level `OUTPUT_URI_RESOLVER` inapplicable to SaxonCS. Continue to accept only trusted rule packages and use OS-level isolation for adversarial stylesheets. CI exercises the restrictions and supported official packages; the completed work and its evidence are tracked in issue #97. Platform and deployment boundaries still apply. See [SaxonCS extension functions](https://www.saxonica.com/html/documentation11/saxon-cs/saxon-cs-extension-functions.html) and [secondary output](https://www.saxonica.com/html/documentation13/using-xsl/stylesheet-output/secondary-output.html).

Run the synthetic benchmark with:

```sh
dotnet run --project tests/Smoke -c Release -- --benchmark
```

The synthetic smoke benchmark reports throughput and allocations. For paired XRechnung workloads, see the [benchmark procedure](performance.md) and [measured results](release-evidence.md#measured-baseline).

## Persistence and notifications

Applications can use the SDK's local document store, an explicit authorization-policy wrapper and append-only audit log. Their single-instance and transaction boundaries are described in [persistence.md](persistence.md). The HTTP API is a separate single-key service; it does not expose a tenant-management API. Optional outbound validation notifications use an operator-configured endpoint, a local outbox and signed events; see [webhooks.md](webhooks.md) and [api.md](api.md). A local file outbox does not supply distributed coordination or transactional coupling to invoice state.

## Release boundaries

The API container and NuGet packaging workflow are starting points documented in [release.md](release.md). Original code and separately licensed dependencies and rule artifacts are described in [licensing.md](licensing.md). Building a package, validating an invoice and obtaining Peppol authorization are separate steps. Rule bundles, certificates, external approval and interoperable services must be provisioned and verified for the relevant environment.

### Isolated rule execution

`EInvoice.Validation.IsolatedValidator` can execute a portable rule package in the separate `EInvoice.Validation.Worker` executable. A trusted application supplies the executable and arguments (for example `dotnet` and an absolute path to the published worker DLL), an absolute package path, a version, a timeout, a maximum working set, and a managed heap cap. Invoice bytes use framed standard input rather than command-line arguments; response and error streams have bounded sizes. Timeout, cancellation, process failure, invalid output and memory-limit termination fail closed. Cancellation requested by the caller is propagated.

Each instance limits concurrent workers and queued requests; the deadline includes queueing. The child environment is cleared before the managed heap limit is set, so environment-based secrets are not inherited. For Linux resource limits, provide `LinuxCgroupRoot` pointing to an operator-delegated writable cgroup v2 directory with memory, CPU and pids controllers enabled. The parent creates a per-request group, sets memory, swap, CPU quota and process limits, starts a trusted `/bin/sh` launcher which joins the group before it executes the worker or bubblewrap, and attempts to remove the group after execution. A failed join exits without starting the worker. The shell and its loader start outside the cgroup; a fully atomic process birth requires an external supervisor or kernel support such as `clone3(CLONE_INTO_CGROUP)`. Without a delegated cgroup, the .NET managed heap has a hard cap and the parent polls the worker working set, but native allocations and short-lived spikes can exceed the polling threshold. On non-Linux platforms the cgroup option is unavailable. These resource limits alone do not restrict filesystem or network access, protect secrets in files, or guarantee cleanup after a parent crash; use the additional isolation options described below and appropriate OS/container policy for those boundaries. Issue #98 records the completed worker-isolation work and its verification; deployment-specific kernel and host policy remain operator responsibilities.

On completion or cancellation the parent also attempts `cgroup.kill` to terminate descendants that outlive the worker. This requires kernel support and permissions; cleanup is best effort, and the operator must arrange recovery of stale groups after a host crash. CI exercises queue overflow, timeout, cancellation, a worker crash and excessive output on Linux; the optional bubblewrap smoke also checks that temporary files do not survive into the next job. A separate Linux CI step obtains a delegated cgroup through systemd and exercises memory and process exhaustion and recovery; it fails if delegation is unavailable. CPU exhaustion, equivalent Windows isolation and cleanup after a host crash remain unverified. The step must pass in CI before its results can be considered evidence.

The Linux memory exhaustion check records the worker's actual `memory.max` before allocation and requires the delegated parent's hierarchical `memory.events` `oom_kill` count to increase. An ordinary worker launch failure or timeout alone cannot satisfy it. This evidence requires hierarchical memory events and an isolated delegated parent; configurations using local-only memory events are not covered by this check.

On Windows, setting `WindowsJobLimits` on `ValidationWorkerOptions` opts into a per-worker Job Object with a job-wide committed-memory limit (`MaxWorkingSetBytes`), cumulative user CPU time (`WindowsCpuSeconds`), active process limit (`WindowsMaxProcesses`), and kill-on-close. The parent assigns the worker immediately after starting it and before writing the request; assignment failure fails the request. The worker and its loader can execute before assignment, so the launch is not atomic and the executable must remain trusted. The memory limit is committed memory, not a working-set cap; the existing working-set poll remains separate. Closing the job terminates its remaining processes after completion, cancellation or parent exit. Existing enclosing jobs, OS policy or permissions can prevent assignment, and the job is not a network, filesystem, identity or secret sandbox. Windows smoke coverage attempts real memory, process and CPU exhaustion and cancellation; these checks require a successful Windows CI run before they are evidence.

Windows also has an experimental opt-in AppContainer supervisor. Set `WindowsJobLimits` and the `WindowsAppContainerLauncher`, `WindowsAppContainerSid` and `WindowsAppContainerWorkingDirectory` properties together; the optional `WindowsAppContainerDotnetRoot` supplies a trusted runtime location for framework-dependent deployments. Publish and configure the trusted `EInvoice.Validation.AppContainer` executable. The operator must create the profile and provision its SID with read-only access to the worker, runtime and rules, and write access to a private scratch directory. The SDK creates a new scratch subdirectory for each request and attempts to remove it after the job ends. The pre-existing scratch root must have inheritable ACLs that grant the provisioned SID access, and the operator must remove stale directories after a host crash or failed cleanup. The SDK does not create profiles or provision ACLs. A shared SID can access any sibling directory allowed by the root ACL, so separate subdirectories alone do not isolate concurrent or mutually untrusted jobs; use separately provisioned profiles and ACL roots for those jobs. The supervisor waits for request input after its assignment to the Job Object, creates the worker with `STARTUPINFOEX` security capabilities and no network capability, and allows only the standard input/output/error handles to be inherited. Startup or assignment errors fail the validation without retrying outside the sandbox. The supervisor itself starts outside the Job Object and must be trusted. Standard AppContainer access also depends on existing `ALL APPLICATION PACKAGES` ACLs and host policy; it does not hide every host file. Host ACLs, the profile, runtime and kernel remain security boundaries. See Microsoft's [AppContainer launch documentation](https://learn.microsoft.com/en-us/windows/win32/secauthz/implementing-an-appcontainer) and [profile API](https://learn.microsoft.com/en-us/windows/win32/api/userenv/nf-userenv-createappcontainerprofile). A Windows CI test checks the token and negative file/network canaries; the integrated validation batch passed this test on the CI host. Verify host-specific ACL and access policy before relying on this boundary. A Windows CI smoke checks that successive jobs receive separate temporary directories and that completed directories are removed. Isolation between concurrent jobs sharing a SID, cleanup after host failure and comprehensive Windows access tests remain open.

The existing synchronous in-process `Validator` remains available for trusted, resource-controlled contexts. Applications must explicitly use `IsolatedValidator` to obtain worker isolation. Ship the published `EInvoice.Validation.Worker` alongside the application and configure a trusted path; the worker reads only one request per process.

On Linux, `LinuxBubblewrap` and `LinuxWorkerRoot` may both be set to absolute paths to opt into a bubblewrap launcher. It creates namespaces including a network namespace, mounts the worker and package trees read-only, provides a private `/tmp`, and mounts `/usr`, `/lib`, `/lib64` and `/bin` read-only for the runtime. It requires a working bubblewrap installation and user namespaces; startup failure is reported as an incomplete validation and never retried unsandboxed. The operator must ensure the exposed runtime, worker and package trees contain no secrets and that the executable and all required runtime files are visible in those mounts. This option is not a complete security boundary: the trusted shell starts before cgroup placement, host kernel and namespace configuration remain part of the trust boundary, and CI exercises a bounded bubblewrap smoke test when user namespaces are available, while broader isolation and exhaustion coverage remains incomplete. Do not rely on it for untrusted stylesheets until those limitations are addressed and tested.

Diagnostic results use hard upper bounds of 1,000 findings, 16,384 characters per diagnostic field, and 1,000,000 characters in aggregate. `new Validator(engine, new DiagnosticLimits(...))` can lower these bounds; raising them above the hard maximum or setting nonpositive values is rejected. An exceeded count, field or aggregate bound produces an incomplete, invalid result. A fixed generic limit marker is included only when it fits all configured budgets; it may replace the last retained finding. If it cannot fit, the incomplete flag alone signals the limit. Results are never silently truncated and presented as valid. `new SaxonSchematron(maxSvrlBytes)` can similarly lower the default 40,000,000-byte output ceiling. Custom `ISchematron` implementations are responsible for bounding their own execution and intermediate allocations before returning an `XDocument`; the validator cannot constrain an arbitrary external engine. Output limits are not a substitute for process-level CPU or memory isolation. Diagnostics may contain invoice data; clients must encode them for their output context and must not put invoice contents into operational logs.

For individually provisioned jobs, `ValidateWithAppContainerJobAsync` accepts a host-created `WindowsAppContainerJob` containing a fresh AppContainer SID and private scratch root. It rejects a SID or overlapping scratch root already claimed through this API in the current process, including after a failed or cancelled request. It also rejects a scratch root that is itself a reparse point. This one-time registry is capped at 100,000 entries and is intentionally not reset on completion. The host must create distinct profiles and protected ACL roots, provision read access to trusted runtime and rule files without broadening their existing security boundary, and retire each profile and directory after use. This API does not inspect ACLs, reject reparse points in every ancestor, prevent alias paths, or persist the registry across host restart. The operator must prevent identity/root reuse across processes and clean stale profiles and directories after a crash. Ordinary `ValidateAsync` with the static SID retains its existing shared-profile behavior and is not cross-job isolated. The Windows CI case provisions two separate test profiles, grants each runtime access, applies cross-profile scratch denies and exercises concurrent jobs against each other's file canaries; its outcome must be verified in CI.

## Selecting an integration path

```mermaid
flowchart LR
  ERP[ERP JSON v1] --> REST[Local REST API]
  Clients[Python / TypeScript / Java / PHP / Go] --> REST
  Browser[Offline viewer] -->|Optional loopback| REST
  REST --> Shared[Captured rule context]
  CLI --> Shared
  Shared --> Native[Native validation]
  Shared --> Batch[Bounded validation batch]
  Shared --> Repair[Reviewed UBL changes]
  Repair --> Native
  Batch --> Native
  Native --> Evidence[Rule identity and diagnostics]
  CLI --> Adapter[Optional KoSIT adapter]
  Adapter --> JVM[Official KoSIT process]
  JVM --> Report[XML assessment and HTML summary]
```

ERP vendors can retain their invoice system and map existing data once to JSON v1. Developers can install the validation library alone or generate calls from the [HTTP contract](openapi-erp-v1.yaml). Operators can compare existing portfolios before changing a rule version, then use [recovery procedures](runtime-recovery.md) to manage interrupted operations. The optional Java path uses the original assessment engine. The [comparison procedure](kosit-compatibility.md) identifies which checks are independent of it.
