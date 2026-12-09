# Identifier checks

## eDelivery participant identifiers

The source is the [OpenPeppol eDelivery identifier scheme list 9.8](https://github.com/OpenPEPPOL/edec-codelists/blob/f553ec52aab4bcd07f1b88ff4f5f2a75b4af86f2/publication/v9.8/Peppol%20Code%20Lists%20-%20Participant%20identifier%20schemes%20v9.8.json). The loader accepts only entries marked active and registrable. `PeppolSchemeFormats` applies the explicit regular-expression and character-repertoire descriptions to ISO 6523 participant values for 0002, 0007, 0009, 0060, 0088, 0096, 0097, 0106, 0151, 0158, 0183, 0184, 0190, 0191, 0192, 0195, 0196, 0198, 0199, 0200, 0201, 0204, 0208, 0210, 0211, 0216, 0218, 0225, 0235, 0240, 0242, 0244, 0245, 0246, 0248, 9910 and 9915. It checks the published checksums for 0002, 0007, 0088, 0151, 0158, 0183, 0191, 0192, 0196, 0198, 0199, 0200, 0208, 0211 and 9910. A failure prevents enqueue or send. These eDelivery list entries do not assign Schematron rule IDs or severity flags; the client treats its configured registration policy as a rejection.

The 0097 entry refers to an external historical checksum algorithm which the source itself says it could not locate; its numeric length is checked, but its check digit needs independent verification. Entry 0209 refers to an external GS1 application standard without specifying a machine-readable expression in the list. Other entries with narrative or externally maintained requirements are subject to their issuer's verification; absence of a local rejection does not establish registration or legal validity. Check digit and format checks do not establish that an identifier is assigned to the stated party.

## Peppol BIS Billing 3.0 UBL

The source is the [pinned Billing Schematron](https://github.com/OpenPEPPOL/peppol-bis-invoice-3/blob/38d693d71d28d813781323a6ca97324edcc4d239/rules/sch/PEPPOL-EN16931-UBL.sch). `PeppolBillingParticipantRules.ValidateEndpoints` checks the common rules on `cbc:EndpointID`, `cac:PartyIdentification/cbc:ID` and `cbc:CompanyID` when the corresponding `schemeID` is present. It throws for fatal findings and returns warnings with rule ID, scheme and value. The client uses the fatal result; callers needing warnings can call this method directly. Full invoice validation remains necessary for missing identifiers, EAS/ICD code lists, country-dependent requirements, other document fields and all other BIS rules.

| Rule ID | Scheme | Severity | Check |
| --- | --- | --- | --- |
| PEPPOL-COMMON-R040 | 0088 | fatal | GLN mod-10 check |
| PEPPOL-COMMON-R041 | 0192 | fatal | Norwegian nine-digit mod-11 check |
| PEPPOL-COMMON-R042 | 0184 | fatal | Eight digits, optionally prefixed DK |
| PEPPOL-COMMON-R052 | 0096 | fatal | Ten digits |
| PEPPOL-COMMON-R053 | 0198 | fatal | DK plus eight digits |
| PEPPOL-COMMON-R043 | 0208 | fatal | Belgian ten-digit mod-97 check |
| PEPPOL-COMMON-R049 | 0007 | fatal | Swedish ten-digit Luhn check |
| PEPPOL-COMMON-R050 | 0151 | fatal | Australian eleven-digit ABN mod-89 check |
| PEPPOL-COMMON-R044 | 0201 | warning | Italian IPA format |
| PEPPOL-COMMON-R045 | 0210 | warning | Italian fiscal-code format |
| PEPPOL-COMMON-R046 | 9907 | warning | Italian fiscal-code format on EndpointID only |
| PEPPOL-COMMON-R047 | 0211 | warning | Italian VAT format/checksum when prefixed IT |
| PEPPOL-COMMON-R054 | 0106 | warning | Eight digits |
| PEPPOL-COMMON-R055 | 0190 | warning | Twenty digits |
| PEPPOL-COMMON-R056-1 | 9944 | warning | Dutch VAT format |
| PEPPOL-COMMON-R056-2 | VAT | warning | Dutch VAT format on PartyTaxScheme/CompanyID when VAT and prefixed NL |
| PEPPOL-COMMON-R057 | 0217 | warning | Twelve digits |

Other applicable Schematron assertions, including CL008 for endpoint scheme membership, R010/R020 for endpoint presence and country-specific checks such as GR-R-009/010, are implemented by the full Billing rule package, not by this helper. `PeppolAs4Client` and `PeppolInboundMessageVerifier` validate Billing payloads through that package and reject errors or incomplete validation; warnings do not make a document invalid. The helper is also available separately when its detailed warnings are needed.
