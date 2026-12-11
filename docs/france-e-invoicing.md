# French electronic invoicing and lifecycle messages

`scripts/prepare-france-extended-ctc-package.py` also accepts `--profile en16931` to prepare the FNFE EN 16931 CII or UBL package, including the French business rules. UBL invoice and credit-note documents are registered separately. The France CI workflow prepares and exercises these packages as well as EXTENDED-CTC-FR.

French exchange-schema descriptors require an independently trusted SHA-256 and reject duplicate JSON object properties, including nested properties, before loading their verified schema assets.

When a schema is loaded from an authenticated descriptor, composite and generated-report results expose its SHA-256 identity. A validator constructed directly from in-memory settings has no descriptor identity and reports it as null.

SDK callers may use `French15CompositeValidator.CheckCdarWithSchema` to apply an explicitly selected trusted CDAR exchange schema to the same captured bytes as the lifecycle checks. `SelectedSchemaChecked` records a completed schema check; a schema rejection is retained even if another check is incomplete.

For invoices, SDK callers can supply an explicitly selected trusted exchange-schema validator to the `French15CompositeValidator` constructor. The schema checks the same captured bytes as the invoice supplements, and a completed schema rejection is retained even when other checks are incomplete.

The `france-1.5-invoice` CLI accepts the same paired `--schema=DIR --schema-sha256=SHA256` options for an explicitly selected local invoice schema package.

The `france-1.5-cdar` CLI accepts the paired options `--schema=DIR --schema-sha256=SHA256` for the same selected schema check; the directory contains `schema-definition.json` and the verified local schema assets.

For Chorus Pro, the focused checks also cover selected buyer and seller identifiers, reference lengths, payment conditions, contacts, field lengths and billing modes. Contract code `BC` is reported as incomplete because the supplied rule and field mapping specify conflicting codes. These are additional checks, not complete coverage of the Chorus Pro rules.

For buyer-specific directory requirements (CPRO-11–13), SDK callers can pass `FrenchChorusDirectoryEvidence` to `CheckInvoiceWithChorusDirectory`; the SIRET must match the invoice's unique buyer SIRET. CLI callers can use `--chorus-directory=PATH` with a JSON object such as `{"buyerSiret":"12345678900012","requiresServiceCode":true,"requiresPurchaseOrder":false,"requiresEither":false,"allowedServiceCodes":["ROUTE"]}`. Callers must obtain and authenticate the directory data. Missing or mismatched evidence leaves these checks incomplete.

Optional `buyerIsPublic`, `agentSiretActivity`, and `sellerSiretPrivacy` evidence supports the public-buyer, seller-agent registration and private-seller checks. The latter two are JSON objects keyed by the exact SIRET; absent evidence leaves the relevant check incomplete.

Optional `sellerIdentifierRegistryMatches` binds a registry-match boolean to `scheme:identifier` for foreign, RIDET and TAHITI seller identifiers. For EU and non-EU identifiers of exactly 18 characters the supplied rule and its descriptive identifier list conflict; the check reports that case as incomplete rather than guessing.

For UBL payment-account identifiers without an explicit scheme, optional `accountIsIban` evidence maps the exact account identifier to a boolean. Without a matching classification the IBAN-specific Chorus Pro checks remain incomplete; unrelated evidence is never applied to the account.

