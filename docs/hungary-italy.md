# Hungary and Italy

Use the existing [ERP JSON v1](erp-json-integration.md) model. Keep transmission credentials and sequence allocation in the calling application. The authenticated REST routes and CLI process documents offline. Government exchange requires an explicit SDK call.

## Install and convert

From the extracted CLI bundle, provision the schemas on a connected machine and mount them read-only. Add `--country hungary` or `--country italy` for one country. The [manifest](../resources/national-schemas.json) pins URLs and SHA-256 values. The libraries check their own embedded digests and resolve all imports offline.

```sh
python3 scripts/prepare-national.py var/national
dotnet app/EInvoice.Cli.dll hungary var/national from-json hu.json hu.xml --appearance=ELECTRONIC
dotnet app/EInvoice.Cli.dll hungary var/national validate hu.xml
dotnet app/EInvoice.Cli.dll italy var/national from-json it.json it.xml --sequence=00001 --regime=RF01
dotnet app/EInvoice.Cli.dll italy var/national json it.xml output.json --allow-lossy
```

Set `EINVOICE_HUNGARY_SCHEMAS` and/or `EINVOICE_ITALY_SCHEMAS` to the corresponding directory inside the API container. Use the existing API key and invoice authorization policy.

```sh
curl -fsS -H "Authorization: Bearer $EINVOICE_API_KEY" -H 'Content-Type: application/json' --data-binary @it.json \
  "$API/v1/invoices/italy/from-json?sequence=00001&regime=RF01" -o it.xml
curl -fsS -H "Authorization: Bearer $EINVOICE_API_KEY" -H 'Content-Type: application/json' --data-binary @hu.json \
  "$API/v1/invoices/hungary/from-json?appearance=ELECTRONIC" -o hu.xml
```

Both countries accept `validate`, `from-json`, `from-xml` (UBL/CII), `json`, `ubl` and `cii`. The latter three read national XML. Transmission metadata, national fields and extensions without an ERP equivalent are reported. Strict conversion returns no file on loss (HTTP 422, CLI 2). Review the paths before explicitly using `allowLossy=true` or `--allow-lossy`. Lossy HTTP success returns a JSON envelope with base64 content and losses. Keep the original signed bytes. Native reserialization can change signatures. Schema and arithmetic checks cannot establish authorization or government acceptance.

## NAV Online Számla

