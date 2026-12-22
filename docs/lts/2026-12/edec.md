# Peppol eDelivery identifier review · 22 December 2026

The original 1.0.0 loader already pins [9.8, published 26 November](https://docs.peppol.eu/edelivery/codelists/changelog.html). [Source files](https://github.com/OpenPEPPOL/edec-codelists/tree/f553ec52aab4bcd07f1b88ff4f5f2a75b4af86f2/publication/v9.8) are downloaded separately. The repository's Apache notice covers code. No additional permission to redistribute list data is assumed.

| Input | SHA-256 | Active / deprecated / removed |
|---|---|---|
| Participant schemes | 56286477c7758c4fa21b88e70592cd4b2e5e5e73a71e3238085a866dd20ad7b4 | 85 / 4 / 17 |
| Document types | 588c1b3c05736253ae23695b49b9f7f388e477fe8e20d1e60f28b2056bd1ebc4 | 239 / 54 / 58 |
| Processes | dc28473a46be3894906ba49ced8a1504da0e393eab7c0c0a781b78315bb3b5c2 | 108 / 13 / 5 |

Core requires active registrable participant schemes and concrete active busdox documents paired with active processes. 0193 was removed on 7 July 2026. XRechnung 2.0 and the 3.0 extension credit note were removed on 1 August 2026. The ordinary 3.0 invoice and credit note remain active. List state is a snapshot, not an as-of-date lookup.

The AS4 client loads the directory. Inbound verification and statistics can use it explicitly. Discovery resolves identifiers supplied by callers and has no independent current registry. Operators building custom allowlists must update them and validate participant and capability before dispatch. Historical XML validation does not grant network registration.

The old format switch had no 9960 branch. Add eight-digit and [Taiwan UBN checksum](https://gazette.nat.gov.tw/EG_FileManager/eguploadpub/eg029234/ch04/type2/gov30/num6/images/Eg01.pdf#page=182) checks, including the seventh-digit exception. This change is scoped to format-enforcing registries. It does not add 9960 to BIS Billing's electronic address list. Backport PeppolSchemeFormats.cs and TaiwanBusinessNumber.cs together. No new assembly dependency.