For an identified IBAN, the Chorus Pro check also validates the optional BIC's basic structure: eight characters for the business party, optionally followed by a three-character branch, with a two-letter country position. The structure follows [Swift's BIC policy](https://www2.swift.com/knowledgecentre/rest/v1/publications/bic_policy/_latest/bic_policy.pdf); it does not verify registration or current status in a BIC directory.

The reporting invoice fragment maps long invoice identifiers to the required 20-character representation, maps the specified overseas country codes and delivery-date VAT codes, and supplies required delivery-address placeholders. For a type 262 global-rebate credit note, callers supply the contract reference and billing-period start so the fragment can produce the required type 381 and reference fields. The document builder rejects two invoices for the same seller and issue year if their mapped identifiers collide. Historical uniqueness requires a separate check against earlier transmissions. The fragment still covers selected fields only.

The invoice composite checks changed child cardinalities for UBL order references and tax exchange rates and for CII header and line notes when their optional parent groups are present. It does not infer a requirement to create an absent optional group.

Delivery-address fields used by the business-context check are taken from the invoice. If caller-supplied address evidence conflicts with those XML fields, the check is incomplete instead of treating the supplied address as present in the invoice.

For service invoices where the seller has opted for VAT on debits, the invoice composite checks the applicable due-date code. The optional business-context fields `isServiceSupply` and `sellerOptedVatOnDebits` must be established by the caller; missing facts produce an incomplete check.

The central validation batch includes the private French reference examples and synthetic field-cardinality mutations, including missing detail-line quantity and net amount in each available invoice syntax. Those focused cases cover selected behaviors; they do not establish complete rule or legal coverage.

The invoice composite also checks that the payable amount equals the gross total less prepayments plus the declared rounding amount. Ambiguous or unrepresentable totals leave that calculation incomplete.

`FrenchInvoice15PaymentSupplement.Check` checks that each payment instruction has a means code (BR-49) and that a positive payable amount has a due date or payment terms (BR-CO-25). Date validity and code-list membership are separate checks; malformed or ambiguous inputs can leave the payment check incomplete.

For Factur-X BASIC-WL, the composite uses the explicitly supplied validation date for the transition described in the supplied standard. It accepts dates before September 2027 for this selected check, reports 1 September as an ambiguous boundary, and reports later dates as outside that stated transition. Without a date this check is incomplete; the standard also says the transition is subject to confirmation in the applicable texts.

French invoice-identifier length and character restrictions also apply to preceding invoice references, and document-type restrictions apply to their explicitly supplied types. A UBL group reference to the current invoice is not treated as a preceding invoice for the document-type check; when the current invoice identifier is missing, an ambiguous line reference remains incomplete.

For the French extended profile, the composite compares the line and invoice net totals with detail lines and document-level allowances, charges and CII logistics charges. Group and information lines are excluded from the sum; a conservative per-item tolerance avoids rejecting values allowed by either supplied historical syntax implementation.

The composite also uses `FrenchExtendedAdjustmentTotals15Supplement.Check` to compare declared document allowance and charge totals with their components (BR-FREXT-CO-11 and BR-FREXT-CO-12). The allowed difference is one cent per respective component; CII logistics service charges are included in the charge sum and count. Missing totals with components, ambiguous or unrepresentable values, conflicting currencies, and excessive component counts leave this focused check incomplete. An independently established difference is retained when the other total is incomplete. The check does not assess standard-profile totals or establish full invoice coverage.

Totals and payment validation remains incomplete. The current-edition composite still needs a complete profile-by-profile inventory and implementations for standard-profile line, allowance, charge, net, VAT and gross reconciliation (BR-CO-10–15); extended-profile VAT-total reconciliation (BR-CO-14) and the unresolved extended tolerance and missing-total cases; and credit-transfer accounts and card data (including BR-50, BR-51 and BR-61). Historical package diagnostics do not establish current-edition coverage. VAT breakdown and rate calculations, profile-specific payment representations, multi-seller and bidirectional totals, and selected schema/rule-package applicability also need a complete audit. The prepared regression cases have not been executed, and no conformance conclusion follows from these focused checks.

Reporting tax breakdowns map the French franchise exemption to category `Z` and remove its exemption code and text. If an exemption code has no text, the caller must supply its authenticated VATEX description through the reporting view; if only text is present, the reporting code is `NR`. Missing gross unit prices use the net unit price.

Reporting seller and buyer identifiers are checked against the supported French scheme codes and their length constraints; the builder does not silently infer an absent identifier scheme.

Reporting lines retain allowances and charges, with the required `ChargeIndicator` identifying each adjustment. Prices expressed per base quantity are converted to unit prices only when the units match and decimal division is exact; precision-losing conversions remain explicit errors.

Generated reporting amounts, quantities and unit prices enforce the applicable G1.14–G1.16 precision and position limits, counting a minus sign as a position. Net and gross unit prices cannot be negative; the mapped allowance-minus-charge adjustment can remain negative as specified by MAP-30.

`FrenchTransactionReporting15Validator.CheckNumbers` checks the same selected numeric fields in existing invoice and aggregated transaction reports. The transaction-check CLI includes these checks.

For G1.42, SDK callers may use `FrenchTransactionReporting15Validator.CheckDuplicates` with explicit seller-declaration context and a complete authenticated set of previously accepted seller invoice identities. The check compares the reported identifier, invoice year and seller SIREN, and detects duplicates within the submitted report. Missing history or ambiguous identities leave the assessment incomplete. Callers must also ensure the historical lookup and submission are atomic; this method does not query or update a registry.

`FrenchTransactionReporting15Composite.Check` combines the available transmission, timing, transaction, date, number, reference and duplicate checks on a captured input with a SHA-256 identity. Its outcome is `rejected` for established rule errors or `incomplete` otherwise; the current selected checks do not establish full report conformance.

SDK callers may also supply an explicitly selected trusted exchange-schema validator to the transaction composite. A completed schema rejection is reported as rejected, and `SelectedSchemaChecked` records whether schema validation completed on the captured input.

CLI callers can select the same schema with `--schema=DIR --schema-sha256=SHA256`, where `DIR/schema-definition.json` has the independently trusted digest and names the verified local schema assets. Both options are required together.

The CLI command `france-transaction-reporting-1.5-composite report.xml --control-date=2026-12-11 --seller-declaration --prior-identities=history.json` accepts an authenticated, complete history as a JSON array, for example `[{"invoiceNumber":"INV-1","invoiceYear":2026,"sellerSiren":"123456789"}]`. Use `--other-declaration` for a non-seller declaration. The history file is caller-managed evidence; an omitted file leaves seller-history checks incomplete. To check G1.10, supply `--codelists=PATH` together with its independently trusted `--codelists-sha256=SHA256`.

For MAP-30, the reporting price adjustment is the sum of unit-price allowances less unit-price charges; a negative result remains visible to the caller. When an adjustment is present, the builder rejects gross and net prices that fail G1.55's one-cent tolerance. Missing gross prices use the prescribed net-price fallback, and absent adjustments are omitted.

For G1.53, the invoice reporting builder compares the net total with the sum of taxable breakdown amounts. It also compares the total VAT with the breakdown VAT amounts when the invoice currency is EUR. Both comparisons allow a one-cent difference.

`FrenchTransactionReporting15Validator.Check` and `france-transaction-reporting-1.5-check` apply the same selected arithmetic checks to existing flow 10.1 invoices and 10.3 aggregated transactions. Missing or ambiguous amounts and currency leave the assessment incomplete; this focused check does not establish full report conformance.

For invoice lines that provide both gross price and adjustment, the transaction-reporting check also applies G1.55 to the net price using the one-cent tolerance. Ambiguous or unrepresentable price fields leave that check incomplete.

G1.40 requires both the exemption reason and its code for reporting invoice tax breakdowns in category `E`. The builder enforces the same rule after applying the documented franchise and VATEX mappings.

For G6.28, the transaction-reporting check requires a buyer identifier on reported invoices. Aggregated transactions use their own structure and are not treated as invoice reports.

For G2.19, seller and buyer identifiers on invoice reports are checked against the supported scheme and length combinations. Registry existence is not inferred from the identifier's shape.

G2.33 requires a VAT-qualified tax identifier for a reported seller or buyer using a SIREN (`0002`) or intra-EU (`0223`) identifier. The builder requires the corresponding VAT value and writes the qualifier.

G1.05 identifier restrictions are checked for reported invoices and header or line invoice references. The builder checks identifiers before applying the separate MAP-01 shortening rule.

`FrenchTransactionReporting15Validator.CheckDates` checks invoice dates, header and line reference dates, and aggregate transaction dates using an explicit control date. The transaction-check CLI accepts `--control-date=YYYY-MM-DD`; the report builder uses the control date from its envelope.

The same focused check validates due dates, delivery dates and header or line invoice-period date formats and year ranges. Those dates may be in the future; the control-date ordering rule applies to issuance, transaction and prior-reference dates.

Generated and existing invoice reports check the permitted G1.01 invoice type codes. Global-rebate credit type `262` is mapped to reporting type `381` before this check.

G1.02 checks the individual-invoice reporting framework against the specified list; multi-seller and bidirectional source frameworks must first be mapped to the relevant individual framework.

G1.60 rejects the combination of final-invoice frameworks B4, S4 or M4 with advance invoice or advance-credit types.

G1.24 checks present invoice allowance and charge VAT rates and required invoice and aggregate transaction breakdown rates against the specified rate values and field length.

G6.29 is also checked from the transaction side: aggregated transactions and aggregated payments cannot share a transmission.

G6.08 checks the specified mandatory transaction-report invoice fields from 1 September 2026, including identifiers, process, seller country, tax total and tax breakdown. The transaction report builder applies this check using its control date.

The transaction composite also applies G6.08 to the captured report and keeps established missing-field findings even when unrelated checks are incomplete.

G6.30 delivery-address checks accept an explicit control date and authenticated context bound to the report SHA-256. From 1 September 2027, a differing goods delivery address requires street, city, postal code and country at the supplied header or line location; service-only transactions are exempt. Missing or ambiguous context remains incomplete, and placeholder `-` is not treated as an actual address.

The transaction composite accepts the same delivery evidence through its SDK overload, keeping any established G6.30 finding alongside unrelated incomplete checks.

CLI callers can pass `--delivery-context=PATH` with a caller-authenticated object such as `{"inputSha256":"<report-sha256>","byGroup":{"0":{"isServiceOnly":false,"deliveryDiffersFromBilling":true}}}`. An optional zero-based `lineIndex` selects a line delivery address; omitting it selects the invoice header.

For G1.38, the same report-bound context can include `deliveryDateKnownAndDifferent`. When true, the invoice report requires a delivery/completion date or an invoice-period date; when the fact is missing, that assessment remains incomplete.

G1.68 restricts aggregate transaction categories to `TLB1`, `TPS1`, `TNT1` and `TMA1`.

S1.12 source-profile mapping can be checked with `FrenchTransactionReporting15Validator.CheckSourceProfiles` and authenticated source-profile facts bound to the exact report. A source profile is preserved; an explicitly absent source profile requires the reporting default. Missing context remains incomplete.

The transaction composite also accepts this evidence through its SDK overload, preserving established profile-mapping violations alongside unrelated incomplete checks.

CLI callers can pass `--source-profiles=PATH` with a caller-authenticated object such as `{"inputSha256":"<report-sha256>","byGroup":{"0":null}}`. A string supplies the source profile; `null` explicitly records that the source has none and requires the reporting default.

G1.67 can be checked with `FrenchTransactionReporting15Validator.CheckVatOption`. Its authenticated business evidence is bound to the exact report SHA-256 and indexed by transaction group. It supplies whether the transaction involves services or a mixed supply and whether the seller opted for VAT on debits. Missing or conflicting facts leave the check incomplete.

The transaction composite also accepts this evidence through its SDK overload, retaining an established G1.67 rejection alongside unrelated incomplete checks.

CLI callers can pass `--vat-options=PATH` with a caller-authenticated object such as `{"inputSha256":"<report-sha256>","byGroup":{"0":{"isServiceOrMixed":true,"sellerOptedForDebits":true}}}`. Indexes follow the report's invoice and aggregate-transaction order and must refer to aggregate transactions.

G1.10 checks invoice and aggregate transaction currency codes against the `currency` list in an independently authenticated `French15CodeLists` descriptor. Without that list the focused currency assessment remains incomplete; the transaction composite accepts the descriptor through its SDK overload.

G1.52 checks present invoice-report note subjects against the descriptor's trusted `noteSubject` list. Without the list, a present subject remains unassessed; notes without a subject do not require a fabricated code.

G1.51 rejects multiple subject codes in one reported invoice note. Separate notes remain separate blocks.

For G6.23, `FrenchTransactionReporting15Validator.CheckTaxCurrency` checks whether invoice and aggregate tax totals are in euros. When the XML does not declare the total's currency, callers can supply authenticated currencies by group index, bound to the exact report SHA-256. Missing, conflicting or mismatched evidence leaves the check incomplete; the invoice or transaction currency is not assumed to be the tax-total currency.

For G6.27, the payment-reporting SDK check similarly accepts report-bound currency evidence by zero-based payment group. Each supplied group currency covers its payment subtotals; missing or conflicting evidence remains incomplete.

The payment-reporting SDK composite can apply that evidence and an explicitly selected trusted schema to the same captured bytes. A completed schema rejection or independently established payment-rule violation is reported as rejected; `SelectedSchemaChecked` records completed schema validation.

The payment-reporting CLI composite accepts the same `--tax-currencies=PATH` evidence and paired `--schema=DIR --schema-sha256=SHA256` options as the transaction composite. Evidence indexes use payment-group order in that report.

The transaction composite also accepts this evidence through its SDK overload and retains any independently established G6.23 rejection alongside incomplete checks.

CLI callers can pass `--tax-currencies=PATH` with a caller-authenticated object such as `{"inputSha256":"<report-sha256>","currencyByGroup":{"0":"EUR"}}`. Group indexes are zero-based in the report's invoice and aggregate-transaction order; duplicate indexes are rejected.

G1.32 requires one dated header reference for corrective invoice types and a dated header reference or dated reference on each line for credit-note types. The report builder and transaction-check CLI apply this selected check; date syntax is checked separately when a control date is supplied.

For supported CII and UBL grouped invoice inputs, the reporting readers retain a detail line's prior invoice identifier and date. The reporting fragment writes those values to the line reference; multiple prior references on one line are rejected as ambiguous instead of being silently dropped.

The CII and UBL reporting readers retain the invoice-level billing period and contract reference. The flow 10.1 fragment writes the available period dates in reporting format and rejects an inverted period; global-rebate credit notes also use the contract and period start for the required prior-document mapping.

`FrenchMultiSeller15Mapping.Split` builds one intermediate reporting view per S8/B8/M8 invoice group from explicitly supplied sellers, groups, detail lines and tagged tax breakdowns. It rejects missing or mismatched sellers, cross-group parent references and unmatched tax breakdowns. `FrenchBidirectional15CiiReader.ReadMultiSeller` and `FrenchBidirectional15UblReader.ReadMultiSeller` extract selected fields from the source document; UBL group gross amounts remain explicitly supplied and are bound by hash. The CLI exposes these views through `france-multiseller-1.5-view`. These are intermediate views and do not establish complete flow serialization or conformance.

Invoice-object identifiers used for these views are selected only from the mapped document-reference type `130`; supporting documents do not become group identifiers merely because they use the same reference scheme.

For the remaining rule-by-rule audit, `scripts/audit-france-rule-references.py <annex.zip> <fnfe.zip> <new-report-under-var.json>` lists rule identifiers, candidate source references and whether the normalized French rule description changed between the supplied editions, without copying the annex text. Every entry remains explicitly unreviewed: an identifier match or unchanged description alone does not demonstrate implementation or test coverage.

French rule BR-FR-19 requires compatible intake for invoices below 100 MB including attachments. The core validator, isolated worker and French composite accept explicit `XmlInputLimits` up to 100 MB; defaults remain unchanged. The API can opt in to a larger validation request using `EINVOICE_MAX_VALIDATION_BYTES` with an isolated worker, and the French invoice CLI exposes `--large-input`. Hybrid PDF extraction can opt in separately with `EINVOICE_MAX_HYBRID_BYTES`; its PDF, invoice XML and embedded attachment limits are raised together. These configurations still require an end-to-end capacity and resource-budget verification before BR-FR-19 can be claimed. `FrenchInvoiceIntakePolicy.Assess` distinguishes an invoice exceeding configured capacity from one above the French threshold; it does not validate the invoice.

Worker resource budgets can be configured through `EINVOICE_VALIDATION_TIMEOUT_SECONDS`, `EINVOICE_VALIDATION_WORKING_SET_BYTES` and `EINVOICE_VALIDATION_MANAGED_HEAP_BYTES`. The managed heap must fit within the worker working-set budget; container memory and temporary storage must accommodate the configured concurrency and hybrid PDF tools. Both Compose configurations pass the values through while retaining their existing defaults.

The French CI workflow includes a generated 95 MB XML case and an over-limit case for the explicit large-input path. The hybrid integration workflow also generates a PDF larger than the previous 50 MB limit and checks extraction, byte identity and PDF/A. Synthetic files and private tool data stay under `var/`. These cases still need to pass before they count as evidence.

French exchange-schema checking and bidirectional or multi-seller view extraction also accept explicit XML limits; their CLI commands support `--large-input`. Batch callers may configure `MaximumDocumentBytes` up to 100 MB together with sufficient queue and worker memory budgets and a validation delegate configured for the same size. Reporting-document generation accepts explicit bounded output and XML limits as well.

The latest published FNFE-MPE validation package is 1.4.0.04. The project can download and prepare it for French invoice profiles and CDAR; the [France conformance workflow](../.github/workflows/france-conformance.yml) pins and checks the download before preparing the packages. The package is not bundled automatically with every installation. A newer complete FNFE-MPE rule package has not been verified as published; selected checks based on the separately supplied 1.5 material do not constitute a complete replacement.

The v0.5.0 validation batch checked the documented historical French profiles and the five Factur-X 1.10 profiles. Full AFNOR 1.5 coverage is outside this release and is tracked in [#122](https://github.com/debuggerone/e-invoice-validator/issues/122); the selected 1.5 checks documented below do not establish complete conformance. [Validation batch](https://github.com/debuggerone/e-invoice-validator/actions/runs/48622253549)

The French tax authority's [external specifications page](https://www.impots.gouv.fr/specifications-externes-b2b) distinguishes public-platform directory and reporting interfaces from the common invoice and lifecycle formats governed by AFNOR. As checked on 10 December 2026, the authority publishes external specifications v3.2 dated 30 April 2026; its ZIP includes invoice-exchange XSDs, reporting schemas and lifecycle annex 2.3. The authority points to AFNOR XP Z12-012 for common invoice and lifecycle formats; AFNOR lists the [December 2026 edition](https://www.boutique.afnor.org/fr-fr/norme/xp-z12012/formats-et-profils-des-messages-factures-et-statuts-de-cycle-de-vie-constit/fa302087/609107); its full rule coverage is not part of this release. The current standard and associated files are not included in this repository. The supplied 1.5 annex archive contains the spreadsheet and examples, but no XSD, XSLT or Schematron rule files; those examples alone do not provide a complete executable 1.5 baseline. Do not equate public-platform exchange schemas with complete French B2B invoice or CDAR conformance.

The public ZIP downloaded from the authority has SHA-256 `cd8f6e817e37f329e6f62a35aa131b78a51379bec953445b774fa8adbaaa3862`; this identifies the locally reviewed bytes, not a publisher signature. Keep upstream ZIPs and examples in ignored `var/` and respect their separate terms. The v3.2 archive contains `Annexe 2 - Format sémantique FE CDV - Flux 6 - V2.3.xlsx`, including a status-code table, but does not contain a CDAR XSD in its XSD directories. An invoice being accepted by a rule package does not establish directory registration, e-reporting, transmission through an accredited platform, payment reporting, or a valid CDAR exchange.

## Platform and reporting boundary

The authority publishes separate specifications for invoice exchange, lifecycle messages, directory data and e-reporting. An operator must identify its applicable flows, connect through the appropriate authorized platform interfaces, maintain the required directory information and handle acknowledgements, failures and reporting obligations for its business context. Platform eligibility, registration, authentication, routing, actual transmission, directory freshness and regulatory deadlines are outside the document validators in this repository. A status-code lookup does not prove that a status was sent or accepted. Consult the authority's [external specifications and notices](https://www.impots.gouv.fr/specifications-externes-b2b) and the applicable AFNOR standards when implementing those workflows.

`FrenchLifecycleStatusCatalog` exposes only the public-platform v3.2 annex status codes with their object of reference. The same number can be used in different objects; callers must supply the exact subject. Unknown codes return no match. The catalog does not infer a state transition, parse CDAR XML or validate the current AFNOR profile. The existing Factur-X reader and writer continue to support their documented profiles and must not be presented as complete French reform compliance.

## Explicitly versioned schema and CDAR bundles

`scripts/prepare-france-exchange-schema.py` prepares one DGFiP v3.2 F1 BASE or FULL CII, UBL invoice, UBL credit-note or `ereporting` schema bundle from the exact pinned public archive. For UBL, the authenticated descriptor maps the absent generic common-basic schema location to the corresponding verified F1 BASE or FULL schema already in the bundle. This resolves the published import paths without modifying upstream files or loading duplicate definitions. The e-reporting schema is the published v3.2 format and is distinct from the newer AFNOR 1.5 field mapping. Its output includes a descriptor hash which must be independently protected and supplied to `FrenchExchangeSchemaValidator.Load`. A schema match is only structural validation; it does not apply the French business rules.

The CLI equivalent is `einvoice france-schema-check <schema-package> <descriptor-sha256> <document.xml>`. Its JSON identifies the scope as `schema-only`; exit 0 means the selected schema accepted the document, not that business or platform requirements were checked.

`scripts/prepare-france-cdar-package.py` imports the historical [FNFE-MPE 1.4.0.04 release](https://github.com/fnfempe/France_RFE/tree/97ba0f3d4ef2abed5780e9490d5c3a2be832ab1d) into the portable validation registry. It pins the source archive SHA-256 to `8728ce11486d4aa6db24c6fd653ba0c655f0fc47f8d6f69b065f2922cc595467` and uses the original CDAR D22B XSD and fatal-rule stylesheet. The FNFE repository has an Apache-2.0 license; imported third-party assets retain their own notices and terms. As checked on 10 December 2026, the FNFE repository main branch was identical to its `v1.4.0.04` release; no newer published FNFE rule bundle was available there. This historical package is **not** the December 2026 AFNOR 1.5 rule set. In particular, that edition introduces additional CDAR checks which the historical stylesheet cannot establish. Do not label its outcome as conformance to the current edition.

The prepared bundle registers both the invoice and public-platform invoice CDAR identifiers explicitly, allowing the partial composite to select the same historical baseline for either. The 1.5 supplement checks the selected recipient context; registration does not make the older stylesheet a current platform rule package.

`FrenchCdar15Supplement.Check(xml, addressedToPublicPlatform)` adds focused checks for the 1.5 CDAR additions CDV-17 through CDV-20, recipient-specific profile and mandatory message headers, message type, sender role, issuer identifiers and recipient endpoint, status, required reason and detail sequence, the business-process list CDV-CL-01 and DEC-01 on reported amounts. The CDV-CL-01 values were already present in the 1.4 annex. It returns explicit rule IDs and requires the caller to identify messages sent to the public platform; the supplied timestamp has no timezone offset, so the check verifies the calendar value and required format but cannot establish the sender's actual timezone. This independent supplement does not load or validate a schema and does not replace the other invoice or CDAR rules. In particular, combining it with the older 1.4 stylesheet does not turn the latter into a 1.5 stylesheet: earlier rules and optionality also changed. A complete current-edition rule package and its verification remain outstanding.

For CDV-11 and CDV-13, the supplement checks that the referenced invoice date and seller identifier are present when applicable. `CheckSellerReference` compares the seller identifier to evidence independently obtained from the referenced invoice; callers can pass the same evidence to the composite or use CLI option `--seller-id=ID`. A missing external value is not proof of a match, and the check does not authenticate the supplied value.

For invoice lifecycle messages addressed to the public platform, the focused check also applies G7.44 to the four mandatory invoice statuses; status 501 remains handled as the explicitly described irreceivable-message case. It checks G7.25's required explanatory comment for refusal or suspension. Other-recipient checks do not apply these recipient-specific requirements. For either sender or recipient explicitly identified as the public platform, G7.55 checks the matching role and platform identifier.

The supplement checks the mapped sender, issuer and recipient role lists. CDV-CL-02 and CDV-CL-04 omit `DFH`, although G7.55 requires it when the public platform sends or receives a message and the supplied examples use it for the recipient. The check accepts `DFH` for a correctly identified platform and separately verifies the platform identifier; this resolves the apparent conflict for this focused implementation, not for every platform interpretation.

When a standard status code is provided, CDV-CL-05 checks whether it belongs to the transmission or processing phase and applies the annex's listed mappings, including the information-only code for other processing statuses. Transmission statuses without an explicit correspondence remain subject to the phase list rather than an inferred mapping.

CDV-CL-06 checks both the referenced invoice status and any detail status against the AFNOR 1.5 invoice status table. Platform-specific restrictions remain a separate check.

For messages addressed to the public platform, the focused CDAR check also applies P1.18: a reported amount requires an applicable VAT rate, including in characteristics other than `MEN`. Supplied rates are checked against the G1.24 values and the mapped field's precision; equivalent values such as `20` and `20.00` are accepted.

For messages sent to the public platform, the focused check requires sender role `WK` and a four-digit platform identifier using scheme `0238` (G7.51 and G7.54). These checks do not prove that the platform is accredited or that the identifier belongs to the sender.

For those messages, G7.46 requires a name for sender, issuer and recipient parties with a non-platform role; `WK` and `DFH` are exempt from that name requirement.

For an invoice lifecycle message addressed to that platform, G7.32 and G7.55 also require an identified recipient using role `DFH` and platform identifier `0238:0000`. The irreceivable-flow status `501` is handled separately.

Attachments in lifecycle messages sent to the public platform are reported under G7.49, even though the underlying CDAR schema allows them.

G7.06 checks the mapped message, status, receipt and reference timestamps when present: the value must be a valid `yyyyMMddHHmmss` calendar timestamp with format code `204`. The XML does not carry an offset, so this cannot verify the actual Paris timezone.

For a collected-payment status sent to the public platform, a negative `MEN` amount also requires a cancellation reason in the corresponding status-detail note (P1.17).

For CDAR messages referring to e-reporting transmissions, `CheckReportingPeriods` checks the 50-character transmission-ID limit (G7.34) and checks G7.35 against independently supplied start and end dates keyed by transmission ID. The CLI equivalent is `france-cdar-reporting-periods message.xml periods.json`, with a context file such as `{"transmission-1":{"start":"2026-12-01","end":"2026-12-31"}}`. The composite accepts the same context through the SDK's `reportingPeriods` argument or the CLI option `--reporting-periods=periods.json`. The caller must authenticate that context and select the reporting-transmission case; missing or ambiguous context produces an incomplete result. This check is separate from full schema and lifecycle validation.

For CDAR messages referring to invoices, `CheckInvoiceDates` compares the referenced issue dates with independently supplied invoice dates (G7.31). The SDK's `French15CompositeValidator.CheckCdar` also accepts these dates through its optional `invoiceDates` argument. Status `501` is excluded because it refers to an unreadable flow; missing or ambiguous invoice context remains incomplete.

For `france-1.5-cdar`, `--invoice-dates=PATH` accepts a JSON object mapping referenced invoice identifiers to ISO dates, for example `{"invoice-1":"2026-12-01"}`. `--seller-ids=PATH` accepts the same mapping to the corresponding seller identifiers, for example `{"invoice-1":"123456789"}`. Use either `--seller-ids` or the single-invoice `--seller-id` option. These files are caller-supplied context; the caller must authenticate them and bind each entry to its referenced invoice.

For messages referencing multiple invoices, `CheckSellerReferences` and the composite's `invoiceSellerIds` argument associate each invoice ID with its independently obtained seller identifier. A single shared `invoiceSellerId` remains available for the one-seller case; supplying both context forms is rejected.

If a requested action code is supplied on a status detail, CDV-CL-10 checks it against the seven action codes listed in the 1.5 annex.

CDV-CL-11 lists characteristic codes but marks the list as open to additions. The supplement recognizes the listed codes; an unknown code makes the focused result incomplete with an informational finding instead of categorically rejecting the message.

The private AFNOR code-list importer also derives the status-reason lists from the annex's marked table. The focused CDAR code-list check selects the list using the detail status or referenced status. For refusal it distinguishes B2B and B2G using the sender's `0238` identifier; a B2G-only reason with no evidence of that context produces an incomplete result. For rejection, callers can supply emission or reception context to the SDK, or `--rejected-emission` / `--rejected-reception` to either CDAR composite or code-list CLI. Without this context a reason valid in only one direction produces an incomplete result.

`FrenchInvoice15AmountSupplement.Check(xml)` applies DEC-01 to mapped EN 16931 amounts and selected tax-inclusive extensions, DEC-02 to mapped quantities, DEC-03 to mapped unit prices and adjustments, and DEC-04 to mapped VAT rates. Entries explicitly identified as other tax types are excluded from the VAT-rate precision check. Bidirectional billing permits negative unit prices as specified. It is a focused check and does not cover every French extension amount or validate a complete invoice. The CLI exposes the checks as `france-cdar-1.5-check message.xml --public-platform` (or `--other-recipient`) and `france-invoice-1.5-amounts invoice.xml`. Their JSON output names the scope; exit 0 means these particular checks found no issue, not that the whole document conforms.

For VAT breakdown amounts, DEC-01 applies to VAT entries and entries whose tax type is unspecified; it does not treat an explicitly non-VAT breakdown as VAT. A UBL tax total is excluded only when all of its supplied subtotals explicitly identify other tax types.

For the listed 1.5 CII EXTENDED and UBL invoice fields, the quantity and unit-price checks cover the mapped billed quantity, price base quantity, gross and net price, and price-level adjustment amounts. The tax-inclusive CII price extensions use their separate six-decimal field format; the corresponding line-level tax-inclusive allowance amounts use their two-decimal format. This source mapping review does not itself verify runtime behavior.

`FrenchInvoice15BusinessSupplement.Check(xml, sellerInFranchise)` applies the new invoice rule CO-18 and the mapped parts of CO-16 to VAT exemption fields, checks mapped routing identifiers and BAR processing notes against rules FR-24, FR-26 and FR-20, and enforces the bidirectional self-billing types in BD-13. Callers may explicitly supply franchise status when it cannot be inferred from the invoice. The composite requests this context: if neither a franchise code nor a seller status is available, CO-16 is identified as unchecked. The focused SDK method exposes the same behavior through `requireFranchiseContext: true`; its default retains the narrower inferred-check scope. `france-invoice-1.5-check invoice.xml --other-processing` runs these inferred checks with the mapped-amount, VAT-rate and single-taxable-entity checks. Use `--b2c-international` for that processing context and provide `--seller-listed` or `--seller-not-listed` when applicable. These checks do not cover the separate Chorus Pro and e-reporting rules, all other changes in 1.5, or a full schema and profile validation.

The 1.5 annex refers to a `B2CINT` BAR note as an exemption from the VAT-rate rule FR-16, while the BAR value list in FR-20 does not list that value. The VAT-rate, VAT-category and CII VAT due-date code-list checks exclude entries explicitly identified as other tax types; the separate VAT type-code list is applied to mapped header, allowance and line tax categories. Missing tax-type information still requires schema validation. The focused checks apply both stated rules independently; the processing-context argument can also be supplied without a note. Resolve any ambiguity with the applicable platform's published rules rather than treating either check as complete conformance.

The trusted code-list supplement checks identifier schemes, endpoint schemes and country codes on mapped UBL line-seller parties as well as CII line sellers. It checks payee identifier schemes (BT-60-1 and BT-61-1) against ISO 6523 in both syntaxes. For standard item identifiers (BT-157-1), it uses the trusted ISO 6523 list also used for party schemes; item classification schemes (BT-158-1) use the separate UNTDID 7143 list. The unit list also applies to the mapped item-attribute measurement unit (EXT-FR-FE-161), and the country list covers line-level delivery addresses (EXT-FR-FE-157). For EXTENDED-CTC-FR, unit-price discount reason codes (EXT-FR-FE-196) use the allowance-reason list. A price-level non-VAT tax reason (EXT-FR-FE-205/206) uses the UNTDID 5153 list and its `listID=5153`; ordinary price charge reasons remain separate. For mapped CII EXTENDED fields, selected language, line-status, transport-mode and price-type codes are checked against their corresponding trusted lists.

Mapped buyer and sales agents, payers, invoicees and invoicers use the trusted ISO 6523 list for their identifier and endpoint schemes. The payee endpoint uses the EN 16931 endpoint list. Delivery-location identifier schemes are checked against ISO 6523 at header and line level in UBL and CII.

For UBL, the selected business checks also inspect agent, payee and payer parties for the applicable endpoint and private-identifier rules. These checks do not replace full profile validation.

For a delivery-location SIRET, the focused business check enforces its 14-digit representation. If the mapped delivery data does not supply the legal SIREN needed for BR-FR-09, callers may supply independently authenticated evidence keyed by SIRET through the SDK's `deliverySirens` argument or CLI `--delivery-sirens=PATH`, using JSON such as `{"12345678900001":"123456789"}`. Unrelated or malformed entries are rejected. Without the matching evidence, consistency remains incomplete rather than being inferred from another party.

BR-FR-05 also specifies the content of the PMT, PMD and AAB notes. SDK callers can pass `requiredNoteContent` to the invoice composite, or call `FrenchInvoice15NotesSupplement.CheckRequiredContent`, with a boolean per subject indicating whether an independently reviewed note meets its specific requirement. The CLI accepts the same evidence with `--required-note-content=PATH`, for example `{"PMT":true,"PMD":true,"AAB":false}`. Missing evidence or ambiguous notes remain incomplete; a supplied negative review or empty required note is reported as a violation. This does not automatically interpret free text, and callers must authenticate and bind the review to the exact invoice.

For mapped CII and UBL parties, the business supplement also checks distinct private identifier schemes, the seller-only single-taxable-entity identifier and SIRET/SIREN consistency under CO-10, CO-11 and FR-09. It does not look up or authenticate company registrations.

For rules replaced by a 1.5 supplemental implementation, the composite suppresses the matching historical 1.4 diagnostic and reports the current supplemental result instead. This includes the CDAR role and open characteristic lists; the historical status-reason diagnostic is suppressed only when the current code-list check completed. This prevents a superseded assertion from being presented as a current rule finding; it does not establish coverage for the remaining rules.

In a composite result, diagnostics originating from the selected baseline package use a `baseline:` stage prefix; their rule IDs remain unchanged and do not by themselves prove a 1.5 rejection. A completed supplemental check can establish a rejection even if another, independent check lacks context. The composite also recognizes individually established code-list, date, classified-note, group-structure and supplied-business-context violations, as well as CDAR invoice-date, seller and reporting-period violations retained by an incomplete check. Other incomplete checks cannot establish rejection on their own. The caller must authenticate context and associate it with the document. The overall composite still cannot report full 1.5 compliance.

Combined results contain at most 1,000 diagnostics. Current-edition findings take precedence over historical baseline diagnostics; if the output is truncated, an informational diagnostic marks the truncation and a finding that establishes any rejection is retained. The limit does not turn an otherwise incomplete result into a conformance claim.

For CDAR, individually identified rule errors from the focused check also establish rejection when an unrelated reference or extensible characteristic cannot be fully assessed. Unclassified processing failures remain incomplete.

Each composite captures the bounded invoice or CDAR byte buffer once before invoking its baseline and supplemental checks. This ensures those checks assess the same captured bytes even if an SDK caller subsequently modifies its input buffer. `InputSha256` identifies that captured input; it does not authenticate it. Inputs rejected before capture because of the size limit do not have an input hash in the result.

Multi-seller checks preserve individually established rule violations when an unrelated group amount or other required comparison input is unavailable; the result remains incomplete for checks that could not be made. Such established multi-seller violations can still cause the composite to reject.

When explicitly using the composite prepared with Factur-X 1.10, rejection by its current Factur-X XSD is reported as a rejection. A schema rejection or technical failure from the historical 1.4 package alone remains incomplete for purposes of the newer edition; independent current-edition checks still run and can establish a rejection.

`FrenchInvoice15CreditReference.Check` checks BR-FR-CO-03/04/05: a global rebate credit needs a contract reference and billing period; a corrective invoice needs exactly one dated prior-invoice reference; other specified credits need a dated preceding invoice at header level or on each DETAIL/unspecified line. GROUP and INFORMATION lines are excluded from the per-detail alternative. This checks presence; date syntax is handled separately. The CLI exposes the check as `france-invoice-1.5-credit-reference invoice.xml`.

`FrenchMultiSeller15Structure.Check` separately checks line subtypes, group counts, bidirectional group parties and the prohibition on self-billed types in multi-seller frameworks (MV-01/02/13 and BD-02). Its result is included in the partial invoice composite and remains independent of externally supplied UBL group gross amounts. The CLI exposes it as `france-invoice-1.5-group-structure invoice.xml`.

`FrenchMultiSeller15Supplement.Check(xml)` checks required group seller information for MV-03, mapped line seller identities, invoice references and exemption notes for MV-06, MV-07, MV-08, MV-11 and MV-12, compares group net amounts with their direct children for MV-05 and group tax against matching tax breakdowns for MV-09, checks mapped group gross amounts with the detail-line tolerance for MV-10, and checks prior invoice references for grouped corrections under MV-14 and BD-14. MV-11 is evaluated when the main seller and invoice identifiers are available. The gross line amount is mapped for CII; no UBL 2.1 mapping is assigned, so MV-03 remains incomplete for UBL group lines. Amounts are compared exactly without rounding. Duplicate line IDs, ambiguous references, unresolved parents and amounts that cannot be compared exactly produce an incomplete result; the helper does not replace the other multi-seller rules or profile validation.

For UBL, an SDK caller can supply `groupGrossAmounts` as a mapping from group line IDs to exact decimal strings in the invoice currency. The caller is responsible for authenticating this external evidence and its currency; it does not become an embedded UBL field. For CII, an explicitly specified group gross currency must match the invoice currency. When several group tax amounts are present, the check selects the invoice currency and reports ambiguous or unidentifiable amounts as incomplete. Unknown line IDs and invalid amounts make the check incomplete. Without an amount for each group, the selected UBL checks remain incomplete; even with these values the composite does not claim complete AFNOR 1.5 coverage.

The focused CLI command `france-multiseller-1.5-check invoice.xml` reports these selected diagnostics and returns exit code 3 when the checks are incomplete. Both it and `france-1.5-invoice` accept `--group-gross=PATH`, where the file is a JSON object such as `{"1":"10.00"}` mapping group line IDs to exact decimal strings. The file is caller-supplied evidence, not an authenticated part of the UBL invoice. The private AFNOR example replay records the known UBL group mapping limitation separately rather than presenting it as complete validation.

For messages addressed to Chorus Pro, `FrenchChorusPro15Supplement.Check(xml, endpointListedInDirectory)` checks CPRO-19 and the newly listed CPRO-51 through CPRO-57. The caller must obtain and authenticate the directory-membership evidence; passing `null` makes the result incomplete instead of assuming that an endpoint is registered. Earlier CPRO rules still need the appropriate versioned rule package. Documents exceeding the parser's resource limits cannot be assessed by this helper.

For CPRO-55 the helper only treats a buyer legal identifier explicitly marked with scheme `0002` as the SIREN. The AFNOR CII mapping allows the scheme to be omitted; when it is omitted or ambiguous, the helper leaves this comparison incomplete instead of assuming the identifier's meaning. SDK callers may supply independently authenticated `chorusBuyerSiren`, or CLI callers may pass `--chorus-buyer-siren=SIREN`, to identify an unmarked legal identifier; the supplied SIREN must match the value in the invoice. Independently established Chorus Pro errors remain available even if directory or identifier context is incomplete.

For BR-FR-09, an unmarked nine-digit legal identifier is likewise not automatically treated as a SIREN when comparing a party's SIRET. The invoice composite accepts authenticated seller or buyer classifications through `sellerLegalSiren` and `buyerLegalSiren`; the value must match the unmarked identifier. Without that evidence the affected comparison is incomplete, while an independently malformed SIRET remains an error.

To include these checks in the composite, pass `addressedToChorusPro: true` and the buyer directory evidence. The CLI uses `--chorus-pro` together with `--buyer-listed` or `--buyer-not-listed`; omitting the buyer evidence leaves the relevant check incomplete.

`FrenchSingleTaxableEntity15Supplement.Check(xml, sellerSirenListedInDirectory)` covers the changed CO-13 through CO-15 cross-field checks. If a single taxable entity is declared, callers must supply separately authenticated directory membership; unknown membership makes the result incomplete.

`FrenchVatRate15Supplement.Check(xml, processedAsB2CInternational)` checks the revised BR-FR-16 with the caller-supplied processing context and the corresponding invoice note. A prior 1.4 stylesheet does not automatically adopt this exception.

`FrenchReporting15Supplement.Check(fields)` checks the newly listed EREP-01 through EREP-04 against caller-extracted transmission fields, including the public-platform context. `CheckXml` and the CLI command `france-reporting-1.5-check report.xml` extract those fields using the unqualified flow 10 XML paths in the AFNOR 1.5 mapping and report an incomplete check for ambiguous fields. The separately published DGFiP 3.2 schema is an older version and does not contain every field in this mapping. Neither method validates the entire reporting schema, transmits the report, or covers the remaining reporting obligations.

`FrenchPaymentReporting15Validator.Check` and `france-payment-reporting-1.5-check report.xml --control-date=YYYY-MM-DD` apply selected flow 10.2 and 10.4 checks for payment dates, VAT rates, amount format and currency, and the separation of transaction and payment reports. Flow 10.2 invoice identifiers are checked against G1.05. Missing currency evidence is incomplete. Established findings remain available if a later record is ambiguous. These checks do not replace schema validation or cover every reporting rule.

`FrenchPaymentReporting15Composite.Check` and `france-payment-reporting-1.5-composite` combine the available transmission, period and payment checks on the same captured bytes. A proven violation returns `rejected`; otherwise the outcome remains `incomplete`, because the complete reporting schema and rule set have not yet been established. The result includes the input SHA-256 for reproducibility.

`FrenchPaymentReporting15DocumentBuilder.Create` builds selected invoice-payment and aggregate-payment fields using an explicit reporting envelope and EUR subtotals. It checks the implemented transmission, timing and payment rules before returning bytes. The returned document still reports `FullCoverageEstablished: false`; complete schema and business validation remain separate work.

The payment and transaction report builders optionally accept a caller-selected `FrenchExchangeSchemaValidator` and return output only if that schema check completes and succeeds. `SelectedSchemaChecked` records that the chosen schema was applied, and `OutputSha256` identifies the bytes at creation so later changes to the returned buffer can be detected. Callers are responsible for authenticating the schema and selecting the version applicable to their exchange. This evidence does not establish full reporting conformance.

The previous-transmission reference group TG-2 is optional. When present, its report identifier and `schemeId` are required and the supplied type is checked against EREP-02; an absent group is not treated as an invalid type.

For reports directed to the public platform, the focused field check also applies G7.34's 50-character transmission-ID limit.

`FrenchReporting15Supplement.CheckXmlTiming` checks G7.43 against a caller-supplied control date in Paris: each supplied reporting period must end before both the creation date and the control date, and creation must precede the control date. It also checks permitted period years and start dates under G1.36 and G6.24, plus transaction and payment period ordering under G6.25. In the CLI, add `--control-date=YYYY-MM-DD` to include these checks. Missing or ambiguous date fields produce an incomplete result.

If a later reporting period is unreadable, timing findings already established for an earlier period remain in the incomplete result.

`FrenchReporting15DocumentBuilder.Create` wraps selected invoice fragments in a flow 10.1 reporting envelope supplied by the caller. The caller supplies the Paris wall-clock timestamp, reporting period, control date and authenticated sender/declarant context. It applies the implemented transmission and timing checks and bounds output, but deliberately returns `FullCoverageEstablished: false`: complete 1.5 schema and business validation, lossless field coverage and transmission are not provided.

`FrenchReporting15InvoiceFragment.Create` maps selected structured-view fields to an AFNOR 1.5 flow 10.1 invoice XML fragment. It requires the caller to provide missing mandatory data and maps selected invoice-level delivery fields and line-level adjustments. This fragment is not lossless, is not a complete reporting message, and has not established schema or business-rule conformance.

For MAP-12, the fragment emits permitted VAT rates in normalized decimal form so that insignificant trailing zeros do not exceed the reporting field's position limit.

For delivery fields that do not exist at the corresponding reporting location, the fragment builder rejects supplied values instead of silently omitting them: header delivery name and location identifiers, and line delivery date and second street line. Callers must resolve these fields explicitly before building a fragment. MAP-11 explicitly excludes the line-level global location identifier, so the builder accepts that identifier without writing it into the reporting address.

`FrenchReadablePdfCompliance.Check` evaluates the dated French requirements for a readable PDF using independent PDF/A and PDF/UA results bound to the exact PDF bytes by SHA-256. It does not itself validate PDF/A or PDF/UA. Missing or mismatched evidence leaves the check incomplete; this helper does not establish full invoice conformance.

Alternatively, `FrenchReadablePdfCompliance.Validate` invokes explicitly supplied PDF/A-3a, PDF/A-3u and PDF/UA validators on captured copies of the same PDF. The application must configure the correct validation profiles and establish whether the PDF is attached. Validator errors and missing evidence leave the result incomplete; cancellation propagates to the caller.

`FrenchHybridInvoiceValidator` combines a Factur-X-configured hybrid reader, the French invoice composite and readable-PDF checks. The application provides a composite callback that applies the supplied processing date and its authenticated business context. The result binds the PDF and extracted XML by their hashes; extraction failure or an unbound invoice result remains incomplete. The current composite does not yet establish full French coverage, so this path cannot claim complete acceptance.

`FrenchInvoice15ProcessTypeSupplement` applies BR-FR-CO-08 to CII and UBL invoices and credit notes: a final-invoice billing process cannot be paired with an advance invoice type. Missing or ambiguous fields leave this check incomplete.

`FrenchInvoice15DueDateSupplement` applies BR-FR-CO-07 to a mapped due date, including its advance-invoice and already-paid process exceptions. A date or exception that cannot be established unambiguously leaves this check incomplete.

`FrenchInvoice15AccountingCurrencySupplement` applies BR-FR-CO-12 to non-euro CII and UBL invoices and credit notes, requiring EUR as the VAT accounting currency and an explicitly EUR-denominated VAT total.

`FrenchAttachmentClassification.Extract` maps supporting-document references and the attachment purposes listed by BR-FR-17 for CII and UBL. Unknown descriptions remain available as unclassified values, not errors. The method does not retrieve external resources or decode embedded files and reports ambiguous input as incomplete.

`FrenchInvoice15PaidProcessSupplement` applies BR-FR-CO-09 to already-paid billing processes. It requires explicitly present gross, prepaid and payable amounts, including for a zero total. The invoice composite accepts the independently established payment date via `actualPaymentDate`, or `--actual-payment-date=YYYY-MM-DD` in the CLI; without this external fact, comparison with the due date remains incomplete. Independent amount violations are still reported.

French code-list descriptors reject duplicate JSON object properties, including repeated list names, even when their bytes match the caller-supplied trusted digest.

`FrenchReporting15Mapping.SelectReportingVatAmount` selects the explicitly provided EUR VAT amount required for TT-52; it does not calculate an exchange rate. `FrenchReporting15Mapping` supplies selected changed mappings for separately retained notes, out-of-scope VAT rates, UBL dates, item-price adjustments and the inverse document type in bidirectional self-billing. In flows 1 and 10.1, `MapNotes` also translates the exact single-taxable-entity marker in a TXD note to the reporting text required by MAP-06 and MAP-07; other note content is retained subject to the length limit below. `MapReportingVatRate` checks the mapped rate against the listed flow 1/10.1 values; `MapVatRate` only applies the out-of-scope zero default. A negative item adjustment is returned to the caller rather than silently altered; platform acceptance depends on the applicable platform version and rollout date. These helpers do not generate or transmit a complete reporting message, and the bidirectional type mapping alone does not implement the required flow generation.

For notes, `MapNotes` applies MAP-18's 1024-character reporting limit after the marker translation. `TruncateReportingText` is also available for other mapped fields where MAP-18 applies; it counts Unicode code points and does not split a surrogate pair. Source invoice text is not modified.

The selected invoice business checks also enforce BR-FR-18 for at most one readable supporting document, BR-FR-23 and BR-FR-25 on mapped electronic addresses, BR-FR-28 for mutually exclusive text and measured item-property values, BR-FR-29/30 for duplicate AFL and AVV object schemes at invoice and individual line level, BR-FR-31 for conflicting recognized BAR values, and BR-FR-32 for nine-digit party identifiers in the mapped party identification and legal-entity fields. These checks do not establish coverage of all extensions or all French rules.

`FrenchInvoice15RoutingSupplement.Check` checks the applicable buyer or self-billing seller address against the party SIREN for B2B (BR-FR-21/22). A B2B BAR note activates the rule; otherwise callers supply the processing context. Missing context or ambiguous party identifiers leave this check incomplete. The invoice composite accepts the optional `processedAsB2B` context; in the CLI use `--b2b` or `--not-b2b` with `france-1.5-invoice`.

`FrenchInvoice15RoutingSupplement.CheckLifecycleAddresses` checks the buyer and seller electronic addresses required by BR-FR-12/13 when the caller says lifecycle statuses are expected. The composite accepts `expectsLifecycleStatuses`; CLI callers can supply `--expect-statuses` or `--no-statuses`. Missing context remains incomplete.

`FrenchVatCategory15Supplement.Check` checks BR-FR-15 for tax entries explicitly marked as VAT in the mapped UBL and CII header and line fields; other tax types are not treated as VAT. The composite includes this focused check.

`FrenchInvoice15DirectorySupplement.Check` checks the seller and B2B buyer SIREN requirements (BR-FR-10/11) against caller-supplied active-directory evidence. The invoice composite accepts separate `sellerDirectoryActive` and `buyerDirectoryActive` arguments; these concern the exact legal SIRENs in the document and are distinct from single-taxable-entity evidence. For an unmarked nine-digit identifier, callers can supply its authenticated SIREN classification to `CheckWithSirenClassification` or the composite. CLI callers use `--seller-legal-siren=SIREN` or `--buyer-legal-siren=SIREN` alongside the respective active/inactive directory flag. The value must match the invoice exactly; missing or conflicting classification leaves the check incomplete. Callers must authenticate the evidence themselves.

`FrenchInvoice15IdentitySupplement.Check` checks the required specification identifier, invoice number, issue date and currency (BR-01/02/03/05). It also applies the invoice-identifier length and character rules, the 35-character limit to mapped preceding-invoice identifiers at header and line level, and the 1.5 document-type and invoicing-framework lists (BR-FR-01/02/04/08) to UBL and CII. It checks the issue-date year under BR-FR-03. `FrenchInvoice15DateSupplement.Check` covers the mapped due, preceding-invoice, delivery and billing-period dates in addition to the issue date; the composite uses both without duplicating that finding. The CLI exposes the mapped-date check as `france-invoice-1.5-dates invoice.xml` and the identity check as `france-invoice-1.5-identity invoice.xml`. For S3, the public-sector business condition requires separate context.

`FrenchInvoice15PartyRequirements.Check` checks the mapped seller and buyer legal names and postal country codes (BR-06/07/09/11), including when a historical baseline cannot establish a current-edition outcome. Ambiguous values leave the relevant check incomplete; this is not a full party or schema validation.

If one mapped date is malformed, the date check remains incomplete while retaining findings from other dates. A separately established out-of-range date can still establish a rejection in the composite.

`FrenchInvoice15NotesSupplement.Check` checks the presence of PMT, PMD and AAB note subjects and uniqueness of PMT, PMD, AAB and TXD (BR-FR-05/06). Notes longer than 1,024 characters are reported as requiring the specified reporting-flow mapping; the UBL subject prefix is excluded from BT-22. The general check leaves these cases incomplete because the supplied mapping explicitly describes truncation. The separate Chorus Pro check enforces its explicit B2G limit. Neither check interprets the meaning or legal sufficiency of free text. The CLI exposes the general check as `france-invoice-1.5-notes invoice.xml`.

`FrenchInvoice15TextLimits.Check` identifies oversized item names, delivery addresses and VAT-exemption text for which the supplied specification describes reporting-flow truncation; these cases remain incomplete rather than establishing an invoice rejection by themselves. It also checks the mapped BT-24 profile, BT-31/48/63 VAT identifiers and line VAT-exemption reason EXT-FR-FE-178. Explicitly non-VAT tax categories and registrations are excluded from VAT-field checks. The invoice composite includes these selected field checks; the CLI exposes them as `france-invoice-1.5-text-limits invoice.xml`. They do not establish coverage of all text-field limits.

BR-FR-07 assigns note subjects according to the meaning of free text, including factoring, legal, customs and other categories. `FrenchNoteMeaning15.Check` checks supplied classifications; `CheckInvoiceXml` and the composite's optional `noteMeanings` argument bind them to zero-based note positions in the supplied invoice. `Other` explicitly identifies notes outside BR-FR-07, whereas unknown meanings leave that check incomplete. The caller must classify the notes in that exact document; the selected automatic checks do not infer meanings from arbitrary note text. BDMAP-01 additionally requires constructing two reporting flows for the bidirectional cases, selecting the relevant seller's detail lines, substituting group values and reversing the parties and applicable signs for the inverse flow. `FrenchBidirectional15Mapping.Split` builds two structured intermediate views from caller-extracted parties, groups, details and tax breakdowns, reversing inverse line amounts and price- and line-level charges and allowances, and selecting group-tagged tax entries. It requires two distinct group invoice identifiers shorter than 35 characters, checks supplied parent links for cycles and cross-seller references, and bounds the detail and adjustment counts. `FrenchBidirectional15CiiReader.Read` and `FrenchBidirectional15UblReader.Read` extract selected CII and UBL fields, including issue and payment-due dates, source profile identifier, party identifier schemes, selected delivery details, currencies, mapped notes, selected party address, VAT and endpoint fields, detail quantities, units, price base quantities and gross unit prices, item names, descriptions, buyer/seller and standard item identifiers and mapped VAT metadata on both details and tax breakdowns, into those views. The views record the SHA-256 and syntax of the captured source XML; the UBL views also record a separate SHA-256 over the UTF-8 .NET JSON serialization of the group-gross map sorted by ordinal key. These hashes identify inputs and do not authenticate them. The CLI exposes them via `france-bidirectional-1.5-view`; UBL requires `--group-gross=PATH` with authenticated, caller-supplied group gross amounts in the invoice currency because UBL 2.1 lacks an assigned field. Full party and line payload mapping, complete flow 1 / 10.1 serialization and complete flow validation remain unimplemented; callers must authenticate and validate the supplied data. The inverse-type helper alone does not perform those operations.

For `france-1.5-invoice`, the equivalent CLI input is `--note-meanings=PATH`, pointing to a JSON object such as `{"0":"LegalInformation","1":"Other"}`. Keys are zero-based positions among invoice-level notes; values are exact `FrenchNoteMeaning` names. Omitted positions remain unknown. The caller must bind the classifications to the exact invoice being checked.

A rule-ID inventory of the 1.5 invoice rule table found 110 entries. Of these, 51 IDs do not occur by name in the 14 historical FNFE Flux 2 Schematron source files examined. The absent IDs include reporting mappings, platform and directory obligations, and contextual rules; several have selected local supplements described here. This string inventory is a way to identify gaps, not evidence that the remaining IDs are implemented correctly or that all 1.5 behavior is covered.

`French15ExtendedReader.Read` exposes selected 1.5 EXTENDED price, adjustment, tax-inclusive and product-characteristic fields without converting their decimal text to `decimal`. It also reads mapped line subtype, parent and AFL object references, seller VAT identifiers and line tax amounts with their currency attributes. AFL references have framework-dependent meanings; they identify grouped invoices in the applicable multi-seller cases. CII group gross amounts are exposed with their original decimal text; UBL fields that the 1.5 annex leaves for a future UBL version are not invented. The CLI exposes the same selected data as JSON through `france-invoice-1.5-extensions invoice.xml`. This focused reader does not serialize a new invoice or replace the invoice model and conversion loss report.

The reader also returns line-level prior-invoice IDs and their original date text. In UBL it distinguishes a current-invoice reference carrying group metadata from a dated prior-invoice reference, even if both use the same identifier. If the invoice ID is missing, it cannot distinguish these references and reports an error instead of guessing. The bidirectional UBL reader uses the same distinction and reports ambiguous group, parent or prior-invoice references as incomplete input.

`FrenchInvoiceContext15.Check` handles the invoice-date and duplicate-invoice checks when callers provide the invoice date, validation date and their independently determined duplicate result. `ReadIdentity` extracts the invoice number, year and explicitly schemed legal seller SIREN (BT-30) for a caller's duplicate lookup. A private SIRET cannot replace the required legal SIREN; missing, malformed or conflicting identifiers produce no identity. Neither method queries a platform, retains invoice history, or assumes missing evidence means uniqueness. A caller may also pass the check values as `FrenchInvoiceContext15Evidence` to the composite. Other rules that depend on facts outside the XML remain outside the focused checks; the existing XML input limit is 40 MB rather than the platform's broader file-acceptance obligation.

BR-FR-19 concerns the invoice file including attachments and the platform's ability to process files below 100 MB. It is not a statement that XML below this validator's 40 MB input limit has passed platform acceptance. The rule permits an irreceivable status for files above 100 MB; it does not by itself establish the outcome at the exact boundary. A platform integration must account for the complete submitted file and its own applicable limits.

The CLI command `france-invoice-1.5-identity-key invoice.xml` exposes that lookup identity as JSON and returns exit 3 when the required fields cannot be extracted. For `france-1.5-invoice`, callers can supply evidence with `--validation-date=YYYY-MM-DD` and `--duplicate` or `--not-duplicate`. The composite reads the invoice date from the supplied XML; if an optional `--invoice-date=YYYY-MM-DD` is also supplied, it must match. Missing facts remain unknown. The caller must bind the duplicate lookup to the exact invoice; the options do not perform a directory or invoice-history lookup.

`FrenchBusinessContext15.Check` accepts caller-established facts for the dated goods-delivery address requirement, known deposit and delivery dates, and VAT registration of group-line sellers. It checks BR-FR-14, CO-06, CO-17 and MV-04 only against that supplied context; absent triggering facts make the result incomplete. To assess a line delivery address, set `DeliveryLineId` in SDK evidence or `deliveryLineId` in CLI JSON; the address is read from the uniquely identified line and any supplied address values must match it. These checks do not infer real-world facts from invoice XML.

The invoice CLI accepts this evidence through `--business-context=PATH`. Its JSON requires `validationDate` (ISO date). Optional fields are `invoiceType`, `hasPaymentDueDate`, `hasDeliveryDateOrPeriod`, `isGoodsSupply`, `deliveryAddressDiffers`, `deliveryAddressLine1`, `deliveryCity`, `deliveryPostalCode`, `deliveryCountry`, `depositDateKnownAndDifferent`, `deliveryDateKnownAndDifferent` and `lineSellers` (an array). The composite reads the invoice type from the XML; when `invoiceType` is supplied it must match. Omitted date-presence flags are read from the invoice. Each line-seller entry requires the boolean fields `isGroupWithoutParent` and `hasLineVatNumber`; `billingProcess` and `sellerHasVatNumber` can be supplied where known. Omitted seller evidence remains unknown. Unknown, duplicated or incorrectly typed fields are rejected. The caller must authenticate and bind all supplied facts to the invoice.

For a multi-seller or bidirectional invoice, `lineSellers` is either empty when external VAT-registration facts are unavailable, or contains one entry per top-level group in document order. Each CLI entry must include `lineId`; the composite checks it against the corresponding group, as well as the declared process, group status and VAT-identifier presence. Missing or duplicate line IDs make the context incomplete. SDK callers can also provide `FrenchBusinessLineSeller15.LineId` to bind their evidence to a specific group. `france-invoice-1.5-extensions` exposes the line ID, subtype, parent ID and seller VAT IDs for locating those groups; it does not establish registration status. CII VAT identifiers use scheme `VA`, and UBL identifiers use tax scheme `VAT`.

The composite also compares `hasPaymentDueDate` with the mapped BT-9 fields and `hasDeliveryDateOrPeriod` with mapped header and line delivery dates or the invoice period in the XML. Inconsistent context is reported as incomplete. Date syntax is checked separately; an application must still supply the real-world facts about whether the dates are known and different.

`French15CompositeValidator` and the CLI commands `france-1.5-invoice` and `france-1.5-cdar` combine an explicitly selected verified historical package with the implemented 1.5 additions. They replace the historical assertions for rules with changed semantics, retain the baseline manifest hash, and surface transport or directory evidence requirements. They report `Full15CoverageEstablished: false` and cannot return a complete valid outcome until the outstanding 1.5 coverage has been implemented and verified. They do not silently select a different package.

For authenticated package loading in either French composite CLI command, supply both `--public-key=PATH` and `--signature=PATH`. The RSA signature is checked against the trusted public key before the manifest and assets are loaded; a missing, invalid or mismatched signature fails the operation without falling back to unsigned loading. Omitting both options selects the existing unsigned mode, whose trust depends on package deployment.

Operators with licensed AFNOR 1.5 annexes can run `scripts/prepare-france-afnor15-codelists.py` with the local ZIP path, its independently trusted SHA-256 and a new output path under `var/`. The selected code lists remain local. `French15CodeLists.Load` requires the separately protected descriptor hash before offering exact list membership. `French15CodeListChecks.Check` applies the lists to selected invoice type, currency, payment, party and endpoint schemes, references, item classification, country, unit, note, attachment, adjustment and VAT fields; pass the loaded lists explicitly to `French15CompositeValidator.CheckInvoice` to include those checks. Code-list checks cover selected fields and do not establish full profile conformance. The historical baseline may still reject a code introduced only in 1.5.

When a UBL line status cannot be associated with the invoice because its document identifier is missing, the code-list result remains incomplete but retains findings for independent fields. The line status itself is not guessed.

The mapped country checks include the delivery country (BT-80) and item origin country (BT-159) for both CII and UBL, in addition to the selected party addresses.

For CII dates, the selected date-format code-list check covers both unqualified and qualified UN/CEFACT date values, including dates on referenced documents.

For CII multi-seller lines, the selected code-list checks also cover the line seller's country, private and legal identifier schemes, and electronic-address scheme. Legal identifier schemes of the mapped header parties are checked for CII and UBL.

For either composite CLI, supply both `--codelists=var/path/to/lists.json` and `--codelists-sha256=...`; the output records the descriptor identity. The selected CDAR checks include the referenced invoice type for invoice profiles and currencies on reported amounts. Only supply a hash obtained and protected independently of the document sender.

For CDV-10, `FrenchCdar15Supplement.CheckIrreceivableReference` accepts the separately obtained original filename and/or SBDH instance identifier. It checks the reference against this transport context; without either value it returns an incomplete result. Authenticating the transport context remains the caller's responsibility.

`FrenchCdarB2gRefusalReasons.Check` adds selected B2G refusal-reason checks, including the required sender identifier and explanatory note. Supply independently established B2G context with `isB2g` in the composite or `--b2g` / `--not-b2g` in the CLI. The five specified exclusive reasons are checked directly. With a trusted B2G reason list, the composite also binds shared codes to the invoice context when the B2G sender and refusal status are identified. Unknown context or an unavailable list leaves the relevant check incomplete.

For these refusal checks, a detail status identifies its own historical event. A historical refusal remains incomplete when its sender is unknown; duplicate or mixed-content status fields also leave the dependent checks incomplete.

For a status supplied only on a CDAR detail, the lifecycle supplement applies the reason and public-platform refusal-comment requirements to that detail. AFNOR also permits status history: a detail with a different status does not supply the current status's reason, comment or collected amount. Reason code lists use the detail status when present. A historical refusal's original sender and a historical rejection's direction cannot be inferred from the current message, so the affected list checks remain incomplete when those facts are needed.

For detail-only collected-payment status `212`, the supplement also applies the MEN amount and VAT-rate requirement and the public-platform explanation requirement for negative amounts.

For public-platform collected-payment status `212`, G7.36 requires a collection date and G7.45 requires allocation by VAT rate in the MEN details. The checks apply to reference-level and detail-only statuses.

Duplicate or mixed-content reference statuses also leave status-dependent checks incomplete, so the first value cannot silently determine whether status-specific exceptions apply.

`FrenchCdar15Supplement.CheckStatusTimestampContext` checks the CET requirement of CDV-18 using independently authenticated evidence about the status timestamp. Pass `true` or `false` only when the time basis is established; pass `null` when unknown. Missing or ambiguous timestamps and unknown evidence produce an incomplete result. The timestamp itself has no offset, and this separate check is not automatically included in the composite or CLI.

The invoice-date, seller and irreceivable-reference comparisons also leave duplicate or mixed-content reference statuses incomplete. A seller identifier is optional for status `501`, but is compared with supplied evidence when present.

Duplicate or mixed-content sender, issuer and recipient role fields similarly leave role-dependent lifecycle checks incomplete; independent findings remain available.

Both importers write only to a new directory below ignored `var/`. Source archives and private AFNOR documents or examples are not part of this repository. A checksum identifies the pinned bytes but does not itself authenticate their publisher; operators must independently protect rule bundles or require a signed manifest.

`scripts/prepare-france-invoice-package.py` similarly prepares the historical FNFE Factur-X BASIC-WL, EN16931 or EXTENDED profile, including the original profile-specific schema, Factur-X stylesheet and French business-rule stylesheet. These definitions are separately selected and pinned to the same FNFE release; they do not represent the current AFNOR 1.5 edition. The historical-profile CI replay uses public FNFE examples and generated negative cases. A separate CI job restores the authorized private AFNOR XML examples and codelists from encrypted environment secrets; it uploads only a summary, not the private examples or original archive.

`scripts/prepare-france-extended-ctc-package.py` prepares the historical FNFE EXTENDED-CTC-FR profile for CII D22B or UBL invoice and credit note. The packages use the exact profile identifier, original schema and both original rule stylesheets. They can also be supplied explicitly to the partial 1.5 composite, retaining the historical baseline identity and incomplete coverage status. The configured replay includes public CII and UBL invoices and exercises both composite routes; a configured credit-note profile is not itself a credit-note conformance result.

For the historical Factur-X profiles, FNFE also publishes a `_WARNING` variant of the French stylesheet. It is an alternative severity policy for the same assertion identifiers, not a separate set of rules to run in addition. The current import explicitly selects the non-`_WARNING` variant; it does not offer the alternate severity policy. Neither variant establishes AFNOR 1.5 compliance.

For Factur-X 1.10 / ZUGFeRD 2.6, `scripts/prepare-facturx-110-package.py` prepares all five profiles from the independently obtained, hash-pinned original archive. FeRD states that version 2.6 takes effect on 4 January 2027. `scripts/prepare-france-15-composite-package.py` can combine the verified 1.10 package with the historical FNFE French stylesheets for BASIC-WL, EN16931 and EXTENDED; its version explicitly says `1.5-partial-facturx-1.10.0`. In France, profile use and transitional periods must be assessed separately from whether an XML document passes a schema. The original FeRD archive and its licensed contents are not committed or redistributed by these scripts. [FeRD's 2.6 release description](https://www.ferd-net.de/publikationen-produkte/publikationen/detailseite/zugferd-26-deutsch) · [FNFE's Factur-X 1.10 page](https://fnfe-mpe.org/factur-x/).

```sh
python3 scripts/prepare-facturx-110-package.py /path/to/ZUGFeRD_2.6.0_DE.zip var/facturx-1.10
python3 scripts/prepare-france-15-composite-package.py var/facturx-1.10 /path/to/fnfe-1.4.0.04.zip var/france-1.5
```

Flow 10.1 reporting views retain individual CII and UBL detail-line notes and optional subject codes. The invoice fragment writes each note separately, truncating its text to 1,024 characters; trusted code-list validation and full reporting conformance remain separate.

The reporting composite also checks line-note subject codes against the caller-trusted note-subject list (G1.52). Without that list, the subject check remains incomplete.

Payment reporting checks present flow 10.2 and 10.4 currency codes against an explicitly trusted ISO 4217 list (G1.10). The CLI accepts `--codelists=PATH --codelists-sha256=SHA256`; omitted currency fields still require the separate currency evidence used by G6.27.

For flow 10.1, invoice lines are optional. The builder requires seller and buyer countries and can serialize explicitly supplied `FrenchReportingAdjustment15` document allowances and charges and a `FrenchReportingTaxRepresentative15` VAT identifier. For an adjustment with category O, a missing source rate maps to zero (MAP-31). The current grouped-invoice readers flag source header adjustments or tax representative data as unallocated; the builder refuses such views until the caller explicitly allocates the data to each group and clears the flag. The existing view and builder remain selected-field interfaces, and they do not detect every source field omitted by a reader.

`CheckTaxDetails` and the transaction composite check reporting VAT categories (G2.31), the document-allowance rate condition (G6.18), and the seller or representative VAT identifier for an exempt breakdown (G1.102). The builder applies the same conditions. The selected schema remains necessary for cardinalities and other structural constraints.

`CheckRegistration` and the SDK transaction composite accept `FrenchReportingRegistrationEvidence`, bound by SHA-256 and indexed by zero-based invoice/transaction group order. For G1.65 and G1.66 the caller supplies each party's French VAT liability and, when applicable, whether its reported SIREN is known to INSEE. Missing, ambiguous or mismatched evidence gives an incomplete check; the SDK does not query INSEE or authenticate the evidence. The CLI accepts this evidence via `--registration-context=PATH`, with `inputSha256` and a `byGroup` object whose `seller` and `buyer` objects can contain `subjectToFrenchVat` and `reportedSirenKnownToInsee` booleans. These checks do not establish complete flow 10.1 mapping or conformance.

`CheckInvoiceStructure` and the transaction composite check selected flow 10.1 field-table cardinalities, including buyer country, monetary currency, VAT category and fields within a reported line. `FR-REPORTING-10-1-CARDINALITY` is a local diagnostic, not an AFNOR rule number. Ambiguous duplicate structures remain incomplete. This check does not replace schema validation.

The BR-FR-03 date check also covers UBL date elements and CII date-time values outside the previously enumerated invoice fields, including dated references. CII formats 102, 203 and 204 are interpreted; other formats leave the date check incomplete.
