# French LTS review · 22 December 2026

The [DGFiP index](https://www.impots.gouv.fr/specifications-externes-b2b) published 3.3 and Chorus Pro 1.2 on 18 December. No universal effective or 3.2 withdrawal date was established. Recheck weekly and before switching each flow. The December 23 date is our triage deadline. Keep the [statutory calendar and date bounds](../../france-lts.md) separate. Supply the assessment date when using a dated descriptor.

| Private input | SHA-256 |
| --- | --- |
| DGFiP 3.2 | `cd8f6e817e37f329e6f62a35aa131b78a51379bec953445b774fa8adbaaa3862` |
| DGFiP 3.3 including Chorus Pro 1.2 | `fb3409c72ed61ff0346837dc6fa6dbec4f5c70f64f2e303970a87bd6b54c7be2` |
| [Chorus Pro companion](https://portail.chorus-pro.gouv.fr/aife_documentation?id=kb_article_view&sysparm_article=KB0011471) | `f8263ae7742fa15d4772b7a8dd65d5d0dc3da11462781752ab13529e6dbb9c4d` |
| XP Z12-012 1.5 A/B and examples | `5c2ecfbb142c6bac8685352c51f226b46efb1465d0c3c1b4b719dc33dece6f9c` |

No redistribution grant established. Retain private originals and pin the resulting descriptor digest independently.

## Explicit selection

```sh
python3 scripts/prepare-france-exchange-schema.py ereporting var/dgfip33.zip var/f10-33 --edition 3.3
```

For F1 use base-invoice, base-creditnote, full-invoice or full-creditnote with independently verified identifiers. All four UBL bindings retain the previous schema inventories. The two CII sets each lack the imported ReusableAggregateBusinessInformationEntity XSD. FULL also changes the directory spelling to unefact. Reject both until the publisher supplies a complete edition. No XML examples occur in either DGFiP ZIP. The two companion XML files are separate inputs.

For F10 the five public schemas include one changed file, transaction.xsd. The nested complete draft is excluded. Mandatory fields now include seller address, buyer with company ID and address, adjustment amounts and categories, net total, tax category, line quantity and unit, price with amount and base, and product. See the [annex delta](dgfip-delta.json) for exact IDs. The comparison groups normalized populated cells by business ID. Column moves and wording also count as changes.

## Lifecycle and B2G

F6 annex 2.4 retains all 311 indexed terms with 29 changed rows. Preserve the FNFE 1.4.0.04 CDAR D22B source separately. DGFiP supplies no replacement CDAR schema. Annex 7 adds G6.18 and G6.19 and keeps the 40 refusal rows unchanged. Do not infer a transition from a reason alone.

Keep the [57 Chorus checks](../../france-rule-inventory.md#chorus-pro-57) scoped to B2G. Chorus 1.2 distinguishes establishment and service routing, administrative corrections and refusal with a reason. Evaluate the SIRET, service code and commitment against actual directory evidence. XP Z12-012 A/B defines the invoice and lifecycle data. XP Z12-013 governs platform interfaces and -014 the business scenarios. Directory or platform events require external evidence. The [December annex replay](https://github.com/debuggerone/e-invoice-validator/actions/runs/49560638501) is separate from network interoperability.
