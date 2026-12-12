# French CDAR and reporting evidence checks

These focused checks require caller-authenticated facts. Input hashes bind the facts to captured bytes; they do not authenticate the source, establish legal applicability or prove complete conformance.

`FrenchTransactionReporting15Validator.CheckMargin` assesses G1.57 for TMA1 aggregate transactions. Facts use zero-based positions among invoice and transaction groups, the exact transaction currency, the independently established total taxable margin and the taxable margin at each numeric VAT rate. Expected amounts must already reflect the applicable rounding in that currency. Rate representations such as `20` and `20.0` compare numerically. Missing or conflicting facts, duplicate rate allocation, unknown currency, mismatched input and unused positions remain incomplete; independently established total and rate discrepancies remain errors. This does not derive margins from purchase and sales data, select a rounding method or validate all other report fields.

`FrenchReporting15Creation.Check` assesses G7.40 using report-bound creation, sender and platform facts. For WK senders, the caller authenticates whether the issuing platform generated the timestamp at creation. For DFH senders, the source's correction column describes a public-platform processing timestamp while the later rule refers to an issuing platform and creation time. The check returns an error only if both interpretations fail, completes successfully only if both pass, and otherwise remains incomplete. Its informational diagnostic distinguishes missing facts from a disagreement between the two interpretations. A DFH sender also conflicts with the separately implemented reporting sender-role check; its G7.40 result does not override that finding. Other sender roles, mismatched timestamp or sender facts, and unknown evidence remain incomplete. This check does not authenticate the platform or its clock.

`FrenchCdar15StatusTimeEvidence.Check` binds the CDV-18 time basis to the message hash and status timestamp. A non-platform exchange uses the authenticated CET fact. For a public-platform exchange it completes only when the supplied CET and Paris-time facts agree; differing or missing facts remain incomplete. An explicitly identified public-platform party conflicts with evidence claiming a non-platform exchange. This selected check does not determine the timezone from a timestamp without an offset, verify the evidence, or check other message timestamps.

The transaction and payment composites accept `FrenchReportingExternalEvidence` through their additional SDK overloads. `Creation` applies to both; `Margin` applies to transaction reports. The CLI accepts `--creation-context=PATH` for either report and `--margin-context=PATH` for transaction reports. For example:

```json
{"inputSha256":"<report-sha256>","localTimestamp":"20261210123000","senderScheme":"0238","senderId":"1234","generatedByIssuingPlatform":true,"generatedAtCreation":true}
```

```json
{"inputSha256":"<report-sha256>","byGroup":{"0":{"currencyCode":"EUR","totalTaxableMargin":"100.00","rates":[{"rate":"20","taxableMargin":"100.00"}]}}}
```

For DFH creation evidence, `generatedByPublicPlatform` and `matchesProcessingTimestamp` provide the facts for the alternative interpretation. Unknown facts may be `null`. The caller authenticates all facts and associates them with the exact report; the composite does not query the issuing platform.

The invoice lifecycle composite accepts `FrenchCdarStatusTime15Evidence` through `CheckCdarWithStatusTime` or `CheckCdarWithSchemaAndStatusTime`; the CLI accepts `--status-time-context=PATH`. For example:

```json
{"inputSha256":"<message-sha256>","statusTimestamp":"20260701120000","isPublicPlatformExchange":true,"usesCet":false,"usesParisTime":true}
```

For public exchanges, the composite reconciles the status timestamp's CET and Paris facts rather than retaining a rejection from just one interpretation. The legacy CET option and `status` entry in `--paris-timestamps` remain available; conflicting bound and legacy facts leave the assessment incomplete. If evidence is stale, the composite does not fall back to legacy status facts. Legacy non-platform assessment requires an explicit non-platform sender context; a missing party does not establish it. Message, receipt and detail timestamps retain their independent checks, and status timestamp syntax is still checked. Invoice status-time evidence supplied for another subject is reported as inapplicable.

Matching bound evidence can be supplemented by independently supplied exchange and legacy time-basis facts when its fields are unknown. Stale or unmatched CDAR reason records make reason-list checks incomplete, while independently established violations remain visible. For registration checks, unused group facts or unrelated aggregate context also leave the result incomplete without suppressing a separately established seller violation.

For G1.69, an aggregate group's optional `aggregateSellerSirenPresent` fact distinguishes an authenticated absence (`false`) from an unknown identifier (omitted). The absence is a violation only when the same bound group is B2C and its seller is subject to French VAT. A supplied SIREN or an INSEE result for a reported SIREN alongside an asserted absence leaves that group incomplete; other groups retain their findings. This fact concerns the identified seller, and does not establish a missing XML field mapping. For example:

```json
{"inputSha256":"<report-sha256>","byGroup":{"0":{"seller":{"subjectToFrenchVat":true},"aggregateIsB2C":true,"aggregateSellerSirenPresent":false}}}
```

