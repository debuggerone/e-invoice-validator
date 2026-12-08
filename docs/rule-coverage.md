# EN 16931 rule coverage (issue #5)

Inventory: upstream release validation-1.3.17, preprocessed UBL and CII Schematron assertions. Rows are unique assertion IDs per syntax; repeated contexts sharing an ID are not independently counted. UBL includes invoice and credit note; implemented does not imply both document types have a targeted test. Source: https://github.com/ConnectingEurope/eInvoicing-EN16931/tree/validation-1.3.17

| Syntax | Unique IDs | Targeted negative test implemented | Not targeted |
|---|---:|---:|---:|
| UBL | 981 | 32 | 949 |
| CII | 810 | 18 | 792 |

Full inventory: [rule-coverage.csv](../tests/Conformance/rule-coverage.csv). This is an implementation inventory, not measured execution coverage. Incidental failures and synthetic rules are not counted. CI status remains not-verified until the corresponding logs demonstrate the expected rule. This matrix does not inventory XRechnung CIUS, Peppol or Factur-X-specific assertions, XSD or profile routing; those must be tracked separately. No claim of complete EN 16931 test coverage is made.
