# French partial-rule integration

`FrenchVatCategory15Supplement.CheckWithEvidence` accepts caller-authenticated VAT classifications for ambiguous tax groups in EXTENDED-CTC-FR and CII Factur-X EXTENDED. The evidence SHA-256 binds facts to the exact invoice bytes; it does not authenticate them. Evidence is used only where the mapped tax type is ambiguous. Missing, stale, unused, out-of-range or inapplicable facts leave the assessment incomplete. A contradictory explicit tax type is not overridden. Independent category violations remain visible. Classification does not establish valid XML, mandatory tax-type presence, other VAT rules, or full profile conformance.

Indexes are zero-based in this order, preserving document order within each category: CII header `ApplicableTradeTax`, header allowance/charge `CategoryTradeTax`, line `ApplicableTradeTax`, then line allowance/charge `CategoryTradeTax`; UBL header tax-subtotal `TaxCategory`, header allowance/charge `TaxCategory`, line item `ClassifiedTaxCategory`, then line allowance/charge `TaxCategory`. The caller must classify the exact group selected by this ordering. Duplicate CII transactions, header settlements or settlements within a line leave the result incomplete. Hash-bound evidence can still classify an indexed group in these containers, so independently established category errors remain visible. Explicit tax types that contradict the evidence cannot be overridden. Unknown profile applicability remains unresolved. Only the existing mapped paths are covered.

The listed rule mappings do not separately identify extended line-adjustment tax categories. The existing treatment of those categories is retained pending clarification of that scope.

G1.16 numeric checks treat signed decimal zero as zero. Negative unit prices remain incomplete with a rule-specific informational diagnostic because the supplied rule and correction information conflict; precision and other independent errors are still checked.

The CDAR B2G refusal supplement also derives refusal-only B2G exclusivity from the two authenticated refusal lists. It applies the inference only to refusal and does not add the separate explanatory-note requirement of the explicitly enumerated reasons to other codes. Historical event and sender evidence remain necessary where the message does not establish them; missing lists do not establish exclusivity.

The VAT evidence API is wired into the composite, CLI and smoke runner. The [integrated smoke matrix](https://github.com/debuggerone/e-invoice-validator/actions/runs/49556676589) passed on Windows and Linux with .NET 10 and 11.

The following cases retain evidence or source restrictions under the [LTS contract](france-lts.md).

- Invoice: BR-FR-03, BR-FR-15, BR-FR-19, BR-FR-BD-14, BR-FR-BDMAP-01, BR-FR-CO-12, BR-FR-MAP-11, BR-FR-MAP-13, BR-FR-MAP-16, BR-FR-MAP-21, BR-FR-MAP-22, BR-FR-MAP-30, BR-FR-MV-10, BR-FR-MVMAP-01 and BR-FR-MVMAP-02.
- CDAR: BR-FR-CDV-18, BR-FR-CDV-CL-02, BR-FR-CDV-CL-04 and BR-FR-CDV-CL-09.
- Reporting: G1.16 and G1.69.

These classifications include unresolved source conflicts, external evidence and mapping limitations. The inventories are static reviews and do not establish conformance.

## Interpreting the private annex replay

The replay uses the [47-example digest index](../resources/france/afnor-1.5-examples-index.json). Example numbers below are zero-based. The [expected outcomes](../tests/Conformance/france/annex_expectations.py) apply only to the indexed input bytes and named checks. Unexpected success, a different exit code or severity, or an additional finding fails the comparison.

| Examples | Focused check | Expected result and integration decision |
| --- | --- | --- |
| 0, 1, 7, 8 | CDAR recipient | The platform identity carries role DFH. The recipient list omits the role required by G7.55. Keep the CDV-CL-04 information finding and an incomplete outcome. Do not remove the recipient or infer a private recipient. |
| 11–15 | Single taxable entity | The seller is identified under scheme 0231. A listing does not prove that the declared representative VAT ID belongs to this entity. CO-15 remains incomplete until the caller authenticates the association and binds it to the input digest. |
| 27–35 | Grouped invoice | The originals have invoice tags on detail lines but lack them on group lines. MV-08 requires the prefix on every line. Retain the error. The UBL versions also lack a mapped gross amount, so their overall assessment is incomplete. |

For each grouped example, a separate synthetic control supplies the missing line prefixes. UBL controls use the corresponding CII group totals by line ID. The control must complete with zero issues. These mutations exercise a specific business rule and do not replace the originals or establish schema conformance. The UC13 comparison requires one explicit zero allowance per UBL detail and no CII price allowance. UBL carries its gross price in the allowance base. CII supplies a separate gross price element. Both views must preserve these source differences and agree on every other detail field, including the gross price basis.

Report expected rejections and incomplete assessments separately from assertion failures. A successful replay confirms that the software produced the specified decisions. It does not certify every sample as a valid invoice.
