# Architecture and acceptance gates
Independent .NET SDK. Modules must be separately testable. Implement document models/serialization, UBL/CII conversion, PDF embedding/extraction and PDF/A checks; native XSD validation and SaxonCS-HE Schematron; official versioned rules and conformance fixtures; Peppol discovery, signed SMP metadata, SML registration, SBDH, AS4/ebMS3/WS-Security, PKI, receipts, retry, deduplication, storage, reporting, API and CLI.
Current implementation includes native XSD validation, SaxonCS Schematron execution, SVRL diagnostics, secure XML parsing with DTD rejection, UBL/CII profile identity detection and exact profile/version selection for explicitly registered bundles. CI run 48140568775 confirms 218 smoke checks. These checks exercise technical fixtures, not official invoice conformance. Rule asset manifests verify declared file hashes against trusted metadata; they do not authenticate the metadata itself or establish that all dependencies are listed. Official rule imports and dependency resolution are tracked in #3, independent conformance in #4, broader security and resource-limit testing in #6. The caller must provide trusted local stylesheets and schema sets; do not accept them from invoice senders. No production AS4 or SMP functionality yet. Never treat incomplete validation as success.
Compare results against official KoSIT fixtures before comparison with competing .NET libraries.

## Validation security and benchmark (#6)

The validator rejects input above 40,000,000 bytes, limits XML parsing to 20,000,000 characters and rejects nesting deeper than reader depth 128. DTD processing is prohibited and the invoice XML reader has no external resolver. Missing rule bundles, XML/XSD errors and failed or malformed Schematron execution produce incomplete validation, never success. These controls are not a process-wide memory or execution-time guarantee; trusted stylesheet resource access and operational isolation remain separate requirements.

Run the synthetic benchmark with:

```sh
dotnet run --project tests/Smoke -c Release -- --benchmark
```

The benchmark warms up five validations, then validates 100 identical synthetic documents per configuration with one and four workers. It reports wall-clock elapsed time, throughput, amortized time per document, total managed allocations per document and process peak working set. The latter is cumulative over the process lifetime, not an isolated per-configuration measurement. The benchmark includes stylesheet compilation and does not represent official invoice workloads. Amortized time is not individual request latency. CI runs it on pushes to main; no performance threshold or verified baseline has yet been established. Official fixture measurements, resource isolation and production load testing remain outstanding.
