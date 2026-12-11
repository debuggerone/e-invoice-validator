# French partial-rule integration

`FrenchVatCategory15Supplement.CheckWithEvidence` accepts caller-authenticated VAT classifications for ambiguous tax groups in EXTENDED-CTC-FR and CII Factur-X EXTENDED. The evidence SHA-256 binds facts to the exact invoice bytes; it does not authenticate them. Evidence is used only where the mapped tax type is ambiguous. Missing, stale, unused, out-of-range or inapplicable facts leave the assessment incomplete. An explicit non-VAT tax type is not overridden. Independent category violations remain visible. Classification does not establish valid XML, mandatory tax-type presence, other VAT rules, or full profile conformance.

Indexes are zero-based in this order, preserving document order within each category: CII header `ApplicableTradeTax`, header allowance/charge `CategoryTradeTax`, line `ApplicableTradeTax`, then line allowance/charge `CategoryTradeTax`; UBL header tax-subtotal `TaxCategory`, header allowance/charge `TaxCategory`, line item `ClassifiedTaxCategory`, then line allowance/charge `TaxCategory`. The caller must classify the exact group selected by this ordering. Multiple CII transaction or header-settlement groups leave classification incomplete. Unknown profile applicability remains unresolved. Only the existing mapped paths are covered.

G1.16 numeric checks treat signed decimal zero as zero. Negative unit prices remain incomplete because the supplied rule and correction information conflict; precision and other independent errors are still checked.

The CDAR B2G refusal supplement also derives refusal-only B2G exclusivity from the two authenticated refusal lists. It applies the inference only to refusal and does not add the separate explanatory-note requirement of the explicitly enumerated reasons to other codes. Historical event and sender evidence remain necessary where the message does not establish them; missing lists do not establish exclusivity.

Coordinator integration after the newer main changes and modular architecture work: add an optional `FrenchVatCategory15Evidence` property to `FrenchInvoiceContext15Evidence` and pass it to `FrenchVatCategory15Supplement.CheckWithEvidence(xml, context?.<property>)` at the existing VAT category call in `French15CompositeValidator`. If CLI access is required, add a hash-bound evidence JSON option and populate that property using the existing context patterns. Register `FrenchVatCategoryEvidenceCases.Run(CheckFrench)`, `FrenchReportingSignedZeroCases.Run(CheckFrench)` and `FrenchCdarRefusalListCases.Run(CheckFrench)` in the smoke runner. The France module's wildcard includes the changed sources; regenerate and review umbrella type forwards for the new public evidence record under the modular architecture. No shared composite, runner or grouped mapping was changed here.

The cases are prepared but unexecuted. The private inventories still mark these entries partial:

- Invoice: BR-FR-03, BR-FR-15, BR-FR-19, BR-FR-BD-14, BR-FR-BDMAP-01, BR-FR-CO-12, BR-FR-MAP-11, BR-FR-MAP-13, BR-FR-MAP-16, BR-FR-MAP-21, BR-FR-MAP-22, BR-FR-MAP-30, BR-FR-MV-10, BR-FR-MVMAP-01 and BR-FR-MVMAP-02.
- CDAR: BR-FR-CDV-18, BR-FR-CDV-CL-02, BR-FR-CDV-CL-04 and BR-FR-CDV-CL-09.
- Reporting: G1.16 and G1.69.

These classifications include unresolved source conflicts, external evidence and mapping limitations. BR-FR-15 also requires the integration above and a remaining mapped-field audit. The inventories are static reviews and do not establish conformance. The main project already contains some fixes absent from this worktree; integrate against its current revision before reassessing them.
