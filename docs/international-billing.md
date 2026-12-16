# International BIS Billing and bank details

Use these routes when the other party accepts **Peppol BIS Billing 3.1.0**. Each route reads, generates and validates UBL invoices and credit notes and supports conversion from ERP JSON v1 or invoice XML. Either the seller or the buyer must be in the selected market.

All 108 international routes use the shared BIS document format. The 31 routes with a registered IBAN structure also check local account formats. Domestic fiscal documents, clearance and live delivery require separate integrations.

## 38 additional markets on main

These routes are ordered by 2025 merchandise trade, using the sum of World Bank [imports](https://data.worldbank.org/indicator/TM.VAL.MRCH.CD.WT) and [exports](https://data.worldbank.org/indicator/TX.VAL.MRCH.CD.WT) among remaining eligible countries. Values are in billions of current US dollars, from the 11 November 2026 data release. Currency and minor units follow [ISO 4217 list one](https://www.six-group.com/dam/download/financial-information/data-center/iso-currrency/lists/list-one.xml) dated 17 September 2026. A dash means no local IBAN pattern is registered in the route.

Use an explicitly registered GLN, D-U-N-S or LEI. Honduras, Mongolia, Djibouti, Mauritania and Sudan also support local IBAN addresses under scheme 9918. The currency column is a billing example. The selected route preserves foreign currencies. Fractional final payments in PYG, GNF and DJF produce a settlement warning without changing the amount.

| Market | CLI and API route | Currency | Minor units | IBAN length | Trade (USD bn) |
| --- | --- | --- | ---: | ---: | ---: |
| Iran (IR) | `iran` | IRR | 2 | — | 178.86 |
| Uzbekistan (UZ) | `uzbekistan` | UZS | 2 | — | 65.40 |
| Cambodia (KH) | `cambodia` | KHR | 2 | — | 65.16 |
| Democratic Republic of the Congo (CD) | `democratic-republic-of-the-congo` | CDF | 2 | — | 60.20 |
| Angola (AO) | `angola` | AOA | 2 | — | 47.46 |
| Panama (PA) | `panama` | PAB | 2 | — | 37.67 |
| Honduras (HN) | `honduras` | HNL | 2 | 28 | 30.64 |
| Paraguay (PY) | `paraguay` | PYG | 0 | — | 30.21 |
| Myanmar (MM) | `myanmar` | MMK | 2 | — | 29.63 |
| Guyana (GY) | `guyana` | GYD | 2 | — | 28.91 |
| Mongolia (MN) | `mongolia` | MNT | 2 | 20 | 27.07 |
| Zambia (ZM) | `zambia` | ZMW | 2 | — | 26.48 |
| Guinea (GN) | `guinea` | GNF | 0 | — | 23.45 |
| Laos (LA) | `laos` | LAK | 2 | — | 22.72 |
| Venezuela (VE) | `venezuela` | VES | 2 | — | 22.41 |
| Turkmenistan (TM) | `turkmenistan` | TMT | 2 | — | 20.32 |
| Papua New Guinea (PG) | `papua-new-guinea` | PGK | 2 | — | 20.16 |
| Zimbabwe (ZW) | `zimbabwe` | ZWG | 2 | — | 19.82 |
| Bolivia (BO) | `bolivia` | BOB | 2 | — | 19.73 |
| Mozambique (MZ) | `mozambique` | MZN | 2 | — | 17.31 |
| Brunei (BN) | `brunei` | BND | 2 | — | 16.53 |
| Kyrgyzstan (KG) | `kyrgyzstan` | KGS | 2 | — | 15.82 |
| Namibia (NA) | `namibia` | NAD | 2 | — | 15.45 |
| Trinidad and Tobago (TT) | `trinidad-and-tobago` | TTD | 2 | — | 12.61 |
| Djibouti (DJ) | `djibouti` | DJF | 0 | 27 | 12.35 |
| Botswana (BW) | `botswana` | BWP | 2 | — | 11.51 |
| Syria (SY) | `syria` | SYP | 2 | — | 11.29 |
| Tajikistan (TJ) | `tajikistan` | TJS | 2 | — | 10.80 |
| Cuba (CU) | `cuba` | CUP | 2 | — | 10.37 |
| Mauritania (MR) | `mauritania` | MRU | 2 | 27 | 10.20 |
| Jamaica (JM) | `jamaica` | JMD | 2 | — | 9.37 |
| Sudan (SD) | `sudan` | SDG | 2 | 18 | 9.00 |
| Madagascar (MG) | `madagascar` | MGA | 2 | — | 7.74 |
| Bahamas (BS) | `bahamas` | BSD | 2 | — | 6.23 |
| Haiti (HT) | `haiti` | HTG | 2 | — | 5.18 |
| Suriname (SR) | `suriname` | SRD | 2 | — | 4.89 |
| Malawi (MW) | `malawi` | MWK | 2 | — | 4.61 |
| Liberia (LR) | `liberia` | LRD | 2 | — | 4.56 |

## Original 20 IBAN routes

The route name is the .NET dictionary key, CLI command and REST path segment. Length includes the country code and both check digits.

| Market | Route | Country | IBAN length |
| --- | --- | --- | ---: |
| Bahrain | `bahrain` | BH | 22 |
| Brazil | `brazil` | BR | 29 |
| Costa Rica | `costa-rica` | CR | 22 |
| Dominican Republic | `dominican-republic` | DO | 28 |
| Egypt | `egypt` | EG | 29 |
| El Salvador | `el-salvador` | SV | 28 |
| Guatemala | `guatemala` | GT | 28 |
| Iraq | `iraq` | IQ | 23 |
| Israel | `israel` | IL | 23 |
| Jordan | `jordan` | JO | 30 |
| Kuwait | `kuwait` | KW | 30 |
| Lebanon | `lebanon` | LB | 28 |
| Mauritius | `mauritius` | MU | 30 |
| Nicaragua | `nicaragua` | NI | 28 |
| Pakistan | `pakistan` | PK | 24 |
| Qatar | `qatar` | QA | 29 |
| Saint Lucia | `saint-lucia` | LC | 32 |
| Saudi Arabia | `saudi-arabia` | SA | 24 |
| Seychelles | `seychelles` | SC | 31 |
| Tunisia | `tunisia` | TN | 24 |

## Additional markets in 1.3.0

The following 50 routes use the same SDK, CLI and authenticated API operations as Brazil below. The currency is a reference for local billing. A route preserves the supplied document currency and does not apply exchange rates. National tax filing, domestic clearance and network onboarding are separate from cross-border billing.

| Issue | Market | Route | Currency | Reference and source |
| --- | --- | --- | --- | --- |
| [#666](https://github.com/debuggerone/e-invoice-validator/issues/666) | Nigeria (NG) | `nigeria` | NGN | [TIN](https://docs.peppol.eu/edelivery/codelists/v9.8/Peppol%20Code%20Lists%20-%20Participant%20identifier%20schemes%20v9.8.html) |
| [#667](https://github.com/debuggerone/e-invoice-validator/issues/667) | United States (US) | `united-states` | USD | [EIN](https://www.irs.gov/forms-pubs/about-form-ss-4) |
| [#668](https://github.com/debuggerone/e-invoice-validator/issues/668) | Taiwan (TW) | `taiwan` | TWD | [UBN](https://docs.peppol.eu/edelivery/codelists/v9.8/Peppol%20Code%20Lists%20-%20Participant%20identifier%20schemes%20v9.8.html) |
| [#669](https://github.com/debuggerone/e-invoice-validator/issues/669) | Burundi (BI) | `burundi` | BIF | [IBAN](https://www.swift.com/swift-resource/9606/download) |
| [#670](https://github.com/debuggerone/e-invoice-validator/issues/670) | Libya (LY) | `libya` | LYD | [IBAN](https://www.swift.com/swift-resource/9606/download) |
| [#671](https://github.com/debuggerone/e-invoice-validator/issues/671) | Somalia (SO) | `somalia` | SOS | [IBAN](https://www.swift.com/swift-resource/9606/download) |
| [#672](https://github.com/debuggerone/e-invoice-validator/issues/672) | São Tomé and Príncipe (ST) | `sao-tome-and-principe` | STN | [IBAN](https://www.swift.com/swift-resource/9606/download) |
| [#673](https://github.com/debuggerone/e-invoice-validator/issues/673) | Timor-Leste (TL) | `timor-leste` | USD | [IBAN](https://www.swift.com/swift-resource/9606/download) |
| [#674](https://github.com/debuggerone/e-invoice-validator/issues/674) | Yemen (YE) | `yemen` | YER | [IBAN](https://www.swift.com/swift-resource/9606/download) |
| [#675](https://github.com/debuggerone/e-invoice-validator/issues/675) | Benin (BJ) | `benin` | XOF | [XOF](https://www.six-group.com/dam/download/financial-information/data-center/iso-currrency/lists/list-one.xml) |
| [#676](https://github.com/debuggerone/e-invoice-validator/issues/676) | Burkina Faso (BF) | `burkina-faso` | XOF | [XOF](https://www.six-group.com/dam/download/financial-information/data-center/iso-currrency/lists/list-one.xml) |
| [#677](https://github.com/debuggerone/e-invoice-validator/issues/677) | Côte d’Ivoire (CI) | `ivory-coast` | XOF | [XOF](https://www.six-group.com/dam/download/financial-information/data-center/iso-currrency/lists/list-one.xml) |
| [#678](https://github.com/debuggerone/e-invoice-validator/issues/678) | Guinea-Bissau (GW) | `guinea-bissau` | XOF | [XOF](https://www.six-group.com/dam/download/financial-information/data-center/iso-currrency/lists/list-one.xml) |
| [#679](https://github.com/debuggerone/e-invoice-validator/issues/679) | Mali (ML) | `mali` | XOF | [XOF](https://www.six-group.com/dam/download/financial-information/data-center/iso-currrency/lists/list-one.xml) |
| [#680](https://github.com/debuggerone/e-invoice-validator/issues/680) | Niger (NE) | `niger` | XOF | [XOF](https://www.six-group.com/dam/download/financial-information/data-center/iso-currrency/lists/list-one.xml) |
| [#681](https://github.com/debuggerone/e-invoice-validator/issues/681) | Senegal (SN) | `senegal` | XOF | [XOF](https://www.six-group.com/dam/download/financial-information/data-center/iso-currrency/lists/list-one.xml) |
| [#682](https://github.com/debuggerone/e-invoice-validator/issues/682) | Togo (TG) | `togo` | XOF | [XOF](https://www.six-group.com/dam/download/financial-information/data-center/iso-currrency/lists/list-one.xml) |
| [#683](https://github.com/debuggerone/e-invoice-validator/issues/683) | Cameroon (CM) | `cameroon` | XAF | [XAF](https://www.six-group.com/dam/download/financial-information/data-center/iso-currrency/lists/list-one.xml) |
| [#684](https://github.com/debuggerone/e-invoice-validator/issues/684) | Central African Republic (CF) | `central-african-republic` | XAF | [XAF](https://www.six-group.com/dam/download/financial-information/data-center/iso-currrency/lists/list-one.xml) |
| [#685](https://github.com/debuggerone/e-invoice-validator/issues/685) | Chad (TD) | `chad` | XAF | [XAF](https://www.six-group.com/dam/download/financial-information/data-center/iso-currrency/lists/list-one.xml) |
| [#686](https://github.com/debuggerone/e-invoice-validator/issues/686) | Republic of the Congo (CG) | `republic-of-the-congo` | XAF | [XAF](https://www.six-group.com/dam/download/financial-information/data-center/iso-currrency/lists/list-one.xml) |
| [#687](https://github.com/debuggerone/e-invoice-validator/issues/687) | Equatorial Guinea (GQ) | `equatorial-guinea` | XAF | [XAF](https://www.six-group.com/dam/download/financial-information/data-center/iso-currrency/lists/list-one.xml) |
| [#688](https://github.com/debuggerone/e-invoice-validator/issues/688) | Gabon (GA) | `gabon` | XAF | [XAF](https://www.six-group.com/dam/download/financial-information/data-center/iso-currrency/lists/list-one.xml) |
| [#689](https://github.com/debuggerone/e-invoice-validator/issues/689) | Canada (CA) | `canada` | CAD | [BN](https://www.oecd.org/content/dam/oecd/en/topics/policy-issue-focus/aeoi/canada-tin.pdf) |
| [#690](https://github.com/debuggerone/e-invoice-validator/issues/690) | Mexico (MX) | `mexico` | MXN | [RFC](https://www.oecd.org/content/dam/oecd/en/topics/policy-issue-focus/aeoi/mexico-tin.pdf) |
| [#691](https://github.com/debuggerone/e-invoice-validator/issues/691) | Argentina (AR) | `argentina` | ARS | [CUIT](https://www.oecd.org/content/dam/oecd/en/topics/policy-issue-focus/aeoi/tin_argentina.pdf) |
| [#692](https://github.com/debuggerone/e-invoice-validator/issues/692) | Chile (CL) | `chile` | CLP | [RUT](https://www.oecd.org/content/dam/oecd/en/topics/policy-issue-focus/aeoi/chile-tin.pdf) |
| [#693](https://github.com/debuggerone/e-invoice-validator/issues/693) | Colombia (CO) | `colombia` | COP | [NIT](https://www.oecd.org/content/dam/oecd/en/topics/policy-issue-focus/aeoi/colombia-tin.pdf) |
| [#694](https://github.com/debuggerone/e-invoice-validator/issues/694) | Peru (PE) | `peru` | PEN | [RUC](https://www.oecd.org/content/dam/oecd/en/topics/policy-issue-focus/aeoi/peru-tin.pdf) |
| [#695](https://github.com/debuggerone/e-invoice-validator/issues/695) | Uruguay (UY) | `uruguay` | UYU | [RUT](https://www.oecd.org/content/dam/oecd/en/topics/policy-issue-focus/aeoi/uruguay-tin.pdf) |
| [#696](https://github.com/debuggerone/e-invoice-validator/issues/696) | Ecuador (EC) | `ecuador` | USD | [RUC](https://www.oecd.org/content/dam/oecd/en/topics/policy-issue-focus/aeoi/ecuador-tin.pdf) |
| [#697](https://github.com/debuggerone/e-invoice-validator/issues/697) | South Africa (ZA) | `south-africa` | ZAR | [VAT](https://www.sars.gov.za/guide-to-completing-the-value-added-tax-vat201-return/) |
| [#698](https://github.com/debuggerone/e-invoice-validator/issues/698) | Kenya (KE) | `kenya` | KES | [PIN](https://www.oecd.org/content/dam/oecd/en/topics/policy-issue-focus/aeoi/kenya-tin.pdf) |
| [#699](https://github.com/debuggerone/e-invoice-validator/issues/699) | Uganda (UG) | `uganda` | UGX | [TIN](https://www.oecd.org/content/dam/oecd/en/topics/policy-issue-focus/aeoi/uganda-tin.pdf) |
| [#700](https://github.com/debuggerone/e-invoice-validator/issues/700) | Tanzania (TZ) | `tanzania` | TZS | [TIN](https://tanesw.tra.go.tz/ptle/info/tininfo/ptle0513001q?menuId=menu_ptle0073) |
| [#701](https://github.com/debuggerone/e-invoice-validator/issues/701) | Rwanda (RW) | `rwanda` | RWF | [TIN](https://www.rra.gov.rw/fileadmin/user_upload/RRA_Taxation_Procedures_2023.pdf#page=6) |
| [#702](https://github.com/debuggerone/e-invoice-validator/issues/702) | Ghana (GH) | `ghana` | GHS | [TIN](https://www.oecd.org/content/dam/oecd/en/topics/policy-issue-focus/aeoi/ghana-tin.pdf) |
| [#703](https://github.com/debuggerone/e-invoice-validator/issues/703) | Morocco (MA) | `morocco` | MAD | [ICE](https://www.ompic.ma/fr/identifiant-commun-de-lentreprise) |
| [#704](https://github.com/debuggerone/e-invoice-validator/issues/704) | Algeria (DZ) | `algeria` | DZD | [NIF](https://www.mfdgi.gov.dz/fr/professionnels/nouveau-contribuable-fr/ouvrir-dossier-fiscal) |
| [#705](https://github.com/debuggerone/e-invoice-validator/issues/705) | Ethiopia (ET) | `ethiopia` | ETB | [TIN](https://www.hra.gov.et/services/tin) |
| [#706](https://github.com/debuggerone/e-invoice-validator/issues/706) | India (IN) | `india` | INR | [GSTIN](https://einvoice6.gst.gov.in/content/wp-content/uploads/2022/07/notification-60-central-tax-english-2020.pdf?x16745=#page=6) |
| [#707](https://github.com/debuggerone/e-invoice-validator/issues/707) | China (CN) | `china` | CNY | [USCC](https://www.chinatax.gov.cn/download/ssxxjhzt/china.pdf#page=14) |
| [#708](https://github.com/debuggerone/e-invoice-validator/issues/708) | South Korea (KR) | `south-korea` | KRW | [BRN](https://www.oecd.org/content/dam/oecd/en/topics/policy-issue-focus/aeoi/korea-tin.pdf) |
| [#709](https://github.com/debuggerone/e-invoice-validator/issues/709) | Indonesia (ID) | `indonesia` | IDR | [NPWP](https://www.oecd.org/content/dam/oecd/en/topics/policy-issue-focus/aeoi/indonesia-tin.pdf) |
| [#710](https://github.com/debuggerone/e-invoice-validator/issues/710) | Thailand (TH) | `thailand` | THB | [TIN](https://www.oecd.org/content/dam/oecd/en/topics/policy-issue-focus/aeoi/thailand-tin.pdf) |
| [#711](https://github.com/debuggerone/e-invoice-validator/issues/711) | Vietnam (VN) | `vietnam` | VND | [TIN](https://dangkykinhdoanh.gov.vn/en/Pages/Detaildocument.aspx?TypeVB=1&vID=26992) |
| [#712](https://github.com/debuggerone/e-invoice-validator/issues/712) | Philippines (PH) | `philippines` | PHP | [TIN](https://bir-cdn.bir.gov.ph/BIR/pdf/RMC%20No.%2091-2024.pdf#page=1) |
| [#713](https://github.com/debuggerone/e-invoice-validator/issues/713) | Bangladesh (BD) | `bangladesh` | BDT | [TIN](https://nbr.gov.bd/uploads/form/483.pdf#page=1) |
| [#714](https://github.com/debuggerone/e-invoice-validator/issues/714) | Sri Lanka (LK) | `sri-lanka` | LKR | [TIN](https://www.ird.gov.lk/en/Downloads/SiteAssets/TPR_Guidelines_2026_E.pdf#page=2) |
| [#715](https://github.com/debuggerone/e-invoice-validator/issues/715) | Nepal (NP) | `nepal` | NPR | [PAN](https://ird.gov.np/faq/) |

### Business references

Use compact values as strings, including leading zeroes. The table pins the sources reviewed on 16 December 2026. Jurisdiction notes come from the [OECD TIN portal](https://www.oecd.org/en/networks/global-forum-tax-transparency/resources/aeoi-implementation-portal/tax-identification-numbers.html) or the listed national authority. These mappings cover selected business representations. Format checks do not establish tax registration or verify an identity.

```csharp
var canada = InternationalBilling.Routes["canada"];
var supplier = canada.WithBusinessIdentifier(party, "123456789", seller: true);
var bn = canada.ReadBusinessIdentifier(supplier, seller: true);
```

- For Canadian BN, Taiwanese UBN, Moroccan ICE, Chinese USCC and Korean BRN use an unqualified `companyId` for the legal registration. Other mapped references use seller `taxRegistrationId` with `taxRegistrationScheme` set to `FC`, or buyer `partyLocalId` by agreement. The buyer reference is a party identifier, not a buyer tax declaration. Keep VAT numbers in `vatId`. A directory endpoint always uses its own `endpointId` and `endpointScheme`.
- The helper refuses to overwrite an occupied field. The validator reports `AMBIGUOUS-BUSINESS-ID` if different unqualified values match the local shape. Review them before selecting one. Existing XML and JSON values are preserved independently.
- For Nigeria, scheme `0244` uses the organization source digit 2 and a 13-digit Luhn check. US EIN `9959` accepts nine digits or the IRS hyphenated representation. D-U-N-S uses `0060` and is a separate address. Use the actual registered spelling.
- Taiwan uses the [Ministry of Finance checksum](https://www.fia.gov.tw/singlehtml/3?cntId=c4d9cff38c8642ef8872774ee9987283) for eight-digit UBNs. Participant list 9.8 includes `9960`, but the [pinned Billing 3.1.0 EAS list](https://raw.githubusercontent.com/OpenPEPPOL/peppol-bis-invoice-3/35f81dfd97a01043af84e4c546686fd6ff824877/structure/codelist/eas.xml) excludes it. Supply a separately registered supported address. The route never substitutes one.

### Settlement and bank accounts

XOF, XAF, PYG, GNF, DJF, BIF, UGX, RWF, CLP, KRW and VND have zero minor units in ISO 4217 list one dated 17 September 2026. A fractional final payable amount produces `SETTLEMENT-FRACTION`. The invoice amounts and line precision remain unchanged. Review the agreed settlement rounding before payment. The SDK and CLI expose the findings in the validation result. HTTP validation returns the issues in JSON and successful file responses carry their codes in `X-Invoice-Warnings`.

The six additional bank formats follow SWIFT Registry 103. Electronic IBAN lengths are BI 27, LY 25, SO 23, ST 25, TL 23 and YE 30. A foreign bank account uses its own country prefix. Only the 31 routes with `HasIbanStructure` support an IBAN as a local electronic address.

## From ERP data to UBL

Use the [ERP JSON v1 contract](erp-json-integration.md) and a [verified BIS package](europe-integration.md). Set the party's country and actual registered electronic address. For example, a Brazilian buyer can have `countryCode` set to `BR` and `endpointScheme` set to `0088` with its GLN in `endpointId`. Use type 380 for an invoice or 381 for a credit note.

```sh
einvoice brazil var/peppol from-json invoice.json invoice.xml
einvoice brazil var/peppol validate invoice.xml
einvoice brazil var/peppol json invoice.xml received.json

curl --fail-with-body -H "Authorization: Bearer $EINVOICE_API_KEY" \
  -H 'Content-Type: application/json' --data-binary @invoice.json \
  http://localhost:8080/v1/invoices/brazil/from-json -o issued.xml
```

The HTTP host must have the verified Peppol package configured. Supply `from-xml` to convert a source document or `ubl` and `cii` to export XML. Review conversion losses before allowing lossy output.

### .NET

Use `EInvoice.Erp` for the routes. Bind the validation callback to your verified rules as in the [regional SDK example](europe-integration.md).

```csharp
var route = EInvoice.Erp.InternationalBilling.Routes["brazil"];
var (validation, output) = await route.ExecuteAsync("from-json", jsonBytes,
    (xml, _) => Task.FromResult(sdk.Validate(xml, "3.1.0")));
if (validation.IsValid && output?.Content is { } xmlBytes)
    await File.WriteAllBytesAsync("invoice.xml", xmlBytes);
```

### Participant identifiers and accounts

- The [OpenPeppol participant list 9.8](https://docs.peppol.eu/edelivery/codelists/v9.8/Peppol%20Code%20Lists%20-%20Participant%20identifier%20schemes%20v9.8.html) defines GLN (`0088`), D-U-N-S (`0060`), LEI (`0199`) and IBAN (`9918`). Use only an address registered by the participant. Payment data never supplies an endpoint automatically. Verify recipient capability separately via SMP.
- The [SWIFT IBAN Registry, release 103](https://www.swift.com/swift-resource/9606/download) defines the national structures. `route.IsValidIban(value)` checks the selected country, character positions, length and MOD 97-10. Supply uppercase electronic format without spaces. Use this method for a field explicitly declared as an IBAN.
- UBL account IDs can also be domestic account numbers. For payee and direct debit accounts starting with a listed country and two digits, the route checks the bank country independently from the trading partner’s country. Other account IDs remain subject to the supplied rule package. A valid checksum establishes neither ownership nor account availability.

[CI fixtures](../tests/National/InternationalRoutes.cs) use synthetic identifiers. The [national workflow](../.github/workflows/national.yml) runs both directions through the pinned rules without contacting a bank or a government service.
