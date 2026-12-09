# Cross-profile validation corpus gap inventory — Issues #21–33

This file preserves the initial inventory snapshot. The [current cross-profile index](ISSUE-33-CROSS-PROFILE-INVENTORY.md) links the integrated manifests and per-scenario rule declarations. Test results are tracked in [#81](https://github.com/debuggerone/e-invoice-validator/issues/81).

Snapshot: 2026-12-09. Sources: issue tracker, open PR list, previously reported fixture counts; these counts are **not independently re-counted from each PR tree**. This inventory deliberately does not infer successful validation from the existence of XML.

| Issue | Scope | PR | Reported XML candidates | Rule-by-rule coverage verified | Native replay verified | Status |
|---|---|---|---|---|---|---|
| #21 | Peppol BIS Billing | #62 | 44 | No | No | Open |
| #22 | ZUGFeRD MINIMUM | #63 | 9 | No | No | Open |
| #23 | ZUGFeRD BASIC WL | #64 | 9 | No | No | Open |
| #24 | ZUGFeRD BASIC | #65 | 9 | No | No | Open |
| #25 | ZUGFeRD COMFORT | #66 | 9 | No | No | Open |
| #26 | ZUGFeRD EXTENDED | #67 | 9 | No | No | Open |
| #27 | EN16931 UBL Invoice | #68 | 9 | No | No | Open |
| #28 | EN16931 UBL CreditNote | #69 | 9 | No | No | Open |
| #29 | EN16931 CII | #70 | 14 | No | No | Open |
| #30 | XRechnung UBL Invoice | — | Not inventoried | No | No | Open |
| #31 | XRechnung UBL CreditNote | — | Not inventoried | No | No | Open |
| #32 | XRechnung CII | — | Not inventoried | No | No | Open |
| #33 | Remaining rulebooks | — | Not inventoried | No | No | Open |

## Outstanding tasks shared by every profile
1. Resolve the exact pinned rule bundle, XSD, Schematron, code lists, version, provenance and hashes.
2. Extract a rule-by-rule inventory (rule ID, severity, applicability and source).
3. Map existing XML witnesses to expected rule IDs and capture hashes.
4. Validate a positive baseline and each negative witness with the native SDK; record actual IDs, severity, XSD/Schematron outcomes.
5. Generate missing witnesses, including difficult and overlapping rule cases; update rule-level coverage and explicitly list unresolved IDs.
6. Reconcile test artifacts, CI replay, and coverage evidence before closing each issue.

## What is measurable now
- Reported candidates for #21–29: **121** (44 + seven batches of 9 for #22–28 + 14 for #29).
- #30–33: no fixture counts established by this inventory; this does not prove zero fixtures.
- 13 open issues (#21–33), each with six unchecked acceptance checklist items as of this snapshot.
- Total applicable rule count, unique rule coverage, remaining witness count, and completion percentage: **not established**. Counting candidates is not counting rules.
- Related upstream open work: #3 pinned rule assets, #4 reference comparison, #5 mutation/edge cases.

## Evidence standard
Only mark a rule covered when a fixture's expected and observed rule ID/severity match, with pinned source version and native validation evidence. Schema-negative fixtures do not automatically cover business-rule assertions.

## Next independent implementation
Implement a machine-readable profile-specific rule inventory for #29 using pinned source artifacts, then populate exact uncovered IDs; separately initiate #30–32. Do not infer coverage from the present summary table.
