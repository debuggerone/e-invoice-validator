# ZUGFeRD 2.6.0 / Factur-X 1.10.0: comparison with 2.5.2

Review date: 2026-12-10. This is a source inventory, not a conformance claim. The two German original ZIPs were supplied privately by the operator. They and the extracted documents remain in ignored project-local or operator-private `var/` directories; no upstream artifacts or examples are included here. SHA-256 identifies the inputs; it does not authenticate their publisher.

| Input | SHA-256 |
| --- | --- |
| `ZUGFeRD_2.6.0_DE.zip` | `9d0ef87845a3cf5b710bfb0cbb10406e7412d417e95c05bad3d15cbaf3b8fd9e` |
| `ZUGFeRD_2.5.2_DE.zip` | `4d35c28b486de495b9db58581b1e5b5e38eeaf83b409e813bd8fe1ace7f7d72e` |
| 2.6 ZIP, `Dokumentation/0_FACTUR-X 1.10.0 DE.pdf` | `03c4e49f6eacdb5d75847d74c0a7ee2e156789c9682e852c17a9bb5ca9b473d1` |
| 2.5.2 ZIP, `Dokumentation/0_FACTUR-X 1.09.2 DE.pdf` | `e1a14c32d68314eb6bda685c93fefff82fec663dbd85d23670460363abcdf4fd` |

The 1.10 main PDF states an effective date of 4 January 2027 (p. 2); its version history is dated 8 December 2026 (p. 57). The main document states Apache 2.0 terms in its disclaimer, while its footer says all rights reserved; the technical appendices also identify their copyright holders. These statements do not establish redistribution rights for every ZIP component, stylesheet, schema, example or referenced standard. Component-level licensing and permission remain open; do not infer package-wide redistribution authorization from this review.

## Profiles and changes

- The 2.6 main specification (p. 2, pp. 10–11 and §7) still names the five genuine profiles MINIMUM, BASIC WL, BASIC, EN16931/COMFORT and EXTENDED, plus XRECHNUNG as a reference profile. Its BT-24 table retains the familiar five identifiers. The ZIP has five profile-specific XSD/XSLT trees and five technical appendices, not a sixth independently packaged profile.
- EXTENDED-CTC-FR is described as a French subset of EXTENDED (main PDF pp. 4, 10–11); EXTENDED-B2B-FR is also discussed in the profile description. These names already appear in the 1.09.2 specification; this inventory does **not** establish them as new 2.6 profiles or as separate BT-24 registrations. Assess their French requirements separately before adding support.
- The 2.6 ZIP labels the MINIMUM and BASIC-WL example folders as no longer supported. The main PDF (Appendix 2, package contents, p. 66) specifically says those **examples** are no longer maintained and are retained for historical reasons. Both profiles still have schemas, stylesheets, technical appendices and BT-24 values in the package. Do not equate example status with removal of profile validation support.
- The syntax baseline changes from CII D22B in 2.5.2 to D25A-1 in 2.6; the main 1.10 PDF describes its intended backward compatibility and highlights receiver interoperability with older D16B for multiple preceding-invoice references (pp. 3–4). This is an upstream assertion, not a compatibility result from this project. The package also contains D25A-1 XSDs, replacing the D22B tree.
- The 1.10 version history (p. 57) changes `ApplicableHeaderTradeDelivery` cardinality to 0..1 for all profiles. EXTENDED changes include optional line settlement for group/information sublines; multiple gross/net price groups and type codes for price changes; effective net prices; VAT-inclusive prices and amounts; new or adjusted rules including BR-FXEXT-13–16, BR-FXEXT-CO-32, BR-FXEXT-BR-26 and informational BR-FXEXT-18–26. Negative item gross/net prices are allowed. The same entry updates hybrid-document guidance and accepts both `text/xml` and `application/xml` for embedded invoice XML.
- The code-list workbook changes from EN16931 v17b, dated in its filename as used from 2026-05-15, to v18, used from 2026-11-15. All five principal XSLT files differ in SHA-256. Schema inventories contain 85 XSD, 5 XSLT, 5 Schematron, 10 XML and 5 spreadsheets in 2.5.2 versus 84 XSD and the same counts of the other listed types in 2.6; counts alone do not describe semantic changes.

## Integration and regression work

The existing `scripts/import-zugferd.py` and the portable 2.5.2 manifest pin the archive, version, paths and five profile assets; they must not be relabelled as 2.6. Add a separately pinned and licensed 2.6 package with exact transitive dependencies and explicit version selection. Because BT-24 identifiers are reused, the document identifier alone does not distinguish the rule release.

Before claiming support, compare profile schemas, Schematron assertions and severity changes, code-list contents and XSLT resource dependencies. Run isolated CI with authorized private 2.6 and 2.5.2 inputs and project-authored positive and negative witnesses for each profile, including D16B/D22B/D25A-1 compatibility, multiple invoice references, changed delivery/line cardinalities, EXTENDED price-change and VAT-inclusive scenarios, negative prices and corresponding severities. Exercise both MIME types and hybrid metadata, profile/version dispatch, historical MINIMUM/BASIC-WL handling and rollback to 2.5.2. Independently evaluate XRECHNUNG and French subsets; do not assume EXTENDED validation alone proves national conformance.

No local invoice validation, build or test was run for this review. No upstream example was republished; directory names, documentation and file hashes are evidence of package contents only.
