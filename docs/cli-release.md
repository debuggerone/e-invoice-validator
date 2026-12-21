# Command-line release

Download `einvoice-cli.tar.gz` and `SHA256SUMS` from the same GitHub release. Check the release provenance or signature using the release notes, and verify the checksum before extracting. The archive is framework-dependent: install the .NET 10 runtime and Python 3.11 or newer. Rule assets are fetched separately from their upstream publishers; their applicable licenses and notices remain in the downloaded packages.

## Discover available countries

From the extracted archive, run these commands without downloading rules.

```bash
dotnet app/EInvoice.Cli.dll countries
dotnet app/EInvoice.Cli.dll countries FI
dotnet app/EInvoice.Cli.dll countries france
dotnet app/EInvoice.Cli.dll countries --json
```

Two-letter searches match the country code exactly. Longer searches match
part of the name. The JSON array contains `code`, `country` and `command`.
Replace `einvoice` in text examples with `dotnet app/EInvoice.Cli.dll` and
supply the indicated rule package or schema directory. Each row describes
a route. A country can have multiple routes, for example Denmark with
Peppol BIS Billing and OIOUBL.

## Validate an XRechnung

From the extracted archive's directory:

```bash
python3 scripts/fetch-rule-packages.py
python3 scripts/extract-rule-packages.py
rules=var/ci/extracted/xrechnung-3.0.2-validator-configuration-2026-08-31
python3 scripts/prepare-xrechnung-package.py "$rules"
dotnet app/EInvoice.Cli.dll validate "$rules" 2026-08-31 examples/valid-xrechnung.xml
dotnet app/EInvoice.Cli.dll validate "$rules" 2026-08-31 examples/invalid-invoice-type.xml
```

The second example contains an invalid invoice type code and should trigger the blocking rule `BR-CL-01`; the selected profile may also emit non-blocking warnings. Both examples derive from the CEN EN 16931 example identified in the project conformance manifest and are distributed under EUPL-1.2; its license is in `licenses/`. The package lock pins upstream archive URLs, sizes and SHA-256 digests; downloads and extraction reject mismatches. Hash verification establishes integrity against this release's lock file, not independent publisher authentication. Extraction requires a fresh destination under the archive's project-local `var/` directory.

Validation produces JSON with `outcome`: `valid`, `rejected`, or `incomplete`. Exit codes are 0, 2, and 3 respectively; 64 indicates command-line usage. A schema rejection may have `Complete: false` because business rules were not run; `outcome` records that the document was nevertheless rejected. Operational errors also return `incomplete`. This distinguishes them from older CLI releases, where both rejection and technical failure returned 2.

Compare explicitly selected package snapshots with:

```bash
dotnet app/EInvoice.Cli.dll compare-rules old-package new-package invoice-a.xml invoice-b.xml
```

The command writes one JSON record per invoice, up to 1000 per invocation. Pass `--human` before the invoice paths for a readable summary. Records contain each package's standard, version and exact manifest SHA-256, the input hash, detected profile, outcomes and finding differences. Finding deltas are omitted if either validation is incomplete. A hash identifies the captured manifest and its declared asset hashes; the caller must independently trust the package source. Comparison currently loads unsigned manifests and does not provide signature authentication.

For date-based SDK selection, `RuleTimeline` accepts caller-provided publication, effective and retirement dates for exact profile identities. Effective dates are inclusive, retirement dates exclusive, and overlaps or uncovered dates fail. The selected package's captured manifest hash, version and exact registration are checked before returning it. Callers must supply authoritative dates and independently authenticate the packages; a manifest hash is not a signature.

For the versioned JSON input, issuance commands and self-contained portable packaging, consult `docs/erp-json-integration.md` and `docs/erp-distribution.md` in this archive or the source repository. Rule packages and PDF assets require separate provisioning. The new packaging and installer require successful integrated verification before release.

## Polish invoices

Run `python3 scripts/prepare-poland.py var/poland/fa3` once with internet access to obtain the pinned Ministry schemas. Then use `dotnet app/EInvoice.Cli.dll poland var/poland/fa3 validate invoice.xml` offline. See [Poland and KSeF](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/poland.md) for conversion, authentication and submission.

