# French invoice totals and payment rule status

This status concerns AFNOR 1.5 invoice totals, payment instructions and group amounts in the supported CII and UBL mappings. It is a source and code review, not evidence that the code was compiled or executed. Inputs outside configured limits and ambiguous XML or unauthenticated external facts remain incomplete. It is not an exhaustive inventory of all invoice, VAT, lifecycle or reporting rules.

No rule in this inventory is claimed fully implemented across every applicable path: the profile, malformed-input and evidence audits described below are not complete. The following algorithms are implemented for the listed supported syntax and unambiguous operands:

| Rules | Implemented scope |
| --- | --- |
| BR-FREXT-08, BR-FXEXT-08 | Exact sums of direct DETAIL and GROUP children for each GROUP with a net amount, including nested groups; INFORMATION is excluded. |
| BR-FREXT-CO-10, BR-FXEXT-CO-10 | Detail and untyped line sums with one cent per included line. |
| BR-FREXT-CO-11, BR-FXEXT-CO-11 | Document allowance sum with one cent per allowance. |
| BR-FREXT-CO-12 | Document charge sum with one cent per BT-99 charge, as written in the 1.5 annex. |
| BR-53 | When a supported non-minimum profile declares an accounting currency distinct from the invoice currency, a mapped VAT total in that currency is required. Same-currency selection and ambiguous VAT classification remain incomplete. |
| BR-49, BR-CO-25 | Payment instructions require a means code; a positive payable amount requires a due date or payment terms. UBL invoice and credit-note due dates use their distinct AFNOR BT-9 locations. Date syntax and code-list membership are separate checks. |
| BR-FR-CO-06 | Advance payment date comparison for invoice types 386, 500 and 503 using source-bound caller-authenticated determination and date facts; absent or conflicting facts remain incomplete. |
| BR-FR-CO-09, BR-FR-CO-12 | Already-paid amounts and actual payment date; EUR accounting currency and VAT total for non-EUR invoices. Source-bound caller-authenticated payment-date evidence is supported where applicable. |

The following remain incomplete:

| Rules | Remaining cases |
| --- | --- |
| BR-CO-10–13 | Duplicate CII line-settlement and charge-indicator wrappers now leave the affected sums incomplete; a complete profile-specific and malformed-structure audit remains outstanding. BASIC-WL intentionally omits reconciliation against line and adjustment detail. |
| BR-FREXT-08, BR-FXEXT-08, BR-FREXT-CO-10, BR-FXEXT-CO-10, BR-FREXT-CO-11, BR-FXEXT-CO-11, BR-FREXT-CO-12 | The algorithms above cover unambiguous inputs; full profile and malformed-structure coverage remains to be audited. Duplicate CII indicator wrappers are incomplete. A missing adjustment total is reported when an independently valid component establishes its need, even if another component is invalid. |
| BR-CO-14, BR-CO-15 | A UBL tax total containing nonzero VAT and non-VAT subtotals cannot be bound unambiguously to BT-110; unknown tax classifications and currencies also prevent assessment. |
| BR-FXEXT-CO-12 | A missing charge total with only CII logistics fees remains incomplete because the supplied historical stylesheet and the 1.5 formula differ. |
| BR-FREXT-CO-13, BR-FXEXT-CO-13 | The 1.5 annex formula omits logistics fees while historical implementations include them; their interaction and all profile-specific paths need further review. |
| BR-FREXT-CO-15, BR-FXEXT-CO-15 | Nonzero mixed UBL tax totals and ambiguous currency or line data can prevent assessment; a missing-VAT gross/net mismatch is independently reported even when line amounts are unavailable. A full applicability audit is outstanding. |
| BR-CO-16, BR-FXEXT-CO-16 | Third-party adjustments are evaluated for CII Factur-X EXTENDED; financial adjustments under other or unidentified profiles remain incomplete. Duplicate transaction, settlement, context and currency fields no longer produce a calculated result. |
| BR-50, BR-61 | Transfer codes 30/58 are checked. Surrounding XML whitespace is normalized for UBL; padded CII transfer codes remain incomplete because the historical match expression differs. Classification and account requirements for other payment representations need review. |
| BR-49, BR-CO-25 | The algorithms above cover mapped payment instructions and positive payable amounts. Duplicate or malformed due-date fields remain incomplete even when another term is present, while independent payment-code findings are retained. A complete malformed-structure and alternate-representation audit remains outstanding. |
| BR-51 | Missing card identifiers and fewer than four visible digits are reported. Hidden suffixes, non-ASCII digits, more than six visible digits and UBL `NetworkID` remain incomplete; more than ten visible digits also triggers a warning. The 1.5 and historical masking/severity differences remain unresolved. |
| BR-FR-DEC-01 | Mapped amounts and supplied UBL group gross evidence are checked, but complete extension-field coverage has not been established. |
| BR-FR-CO-06, BR-FR-CO-09, BR-FR-CO-12 | The checks above require applicable authenticated facts where noted; BR-FR-CO-12 excludes identified non-VAT UBL totals, isolates EUR amounts from explicitly other-currency totals and preserves a definite accounting-currency violation when the VAT total is ambiguous. Mixed tax totals, missing currency identifiers and remaining representations need review. |
| BR-FR-MV-05 | Root group net totals are compared with direct children only when their currency and amount fields can be bound unambiguously. Cyclic parent graphs, duplicate line amount wrappers, and missing or unrecognized billing frameworks are incomplete. A complete malformed-structure audit remains outstanding. |
| BR-FR-MV-09 | Tagged VAT breakdowns are summed for the matching group; identified non-VAT taxes are excluded, and ambiguous classification, reason, amount or currency leaves the comparison incomplete. Remaining XML mappings and evidence paths need audit. |
| BR-FR-MV-10 | Gross/net/VAT checks retain independent group findings when another group's tax, net, gross, invoice reference or seller process is ambiguous. If the hierarchy is invalid, a uniquely identified group's discrepancy exceeding one cent for every document line still establishes a violation. Foreign-currency gross amounts are not compared. Counting direct versus deeper DETAIL descendants remains ambiguous when it changes the outcome; UBL gross amounts require caller-authenticated context, and duplicate line IDs, malformed structural wrappers and cycles can prevent assessment. |
| BR-FR-MVMAP-01, BR-FR-MVMAP-02 | The code builds selected intermediate views; complete seller-specific invoice and reporting-flow construction and allocation are not established. |

The [integrated smoke matrix](https://github.com/debuggerone/e-invoice-validator/actions/runs/49556676589) exercised the totals and payment cases. See the [support contract](france-lts.md) for profile and evidence requirements.