The [NAV 3.0 specification](https://github.com/nav-gov-hu/Online-Invoice/tree/64bfe2d3091ac138c629ba05f0bb229b968ec494/docs/API%20docs/en) documents the 4 January 2021 rollout. This integration uses the English revision dated 14 December 2026, OSA data, base and API schemas and [NTCA common 1.0](https://github.com/nav-gov-hu/Common/tree/ab8d7887967492e5f6d6e25447be853fd767add8). The report describes an invoice. Generation sets completenessIndicator to false.

Supply the delivery date, domestic HU-prefixed VAT identifiers, simple addresses, quantities, units, net prices, VAT rates and totals. Specify the actual invoice appearance and a HUF exchange rate for other currencies (`exchange`). For a signed-difference correction use 384, a referenced ID, `index`, matching original line IDs and, where applicable, `withoutMaster=true`. Use native XML for special VAT schemes, foreign parties, simplified or grouped reports. Do not include personal data for a private individual.

```csharp
var hu = new EInvoice.Countries.Hungary.OnlineSzamla(directory, new("ELECTRONIC"));
var report = hu.Write(invoice);
using var nav = new EInvoice.NAV.NAVClient(directory, credentials, software);
var transaction = await nav.SubmitAsync(report);
var status = await nav.StatusAsync(transaction);
var incoming = await nav.DownloadAsync(invoiceNumber, incomingSupplier: supplierTaxNumber);
```

Register a technical user on the [NAV test portal](https://onlineszamla-test.nav.gov.hu/). Provide its login, eight-digit taxpayer ID, password, signing and exchange keys in `NavCredentials` through a secret store. Supply the registered 18-character software ID, name, version and developer contact in `NavSoftware`. The runtime needs SHA3-512. The client defaults to TEST. Production requires separate credentials and `production: true`. Persist transaction IDs, poll for terminal processing results and inspect business messages. Reconcile ambiguous outcomes before retrying.

## FatturaPA and SdI

The [official format catalogue](https://www.fatturapa.gov.it/it/norme-e-regole/documentazione-fattura-elettronica/formato-fatturapa/) lists 1.2.3 from 1 April 2025 and 1.2.4 from 11 January 2027. Use `--version=1.2.4`, `EINVOICE_ITALY_VERSION=1.2.4` or the explicit SDK version for the latter. FPA12 and FPR12 share the same schema bytes for each release. Checks include transmission format, recipient length, line identity, VAT groups, Natura and tax amounts. [SdI specifications](https://www.fatturapa.gov.it/it/norme-e-regole/DocumentazioneSDI/) list 1.8.4 from 15 May 2026 and 1.8.5 from 11 January 2027. The client implements the RiceviFile 1.0 SOAP binding, transmission types 1.0 and message schema 1.1.

Use seller VAT ID with country prefix, buyer VAT ID or fiscal code (CompanyId) and buyer EndpointId (six characters for public administration, seven for private recipients). Provide the actual tax regime and sequence. Optional `transmitter` overrides the seller VAT ID, `pec` uses route 0000000. TD01, TD02, TD04 and TD05 map to 380, 386, 381 and 383. Use native XML for batches and specialized document types.

```csharp
var it = new EInvoice.Countries.Italy.FatturaPa(directory, new(sequence, regime));
var xml = it.Write(invoice);
using var sdi = new EInvoice.SdI.SdIClient(directory, accreditedEndpoint, clientCertificate);
var receipt = await sdi.SendAsync(fileName, xml);
var notification = sdi.ReadNotification(callbackXml, receipt.Identifier, fileName);
```

Use the HTTPS endpoint and client certificate assigned to an [accredited channel](https://accreditamento.fatturapa.gov.it/). Sign public administration XML before sending. The client sends inline XML, not CAdES containers. Verify signatures and authenticate callbacks at the channel boundary. A synchronous receipt can contain an error and does not establish delivery. Retain the original bytes, ID and filename for asynchronous delivery or rejection messages.

## Provenance and verification

The application downloads official files without bundling them in packages. NAV publishes [Online-Invoice](https://github.com/nav-gov-hu/Online-Invoice/blob/64bfe2d3091ac138c629ba05f0bb229b968ec494/LICENCE.md) and [Common](https://github.com/nav-gov-hu/Common/blob/ab8d7887967492e5f6d6e25447be853fd767add8/LICENCE.md) under MIT, copyright 2019 Nemzeti Adó - és Vámhivatal. Retain the notices with copies. The [Italian portal copyright notice](https://www.fatturapa.gov.it/it/copyright/index.html) reserves rights and restricts redistribution. Obtain appropriate authorization before sharing any copies. The W3C signature schema contains the [W3C Software License notice](https://www.w3.org/TR/2002/REC-xmldsig-core-20020212/xmldsig-core-schema.xsd). For updates review the dates and schemas, change the acquisition manifest and runtime pins together and run the [integration suite](https://github.com/debuggerone/e-invoice-validator/issues/635). It uses public examples and simulated peers.

## Magyarul

A sémákat a `python3 scripts/prepare-national.py var/national --country hungary` paranccsal töltheti le. Az ERP JSON-ból a `/v1/invoices/hungary/from-json?appearance=ELECTRONIC` végpont készít adatszolgáltatást. Adja meg a teljesítés dátumát, az adószámokat és devizás számla esetén az árfolyamot. Az eredményt a `validate` művelettel ellenőrizheti. A beküldéshez külön technikai felhasználó és kulcsok szükségesek. Őrizze meg a tranzakcióazonosítót és kérdezze le a feldolgozás eredményét.

## Italiano

Scaricare gli schemi con `python3 scripts/prepare-national.py var/national --country italy`. Inviare il JSON v1 a `/v1/invoices/italy/from-json?sequence=00001&regime=RF01` indicando il progressivo e il regime fiscale effettivi. Usare il codice destinatario di sei caratteri per FPA12 o di sette per FPR12. Controllare le eventuali perdite prima della conversione. Per la trasmissione tramite SdICoop occorrono un canale accreditato e un certificato. Conservare il file originale e associare le notifiche all’identificativo SdI e al nome del file.

The published Italian FPR02 example puts `ContattiTrasmittente` after `PECDestinatario`. Both pinned schemas require the reverse order. CI asserts rejection of the original and exercises a separately reordered copy in memory. The upstream file remains unchanged.

FPR02 and FPR03 declare 27.00 taxable against 25.00 on their lines. The suite asserts `IT-BASE` and uses separately reconciled copies for the positive round trips. For the 30 NAV files numbered in manifest order, 06, 15, 18 and 30 have gross differences. In 13 and 19 the VAT subtotals differ from invoice VAT. The suite expects `HU-GROSS` and `HU-VAT` respectively. Optional missing line VAT is kept distinct from zero. These are local arithmetic diagnostics, not decisions returned by either authority.
