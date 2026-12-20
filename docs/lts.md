# Stable releases and enterprise maintenance

[Deutsch](wartung.md) · [Evidence and module matrix](release-evidence.md) · [Public contracts](api-compatibility.md) · [Release procedure](release.md)

**Current status.** The [1.0.x designation](lts-1.0.md) covers only the 17 original NuGet packages on the 1.0.x line for 60 months from publication. This policy defines the conditions for designation. A candidate, a passing test run and a major version number each carry no support entitlement on their own.

The [1.3.0 feature release](https://github.com/debuggerone/e-invoice-validator/issues/126#issuecomment-7763535636) ships 35 NuGet libraries as a coordinated set and the Docker image for self-hosting. It neither extends the existing LTS designation nor starts a new LTS term. No server deployment is approved. The [MIT diagnostics library](../diagnostics/README.md) is versioned and released independently.

## Designating a release

The maintainer can qualify a module separately once its entire runtime dependency chain qualifies for the same scope. Record the package, exact supported release line, rule families and editions, runtime/OS combinations, distribution channels, exclusions, start and end in the release decision. A combined SDK inherits every applicable dependency gate. The current workflow ships a coordinated set. A subset requires an explicit scoped build, graph, distribution and approval before publishing it separately.

A designated line receives security updates, critical defect fixes and required regulatory changes **for 60 calendar months**. Start at 00:00 UTC on the published designation date, end exclusive at 00:00 UTC on the corresponding date 60 months later (use the last day if absent). For example, 2027-03-01 through 2032-02-29 ends at 2032-03-01 00:00 UTC. A patch inherits the original dates. Publish end-of-support and migration reminders 12, 6 and 3 months before expiry. Consumers must apply the latest maintenance patch on their line.

The [1.0.x decision](lts-1.0.md) assigns all roles to one owner with documented continuity risk. For a staffed release line, name a primary and backup for security and releases with continuous alert coverage, a regulatory owner for every jurisdiction and a documentation owner. Fund build runners, artifact retention, licensed access, review and retests through expiry. Exercise emergency signing, credential recovery and backporting on every line. Record staffing cover, response drill results and budget approval. Suspend new designations if capacity lapses and escalate existing obligations immediately to the maintainer.

Runtime vendors maintain their own products. Require security-serviced runtime patches, including for self-contained distributions. Review vendor retirement dates quarterly. Publish a tested successor runtime and migration guide at least six months before retirement, with overlapping targets and consumer tests. Backport required fixes to the supported line. A runtime transition does not restart or shorten its term.

## Maintenance calendar

| When | Responsible action | Retained result |
| --- | --- | --- |
| On receipt, including weekends | On-call owner triages security reports, regulatory notices and signing incidents. Page the backup on missed acknowledgement. | Private UTC timeline, severity, affected lines and deadlines |
| Daily | Duty maintainer checks failed CI, private inbox, dependency alerts and impending deadlines. | Assigned action and due date for each new problem |
| Weekly | Regulatory owner checks official feeds, FeRD notification mail, manual downloads, code lists and transition dates. Maintainer reviews dependency changes and backport status. | Version, effective date, rights, digest and affected profiles, or dated no-change entry |
| Monthly | Release owner reviews open fixes, runs locked dependency and consumer upgrades, replays active rule sets and publishes necessary patches. | Per-line disposition, release notes, CI and rollback references |
| Quarterly | Operations runs a clean offline restore, rollback, incident drill and 24-hour endurance test. Check runtime retirement, signing expiry, translations and access rights. | Recovery times, raw metrics, exceptions and remediation owners |
| Annually and before designation | Maintainer renews staffing, security procedures, licensing, dependency choices and retention funding. | Signed capacity and scope decision |
| Each release or rule change | Rebuild evidence on the exact revision, compare old/new verdicts, verify signatures and installation, approve or hold. | Immutable decision and checksums |

Urgent security and statutory deadlines override the calendar. No scheduled task substitutes for a named owner.

## Regulatory changes and offline use

For every covered standard throughout the term, deliver the compatible rule update and necessary engine, schema or runtime backports before the mandatory effective date. If upstream timing threatens the deadline, escalate on discovery, disclose affected operations and provide safe transition guidance. Record publication, optional transition, mandatory use and withdrawal separately. Preserve prior bundles, loaders, signed manifests, inputs and outcomes for replay where redistribution and retention rights permit. Otherwise retain metadata, hashes and authorized reacquisition instructions. Never substitute a newer edition for a requested historical one.

Follow the [rule update process](rule-package-updates.md). Compare identical fixtures under both versions, explain new failures and severity changes, test each active software line, stage the verified bundle and retain the prior selection for rollback. Never roll back past a mandatory cutover or trust floor. Isolate affected traffic if no safe version exists. Keep private archives outside Git. Once provisioned, local document processing must work without cloud calls or license-server access. Evaluate replacing dependencies against equivalent correctness, conformance, security, throughput, memory, rights and lifecycle cost. Retain proven dependencies until comparative evidence supports replacement.

## Release decision

Require positive and negative witnesses per applicable rule, available official suites, reference comparisons, package compatibility, upgrade and recovery tests, component budgets, signed artifacts, checksums, reproducibility, SBOM, dependency and licensing review. Archive evidence outside expiring CI artifacts for the full term. For each absent reference or untestable rule document the exact scope, reason, alternative evidence, residual risk and decision. A failing applicable test blocks approval.

Apply component-specific security checks and interoperability tests to HTTP, PDF and transport where applicable. [Independent security reviews](https://github.com/debuggerone/e-invoice-validator/issues/103) are voluntary for all modules and optional for both stable and LTS releases. When available, record the revision, reviewer qualifications and independence, scope, findings, fixes and retests. Handle findings through the [security response process](security-response.md). Customer deployments are optional evidence, recorded with permission and without endorsement. Peppol Access Point certification and operator authorization are separate from transport tests and SDK qualification.

The maintainer makes the final decision after automation. Record each permitted exception with scope, risk, rationale, approval, expiry and corrective owner. Only claim an audit, conformance or certification when supported by evidence. Require synchronized German and English API references, examples, migration, architecture, diagnostics, operations, security, recovery, support and evidence before designation. Each country module also requires a local official language, including [French](france-lts.md#français) for France. English controls technical discrepancies. Review paired changes in the same revision.