An aggregate can instead authenticate `aggregateSellerBinding` as `{"source":"issuer"}` or `{"source":"invoiceSeller","invoiceGroupIndex":0}`. The latter index uses the same zero-based invoice/transaction group ordering as `byGroup`. The former requires one report issuer with role `SE`; neither relationship is inferred from the XML. The selected party must have one unambiguous scheme `0002` SIREN. When an independently supplied `aggregateSellerSiren` or seller `assessedSiren` is present, it must match that XML value before its registry result can be used. Invoice seller and buyer facts also accept `assessedSiren` to bind the INSEE result to the exact `CompanyId`; omitted values retain the existing report-hash and group/party binding. An unresolved XML link does not suppress a separately authenticated external seller failure, while contradictory identifiers remain incomplete. Unrecognized attributes on a party identifier leave that identifier comparison incomplete. Other groups' errors are retained. For example:

```json
{"inputSha256":"<report-sha256>","byGroup":{"0":{"seller":{"subjectToFrenchVat":true,"reportedSirenKnownToInsee":false,"assessedSiren":"123456789"},"aggregateIsB2C":true,"aggregateSellerBinding":{"source":"issuer"}}}}
```

If a requested XML link cannot be resolved, a registry result is not silently reassigned to `aggregateSellerSiren`. To establish an independent external registry failure in that case, supply the same valid SIREN in `seller.assessedSiren` and `aggregateSellerSiren`. An authenticated absence remains independent. When no XML link is requested, the group’s explicit external SIREN identifies the lookup subject. Conflicting identifiers cannot establish a registry failure. Unused identity facts for a non-liable party, or seller facts for a non-B2C aggregate, leave the assessment incomplete.

The authenticated relationship identifies a seller for comparing evidence; it does not put an invoice seller field inside the aggregate. Applicable B2C aggregate assessments remain incomplete because the supplied rule's listed invoice field and aggregate scope conflict. A hash binds facts to the report but does not authenticate them.

The evidence JSON readers reject duplicate properties, noncanonical group indexes and unknown fields. Missing facts remain incomplete. The registered synthetic cases cover these paths, but they do not establish full reporting or lifecycle conformance. G6.06, G6.07, G1.16, G1.69, CDV-CL-02, CDV-CL-04 and CDV-CL-09 retain their existing limitations in the private inventory.

`FrenchReporting15TransmissionUniqueness.Check` applies G8.05 from the supplied 1.5 material to transaction or payment reports using caller-authenticated, complete prior transmission history bound to the report SHA-256. It compares transmission ID, platform registration number, declarant SIREN, and both period dates. Missing, stale, malformed or ambiguous evidence yields an incomplete result; the SDK does not retrieve or authenticate history. This standalone check does not establish full reporting conformance.

Both reporting composites accept the history in `FrenchReportingExternalEvidence.TransmissionHistory`; the CLI option `--transmission-history=PATH` reads a separate JSON file, for example:

```json
{"inputSha256":"<report-sha256>","priorTransmissions":[{"transmissionId":"REPORT-1","platformId":"1234","declarantSiren":"123456789","periodStart":"2026-09-01","periodEnd":"2026-09-30"}]}
```

The caller must supply the complete relevant history, including an empty array when there are no prior transmissions. A hash binds the evidence to the input but does not authenticate the history. Existing composite calls remain supported and report G8.05 as incomplete when the history is omitted. A proven duplicate remains a rejection even if another check is incomplete.

The supplied 1.5 material's G6.22, G7.51 and G8.01 restrict transmissions sent to the public platform. Both reporting composites accept an authenticated exchange fact through `FrenchReportingExternalEvidence.PublicPlatform`; the CLI uses `--public-platform-context=PATH` with `{"inputSha256":"<report-sha256>","sentToPublicPlatform":true}`. For a confirmed public-platform exchange, the selected checks require the platform identifier with scheme 0238 and four characters, sender role WK, and transmission type IN or RE. A confirmed non-public exchange makes these three checks inapplicable. Missing, stale or ambiguous evidence leaves them incomplete. When valid context is supplied, the related EREP sender and transmission checks use that context in place of inferring it from the identifier prefix. The fact is caller-authenticated; the hash only binds it to the report.

A malformed record in supplied transmission history makes the uniqueness check incomplete, but a separate valid matching record still establishes a G8.05 duplicate. Stale or unbound history cannot establish a duplicate.

G8.05 comparison also requires unambiguous identifier and period leaf fields and the reporting date-year limits from G1.36. Unsupported attributes or out-of-range years leave the comparison incomplete rather than establishing a duplicate from uncertain fields.

Payment checks continue with later groups and subtotals after an ambiguous or missing field makes one group or subtotal incomplete. Independently established errors remain available to the composite, subject to the existing input and diagnostic limits.
