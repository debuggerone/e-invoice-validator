# EN 16931 rule coverage (issue #5)

Inventory: upstream release validation-1.3.17, preprocessed UBL and CII Schematron assertions. Rows are unique assertion IDs per syntax; repeated contexts sharing an ID are not independently counted. UBL includes invoice and credit note; implemented does not imply both document types have a targeted test. Source: https://github.com/ConnectingEurope/eInvoicing-EN16931/tree/validation-1.3.17

| Syntax | Unique IDs | Targeted negative test implemented | Not targeted |
|---|---:|---:|---:|
| UBL | 981 | 32 | 949 |
| CII | 810 | 18 | 792 |

Full inventory: [rule-coverage.csv](../tests/Conformance/rule-coverage.csv). This is an implementation inventory, not measured execution coverage. Incidental failures and synthetic rules are not counted. CI status remains not-verified until the corresponding logs demonstrate the expected rule. This matrix does not inventory XRechnung CIUS, Peppol or Factur-X-specific assertions, XSD or profile routing; those must be tracked separately. No claim of complete EN 16931 test coverage is made.

## Expanded profile inventory

CI now generates a separate per-profile, per-source, per-rule CSV from the verified EN16931, XRechnung and Peppol assets. The authorized ZUGFeRD workflow generates its own inventory across all five profiles. SHA-256 identifies each rule source; unresolved assertion IDs fail the inventory step. The generated inventories intentionally mark execution coverage as not-assessed. They are not proof that each rule has a targeted passing test. ZUGFeRD requires its authorized archive workflow; XSD and routing checks are outside the Schematron assertion inventory. The static EN16931 CSV remains the targeted-test planning matrix until the execution evidence is integrated.

## Targeted execution evidence

The official EN16931 mutation tests can emit JSONL evidence via RULE_COVERAGE_EVIDENCE. Each record is written only after the expected negative assertion is confirmed, and contains the fixture, test, rule ID, version, syntax and exact stylesheet digest. Invoke the inventory script with --evidence to merge evidence; mismatched rule identities or hashes are rejected. Untested rules stay not-assessed. This does not claim positive-path coverage or profile-specific execution coverage. Use a new empty evidence file for each run and retain the overall test exit status separately.
