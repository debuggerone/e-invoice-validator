# France support contract for v1.0 LTS

[English](#integration-contract) · [Deutsch](#deutsch) · [Français](#français) · [Rule index](france-rule-inventory.md) · [CLI](france-cli-quickstart.md) · [HTTP](france-api-quickstart.md)

## Integration contract

Use the invoice, CDAR and reporting checks independently. Persist the original bytes, input digest, selected edition, profile, manifest and descriptor digests, assessment date, evidence references, outcome and findings. An error can be definitive even when another check lacks evidence. Keep those errors. Route an incomplete assessment for review. A successful XSD check establishes structure only. The French composite does not grant platform approval.

### Applicable editions and dates

The [DGFiP publication index](https://www.impots.gouv.fr/specifications-externes-b2b) separates the **December 2026 XP Z12-012** invoice and lifecycle specification (supplied Annex A/B revision 1.5) from **DGFiP 3.2**, published 30 April 2026. Use the latter for public exchange schemas and public status semantics (flow 6, annex 2.3). The authority supplies no CDAR XSD in that schema set. Keep the [FNFE 1.4.0.04 snapshot](https://github.com/fnfempe/France_RFE/tree/97ba0f3d4ef2abed5780e9490d5c3a2be832ab1d) for historical execution. Its executable rules remain a separate layer when running newer supplements.

Under the [DGFiP rollout calendar](https://www.impots.gouv.fr/professionnel/questions/partir-de-quand-suis-je-concerne-par-la-reforme-de-la-facturation), receipt starts on 1 September 2026 for in-scope businesses. Issuance and [e-reporting](https://www.impots.gouv.fr/sites/default/files/media/1_metier/2_professionnel/EV/2_gestion/290_facturation_electronique/faq---fe_je-decouvre-la-facturation-electronique.pdf#page=8) start on 1 September 2026 for large and intermediate-sized enterprises and 1 September 2027 for small, medium and micro enterprises. A publication date does not select a schema. Supply the actual transaction context, applicable reporting period and assessment date. In particular, keep the 1 September 2027 delivery-detail threshold independent of the invoice date. For a dated descriptor, both endpoints are inclusive. An absent or out-of-range assessment date leaves selection incomplete.

### Invoice and schema bindings

| Package or flow | Syntax and exact selection | Execution |
| --- | --- | --- |
| FNFE EN 16931 | CII D22B, UBL 2.1 Invoice or CreditNote, `urn:cen.eu:en16931:2017` | Syntax XSD, EN rule transform, French transform |
| FNFE EXTENDED-CTC-FR | Same three roots, `urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr` | Syntax XSD, extended transform, French transform |
| FNFE Factur-X and the selected 1.10 composite | CII only. BASIC WL uses `urn:factur-x.eu:1p0:basicwl`, EN 16931 uses the ID above, EXTENDED uses `urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended` | Use the profile-specific schema and transform, then the historical French layer. MINIMUM and BASIC have separate Factur-X validation outside this composite. |
| DGFiP flow 1 | CII D22B `base-cii` / `full-cii`, UBL 2.1 Invoice `base-invoice` / `full-invoice`, CreditNote `base-creditnote` / `full-creditnote` | Use the [pinned entry points](../scripts/prepare-france-exchange-schema.py) for the selected root. No conversion between BASE and FULL. |
| FNFE CDAR | D22B CrossDomainAcknowledgementAndResponse, `urn.cpro.gouv.fr:1p0:CDV:invoice` or `urn.cpro.gouv.fr:1p0:CDV:einvoicingF2` | CDAR schema and rule transform, then selected lifecycle checks |
| DGFiP flow 10 | Unqualified `Report`, variant `ereporting`, entry `ereporting.xsd` | Use the five pinned schemas. Apply transaction or payment checks separately. |

MAP-15 names `urn.cpro.gouv.fr:1p0:einvoicingextract#Base` and `urn.cpro.gouv.fr:1p0:einvoicingextract#Full`. An extract ID alone cannot establish the archive edition and syntax. Record verified IDs with `--document-identifier`. The loader compares document and configured process IDs exactly. If a binding is unavailable, the operator can explicitly select a verified DGFiP invoice descriptor with `WithExplicitDgfipSchemaSelection()`. This cannot override a conflicting binding, date or root. The default typed path remains incomplete. The generic schema-only CLI is also available.

### Trust and upstream materials

Authenticate the historical manifest with a trusted SHA-256 or a signature and external public key. An arbitrary hash shipped alongside the same package is insufficient. Verify the pinned Factur-X composite digest and the separate schema, currency and code-list descriptors. Reject a malformed descriptor, duplicate properties, missing dependencies, asset substitutions, hash mismatches and unrecognized DGFiP inventories on load. A trusted custom manifest attests to the selected bytes. It cannot prove the publisher included every applicable rule. Missing business evidence or an unmatched profile cannot trigger a fallback to a different edition.

Keep the AFNOR PDF, ZIP, examples and extracted lists private. Preserve FNFE notices. The [package inventory](france-package-evidence-integration.md) and [per-asset notices](france-upstream-invoice-notices.md) distinguish source hashes, embedded notices and unidentified terms. No redistribution permission is inferred from silence. Reproduce historical packages only within the applicable rights.

### Supported decisions and residual gaps

| Area | Supported decision | When to retain an incomplete result or seek external evidence |
| --- | --- | --- |
| Invoice identity and content | Check identifier, calendar date, type, parties, endpoints, note subjects, legal mentions and mapped cardinalities in the selected syntax. Keep independent errors when other fields are ambiguous. | Registration activity, tax treatment, legal purpose and directory membership require [authenticated facts](france-external-facts-integration.md). XML alone cannot establish them. |
| Lines, tax and totals | Check prices, allowances, charges, taxable bases, VAT categories, currencies, totals, payment instructions and rounding. | Preserve [currency, classification and conflicting formula cases](france-totals-rule-status.md). Require applicable versioned lists and precision tables. A syntactically valid code alone proves no membership. |
| Credits and groups | Check prior references, signs and grouped amounts. Use source-bound allocation for unit documents. | Require the prior document, matched lines, UBL gross amounts and [allocation decisions](france-grouped-inverse-allocation.md) where applicable. Do not invent missing group assignments. |
| CDAR | Bind referenced documents and dates, subject-specific status, sender and recipient schemes and roles, reasons, timestamps and transitions. Format 204 accepts hours 00–23 and minutes and seconds 00–59. | Require trusted reason lists, platform direction, prior events, party policy and transition graph for the exact document. A CET/Paris disagreement remains incomplete. A status code alone cannot prove delivery. |
| Chorus Pro | Apply B2G mandatory identifiers, dates, amounts, service and order alternatives, endpoint suffixes and refusal context. Use the exact 14-digit buyer SIRET and ordinal service codes. | Supply current buyer directory facts. A duplicate order ID or mixed XML content cannot establish a unique order. A stale, malformed or mismatched key cannot impose directory obligations. The SDK performs no live lookup. |
| Reporting | Generate individual or aggregate transaction and payment candidates. Check transmission, date, tax, reference and list rules with the selected schema. Preserve mapped notes, delivery fields, price adjustments and VAT breakdowns. | Supply reporting periods, prior transmissions, EUR VAT, registration, business context and trusted lists. The invoice report builder refuses text overflow. [Unsupported fields](france-ordinary-reporting-map-integration.md) produce findings. Low-level text helpers and flow 1 projections may shorten fields under the mapping rules. Keep the source. |
| External operations | Return diagnostics and candidate documents to the integrating system. | Directory synchronization, platform accreditation, submission, receipt, legal deadlines, archiving and independent certification belong to the operator. |

The [rule inventory](france-rule-inventory.md) distinguishes shared, national, lifecycle and flow 10 identifiers. [Partial rules](france-partial-rules-integration.md) and the [historical flow 10 comparison](france-reporting-14-inventory.md) record source conflicts and evidence-dependent decisions. Independent conformance evidence remains under [#129](https://github.com/debuggerone/e-invoice-validator/issues/129) and the [release gates](https://github.com/debuggerone/e-invoice-validator/issues/126).

### Maintenance

For the designated v1.0 enterprise LTS release, the 60-month maintenance period starts on its published release date. It covers security fixes, critical corrections and applicable regulatory updates for the supported French SDK paths, including necessary backports. Record the exact start and end dates at designation under [#111](https://github.com/debuggerone/e-invoice-validator/issues/111). Rule versions change independently of the SDK. Pin new digests, replay the same corpus against both editions, review changed verdicts, retain the previous package where permitted and roll back using its trusted identity. Never silently substitute rules in an existing deployment.

## Deutsch

Für Rechnungen und CDAR gilt im beschriebenen Umfang XP Z12-012 vom Dezember 2026. Für den öffentlichen Datenaustausch gilt DGFiP 3.2 vom 30. April 2026. FNFE 1.4.0.04 bleibt die historische ausführbare Basis. Der Empfang beginnt für betroffene Unternehmen am 1. September 2026. Ausstellung und Meldung beginnen für große und mittelgroße Unternehmen der französischen Kategorie ETI an diesem Tag, für KMU und Kleinstunternehmen am 1. September 2027.

Profil, Syntax, Prüftag und authentisierte Paketversion getrennt festlegen. Fehlen Verzeichnisdaten, Vorgängerbelege, Statusverlauf oder Zuordnungen, bleibt die betroffene Prüfung offen. Unabhängige Fehler bleiben sichtbar. Die Berichtserstellung lehnt zu lange Texte ab. Übermittlung und Plattformzulassung liegen beim Betreiber. Für die ausgewiesene LTS-Version gelten ab Veröffentlichung 60 Monate Sicherheits-, Fehler- und regulatorische Pflege im oben abgegrenzten Umfang. Die englischen Tabellen enthalten die verbindlichen technischen Details.

## Français

Pour les factures et les messages CDAR, le périmètre décrit repose sur la norme XP Z12-012 de décembre 2026. Les échanges publics utilisent les spécifications DGFiP 3.2 du 30 avril 2026. FNFE 1.4.0.04 reste la base exécutable historique. La réception concerne les entreprises assujetties dès le 1er septembre 2026. L’émission et la transmission des données commencent à cette date pour les grandes entreprises et les ETI, puis le 1er septembre 2027 pour les PME et les microentreprises.

Sélectionner séparément le profil, la syntaxe, la date de contrôle et la version authentifiée du paquet. En l’absence de données d’annuaire, de factures antérieures, d’historique des statuts ou de décisions de répartition, le contrôle concerné reste incomplet. Les autres erreurs restent visibles. La génération du rapport refuse les textes trop longs. L’opérateur assure la transmission et les démarches d’agrément. La version LTS désignée bénéficie de 60 mois de maintenance de sécurité, de corrections critiques et de mises à jour réglementaires dans le périmètre défini ci-dessus. Les tableaux anglais font référence pour les détails techniques.

## December public platform update

Use [the 3.3 selection guide](lts/2026-12/france.md) for DGFiP 3.3 F1 UBL and public F10.
The historical default remains 3.2. The two CII 3.3 packages lack required imports.
