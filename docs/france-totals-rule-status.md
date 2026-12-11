# French invoice totals and payment rule status

This status concerns AFNOR 1.5 invoice totals, payment instructions and group amounts in the supported CII and UBL mappings. It is a source and code review, not evidence that the code was compiled or executed. Inputs outside configured limits and ambiguous XML or unauthenticated external facts remain incomplete. It is not an exhaustive inventory of all invoice, VAT, lifecycle or reporting rules.

The following rule algorithms are implemented for their applicable supported syntax and unambiguous operands:

| Rules | Implemented scope |
| --- | --- |
| BR-FREXT-08, BR-FXEXT-08 | Exact sums of direct DETAIL and GROUP children for each GROUP with a net amount, including nested groups; INFORMATION is excluded. |
| BR-FREXT-CO-10, BR-FXEXT-CO-10 | Detail and untyped line sums with one cent per included line. |
| BR-FREXT-CO-11, BR-FXEXT-CO-11 | Document allowance sum with one cent per allowance. |
| BR-FREXT-CO-12 | Document charge sum with one cent per BT-99 charge, as written in the 1.5 annex. |
| BR-FR-CO-06 | Advance payment date comparison when the caller supplies the applicable authenticated facts; absent or conflicting facts remain incomplete. |
| BR-FR-CO-09, BR-FR-CO-12 | Already-paid amounts and actual payment date; EUR accounting currency and VAT total for non-EUR invoices. External payment-date evidence is required where applicable. |

The following remain incomplete:

| Rules | Remaining cases |
| --- | --- |
| BR-CO-10–13 | Complete profile-specific and malformed-structure audit remains outstanding. BASIC-WL intentionally omits reconciliation against line and adjustment detail. |
| BR-CO-14, BR-CO-15 | A UBL tax total containing nonzero VAT and non-VAT subtotals cannot be bound unambiguously to BT-110; unknown tax classifications and currencies also prevent assessment. |
| BR-FXEXT-CO-12 | A missing charge total with only CII logistics fees remains incomplete because the supplied historical stylesheet and the 1.5 formula differ. |
| BR-FREXT-CO-13, BR-FXEXT-CO-13 | The 1.5 annex formula omits logistics fees while historical implementations include them; their interaction and all profile-specific paths need further review. |
| BR-FREXT-CO-15, BR-FXEXT-CO-15 | Nonzero mixed UBL tax totals and ambiguous currency or line data can prevent assessment; a full applicability audit is outstanding. |
| BR-CO-16, BR-FXEXT-CO-16 | Third-party adjustments are evaluated for CII Factur-X EXTENDED; financial adjustments under other or unidentified profiles remain incomplete. |
| BR-49–51, BR-61, BR-CO-25 | Payment instructions and transfer codes 30/58 are checked; other payment representations and the supplied BR-51 masking/severity differences need review. |
| BR-FR-DEC-01 | Mapped amounts and supplied UBL group gross evidence are checked, but complete extension-field coverage has not been established. |
| BR-FR-MV-05, BR-FR-MV-09, BR-FR-MV-10 | Selected group net, tax and gross checks exist. BR-FR-MV-10 remains incomplete when counting direct versus deeper DETAIL descendants changes the outcome; the complete group-tax and external-evidence paths need audit. |
| BR-FR-MVMAP-01, BR-FR-MVMAP-02 | The code builds selected intermediate views; complete seller-specific invoice and reporting-flow construction and allocation are not established. |

The regression cases are prepared but have not been run. Neither a passing focused check nor this table establishes invoice conformance.
