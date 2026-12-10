# Rule-source extraction and open witness work: #23–33

This file preserves the initial inventory snapshot. The [current cross-profile index](ISSUE-33-CROSS-PROFILE-INVENTORY.md) links the integrated manifests and per-scenario rule declarations. Test results are tracked in [#81](https://github.com/debuggerone/e-invoice-validator/issues/81); the [rule coverage overview](../rule-coverage.md) distinguishes the newer execution artifacts from this historical planning snapshot.

This is static source metadata, not conformance evidence. The inventories under `inventories/` contain every extracted assertion occurrence and mark witness status `not established`. UBL Invoice and CreditNote have separate files but include the same conservative syntax-wide candidate set: a context may apply only to one document type. Counts below are occurrences, not demonstrated applicable rules or coverage. Run no rule or XML validator to obtain these inventories.

| Issue | Rule source and gap recorded in the initial snapshot | Initial proposed work |
|---|---|---|
| #23 BASIC WL | Byte-matched BASICWL assets and extracted rule inventory are recorded below. | Map its nine candidate fixtures and create remaining rule-specific pairs; do not infer IDs from EN 16931. |
| #24 BASIC | Byte-matched BASIC assets and extracted rule inventory are recorded below. | Classify each profile-specific witness; retain XSD-first failures separately. |
| #25 COMFORT | Byte-matched EN16931 profile assets and extracted rules are recorded below; its manifest identifier is the EN16931 identifier. | Map and create profile-specific rule witnesses. |
| #26 EXTENDED | Byte-matched EXTENDED assets and extracted rule inventory are recorded below. | Identify extension-specific cases independently of EN16931. |
| #27 EN16931 UBL Invoice | `en16931-ubl-invoice-1.3.17.json`: 981 candidate assertions. | Separate invoice-applicable contexts from credit-note-only contexts and map each remaining ID to a static positive and negative case. |
| #28 EN16931 UBL CreditNote | `en16931-ubl-creditnote-1.3.17.json`: 981 candidate assertions. | Separate credit-note contexts, especially credit-note type and line quantities; prepare and map both expected outcomes for every applicable ID. |
| #29 EN16931 CII | `en16931-cii-1.3.17.json`: 810 candidate assertions. | Reconcile source XSD variants and phases with the actual validator package, then map the 14 candidate files to target IDs and fill remaining cases. |
| #30 XRechnung UBL Invoice | `xrechnung-ubl-invoice-2026-08-31.json`: 1,056 emitted assertion nodes from both EN and XRechnung transforms. | Resolve `scenarios.xml` dispatch, invoice contexts, codelists and any dynamic SVRL IDs, then create profile-specific cases. |
| #31 XRechnung UBL CreditNote | `xrechnung-ubl-creditnote-2026-08-31.json`: same 1,056 syntax-wide candidates. | Resolve credit-note scenario and contexts; prepare document-type-specific rule cases. |
| #32 XRechnung CII | `xrechnung-cii-2026-08-31.json`: 880 emitted assertion nodes from both transforms. | Resolve scenario dispatch and code-list dependencies; map and add CII rule cases. |
| #33 Other rulebooks | No complete supported-rulebook and version matrix exists. | Derive it from actual SDK selection/configuration; add separate source, XSD and code-list inventories and witnesses for each supported profile. Do not equate this list with the whole product. |

## Specific source-level gaps and witness designs

- CEN CII and UBL assertions BR-CO-05, BR-CO-06, BR-CO-07 and BR-CO-08 have literal `true()` tests in the preprocessed source. CII BR-IP-09 and BR-IG-09 also do. A negative XML cannot cause those particular assertions to fail as written; record them as source-level unexercisable, and decide whether an independently specified implementation or upstream change is required. This observation does not establish anything about other assertions with similar IDs in other packages.
- For #27–29, design static pairs for BR-02 (document ID present/absent), BR-05 (invoice currency present/absent), BR-06 and BR-07 (seller/buyer name present/absent), BR-CO-10 (line net sum consistent/inconsistent), BR-CO-14 (VAT total consistent/inconsistent) and BR-CO-16 (payable total consistent/inconsistent). These are required designs, not claims that existing fixtures trigger the IDs. Some omissions may fail XSD first; isolate rule witnesses with schema-acceptable mutations where possible and record overlapping IDs.
- Include rounding boundary cases, multiple VAT categories, allowances and charges, tax accounting currency, negative credit-note quantities and overlapping assertions. Assign concrete target IDs from the applicable inventory when designing each case; source occurrence alone does not establish reachability.
- `tests/fixtures/en16931-cii/manifest.json` already describes candidates for missing IDs, currency and names, incorrect tax, line and payable totals. Their target IDs and schema outcomes remain unverified. Generated UBL baseline and mutations likewise have null target IDs and an unverified baseline.

## Provenance and limitations

CEN metadata derives from the preprocessed Schematron in the source ZIP for commit `d0dea7300c2ad60d50af4a4f31e122fdbf7c0ed3`, labelled 1.3.17 inside the source. Asset SHA-256 values are calculated during metadata capture; the ZIP is distinct from the locked downloadable release bundles and equivalence is not established. The CEN source XSD listing does not substitute for reconciling actual runtime schema entrypoints and external code lists. XRechnung metadata derives from the locked release archive and records its actual archive and asset digests; matching those to the lock and interpreting the scenario chain are separate tasks. XSLT literal SVRL nodes may not encompass dynamically generated assertions. No upstream source files are redistributed by these inventories.

Reproduce metadata capture with `python3 scripts/inventory-cen-source.py` and `python3 scripts/inventory-xrechnung-source.py` after obtaining the source archives at the paths specified in those scripts. Neither script runs a validator. Native replay and independent evidence belong to #81; no checkbox is completed solely by these partial inventories.

## FeRD profile inventories, byte-matched source copies

The four `zugferd-*-2.5.2.json` inventories were captured from the LandrixSoftware mirror at commit `8399f5459df34b2af9cae0d613870649b3f17a58`. Every one of the six assets per profile was read and its SHA-256 matched to the corresponding official archive-derived entry in the project's FeRD manifest: four XSD files, the profile XSLT and its code database. Each inventory records the official source, mirror path, commit and asset SHA-256, profile identifier, all literal SVRL assertion/report nodes and code-list IDs with entry counts. The copies remain under ignored `var/`; only extracted metadata is versioned.

| Issue | FeRD profile | Failed assertions with ID | Successful reports without ID | Code lists |
|---|---|---:|---:|---:|
| #23 | BASICWL | 278 | 59 | 21 |
| #24 | BASIC | 385 | 87 | 25 |
| #25 | EN16931 (COMFORT) | 433 | 194 | 33 |
| #26 | EXTENDED | 943 | 521 | 53 |

A successful report without an ID is retained with its template context and mode rather than assigned a fabricated identifier. The XSLT emits no severity flag for many nodes, which are recorded with null severity. These are source inventories, not claims that all branches are reachable or that any fixture passes. Per-ID positive and negative witnesses and the identification of schema-constrained and overlapping cases remain open. `scripts/inventory-zugferd-source.py` reconstructs the metadata from the matching local mirror assets and stored mirror tree, refusing a SHA mismatch.

## CEN upstream rule examples and KoSIT scenario selection

The three CEN inventories now link each matching rule ID to the upstream VEFA file path, file SHA-256, test ordinal and declared expectation. Source-defined positive and negative expectations both exist for 198 UBL Invoice IDs, 67 UBL CreditNote IDs and 2 CII IDs; these counts do not claim schema validity or successful execution. Rule entries without such links are the explicit remaining candidate list. CreditNote test expectations mention BR-CO-25, which is absent from the preprocessed UBL assertion inventory and requires investigation; it is retained in `upstream_unmapped_expectations`. XML examples remain in the ignored source ZIP, not the repository. Recreate these links by running `scripts/inventory-cen-witnesses.py` after `scripts/inventory-cen-source.py`.

Each XRechnung inventory now also records its exact standard (non-extension, non-CVD) KoSIT scenario, match expression, selected schema, ordered Schematron assets and report-level overrides. In this KoSIT release the embedded EN rules are labelled 1.3.16, whereas the CEN source examples above are from 1.3.17; no cross-version witness equivalence is assumed. The distinction between invoice and credit-note applicability of generic or union-matched templates, code-list contents and static profile witnesses still needs individual reconciliation.

## Per-ID static witness gap registers

Each profile now has a `*-rule-gaps.json` register generated by `scripts/inventory-profile-rule-gaps.py` from its source inventory and local fixture manifest. Every extracted source ID has its source contexts, applicability qualification, current reachability assessment, explicitly targeted local positive and negative XML candidates, separate upstream VEFA fragment references, pair status and specific remaining work. Untargeted baseline candidates and fixture IDs absent from the source inventory are listed separately, as are ID-less source reports. Local fixture targets are manifest declarations, not observed outcomes; snippets do not count as complete XML documents.

The generator determines root-specific UBL applicability only when each source context branch begins with an explicit document root; generic contexts and predicates remain open. Literal CEN `true()` assertions are recorded as unable to fail in that source. All other reachability remains to be determined. Profile transforms themselves establish which FeRD rules are present, not whether all their conditional branches are reachable. Completeness here is the documented static gap register over the extracted inventory, not completion of the witnesses or replay work.

## FeRD package inputs and initial presence witnesses

CI can now prepare all five FeRD profile packages either from the separately supplied original archive or from 30 technical mirror files pinned by commit and individually matched to the official asset SHA-256 lock. `scripts/prepare-zugferd-mirror-package.py` materializes the latter under project-local runtime data; it does not redistribute the upstream technical bytes. When the original ZIP is supplied, the 57 vendor examples are replayed and reported independently; when absent the report records them as unavailable and does not treat them as passed. The example inventory contains only source paths and hashes. The local archive and extracted original examples remain under ignored `var/`.

`scripts/materialize-zugferd-simple-witnesses.py` builds project-authored positive/negative rule candidates for relative element-presence predicates from the hash-matched XSLT and existing synthetic profile seeds. Current counts are 3 BASIC WL IDs, 11 each for BASIC and COMFORT, and 8 for EXTENDED. Each profile's `*-presence-adaptation-gaps.json` records every other rule ID and the reason this limited generator did not materialize it. Candidates are attached to the existing native FeRD suite with explicit target outcome and normalized severity. Their seeds, context activation and schema validity are not established; removal may be rejected by XSD before the named business rule. The remaining witness checkboxes are not complete.

For #27, `en16931-ubl-invoice-release-assets-1.3.17.json` separately captures hashes and assertion IDs from the locked official CEN release XSLT, together with the actual KoSIT UBL schema assets used by the package builder. The source/compiled ID comparison found UBL-SR-59 only in the release XSLT; it is now listed in the invoice gap register. Predicate equivalence, code-list coverage and invoice-specific applicability still require reconciliation.
