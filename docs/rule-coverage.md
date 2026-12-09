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

The official EN16931 mutation tests can emit JSONL evidence via RULE_COVERAGE_EVIDENCE. They execute the stylesheet directly, so their `schematron-negative-confirmed` records are not sufficient for native pipeline coverage and do not mark inventory rows as covered. The inventory accepts `expected-negative-confirmed` only from a full native replay, keyed by standard, version, profile, syntax, full package-relative source path, digest and rule ID; mismatched identities are rejected. Untested rules stay not-assessed. Use a new empty evidence file for each run and retain the overall test exit status separately.

## Candidate replay packages

For the later CI replay, `scripts/prepare-en16931-package.py` combines the verified CEN EN 16931 1.3.17 stylesheet archives with the UBL 2.1 and CII D16B syntax schemas from the pinned KoSIT configuration. The package records each asset path, SHA-256, source and license information and registers the UBL invoice, credit note and CII syntax separately. The input archives must first be verified against `resources/rule-packages.lock.json`; the generated per-file hashes do not independently authenticate the input archives. KoSIT schema assets retain their upstream license terms.

The committed synthetic EN 16931, XRechnung and ZUGFeRD candidates include SHA-256 checksums. Their expected verdicts remain hypotheses pending profile-specific replay. A rejected candidate can fail at XML, profile or XSD level before reaching the intended business rule. The replay artifacts retain diagnostic stages and rule IDs; a verdict match alone does not establish targeted rule coverage or reference-validator parity.

Portable profiles declare XSD dependencies for their selected syntax and stylesheet dependencies per validation step. The loader restricts each resolver to those declared assets and rechecks file hashes. An asset's presence elsewhere in a package does not authorize an undeclared schema or stylesheet include.

## CEN rule-scoped cases and reference differences

The CEN release supplies 279 VEFA test sets with 1,140 input fragments across UBL Invoice, UBL CreditNote and CII. Each case declares whether a named rule should succeed or emit a warning or error. The source archive is pinned by commit, byte length and SHA-256 in `tests/Conformance/cen-rule-corpus.lock.json`. The official-assets job extracts the cases privately, runs the matching CEN stylesheet and compares the stated expectations. The report retains the original test path, case index, expected rule and outcome, and any differing result. An input may intentionally omit fields outside that rule's scope. Whole-document acceptance is assessed separately by the native and independent validator comparisons. [CEN test sets](https://github.com/ConnectingEurope/eInvoicing-EN16931/tree/d0dea7300c2ad60d50af4a4f31e122fdbf7c0ed3/test)

For KoSIT, Mustang, Rust and Go comparisons, identify the invoice by SHA-256 and source path. The KoSIT CLI validates distinct fixture hashes together in a fresh JVM per group, with hash-based input names and a fresh isolated output directory. Each report is parsed separately and the aggregate exit count is checked; no validation result is reused across runs. Each summary distinguishes which validator accepted the input, the first affected XML or schema stage, differences in diagnostics and multiplicity, and operational errors. A difference with an alternative engine requires review of the profile, rule version, official fixture expectation and the applicable rule before assigning a defect. The CI artifacts retain the comparison summaries. Actual differences, their disposition and rerun evidence belong to #81.

For KoSIT CVD 2026-08-31, the mandatory vehicle classification uses `listID="CVD"`, while the pinned CEN BR-CL-13 classification scheme list does not contain `CVD`; the KoSIT scenario downgrades that finding to information. The CVD BR-CL-13 replay therefore requires a complete valid document with exactly one CVD classification and a separate `AA` classification: the only BR-CL-13 finding must point to the former. A separately generated negative changes only the second scheme to `INVALID-CVD-TEST` and must produce informational findings at both distinct locations. KoSIT must also reject the altered document with BR-TMP-CVD-01 at the changed node. The source documents and complete runtime results remain in the CI corpus; neither the unavoidable CVD finding nor an unrelated rule occurrence alone proves the second classification. KoSIT configuration: [XRechnung releases](https://github.com/itplr-kosit/validator-configuration-xrechnung/releases/tag/v2026-08-31).
