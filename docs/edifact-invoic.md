# UN/EDIFACT INVOIC and ORDERS exchange

The separate `EInvoice.Edifact` package provides `EInvoice.SDK.Edifact`, restricted typed INVOIC subsets for **D96A**, **D22A**, and D01B `EAN010`, and restricted typed ORDERS subsets for D96A, D22A and D01B `EAN010`, using syntax version 3 (`UNOC:3`). Message headers identify the type and directory, for example `INVOIC:D:22A:UN` or `INVOIC:D:01B:UN:EAN010`. See UNECE's directories for [INVOIC D96A](https://service.unece.org/trade/untdid/d96a/trmd/invoic_c.htm), [INVOIC D22A](https://service.unece.org/trade/untdid/d22a/trmd/invoic_c.htm), [ORDERS D96A](https://service.unece.org/trade/untdid/d96a/trmd/orders_c.htm) and [ORDERS D22A](https://service.unece.org/trade/untdid/d22a/trmd/orders_c.htm). See [directory data and validation](edifact-directories.md) for archive provenance, licensing and the limits of directory checks. Independent conformance evidence remains necessary. Both parties must agree to the implemented subsets, identifiers, codes, character repertoire and business rules. The SDK does not claim GS1, directory, partner, EN 16931 or legal conformance. It checks subset structure and selected values; it does not validate complete UNTDID code lists, directory cardinalities, arithmetic, tax law or partner rules.

The interchange contains exactly one message and no functional groups. `UNB` and `UNZ` references must match, as must `UNH` and `UNT`; the message count and segment count are checked. Sender, recipient, preparation time, interchange reference and message reference are returned separately in `EdifactEnvelope`; they are not inferred from invoice parties. The preparation time is a timezone-free local value with minute precision, with years 1950–2049 interpreted using a fixed two-digit-year window. The caller assigns unique references and handles transport, acknowledgements, replay prevention and trading-partner authentication.

Input uses ISO-8859-1 bytes for the supported UNOC repertoire (printable ASCII and U+00A0–U+00FF); controls are rejected except CR/LF between segments. `UNA` may declare distinct printable service characters and a dot or comma decimal mark; in syntax 3 its reserved character must be space. Without UNA the usual `:+.? '` characters are assumed. The release character must precede a delimiter or the release character; EDI.Net rejects an escaped decimal mark. EDI.Net 1.12.0 supplies the streaming reader and writer; a separate bounded scanner checks framing and rejects disagreements before mapping. The writer emits UNA and the default separators, escaping service delimiters and release characters in values. Inputs are limited to 2,000,000 bytes, 20,000 segments, 50 elements per segment, 20 components per element, 100,000 components per interchange and 4,096 characters per component. Numbers are decimal, without exponent or grouping, and limited to 28 digits. Unsupported populated components, qualifiers, segments, versions, repetitions, groups and ordering are rejected with an issue, except that additional FII institution data is retained in orders or reported as invoice losses as described below. Empty optional components are accepted.

## Mapping and required values

The accepted message order is `UNH`, `BGM`, `DTM`, optional `PAI`, header text and references, seller and buyer `NAD`, optional payee and delivery `NAD`, `CUX`, optional document adjustment groups, lines, `UNS+S`, summary `MOA`, optional tax subtotal groups and `UNT`, within `UNB`/`UNZ`.

| INVOIC | Invoice model |
| --- | --- |
| `BGM+380/381+id+9` | invoice / credit note type and ID; only original function 9 |
| `DTM+137`, optional `13`, `35`, `194`, `206` with format 102 | issue, due and delivery dates, and start/end of the invoicing period |
| `FTX` with subject and one text component | header notes and subject codes; subject PMT maps to payment terms; line notes use subject AAI |
| `RFF+ON`, `VN`, `CT`, `AAK`, `ALO`, `AEP`, `PQ`, `IV`; optional `DTM+171` following IV | purchase order, sales order, contract, despatch and receiving advice, project, payment reference and preceding invoice ID/date; multiple preceding invoices are supported, while the other qualifiers occur at most once |
| `PAI+::means` | UNTDID 4461 payment means code |
| `NAD+SU`, `NAD+BY`, optional `NAD+PE` and `NAD+DP` with `LOC+7`, and optional `FII+RB` | seller, buyer and delivery names and structured addresses, D22A subdivision name, payee and delivery-location IDs, and receiving account, holder and S.W.I.F.T. BIC; unqualified local IDs or GS1 agency 9 identifiers (mapped to scheme 0088) |
| Party `RFF+VA/FC`, `CTA+IC`, `COM+...:TE/EM` | VAT and fiscal identifiers and information contact name, telephone and email |
| `CUX+2:currency:4` | document currency |
| `ALC+A/C`, optional `PCD+1/2`, `MOA+8`, `MOA+25` and `TAX+7` | document and line allowances/charges: direction, percentage, amount, basis and VAT category/rate; reason code uses C552/5189 for allowances and C214/7161 for charges; one C214/7160 special-service description maps to reason text |
| `LIN`, optional `PIA+1`, `IMD+F`, `QTY+47`, optional `ALI`, line `DTM+194/206`, `MOA+203`, `PRI+AAA`, optional line `RFF+ON`, optional `TAX+7` | line ID, buyer/supplier item IDs and supported GTINs, description, quantity/unit, country of origin, line period, net price, optional price basis quantity/unit, net amount, order line reference and tax scheme/rate/category |
| Summary `MOA+79`, `176`, `259`, `260`, `9`; D22A additionally `389`, `388` | line total, total VAT, charge and allowance totals and payable; D22A tax-exclusive and tax-inclusive totals |
| Summary `TAX+7`, followed by `MOA+125` and `MOA+124` | tax subtotal scheme, rate, category, taxable and tax amounts |

