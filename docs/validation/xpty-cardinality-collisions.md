# Unresolved cardinality witness collisions

The full compiled transform aborted for the negative witnesses below. CI now also runs the syntax pattern in the original verified stylesheet against the same XML when the full SDK rejects it and the original transform reproduces the type error. The report records the document hash, original stylesheet hash, pattern, context and emitted rule and severity. A missing named diagnostic still fails the test. The scope of this evidence is the syntax pattern. The production pipeline continues to report incomplete validation when the full transform aborts. The observations come from
validation batch `48252345716`, especially jobs `148125597941` (Peppol) and
`148125597984` (XRechnung), and the corresponding retained replay reports.
The statements below describe the pinned transforms, not every possible CEN
implementation.

The XRechnung release contains CEN 1.3.16 UBL source SHA-256
`268d4f7a2688676695e6c69cba6fba69a6802604fee12cb544a6b30ff09555a3`
and bundled UBL runtime SHA-256
`759f2d2e830c7fd1d5a6e8b4f61e5dbafc7a7805862c4ae1c749eeac6adde698`.
The CII source is SHA-256
`54e0dc6d06cd7f17d268bb9696ff56f58d386ee28961c9bbef0a56718c400c89`
and bundled CII runtime SHA-256
`0911e927f13f9ae2cdc7f973643f27bf0ad3c5da02483c04a5b8a47eb4822199`.
The runtime files are respectively
`resources/ubl/2.1/xsl/EN16931-UBL-validation.xsl` and
`resources/cii/16b/xsl/EN16931-CII-validation.xsl` from the
[KoSIT 2026-08-31 release](https://github.com/itplr-kosit/validator-configuration-xrechnung/releases/tag/v2026-08-31).
Peppol 3.0.22 uses the same pinned UBL source hash, but compiles its own runtime;
its runtime-byte hash was not retained in the cited report, so byte identity
with the KoSIT transform is not asserted.

| Rule | Negative condition | Earlier conflicting expression in the bundled CEN runtime |
| --- | --- | --- |
| UBL-SR-09 | More than one seller `PartyLegalEntity/RegistrationName` | BR-06 calls `normalize-space(cac:AccountingSupplierParty/cac:Party/cac:PartyLegalEntity/cbc:RegistrationName)` on that same sequence. |
| UBL-SR-15 | More than one buyer `PartyLegalEntity/RegistrationName` | BR-07 calls `normalize-space(cac:AccountingCustomerParty/cac:Party/cac:PartyLegalEntity/cbc:RegistrationName)` on that same sequence. |
| UBL-SR-22 | More than one representative `PartyName/Name` within the same tax representative | BR-18 calls `normalize-space(cac:PartyName/cbc:Name)` in that same representative context. |
| CII-SR-477 | More than one header monetary `LineTotalAmount` | BR-CO-10 casts `xs:decimal(ram:LineTotalAmount)` without selecting one item; BR-DEC-09 also uses `substring-after(ram:LineTotalAmount,'.')`. |
| CII-SR-478 | More than one header monetary `ChargeTotalAmount` | BR-DEC-11 uses `substring-after(ram:ChargeTotalAmount,'.')`. |
| CII-SR-479 | More than one header monetary `AllowanceTotalAmount` | BR-DEC-10 uses `substring-after(ram:AllowanceTotalAmount,'.')`. |
| CII-SR-480 | More than one header monetary `TaxBasisTotalAmount` | BR-DEC-12 uses `substring-after(ram:TaxBasisTotalAmount,'.')`. |
| CII-SR-481 | More than one header monetary `RoundingAmount` | BR-DEC-17 uses `substring-after(ram:RoundingAmount,'.')`. |
| CII-SR-482 | More than one header monetary `GrandTotalAmount` | BR-DEC-14 uses `substring-after(ram:GrandTotalAmount,'.')`. |
| CII-SR-484 | More than one header monetary `TotalPrepaidAmount` | BR-DEC-16 uses `substring-after(ram:TotalPrepaidAmount,'.')`. |
| CII-SR-487 | More than one header monetary `DuePayableAmount` | BR-DEC-18 uses `substring-after(ram:DuePayableAmount,'.')`. |

Each CII `count` and conflicting `substring-after` apply to children of the
same `SpecifiedTradeSettlementHeaderMonetarySummation`; distributing the
values across separate parents does not falsify that cardinality assertion.
Adding empty values still produces multiple nodes. The cited CI log observed
`XPTY0004` before an SVRL result for these examples. An upstream change or an
independently justified execution strategy is needed to obtain a full native
report; this record is not an impossibility claim about unrelated engines.

For UBL-SR-11, -14 and -17, a narrower XML construction is possible: two
`PartyLegalEntity` elements can contain the duplicated `CompanyID` or
`CompanyLegalForm`, while only the first carries `RegistrationName`. The UBL
2.1 XSD allows the latter to be absent in the second entity. The generated
`ubl-sr-single-name-variants.json` declares these variants per exact scenario;
they have not yet been executed and are not counted as evidence of success.
