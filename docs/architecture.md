# Architecture and acceptance gates
Independent .NET SDK. Modules must be separately testable. Implement document models/serialization, UBL/CII conversion, PDF embedding/extraction and PDF/A checks; native XSD validation and SaxonCS-HE Schematron; official versioned rules and conformance fixtures; Peppol discovery, signed SMP metadata, SML registration, SBDH, AS4/ebMS3/WS-Security, PKI, receipts, retry, deduplication, storage, reporting, API and CLI.
Current implementation includes native XSD validation, SaxonCS Schematron execution, SVRL diagnostics, secure XML parsing with DTD rejection, UBL/CII profile identity detection and explicit profile/version selection. Registered exact process identities take priority; packages that explicitly select by syntax and specification alone can delegate process checks to their rule steps. CI run 48140568775 confirms 218 smoke checks at that earlier revision. These checks exercise technical fixtures, not official invoice conformance. Rule asset manifests verify declared file hashes against trusted metadata; they do not authenticate the metadata itself or establish that all dependencies are listed. Official rule imports and dependency resolution are tracked in #3, independent conformance in #4, broader security and resource-limit testing in #6. The caller must provide trusted local stylesheets and schema sets; do not accept them from invoice senders. No production AS4 or SMP functionality yet. Never treat incomplete validation as success.
Compare results against official KoSIT fixtures before comparison with competing .NET libraries.

## Validation security and benchmark (#6)

The validator rejects input above 40,000,000 bytes, limits XML parsing to 20,000,000 characters, 500,000 reader nodes and attributes, and reader depth 128, including during profile detection. It stops with an incomplete result if more than 1,000 XSD or Schematron diagnostics would be collected. DTD processing is prohibited and the invoice XML reader has no external resolver. For portable packages, Saxon loads only the principal stylesheet and its declared dependencies after verifying their hashes, while other resource requests fail closed. Direct stylesheet execution has no external dependencies. Missing rule bundles, XML/XSD errors and failed or malformed Schematron execution produce incomplete validation, never success. These controls are not a process-wide memory or execution-time guarantee; operational isolation remains a separate requirement. Compatibility with every official package remains to be demonstrated in CI.

Run the synthetic benchmark with:

```sh
dotnet run --project tests/Smoke -c Release -- --benchmark
```

The benchmark warms up five validations, then validates 100 identical synthetic documents per configuration with one and four workers. It reports wall-clock elapsed time, throughput, amortized time per document, total managed allocations per document and process peak working set. The latter is cumulative over the process lifetime, not an isolated per-configuration measurement. The benchmark includes stylesheet compilation and does not represent official invoice workloads. Amortized time is not individual request latency. CI runs it on pushes to main; no performance threshold or verified baseline has yet been established. Official fixture measurements, resource isolation and production load testing remain outstanding.

## Persistence and notifications

Applications can use the SDK's local document store, an explicit authorization-policy wrapper and append-only audit log. Their single-instance and transaction boundaries are described in [persistence.md](persistence.md). The HTTP API is a separate single-key service; it does not expose a tenant-management API. Optional outbound validation notifications use an operator-configured endpoint, a local outbox and signed events; see [webhooks.md](webhooks.md) and [api.md](api.md). A local file outbox does not supply distributed coordination or transactional coupling to invoice state.

## Release boundaries

The API container and NuGet packaging workflow are starting points documented in [release.md](release.md). Original code and separately licensed dependencies and rule artifacts are described in [licensing.md](licensing.md). Building a package, validating an invoice and obtaining Peppol authorization are separate steps. Rule bundles, certificates, external approval and interoperable services must be provisioned and verified for the relevant environment.

### Isolated rule execution

`EInvoice.Validation.IsolatedValidator` can execute a portable rule package in the separate `EInvoice.Validation.Worker` executable. A trusted application supplies the executable and arguments (for example `dotnet` and an absolute path to the published worker DLL), an absolute package path, a version, a timeout, a maximum working set, and a managed heap cap. Invoice bytes use framed standard input rather than command-line arguments; response and error streams have bounded sizes. Timeout, cancellation, process failure, invalid output and memory-limit termination fail closed. Cancellation requested by the caller is propagated.

For a hard memory boundary on Linux, provide `LinuxCgroupRoot` pointing to an operator-delegated writable cgroup v2 directory with the memory controller enabled. The parent creates a per-request group, sets `memory.max` and `memory.swap.max`, moves the worker into it before sending invoice bytes, and removes it after execution. If this setup fails, validation fails closed. Without a delegated cgroup, the .NET managed heap has a hard cap and the parent polls the worker working set, but native allocations and short-lived spikes can exceed the polling threshold. On non-Linux platforms the cgroup option is unavailable. Neither mode restricts filesystem access, network access, CPU usage across descendants, or guarantees cleanup after a parent crash; use OS/container policy for those boundaries.

The existing synchronous in-process `Validator` remains available for trusted, resource-controlled contexts. Applications must explicitly use `IsolatedValidator` to obtain worker isolation. Ship the published `EInvoice.Validation.Worker` alongside the application and configure a trusted path; the worker reads only one request per process.