The model must provide type 380 or 381, ID, issue date, currency, seller and buyer names, at least one line, each line's ID, description, quantity, unit, net price and net amount, and payable amount. This agreement interprets header and line `DTM+194/206` as the corresponding invoice period boundaries; no other period format or meaning is assumed. Item identifiers accept `SA` (supplier), `BP` (buyer), EAN `EN` (8 or 13 digits) and D22A GTIN `SRV` in `LIN` or `PIA+1`; generation uses PIA. The model identifies GTINs with scheme `0160`; accepted values have 8, 12, 13 or 14 digits and a valid check digit. D96A generation maps only 8- and 13-digit EANs. Other identifier schemes and duplicate qualifiers are rejected on input and unsupported model fields are reported on output. A line purchase order `RFF+ON` must carry the same order ID as the header and a line ID of at most six characters. Delivery-location identifiers use `LOC+7` after `NAD+DP`; a delivery-party identifier in the NAD itself is rejected because the invoice model has no separate field for it. D96A subdivision identifiers are not equated with free-text region names: reading them is rejected, and writing a model region reports loss. Line identifiers must be numeric in D96A and are limited to six characters in both versions. A price basis must be positive and contain at most nine digits; its optional unit requires a basis quantity and is limited to three characters in D96A or eight in D22A. Only VAT tax schemes are accepted; this bilateral agreement interprets summary 176 as the total VAT amount. Adjustment percentages and monetary values use qualifiers 1/2 and 8/25 respectively; the message does not calculate or reconcile amounts. C214/7160 is a special-service description, which this agreement treats as the adjustment reason; it supports one component of at most 35 characters. Longer reasons are reported as losses. `FII+RB` following the seller identifies an account and optional account holder name, each limited to 35 characters. The directory does not state the account scheme: invoice parsing represents the identifier as proprietary and reports the missing scheme in `Losses`; generation likewise reports it and requires `allowLossy`. When a separate payee is present its account follows the payee; a seller account alongside a separate payee is rejected because its attribution is ambiguous. Under this bilateral agreement, an `FII` institution identifier with agency `17` (S.W.I.F.T.) and no code-list qualifier is interpreted as a BIC; its 8- or 11-character structure is checked but registration is not verified. The D96A bank-identification code-list qualifier `25` is also read; invoice conversion reports its loss because the invoice model cannot retain it. In invoices, other institution identifiers, branch details, qualifiers, a second account-holder name and account currency are reported as losses; raw segments retain their original values. Orders retain these fields without assigning non-BIC institution identifiers BIC semantics. Callers must carry read losses forward when regenerating a typed model. This agreement interprets header FTX subject PMT as free-text payment terms; a model note with subject PMT is reported as a loss. Structured payment terms, attachments and other references remain unmapped. D96A generation reports tax-exclusive and tax-inclusive invoice totals as losses because corresponding unambiguous qualifiers are not mapped. A tax subtotal requires all five mapped fields. A preceding invoice date requires its ID. Code values, amounts and parties remain the caller's responsibility; code-list membership depends on the selected directory. Notes use one text component, limited to 70 characters for D96A or 512 for D22A; an unqualified model note is assigned AAI and reported as a loss. Populated model fields outside this subset are reported in `Losses` by model read-back; generation defaults to refusing loss. Pass `allowLossy: true` only after examining those losses. Missing required fields are errors even when loss is allowed. The XML bridge additionally reports XML fields not represented by the model. Converting EDIFACT to XML always reports the interchange envelope as lost and refuses it by default; preserve the separately returned envelope if required. A successful parse or write is not a conformance validation.

