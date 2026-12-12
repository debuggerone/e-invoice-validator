# French package evidence and integration

This is an inventory of the assets and changes in this worktree, not a conformance claim or permission to redistribute upstream files. The operator must authenticate each descriptor or manifest independently and determine applicability and licensing for the intended use.

See [the invoice asset notice inventory](france-upstream-invoice-notices.md) for per-file Factur-X 1.10 and DGFiP 3.2 hashes and embedded notice findings.

| Asset family | Identified source and scope | License and remaining provenance |
| --- | --- | --- |
| AFNOR 1.5 selected code lists | The local extractor records the caller-verified supplied annex archive digest and produces a separately authenticated private descriptor. | Licensed material stays outside Git. Selected lists are not a complete code-list or version inventory; the digest does not establish dates, authenticity or usage rights. |
| DGFiP v3.2 F1 BASE/FULL CII and UBL, and e-reporting schemas | `prepare-france-exchange-schema.py` pins the DGFiP v3.2 archive and records its SHA-256 in newly prepared descriptors, alongside asset hashes, root and schema entry. The e-reporting schema is v3.2; its root alone does not identify a reporting subtype. | Descriptor metadata points to the release and its terms; per-asset licensing, exact profile bindings and legal applicability dates remain to be verified independently. The pinned reporting version now requires the archive identity; older reporting descriptors without it must be regenerated and independently approved. |
| FNFE historical invoice and CDAR packages | The preparers pin FNFE release 1.4.0.04 archive bytes and record per-asset hashes and profile steps in the manifests. Historical invoice packages include base and French layers; CDAR includes its D22B schema and French stylesheet. | The FNFE repository is Apache-2.0; imported assets can have separate notices and terms. Per-asset redistribution rights and current applicability remain unverified. These assets do not establish AFNOR 1.5 coverage. |
| Factur-X 1.10 partial French composite | The pinned manifest combines Factur-X assets from the repository source index with historical FNFE French stylesheets for three CII profiles. | See `resources/facturx-1.10.0/source-index.json` and upstream notices; per-asset redistribution is not established. It is partial and has no UBL or current full French rule baseline. |
| Current AFNOR 1.5 schema and rules | The supplied annex archive was inventoried without a complete executable XSD or rule set. | Provenance, licensing, exact per-profile syntax bindings and complete independently verified bundles remain outstanding; historical packages cannot fill that gap. |

`FrenchExchangeSchemaValidator.CheckReporting` now requires a descriptor authenticated through `Load`, just as typed invoice and CDAR schema selection does. The generic `Check` remains a schema-only check for explicit in-memory settings. `SourceArchiveSha256`, when present, is an authenticated descriptor assertion; it is not a publisher signature or proof of the asset derivation. The loader still verifies each captured asset hash. Reporting root matching does not establish flow applicability.

For `DGFiP-3.2-ereporting`, loading additionally pins the archive digest and exact five XSD paths and digests, the `ereporting.xsd` entry and `Report` root, and excludes aliases and schema preloads. A missing, altered or extra asset fails before use; each actual file is then captured and hashed. This inventory identifies the locally reviewed archive and does not authenticate the publisher, settle licensing or establish applicability to a reporting flow. Other descriptor versions are caller-approved selections and do not inherit this specific inventory guarantee.

The following reporting files occur under `3- XSD_v3.2/1 - E-reporting/` in the pinned DGFiP archive. No applicable license terms or copyright notices have been identified in these files or the supplied archive. The schema preparation records this finding as provenance metadata; identifying a license is not a prerequisite for schema validation. Contributions identifying applicable terms, with a source reference, are welcome. This finding does not itself grant redistribution rights.

| File | SHA-256 | In-file license notice |
| --- | --- | --- |
| `ereporting.xsd` | `b6e355094f08e9d90dd6bfaed42319ef490f4dc1a11b1b6b7473b9c35b27d546` | None found |
| `parametre.xsd` | `5971f3f2080e7057a4034121703ebdf403dda0d8f0e41e33987dc432c8671bad` | None found |
| `payment.xsd` | `bf41d73aad46efdf8a26699f6dc7777f54051d8795f85faf1272cd2095b9a048` | None found |
| `report.xsd` | `059cea2615bca67b07df167d3e5b65d8658477f8a12a8723d3fc227f35cb8403` | None found |
| `transaction.xsd` | `ab5139608ec5754227c37b471cdec3b7434dcb21340d9b8c8d98bfc60e6ec841` | None found |