### Explain validation failures

Use `einvoice validate RULES VERSION invoice.xml --language=de --explain-amounts` or send XML to `POST /v1/invoices/validate?language=de&explainAmounts=true`. English is the default. The structured report retains the original rule ID, location and severity. Guidance includes an English or German explanation, a field path and the applicable business term or group when known.

Amounts are opt-in. BR-CO-10 through BR-CO-16 can include formula, operands, actual amount, expected amount, difference (actual minus expected), currency and XPath rounding. Missing data, unsupported mappings, multiple tax currencies and large operand sets suppress calculations. An empty trace never overrides the validator's decision. In isolated deployments the worker computes the trace.

For SDK callers use `DiagnosticGuidance.Report(result, "de")` and `InvoiceXml.ExplainCalculations(xml, result)` with the exact input that produced the result. See the [standalone MIT examples](../diagnostics/examples.md) for individual field mappings.

### Compare a portfolio before activating new rules

Create a UTF-8 list with one XML path per line, relative to the working directory. Keep the output in a dedicated private directory writable only by the operator. It contains invoice findings and trusted restart data. Use a single writer per directory.

```sh
einvoice compare-portfolio rules/old rules/new invoices.txt var/migration 2 0 0 5
```

The last four integers set parallelism (1–8), permitted new rejections, severity changes and new findings. Omit all four for one worker and zero tolerance. Exit 2 means a threshold was exceeded. Exit 3 means the comparison was incomplete, cancelled or empty. Read the exit status of the current invocation before using its summary. The JSON Lines, CSV and HTML reports preserve list order. Repeating a line deliberately counts another document. The summary records replay arguments, package hashes and totals by profile, syntax, change and rule.

Resume with the same command after interruption. Checkpoints apply only to matching input bytes, SDK build and both manifests. Delete checkpoints to force fresh validation. The comparison never activates a package. After signed activation or rollback, call `RulePortfolio.ActivationEvidence(outcome)` to correlate the selected package, authorization scope and sequence with the migration.

### A private offline rule cache

Obtain a permitted [offline bundle](erp-distribution.md), its independent SHA-256 and one or more runtime profile paths. For restricted distributions use the locally prepared bundle. For distributable bundles an HTTPS URL works in place of a local path. Keep the cache private and writable only by the installing account.

```bash
einvoice setup var/rules ./bundle.zip "$SHA256" profiles/runtime.json
einvoice doctor var/rules
einvoice validate var/rules invoice.xml
einvoice update var/rules ./next.zip "$NEXT_SHA256" profiles/runtime.json
einvoice validate var/rules invoice.xml --version="$RULE_VERSION"
einvoice rollback var/rules
```

The cache verifies package assets and locks manifest digests before switching. Multiple runtime profiles may follow the archive digest. Automatic selection checks syntax, specification, process policy and version. An ambiguous match stops the operation. Rollback rechecks the previous installation and can recover a missing directory from its cached archive. Keep archives and the lock file together. Signed production activation continues to require its own increasing authorization sequence.

For .NET, install `EInvoice.Validator.SDK` and construct `RuleCache` with a trusted package loader. For Docker, mount the selected verified package read-only at the configured rule root and pin its rule version and signed trust inputs. See the [integration guide](erp-json-integration.md).

### Review corrections on a copy

```bash
einvoice repair rules invoice.xml
einvoice repair rules invoice.xml "$SOURCE_SHA256" "$MANIFEST_SHA256" format corrected.xml
```

The first invocation returns the source digest, rule digest, proposed changes and review rules. Select only reviewed IDs from that plan, including dependencies. UBL line-extension totals support decimal whitespace normalization, copying a missing document currency attribute and reconciling the exact sum of line amounts for BR-CO-10. Tax, payment, signed documents and business decisions are excluded. The second invocation creates a new file only after validation succeeds. HTTP clients can POST the same original XML to `/v1/invoices/repair`, then repeat with `select`, `sourceSha256` and `manifestSha256`. Read the base64 candidate from `xml`. The optional .NET project exposes `InvoiceRepair.RunAsync` with a caller-provided validation function bound to the same rule snapshot.