For all three directories, a `DTM+171` after a supported non-invoice header reference or a line order reference is accepted and reported as a read loss: the invoice model has no corresponding date field. The local D96A message table describes the header and line reference groups as `RFF-DTM`; this limited mapping recognizes only one date in format 102. The XML bridge separates the model's legacy note-subject prefix from FTX text in each direction, including text that itself starts with a prefix. It reports UBL's loss of the proprietary account distinction, and permits that conversion only when loss is allowed. A sales-order-only reference is also reported because UBL requires a buyer order identifier for its order reference.

```csharp
using EInvoice.SDK.Edifact;
using EInvoice.Validation;

var incoming = EdifactInvoic.Read(File.ReadAllBytes("invoice.edi"));
if (incoming.Succeeded)
{
    var invoice = incoming.Document!;
    var envelope = incoming.Envelope!;
    // Inspect invoice, envelope and Issues; use appropriate independent validation.
    var outgoing = EdifactInvoic.Write(invoice, envelope);
    // outgoing.Data is present only if generation succeeds without loss.
}
var xml = EdifactConversion.ToXml(File.ReadAllBytes("invoice.edi"),
    InvoiceSyntax.UblInvoice, allowLossy: true);
// Inspect xml.Losses and xml.Issues before using xml.Xml.
```

`EdifactConversion.FromXml` reads UBL/CII through the existing XML model and requires an explicitly supplied envelope. `ToXml` accepts UBL Invoice for code 380, UBL CreditNote for 381, or CII for either; the generated XML is not automatically validated against an XML profile. `InvoiceXml` remains XML-only. EDIFACT has separate CLI and HTTP entry points described below.

## Synthetic example

The following example is freely usable, contains no real partner data, and illustrates the restricted agreement; line breaks are between segments. Change BGM 380 to 381 for a credit note with the same values. It is not an official or independently validated partner fixture.

```text
UNA:+.? '
UNB+UNOC:3+SENDER+RECEIVER+261211:1030+I1'
UNH+M1+INVOIC:D:22A:UN'
BGM+380+INV-1+9'
DTM+137:20261211:102'
RFF+ON:PO?+1'
RFF+IV:OLD-1'
DTM+171:20261101:102'
NAD+SU+++Seller+Main Street+Berlin++10115+DE'
NAD+BY+++Buyer+++++DE'
CUX+2:EUR:4'
LIN+1'
IMD+F++:::Service'
QTY+47:2:C62'
MOA+203:21'
PRI+AAA:10.5'
TAX+7+VAT+++:::19+S'
UNS+S'
MOA+79:21'
MOA+389:21'
MOA+176:3.99'
MOA+388:24.99'
MOA+9:24.99'
TAX+7+VAT+++:::19+S'
MOA+125:21'
MOA+124:3.99'
UNT+25+M1'
UNZ+1+I1'
```

## ORDERS

`EdifactOrders.Read` and `Write` use a dedicated `PurchaseOrder` model and the same envelope. This subset accepts BGM code 220/function 9; DTM 137 and optional requested delivery DTM 2 at header and line level; optional PAI payment means, PMT payment terms and AAI header and line FTX; optional RFF CT, VN, AEP and PQ; NAD SU/BY with party tax references and information contacts, optional seller FII account and optional NAD DP delivery party with LOC 7 delivery location; CUX; document and line ALC adjustment groups; one or more LIN/PIA/IMD/QTY 21/ALI lines with optional PRI AAA, including its price basis; then UNS S and, in the bilateral versions, CNT 2 line count. D01B also accepts CNT 2 but does not generate it. The order model keeps its account identifier unqualified and does not claim it is an IBAN. `PaymentInstitution` retains non-BIC institution identifiers, their agencies and code lists, branch details and institution country. `PaymentAccountAdditionalName` and `PaymentAccountCurrency` retain the additional account fields. Adjustment and item identifier mappings use the same rules as INVOIC. There is no general order-to-invoice conversion: ordering and invoicing have different business semantics. Other model fields that the subset cannot carry are reported as losses; unknown input segments or components are rejected. Example (synthetic):

```text
UNA:+.? '
UNB+UNOC:3+SENDER+RECEIVER+261211:1030+I1'
UNH+M1+ORDERS:D:96A:UN'
BGM+220+PO-1+9'
DTM+137:20261211:102'
NAD+SU+++Seller+++++DE'
NAD+BY+++Buyer+++++DE'
CUX+2:EUR:4'
LIN+1'
IMD+F++:::Item'
QTY+21:2:C62'
PRI+AAA:10'
UNS+S'
CNT+2:1'
UNT+13+M1'
UNZ+1+I1'
```