The portable loader requires a trusted manifest hash or signature for every `france-invoice` or `france-cdar` package except the existing exact pinned partial composite. It rejects duplicate properties in French manifests, including nested objects. This authenticates captured identities and checks declared assets; it does not establish that arbitrary caller-approved future manifests contain every necessary rule or are legally applicable. The specific historical layer checks and exact pinned composite remain in force. A caller must obtain trusted identities independently rather than accepting a digest from the package itself.

For historical `france-invoice` 1.4.0.04 profiles, the two stylesheet layers must have different verified SHA-256 values as well as different manifest keys. Aliasing the same stylesheet through a second key or file cannot satisfy the two-layer requirement. Distinct content alone does not prove that the correct base and French stylesheets were selected; the authenticated manifest must still be reviewed against the source.

The historical invoice preparer identifies the FNFE archive by commit `97ba0f3d4ef2abed5780e9490d5c3a2be832ab1d` and archive SHA-256 `8728ce11486d4aa6db24c6fd653ba0c655f0fc47f8d6f69b065f2922cc595467`. The [license at that commit](https://github.com/fnfempe/France_RFE/blob/97ba0f3d4ef2abed5780e9490d5c3a2be832ab1d/LICENSE) is Apache-2.0; this repository-level notice does not resolve any separate upstream terms embedded in individual schemas or stylesheets. The preparer records individual hashes and source links in its generated private manifest, which must be independently approved before use. This evidence does not establish the legal applicability of the historical package to the current edition.

For `france-invoice` 1.4.0.04, the loader accepts only the exact manifest bytes generated by the current preparers for seven historical selections: Factur-X BASIC-WL, EN 16931 and EXTENDED in CII; and EN 16931 and EXTENDED-CTC-FR in CII or UBL (the UBL packages include invoice and credit-note entries). The seven pinned hashes bind each selection's syntax, identifiers, schema, stylesheets and declared dependencies together. Every asset is subsequently captured and hash-checked. A modified manifest, even one changing only formatting or metadata, must not be used under this historical version; regenerate the original and independently authenticate its hash or signature. These pins do not make a historical package a current AFNOR 1.5 baseline or resolve separate asset licensing.

For `france-cdar` 1.4.0.04, the portable loader restricts profile IDs to the two identifiers registered by the historical preparer, and checks the pinned D22B entry, all thirteen schema dependencies and the French stylesheet by their SHA-256 values. It rejects stylesheet dependencies, schema preloads and severity overrides for this baseline. This narrows the allowed package to the reviewed original assets and their registered identities; it does not establish applicability to the current edition. The manifest still requires independent hash or signature authentication, and all referenced files are captured and verified.

For schema-only selection, the generated `FNFE-1.4.0.04-CDAR-D22B` descriptor is pinned by its exact SHA-256 `7974a151b3af81b19e03b2a42ff9c2e136866f5ee866c021b260aa8e58225e53`, binding the archive assertion, fourteen XSD hashes, entry, root and both registered historical profile identifiers. The loader also verifies each actual XSD and compiles its dependencies. The caller must independently authenticate the descriptor digest. Modifying the descriptor, including adding date or process restrictions, requires a separately named and independently reviewed selection; it cannot retain this pinned version label. The pinned descriptor itself does not establish a legal applicability period.

French composite smoke cases use actual historical packages because synthetic assets cannot satisfy those bindings. To prepare them locally, place the pinned FNFE archive at `var/ci/france-smoke/fnfe.zip`, then run:

```sh
python3 scripts/prepare-france-invoice-package.py en16931 var/ci/france-smoke/fnfe.zip var/ci/france-smoke/invoice
python3 scripts/prepare-france-extended-ctc-package.py ubl var/ci/france-smoke/fnfe.zip var/ci/france-smoke/invoice-ubl --profile en16931
python3 scripts/prepare-france-cdar-package.py var/ci/france-smoke/fnfe.zip var/ci/france-smoke/cdar
```

The preparers require new output directories and verify the source archive digest. The Build workflow downloads the pinned archive and prepares these packages before the smoke suite. The preparers write identical manifest bytes across platforms. The cases still use synthetic documents and independently selected synthetic exchange schemas; no FNFE assets are committed.

The DGFiP v3.2 preparer's invoice schema selections map to these entry files within `3- XSD_v3.2/2 - E-invoicing/` in the pinned archive:

| Selection | Syntax | Schema entry |
| --- | --- | --- |
| `base-cii` | CII | `F1_BASE_CII_D22B/uncefact/data/standard/F1BASE_CrossIndustryInvoice_100pD22B.xsd` |
| `full-cii` | CII | `F1_FULL_CII_D22B/uncefact/data/standard/F1FULL_CrossIndustryInvoice_100pD22B.xsd` |
| `base-invoice` | UBL Invoice | `F1_BASE_UBL_2.1/F1BASE_UBL-invoice-2.1.xsd` |
| `base-creditnote` | UBL CreditNote | `F1_BASE_UBL_2.1/F1BASE_UBL-CreditNote-2.1.xsd` |
| `full-invoice` | UBL Invoice | `F1_FULL_UBL_2.1/F1FULL_UBL_invoice-2.1.xsd` |
| `full-creditnote` | UBL CreditNote | `F1_FULL_UBL_2.1/F1FULL_UBL_CreditNote-2.1.xsd` |

These are archive entry and syntax bindings, not verified claims that a particular guideline identifier or legal effective date belongs to a schema. For an invoice selection, repeat `--document-identifier ID` only for exact profile identifiers independently approved for that schema and edition. The generated descriptor records those values and its printed hash must be independently authenticated. Without this option it remains usable for generic schema-only checks but is unbound for typed invoice checks. This option does not apply to the reporting schema. License terms for the DGFiP assets remain unresolved; the public archive URL and digest alone do not establish redistribution permission.

When no profile identifiers are available, an application that has explicitly selected the applicable BASE or FULL variant can call `WithExplicitDgfipSchemaSelection()` on the authenticated validator before `CheckInvoice`. This performs structural validation against that selected schema and retains syntax, process and date restrictions. It does not infer a profile binding; the caller selects the applicable variant. If the descriptor contains profile identifiers, those identifiers remain enforced even with explicit selection.

When a descriptor uses one of those six `DGFiP-3.2-*` invoice version labels, loading pins the archive digest, complete sorted path-and-SHA-256 inventory, schema entry, document root and the required UBL preload and alias configuration. The inventory contains 54 XSDs for each CII variant and 16 for each UBL variant. This prevents a caller-approved descriptor with a historical version label from silently changing the selected assets or syntax. Profile identifiers, process restrictions and applicability dates remain separately authenticated operator assertions; the asset inventory does not establish them. Older descriptors for these labels without the archive digest must be regenerated and independently approved.

The v3.2 archive's invoice semantic annex 1 describes the BASE and FULL columns as the startup and target data trajectories. It maps the business-process field to `cbc:ProfileID` in UBL and `BusinessProcessSpecifiedDocumentContextParameter/ID` in CII, but that mapping alone does not bind a particular process or document-profile identifier to either XSD. The loader reserves the `DGFiP-3.2-` version namespace for its seven known selections and requires the exact published archive URL; an unknown suffix or different source is rejected. This records the expected source assertion but does not authenticate the publisher or settle legal rights.

The same archive's semantic annex names the invoice guideline fields (`cbc:CustomizationID` for UBL and `GuidelineSpecifiedDocumentContextParameter/ID` for CII). A search of the annex and invoice XSDs did not establish identifier values for the BASE or FULL trajectories. Therefore the six variants must not infer a guideline identifier from their file names; `--document-identifier` remains an explicit independently approved input.

The selected code-list checker leaves VAT category, exemption and CII due-date list checks incomplete when the relevant tax type is duplicated or structurally ambiguous; independently identifiable violations remain visible. An absent type retains the existing unqualified VAT interpretation. Schema validation and remaining list coverage are separate.

Coordinator integration: invoke `SmokeCases.France.FrenchPackageEvidenceCases.Run(CheckFrench);` in `tests/Smoke/Program.cs` next to the other French smoke cases. Integrate the behavior and inventory above into `docs/france-e-invoicing.md` as appropriate. Review callers that construct reporting schemas in memory: use an authenticated descriptor through `Load` for `CheckReporting`, composites and builders, or use generic `Check` for schema-only work. Re-prepare and independently approve DGFiP descriptors if archive identity is needed; existing trusted descriptor hashes do not change until regenerated. No shared composite, test runner, or grouped invoice mapping file was edited here.

The prepared cases cover authenticated versus in-memory reporting selections, descriptor archive identity, untrusted and modified/missing package evidence, duplicate manifest properties, and CII/UBL ambiguous tax types with an independent error and an unambiguous VAT case. They are not wired into the runner and have not been executed. The coordinator must integrate them and run the applicable builds, tests and conformance checks. Complete rule-by-rule code-list coverage, trusted version dates, per-asset license evidence, authoritative schema/profile bindings, and complete current invoice, CDAR and reporting rule bundles remain open.
