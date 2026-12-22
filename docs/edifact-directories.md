# EDIFACT directory data and validation

`EInvoice.Edifact` can read directory tables from a caller-provided, byte-for-byte pinned ZIP. It does not contain or download the directories. Keep the archive outside the package and supply it explicitly to `EdifactDirectoryRules.Load(path, version)`. The archive hash is checked before any nested member is read; nested input, message size and validation work are bounded. Nothing is extracted to disk.

| Version | Pinned archive | SHA-256 | Provenance qualification |
| --- | --- | --- | --- |
| D96A | [Smooks resource at b60b715](https://github.com/smooks/smooks-edi-cartridge/blob/b60b715cfc84cfffdecb1cfbbf7065af08107ecd/edifact-schemas/src/main/resources/d96a.zip) | `f5f308c81c28e34f15712ae94190b2f6a519121cf9b1b20d8207316b406120ff` | The bundled README identifies UNECE and describes draft acceptance in March 1996. Its contents have not been compared with a directly obtained UNECE directory. |
| D22A | [Guite fork at 60d5107](https://github.com/Guite/smooks-edi-cartridge/blob/60d5107ebe29475a6f35d6e858a9762d2f73acb4/edifact-schemas/src/main/resources/d22a.zip) | `1ea8ca9c8bb3eba084bac7aef89dd0b6602c9c9cd3f7d4bae485746866a6bc8e` | The archive is part of open, unmerged [Smooks PR 402](https://github.com/smooks/smooks-edi-cartridge/pull/402). Its bytes were not compared with a directly downloaded UNECE original. |

The D22A `TextFiles22A.zip/LICENAGR.TXT` identifies the UN as copyright owner and permits redistribution of the original downloaded file when the licence accompanies it, subject to its stated terms. It prohibits distributing a modified directory without written permission. Smooks source code is offered under Apache-2.0 or LGPL-3.0-or-later; that does not override the UN directory terms. D96A's README does not itself establish redistribution terms. UNECE's own [D96A ORDERS publication](https://service.unece.org/trade/untdid/d96a/trmd/orders_c.htm) also uses the label “DRAFT RECOMMENDATION”; that label alone does not establish that the Smooks archive is unofficial or differs from the UNECE publication. No archive or derived schema is included in this repository or NuGet package. Obtain the applicable original, review its terms and provide it separately.

The [Smooks project](https://github.com/smooks/smooks-edi-cartridge) generates Java/DFDL schema and bindings from directory archives. The contribution containing D22A is unmerged and its generated files are not independently verified here. [Ballerina EDI tools](https://github.com/ballerina-platform/edi-tools) are Apache-2.0 and generate Ballerina schemas and code from a separately downloaded directory; they are not a .NET parser or evidence that generated directory data may be redistributed. Neither supplies verified, directly usable .NET message definitions for this package. `indice.Edi` remains the .NET syntax reader/writer.

The loader derives message group order and repetition from the archive's INVOIC and ORDERS segment tables, reads the segment, composite and data-element directories, and reads the code lists present in UNCL. Segment definitions are compared with the composite component sequence and data-element representations; a fallback to a composite definition or a mismatch is reported as a warning. `EdifactRaw.Read` and `EdifactRaw.Write` retain decoded segments and components, including optional UNB and UNH fields, even where the typed invoice/order mappings reject them. Raw output reports normalized segment line formatting; it is not a byte-preserving archive. The raw parser accepts one UNOC syntax 3 interchange containing one supported message; functional groups and other syntaxes remain unsupported. It checks the envelope references, date and trailer counts. Directory validation additionally checks the supported UNB, UNH, UNT, UNZ and UNS service segment shapes, component representations, selected service codes and transfer sequence. The supplied D96A service text describes an older ISO syntax and the D22A archive does not supply a complete syntax-3 service specification; these checks have not been independently verified as exhaustive syntax-3 validation. Service agreements and all optional service code values remain unverified.

```csharp
var rules = EdifactDirectoryRules.Load(directoryZip, EdifactDirectory.D22A);
var result = rules.Validate(interchangeBytes);
// result.StructureMatches concerns the message segment table only.
// result.Complete is false: inspect all Issues and perform partner validation separately.
```

`Complete` is always false because directory provenance, external code lists, service syntax rules and partner business rules are not exhaustively validated. `StructureMatches` alone is not a conformance result. Unrecognized or unparseable directory segment definitions and discrepancies between directory tables are warnings; invalid parsed constraints and unqualified values outside loaded UNCL code lists are errors. Where a component has adjacent code-list or agency qualifiers, or the directory refers to an external standard, missing trusted data is reported as unverified instead of assuming UNCL is authoritative. References are extracted from directory text by pattern and may not detect every external dependency; the general incomplete warning still applies. Codes marked for deletion remain in the applicable directory list. The typed model is a smaller bilateral subset documented in [INVOIC and ORDERS](edifact-invoic.md); missing mappings remain limitations even when the raw message is structurally accepted.

D01B with association `EAN010` supports limited typed INVOIC and ORDERS subsets and raw interchange access. No D01B archive or EANCOM rule package is pinned or loaded. The D01B HTTP check runs subset checks only and reports an incomplete result, not directory conformance.

## Independently provisioned code lists

The archives refer, among other things, to ISO 3166 country codes (3207 and 3239), ISO 4217 currency codes (6345), UNECE Recommendation 20 measurement units (6411), and Recommendation 16 UN/LOCODE locations (3225). Provision the applicable editions and any partner-specific qualified lists separately, after reviewing their terms and suitability. No external data or licence is supplied here. Some directory references recommend a list rather than mandate it; an operator-provided list deliberately enforces the selected agreement. Hash verification confirms bytes against the operator's trusted hash, not the source, currency, completeness, validity dates or legal rights of the data. The operator must establish those independently.

The input is bounded UTF-8 JSON with exact, case-sensitive identifiers and values. The same standard used for two element IDs needs two files. Omit or set `codeList` and `agency` to null for unqualified values; otherwise both identity values must match the immediately following 1131 and 3055 components. For example, the following invented data is not a standards list:

```json
{"directory":"D96A","elementId":"1234","codeList":"L1","agency":"9","codes":["ALT"]}
```

```csharp
var external = EdifactExternalCodeList.Load(listPath, trustedSha256Hex);
var result = rules.Validate(interchangeBytes, new[] { external });
```

Supply the 64-digit SHA-256 via an independently trusted channel, not from the file being checked. Mismatched hashes, duplicate list identities and wrong directory versions are rejected. A value missing from a matched list is an error; a missing matching list is reported as unverified when a directory reference or explicit qualifier is recognized. Unqualified external lists must be provisioned only for elements whose applicable standard and scope the operator has established.

The CLI command `edifact-directory-check <D96A|D22A> <directory.zip> <source.edi> [--external <list.json> <trusted-sha256>]...` exits 3 for incomplete results with no errors, and 2 for errors. The HTTP route `POST /v1/invoices/edifact/directory-check?directory=D22A` uses only a trusted operator-configured `EINVOICE_EDIFACT_D22A_ARCHIVE` or `EINVOICE_EDIFACT_D96A_ARCHIVE`; missing configuration returns 503. Configure optional `EINVOICE_EDIFACT_D96A_CODE_LISTS` and `EINVOICE_EDIFACT_D22A_CODE_LISTS` as JSON arrays of `[absolute-path, trusted-sha256]` pairs, for example `[["/data/currency.json","<64-digit-sha256>"]]`. Paths must be absolute. Invalid configuration, duplicate identities or hash mismatch prevents startup. Configure archives and lists before service startup; caller requests cannot select server paths or hashes. Optional integration cases use `EINVOICE_TEST_EDIFACT_D96A_ARCHIVE` and `EINVOICE_TEST_EDIFACT_D22A_ARCHIVE`; they do not download or redistribute data.

## Choosing a first INVOIC directory

D96A has a practical source-availability advantage: the pinned archive is already in the main Smooks repository, and Smooks can generate Java/DFDL definitions from it. The archive has not been independently compared with UNECE's published directory, and the generated Java bindings are not directly usable with EDI.Net. EDI.Net itself provides generic syntax handling and partial examples, not a verified D96A INVOIC model.

D22A matches the supplied UNECE reference and has newer element definitions, including longer text fields and separate total-with/without-VAT qualifiers used by this mapping. Its pinned archive comes from an open Smooks contribution rather than the merged upstream tree, and has not been compared with a directly obtained UNECE original. D96A's shorter fields and different subdivision representation can require explicit loss reporting when mapping the shared model.

Neither version is selected as the default. `EdifactEnvelope.Directory` must be supplied for generation; both versions still need integration-time directory, partner and interoperability evidence. No EdiFabric template is included or required.

## LTS directory review · 22 December 2026

Both private third-party copies match the D96A and D22A hashes above. The [UNECE download index](https://unece.org/trade/uncefact/unedifact/download) lists both editions. Direct archive retrieval was denied during the review. No equivalence to the originals, current directory designation or correction history has been established. Keep explicit directory selection. When authorized originals are available, compare each edition offline and retain the output privately.

```sh
python3 scripts/compare-edifact-original.py D96A var/edifact-directories/d96a.zip var/unece/d96a.zip
python3 scripts/compare-edifact-original.py D22A var/edifact-directories/d22a.zip var/unece/d22a.zip
```

The [GS1 July 2026 workbook](https://ref.gs1.org/standards/eancom/2022/codelist/2026-07/EANCOM-072026.xlsx) has SHA-256 `89792fce548ce6cea39cc44ab6df8a560cfb0a5aad3d06aed65210a36807ef57`. Its 4,818 CodeValues rows have no populated change flags. Direct membership review found the following core values for D01B EAN010.

| Data element | INVOIC and ORDERS subset values present |
| --- | --- |
| 1001, 1225, 2005 | 380/381 and 220, function 9, date 137 |
| 3035, 0007, 1153 | BY/SU, 14, ON |
| 6063, 6411, 7143 | 47/21, H87 and KGM, SRV/SA/IN |
| 6347, 6343, 5125 | 2, 4/9, AAA |
| 5025, 5305, 5463 | 203/9/79/77, S/E, A/C |

No change to the typed defaults follows from these entries. PCE is absent from 6411. Do not silently convert partner-supplied units or claim full GS1 validation. Confirm the qualifier set, applicable directory, message guide and cutover date separately with each trading partner. No universal effective date follows from workbook publication. Keep the workbook and licensed directories outside distribution.
