# EDIFACT directory data and validation

`EInvoice.Edifact` can read directory tables from a caller-provided, byte-for-byte pinned ZIP. It does not contain or download the directories. Keep the archive outside the package and supply it explicitly to `EdifactDirectoryRules.Load(path, version)`. The archive hash is checked before any nested member is read; nested input, message size and validation work are bounded. Nothing is extracted to disk.

| Version | Pinned archive | SHA-256 | Provenance qualification |
| --- | --- | --- | --- |
| D96A | [Smooks resource at b60b715](https://github.com/smooks/smooks-edi-cartridge/blob/b60b715cfc84cfffdecb1cfbbf7065af08107ecd/edifact-schemas/src/main/resources/d96a.zip) | `f5f308c81c28e34f15712ae94190b2f6a519121cf9b1b20d8207316b406120ff` | The bundled README identifies UNECE and describes draft acceptance in March 1996. Its contents have not been compared with a directly obtained UNECE directory. |
| D22A | [Guite fork at 60d5107](https://github.com/Guite/smooks-edi-cartridge/blob/60d5107ebe29475a6f35d6e858a9762d2f73acb4/edifact-schemas/src/main/resources/d22a.zip) | `1ea8ca9c8bb3eba084bac7aef89dd0b6602c9c9cd3f7d4bae485746866a6bc8e` | The archive is part of open, unmerged [Smooks PR 402](https://github.com/smooks/smooks-edi-cartridge/pull/402). Its bytes were not compared with a directly downloaded UNECE original. |

The D22A `TextFiles22A.zip/LICENAGR.TXT` identifies the UN as copyright owner and permits redistribution of the original downloaded file when the licence accompanies it, subject to its stated terms. It prohibits distributing a modified directory without written permission. Smooks source code is offered under Apache-2.0 or LGPL-3.0-or-later; that does not override the UN directory terms. D96A's README does not itself establish redistribution terms. UNECE's own [D96A ORDERS publication](https://service.unece.org/trade/untdid/d96a/trmd/orders_c.htm) also uses the label “DRAFT RECOMMENDATION”; that label alone does not establish that the Smooks archive is unofficial or differs from the UNECE publication. No archive or derived schema is included in this repository or NuGet package. Obtain the applicable original, review its terms and provide it separately.

The [Smooks project](https://github.com/smooks/smooks-edi-cartridge) generates Java/DFDL schema and bindings from directory archives. The contribution containing D22A is unmerged and its generated files are not independently verified here. [Ballerina EDI tools](https://github.com/ballerina-platform/edi-tools) are Apache-2.0 and generate Ballerina schemas and code from a separately downloaded directory; they are not a .NET parser or evidence that generated directory data may be redistributed. Neither supplies verified, directly usable .NET message definitions for this package. `indice.Edi` remains the .NET syntax reader/writer.

The loader derives message group order and repetition from the archive's INVOIC and ORDERS segment tables, derives element and component constraints from its segment directory, and reads selected qualifier lists from UNCL. `EdifactRaw.Read` and `EdifactRaw.Write` retain decoded segments and components even where the typed invoice/order mappings reject them. Raw output reports normalized segment line formatting; it is not a byte-preserving archive. The parser accepts one UNOC syntax 3 interchange containing one supported message; groups, extra envelope fields and other syntaxes remain unsupported. The raw API does not infer business meaning or silently map unknown segments into the invoice model.

```csharp
var rules = EdifactDirectoryRules.Load(directoryZip, EdifactDirectory.D22A);
var result = rules.Validate(interchangeBytes);
// result.StructureMatches concerns the message segment table only.
// result.Complete is false: inspect all Issues and perform partner validation separately.
```

`Complete` is always false because code lists, data-element details, version-specific context, syntax rules and partner business rules are not exhaustively validated. `StructureMatches` alone is not a conformance result. Unrecognized or unparseable directory segment definitions are warnings; invalid parsed constraints and invalid selected codes are errors. The typed model is a smaller bilateral subset documented in [INVOIC and ORDERS](edifact-invoic.md); missing mappings remain limitations even when the raw message is structurally accepted.

The CLI command `edifact-directory-check <D96A|D22A> <directory.zip> <source.edi>` exits 3 for incomplete results with no errors, and 2 for errors. The HTTP route `POST /v1/invoices/edifact/directory-check?directory=D22A` uses only a trusted operator-configured `EINVOICE_EDIFACT_D22A_ARCHIVE` or `EINVOICE_EDIFACT_D96A_ARCHIVE`; missing configuration returns 503. Paths must be absolute. Configure archives before service startup; caller requests cannot select server paths. Optional integration cases use `EINVOICE_TEST_EDIFACT_D96A_ARCHIVE` and `EINVOICE_TEST_EDIFACT_D22A_ARCHIVE`; they do not download or redistribute data.

## Choosing a first INVOIC directory

D96A has a practical source-availability advantage: the pinned archive is already in the main Smooks repository, and Smooks can generate Java/DFDL definitions from it. The archive has not been independently compared with UNECE's published directory, and the generated Java bindings are not directly usable with EDI.Net. EDI.Net itself provides generic syntax handling and partial examples, not a verified D96A INVOIC model.

D22A matches the supplied UNECE reference and has newer element definitions, including longer text fields and separate total-with/without-VAT qualifiers used by this mapping. Its pinned archive comes from an open Smooks contribution rather than the merged upstream tree, and has not been compared with a directly obtained UNECE original. D96A's shorter fields and different subdivision representation can require explicit loss reporting when mapping the shared model.

Neither version is selected as the default. `EdifactEnvelope.Directory` must be supplied for generation; both versions still need integration-time directory, partner and interoperability evidence. No EdiFabric template is included or required.