`EdifactProfiles.Supported` lists typed message/directory pairs and identifies the unverified D01B subset scopes. The package depends on `indice.Edi` 1.12.0 (MIT); it does not add a dependency to `EInvoice.Validation`. EDI.Net does not supply complete directory-specific INVOIC or ORDERS models or validate partner profiles. The bounded typed message code is intentionally incomplete and rejects unrecognized data. The .NET 10 dependency locks were restored using the supplied package and cache; .NET 11 entries were assembled from the existing graph and require an SDK 11 locked restore during integration. Release workflows have not yet been executed; no released package is implied.

## D01B EAN010 INVOIC subset

`EdifactRaw.Read` and `EdifactRaw.Write` also accept single-message UNOC syntax 3 interchanges whose UNH identity is exactly `INVOIC:D:01B:UN:EAN010` or `ORDERS:D:01B:UN:EAN010`. They preserve the decoded segments, including envelope qualifiers and unrecognized business data, and check interchange and message references and counts. `EdifactEnvelope.Directory` is `D01B` and `AssociationCode` is `EAN010`; raw writing rejects a mismatch between that metadata and the UNH segment. Unknown or absent D01B association codes are rejected. The writer may normalize formatting and explicitly reports that loss. Raw access does not validate D01B message structure, GS1 business rules, code lists, identifier registration, amounts or partner agreements. It cannot establish EANCOM conformance.

Typed `EdifactInvoic.Read` recognizes only `INVOIC:D:01B:UN:EAN010`; `Write` requires `Directory = D01B` and `AssociationCode = "EAN010"`. The subset targets business invoices and credit notes (`BGM` 380/381, function 9), issue date 137, the header references, payment, party, currency, line, tax and summary fields described above, subject to the conservative D96A field limits. Header dates can occur in any supported order. The subset accepts buyer and seller in either order; each needs a name, a local identifier, or an agency-9 GLN. A GLN must have 13 digits and a valid check digit; registration is not checked. Optional UNB sender and recipient qualifiers are retained as `SenderQualifier` and `RecipientQualifier`; this subset accepts only absent qualifiers or `14` with a valid GLN. Routing addresses, application and communications references, priority, acknowledgement and test indicators, and UNH common access and transfer sequence fields are also retained in the envelope. The password composite and other service fields remain raw-only.

A line requires a numeric ID; currency, payable amount, description, quantity, unit, net amount and price can be absent without inserting default values. `MissingFields` lists these and absent party names when they may be needed by downstream formats; it is not a GS1 mandatory-field verdict. Only supported qualifier combinations are mapped. Other segments and components are rejected with a diagnostic and remain accessible via raw read. An item identifier originally in LIN, an `EN` item qualifier, DTM 171 dates attached to non-invoice header references or line order references, and a line order reference without a matching header and line identifier are reported as read losses because their original representation is not retained. Such a line reference is not assigned to the header order. Generation compares the entire invoice model with its read-back and refuses unmapped data unless loss is explicitly allowed. Carry read losses forward when regenerating a model. The XML bridge reports missing source fields, the D01B message identity and interchange envelope as conversion losses; downstream XML must be independently validated.

```csharp
var eancomEnvelope = envelope with { Directory = EdifactDirectory.D01B, AssociationCode = "EAN010" };
var output = EdifactInvoic.Write(invoice, eancomEnvelope);
var check = output.Succeeded ? EdifactInvoic.ValidateEancom(output.Data!) : null;
// Inspect output.Losses and check.Issues; check.Complete remains false.
```

