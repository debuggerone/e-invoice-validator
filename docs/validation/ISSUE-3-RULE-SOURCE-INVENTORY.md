# Issue #3 — official rule-source inventory

Snapshot: 2026-12-09. This inventory documents declared metadata; it does **not** attest that downloaded bytes have been independently hash-verified or that rule coverage is complete.

## Locked official archives

Source: [`resources/rule-packages.lock.json`](../../resources/rule-packages.lock.json).

| Family | Version | Archive | Declared SHA-256 | Bytes | License declaration |
| --- | --- | --- | --- | ---: | --- |
| EN 16931 CII | validation-1.3.17 | en16931-cii-1.3.17.zip | `e5f3235824b6b38454b1d54cf3f14e01efb5b33971fbefc4e64997d0ef619e89` | 227817 | EUPL-1.2 |
| EN 16931 UBL | validation-1.3.17 | en16931-ubl-1.3.17.zip | `bf02a0e3f6cbe692a4a28e70be7bdcaded5612b4169b543e13d6cb4f33c29e92` | 2651001 | EUPL-1.2 |
| XRechnung | v2026-08-31 | xrechnung-3.0.2-validator-configuration-2026-08-31.zip | `2530cd107c414511c5d0462ec10f886910395abfca820db82e83d70bf01221a8` | 499607 | Mixed; review bundled notices |

Canonical download URLs are retained in the JSON lock, not duplicated here.

## Other known inputs

- ZUGFeRD/Factur-X 2.5.2: 30 declared profile assets across MINIMUM, BASIC WL, BASIC, EN 16931, EXTENDED, in `debuggerone/e-invoice-rules`; separate original archive metadata in `resources/zugferd/2.5.2/NOTICE.md`.
- Peppol BIS 3.0.22: two pinned Schematron sources in `debuggerone/e-invoice-rules`, with upstream Git commit and blob IDs; SHA-256 of those source bytes not established in the current inventory.
- Peppol 2026-Q4: `resources/CodeLists/Peppol/2026-Q4/ISO4217.txt` exists; official list parity is not established.
- Validator submodule `resources/validation-rules` points to `e1594ccd6eea36dbe12928b8e3ca8db53aa83c5f` in the previously inspected main-tree snapshot.

## Outstanding verification

- [ ] Fetch each locked archive and verify SHA-256 and size against the lock.
- [ ] Extract complete per-profile XSD, XSLT, Schematron and code-list inventories with source provenance and rule IDs.
- [ ] Verify Peppol source-byte SHA-256 and official code-list parity.
- [ ] Review upstream license notices, especially mixed-license XRechnung components.
- [ ] Prove offline reproducibility and CI fixture replay.

Package count, asset count, and rule count are different units and must not be added together as if they were distinct rules.

## Evidence and verification gates

The archive SHA-256 values above are *expected* hashes, not measured results. The workflow [Verify official rule package hashes](../../.github/workflows/verify-rule-package-hashes.yml) downloads the locked packages and produces `rule-package-hash-report`; mark the first outstanding checkbox only after its successful run and inspection of all three `PASS` lines. Workflow dispatch or a queued run is not proof.

For each profile, a future rule-level inventory must record: `family`, `version`, `profile`, `syntax`, `asset path`, `upstream source`, `SHA-256`, `rule ID`, `severity`, and `test fixture reference`. This table must distinguish missing, implemented, and verified coverage; a package lock alone is not rule-level coverage.

As of the latest check, workflow run [48210278922](https://github.com/debuggerone/e-invoice-validator/actions/runs/48210278922) was `queued`. No package-byte verification is claimed.
