# EN 16931 CII — Issue #29 coverage matrix

Source: `tests/fixtures/en16931-cii/manifest.json`. This is a **fixture inventory**, not proof of rule coverage. The pinned Schematron/XSD inventory has not yet been reconciled with these witnesses.

| Fixture | Intended scenario | Layer | Expected result | Confirmed rule ID | Native replay | Coverage |
|---|---|---|---|---|---|---|
| missing-context.xml | Missing context and transaction | XSD | Invalid | — | Not run | Unverified |
| missing-document.xml | Missing document | XSD | Invalid | — | Not run | Unverified |
| missing-transaction.xml | Missing transaction | XSD | Invalid | — | Not run | Unverified |
| wrong-root.xml | Wrong root | XSD | Invalid | — | Not run | Unverified |
| wrong-namespace.xml | Wrong namespace | XSD | Invalid | — | Not run | Unverified |
| reference-candidate.xml | Positive reference candidate | XSD + Schematron | Unknown | — | Not run | Unverified |
| missing-invoice-id.xml | Missing invoice ID | Business rule / XSD TBD | Invalid | — | Not run | Unverified |
| missing-currency.xml | Missing currency | Business rule / XSD TBD | Invalid | — | Not run | Unverified |
| negative-payable.xml | Inconsistent payable amount | Business rule | Invalid | — | Not run | Unverified |
| incorrect-tax-total.xml | Incorrect tax total | Business rule | Invalid | — | Not run | Unverified |
| missing-seller-name.xml | Missing seller name | Business rule / XSD TBD | Invalid | — | Not run | Unverified |
| missing-buyer-name.xml | Missing buyer name | Business rule / XSD TBD | Invalid | — | Not run | Unverified |
| missing-issue-date.xml | Missing issue date | Business rule / XSD TBD | Invalid | — | Not run | Unverified |
| wrong-line-total.xml | Inconsistent line amount | Business rule | Invalid | — | Not run | Unverified |

## Counts

- 14 fixture candidates: 1 positive, 13 negative.
- 0 confirmed rule-ID mappings.
- 0 fixtures with confirmed native replay.
- Total applicable rules, missing rules, and percentage of rule coverage: **unknown** until the pinned versioned rule inventory is extracted and reconciled.
- These scenarios may overlap rules and some may fail XSD before Schematron; a candidate is **not** counted as a covered business rule without a native validation result matching its expected rule ID and severity.

## Remaining work

1. Resolve exact pinned EN 16931 CII XSD and Schematron entrypoints, version and hashes.
2. Extract all applicable active assertions with IDs and severities to a rule-level inventory.
3. Replay all fixtures and capture observed XSD failures and SVRL rule IDs.
4. Reconcile each rule to positive/negative witnesses and mark uncovered rules explicitly.
5. Generate missing rule-specific cases and update this matrix only with verified evidence.