`EdifactInvoic.ValidateEancom` checks this subset and the implemented service rules, reports mapping losses, and always returns `Complete = false`. The CLI command `edifact-eancom-check <file>` returns 3 for a matching but incomplete check and 2 for a rejected input. The authenticated directory-check HTTP route accepts `directory=D01B` for the same subset check; it does not load a D01B directory. No GS1 assets or derived schemas are redistributed. The official references are GS1's [EANCOM 2002 S3 data-element directory](https://www.gs1.org/sites/gs1/files/docs/eancom/s3/part3.pdf), [INVOIC guidance](https://gs1.org/sites/gs1/files/docs/eancom/ean02s3/part2/invoic/0511.htm), and UNECE's D01B [INVOIC](https://service.unece.org/trade/untdid/d01b/trmd/invoic_c.htm). The INVOIC search extracts are not complete specifications; direct INVOIC source downloads returned HTTP 403. EAN010 alone does not distinguish every GS1 publication edition, so the trading parties must select the intended S3 agreement independently. Complete D01B and GS1 message/cardinality/code-list validation, full mappings, partner rules and interoperability evidence remain outstanding. Other association codes and syntax versions remain unsupported.

## D01B EAN010 ORDERS subset

`EdifactOrders.Read` and `Write` support a bounded typed subset with `ORDERS:D:01B:UN:EAN010`; generation requires both the directory and association explicitly. The same bounded UNOC syntax, service metadata, GLN checks and single-message envelope described for INVOIC apply. The selected [GS1 Germany EANCOM 2002 S3 textile ORDERS guide](https://www.publikationen.gs1-germany.de/Complete/ae_schuhe/english/print/gs1_de-recommendations.pdf/orders-re.pdf) was consulted for identity, currency `CUX+2:...:9`, buyer/supplier item identifiers, GTIN in `LIN`, quantity `QTY+21`, and its summary without a line count. This is one sector guide, not coverage of all EANCOM or partner requirements. UNECE also publishes [D01B ORDERS](https://service.unece.org/trade/untdid/d01b/trmd/orders_c.htm).

The model accepts order 220/function 9, issue date 137, requested delivery date 2, the existing CT/VN/AEP/PQ header references, seller and buyer in either order, optional currency, and at least one line with numeric ID. A reference may have a `DTM+171` date, exposed as the corresponding `*ReferenceDate` property; older bilateral formats report these dates as generation losses. Descriptions, quantities, units and prices may be absent, without fabricated values. Supported GTINs, supplier and buyer identifiers, dates, notes, payment, delivery and adjustments use the documented typed subset, not every GS1 sector rule. D01B item buyer code `IN` is mapped to the buyer item ID; `BP` and `EN` are accepted but reported as normalized. Identifier location in LIN or a standard identifier in PIA, PIA list/agency qualifiers, an optional CNT count, BGM classification details and price type codes are reported as read losses. Generation puts a valid GTIN in LIN and supplier and buyer identifiers in PIA; the read loss records that the model does not retain the source identifier location. Callers must retain incoming losses separately when regenerating. Missing fields are not a partner-conformance determination. Unsupported populated segments, components and qualifiers are rejected; raw access retains them. In particular, the complete textile example has additional parties, unstructured statements, dates and prices outside this subset and is not claimed to parse.

`EdifactOrders.ValidateEancom` checks the implemented subset and always returns `Complete = false`. The shared CLI and HTTP D01B checks dispatch to the corresponding invoice or order subset. They do not establish full directory, GS1, sector or partner compliance. No GS1 guide content or derived schema is redistributed.

## CLI and HTTP

`einvoice edifact-read invoice|order|raw <file>` returns JSON; `einvoice edifact-write invoice|order|raw <request.json> <output.edi>` writes a model plus explicit envelope. For typed writes the JSON request contains `document` or `order`, `envelope`, and optional `allowLossy`; typed INVOIC and ORDERS also accept D01B with the explicit EAN010 association. Raw writes take the `EdifactMessage` returned by raw read. `einvoice edifact-from-xml` and `einvoice edifact-to-xml` bridge invoice XML, with lossy conversion explicitly selected. Errors return nonzero and loss diagnostics.

The authenticated HTTP routes under `/v1/invoices/edifact` expose `GET /profiles`, `POST /{invoice|order|raw}/read`, `POST /{invoice|order|raw}/write`, `POST /directory-check`, `POST /from-xml` and `POST /to-xml?target=...&allowLossy=true`. Read and to-XML requests use `application/edifact` or `application/octet-stream`; write requests use JSON and return JSON with base64-encoded data and diagnostics. From-XML JSON has `xml` (base64), `envelope` and `allowLossy`. These endpoints apply the existing API authentication and admission limits. Success means the restricted mapping completed; it does not establish regulatory or partner conformance.

The official UN/CEFACT D22A [2005](https://github.com/uncefact/spec-JSONschema/blob/main/JSONschema2020-12/subset/BuyShipPay/D22A/codelists/UNECE_UNTDID2005.json), [1153](https://github.com/uncefact/spec-JSONschema/blob/main/JSONschema2020-12/subset/BuyShipPay/D22A/codelists/UNECE_UNTDID1153.json) and [1001](https://github.com/uncefact/spec-JSONschema/blob/main/JSONschema2020-12/subset/BuyShipPay/D22A/codelists/UNECE_UNTDID1001.json) code-list schemas were consulted for mapped codes. Those schemas carry UN/CEFACT copyright and copying conditions; they are referenced but not redistributed here. The supplied archive licences and source qualifications are documented in [directory data and validation](edifact-directories.md).
