# Issue #23 — ZUGFeRD/Factur-X 2.5.2 BASIC WL coverage audit

Historical pre-integration audit of `tests/Conformance/generated/zugferd-basic-wl/manifest.json`. These numbers describe that earlier snapshot, not the current rule corpus or current CI results. Issue #23 is closed; later evidence and remaining coverage limitations are tracked in #81 and `docs/rule-coverage.md`.

| Metric | Observed | Verification |
| --- | ---: | --- |
| Fixture candidates | 9 | Manifest entries; file presence must be checked in CI |
| Positive candidates | 1 | Not validated as conformant |
| Negative candidates | 8 | Expected failures unverified |
| Explicit target rule IDs | 0 | All `expectedRule` fields null |
| Confirmed rule coverage | 0 | No native validation evidence in manifest |
| Full rule inventory | Unknown | Requires pinned verified BASIC WL 2.5.2 rule bundle |

**Historical blockers at the time of this audit:** Obtain and pin the exact BASIC WL rule bundle with source hashes; extract profile-specific applicable rule IDs; run XSD and native rule validation for each candidate; verify severity and target rule; update the coverage matrix and identify missing cases. Do not count a synthetic seed as a passing positive test.

The historical candidate count must not be interpreted as measured rule coverage.
