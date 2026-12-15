# Security response runbook

Reports enter through GitHub private vulnerability reporting as linked from SECURITY.md. Repository maintainers restrict access to the advisory and never request real customer invoices for reproduction. Confirm receipt privately, identify affected component and versions, and document a provisional severity based on impact and exploit prerequisites. The deadlines below apply to designated stable lines.

1. Reproduce in a project-local isolated environment with synthetic data. Preserve evidence privately; do not post exploit details in public issues, workflow logs, commit messages, release notes, or artifacts before mitigation.
2. Record affected versions, attack surface, exploit prerequisites, confidentiality/integrity/availability impact and any uncertainty. Assign a provisional severity and reassess as evidence changes. If a third-party dependency is involved, coordinate privately with its maintainer and track affected transitive versions.
3. Prepare the smallest safe fix and a regression test, assess supported releases and mitigations, and verify packages and rules separately. Test the fix and upgrade path without using production data. Coordinate a publication date with the reporter where practical.
4. Release a patched version or document mitigation, publish a GitHub advisory with affected and fixed versions when appropriate, and disclose only information needed to protect users. Notify the upstream maintainer privately when relevant. Reassess open issues and dependency alerts.
5. For suspected signing or publishing credential compromise, suspend publication, revoke or rotate the affected credential with its issuer, identify the exposure window, independently compare artifact checksums and provenance, and issue an advisory if artifacts may be affected. A key rotation alone does not establish that previous artifacts are trustworthy.
6. Record the timeline, decisions, retest evidence and follow-up privately. Reopen or revise an advisory if the scope changes. Never claim an external review, response deadline or fixed vulnerability without evidence.

## Tabletop exercise, 2026-12-10

Scenario: a researcher privately reports a hypothetical oversized SVRL diagnostic that might exhaust a validation service. The maintainer verifies the private reporting setting, reproduces with synthetic output, records incomplete versus valid result and checks resource ceilings. A passing fix must be accompanied by a regression showing oversized output cannot return `Complete=true` and by release-package verification. The simulated advisory contains affected versions, mitigation and fixed version only after validation. If the scenario implicates a dependency, the upstream project is contacted privately; a compromised release token instead invokes step 5.

This is a tabletop, not an actual vulnerability report, penetration test or end-to-end reporter submission. On 2026-12-10 the GitHub API reported private vulnerability reporting enabled for this repository. A test advisory was not submitted, so reporter-side form delivery is not independently proven.

## Binding response for designated stable lines

These limits apply upon [designation](lts.md). For 0.x they are planning targets. Start the UTC clock at the earliest private receipt or internal discovery, including weekends. Record impact and exploit prerequisites, use CVSS base severity as a starting point and raise severity for active exploitation or systemic document-integrity risk. Treat uncertain high-impact reports as critical pending triage. Reclassification retains the original start time.

| Severity | Impact examples | Maximum elapsed time to verified remediation or effective mitigation |
| --- | --- | --- |
| Critical | System compromise, widespread unauthorized access | 72 hours |
| High | Significant data disclosure or invoice integrity failure | 14 calendar days |
| Medium | Constrained impact requiring special conditions | 30 calendar days |
| Low | Limited exposure with low impact | 90 calendar days |

On the single-maintainer 1.0.x line, the owner receives alerts directly, repeats escalation through a second notification channel, runs the regression suite and records verification evidence personally. Arrange cover during absences. The deadlines remain unchanged.

For staffed lines, page the on-call owner immediately for critical reports and the backup after one hour without acknowledgement. Escalate to the maintainer at half the deadline without an effective remedy, immediately for active exploitation or a predicted miss. Never wait for the monthly release. A second responder reproduces the original outcome with synthetic inputs, verifies the remedy on each affected line, checks unaffected operations and records the evidence. Stop the clock only when the verified fix or deployable mitigation is available and communicated to affected users. Track the permanent fix separately after mitigation. Record misses and corrective actions. Coordinate disclosure privately, publish affected versions, mitigation, fixed versions and retest outcome when safe.
