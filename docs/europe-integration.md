# European invoice and payment integrations

These six independently installable country packages target 1.1. Use the existing [ERP JSON v1](erp-json-integration.md) contract with explicit amounts. Operations below return files or findings locally. No upload to an authority or network takes place. For routing and test evidence see [#643](https://github.com/debuggerone/e-invoice-validator/issues/643).

From a CLI distribution replace `einvoice` with `dotnet app/EInvoice.Cli.dll`. The API uses the same operations under `/v1/invoices/{country}/{operation}`. Supply a bearer token. Provision packages before starting the host and mount them read-only. Configure trust or signed activation as required by the deployment. Set the rule version explicitly.

## Switzerland

Install `EInvoice.Countries.Switzerland`. Configure `EINVOICE_SWISS_QR=1` for HTTP. The payment part and receipt use the [SIX 2.4 specification](https://www.six-group.com/dam/download/banking-services/standardization/qr-bill/ig-qr-bill-v2.4-de.pdf). This implementation uses 2.4 even during the 2.3 transition. Use a standard IBAN for EUR. For CHF a QR-IBAN requires a valid 27-digit QR reference. A regular IBAN supports a creditor reference (SCOR) or unstructured information. The account must be Swiss or Liechtenstein-based.

```sh
einvoice switzerland - from-json invoice.json payment.txt --creditorHouse=12 --debtorHouse=7
einvoice switzerland - validate payment.txt
einvoice switzerland - read payment.txt payment.json
einvoice switzerland - render payment.txt payment.pdf --language=fr
curl -fsS -H "Authorization: Bearer $EINVOICE_API_KEY" -H 'Content-Type: application/json' \
  --data-binary @invoice.json "$API/v1/invoices/switzerland/pdf?language=de&creditorHouse=12&debtorHouse=7" -o payment.pdf
```

Use a 380 invoice with seller and buyer names, street names, postal codes, towns, country codes, a single payment account and a positive payable amount. Supply house numbers separately. The seller must be the creditor. Use `paymentReference` for the reference or message. If absent, the invoice ID becomes the message. The SDK offers `SwissQr.FromInvoice`, `Encode`, `Read` and `Render`. The PDF contains the payment part and receipt in German, French, Italian, Romansh or English. Read accepts decoded payment text. It cannot reconstruct VAT and lines from payment data. For [eBill](https://www.ebill.ch/de/home/business/faq.html), arrange onboarding with a network partner and obtain the partner-specific interface and test credentials before implementing delivery.

**Deutsch:** QR-Zahlteil und Empfangsschein direkt aus dem ERP erzeugen. Für eBill muss ein Netzwerkpartner den Rechnungssteller anbinden.

## Austria

Install `EInvoice.Countries.Austria`. The [ebInterface 6.1 XSD](https://github.com/austriapro/ebinterface-standards/tree/19f068edc975320f3b60f46ac862bd72487b13a4/schemas/ebInterface6p1) is downloaded separately. Set `EINVOICE_AUSTRIA_SCHEMAS` to the prepared directory.

```sh
python3 scripts/prepare-national.py var/national --country austria
einvoice austria var/national from-json invoice.json invoice.xml
einvoice austria var/national validate invoice.xml
einvoice austria var/national json invoice.xml returned.json
```

Use `new EbInterface(directory)` with `ReadNative`, `WriteNative`, `Read` and `FromModel`. The writer supports invoices and credit memos, numeric positions, unadjusted prices, order references, prior documents, VAT, due dates and bank transfers. Map the supplier number to seller.partyLocalId, the buyer's order to purchaseOrderReference and positions to purchaseOrderLineId. Use the native tree for extensions or unsupported document types. Conversion reports non-representable fields. Schema and amount checks do not replace the [federal receiver's requirements](https://www.erechnung.gv.at/erb/tec_formats_ebinterface).

**Deutsch:** Für die Bundeseinreichung Auftragsreferenz, Lieferantennummer und Kontaktangaben mit der Dienststelle abstimmen. Über USP oder einen angebundenen Dienstleister einreichen und die Rückmeldung prüfen.

## Peppol BIS Billing 3.1.0

Use a [verified BIS package](../.github/workflows/national.yml) with the pinned [3.1.0 inputs](../resources/peppol-3.1.0/source-lock.json). The **Validate regional output** step shows how to compile the package from the repository after fetching and extracting the rule archives. Set `EINVOICE_RULE_PACKAGE_PATH` to that directory and `EINVOICE_RULE_VERSION=3.1.0` for HTTP. The API registers these routes only with that package. Supply the actual endpoint ID and scheme separately for both parties. At least one party must be domestic. Use the general validation endpoint for other registered participant schemes.

| Command | NuGet package and class | Domestic route |
| --- | --- | --- |
| netherlands | EInvoice.Countries.Netherlands · DutchBilling | KVK 0106, OIN 0190 or VAT 9944 |
| belgium | EInvoice.Countries.Belgium · BelgianBilling | KBO/BCE 0208 with check digits |
| denmark | EInvoice.Countries.Denmark · DanishBilling | CVR 0184 or GLN 0088 |
| norway | EInvoice.Countries.Norway · NorwegianBilling | EHF Billing, organisation number 0192 or GLN 0088 |

```sh
einvoice belgium var/peppol from-json invoice.json invoice.xml
einvoice belgium var/peppol validate invoice.xml
einvoice belgium var/peppol json invoice.xml received.json
curl -fsS -H "Authorization: Bearer $EINVOICE_API_KEY" -H 'Content-Type: application/json' \
  --data-binary @invoice.json "$API/v1/invoices/belgium/from-json" -o invoice.xml
```

```csharp
var adapter = new BelgianBilling();
var (validation, output) = await adapter.ExecuteAsync("from-json", json,
    (xml, ct) => Task.FromResult(sdk.Validate(xml, "3.1.0")));
if (validation.IsValid && output?.Content is { } bytes)
    await File.WriteAllBytesAsync("invoice.xml", bytes);
```

Bind the callback to the matching trusted validator. The regional adapter checks routing while the validator applies UBL XSD, EN 16931 and BIS rules. Rejection or incomplete validation suppresses output. Inspect conversion losses before explicitly opting into lossy conversion. For network delivery resolve the actual document and process in SMP, connect an authorised access point and retain its receipt.

- **Nederland:** Gebruik het [voorgeschreven identificatieschema](https://www.peppolautoriteit.nl/technische-specificaties), inclusief het OIN voor overheidsorganisaties waar vereist. Controleer of de ontvanger SI-UBL of BIS accepteert.
- **België:** Controleer het [ondernemingsnummer](https://efactuur.belgium.be/nl/FAQ/algemene-vragen-over-peppol) en de registratie van de ontvanger. Pour un destinataire public, vérifier le routage Mercurius avec le prestataire.
- **Danmark:** Slå modtagerens CVR eller GLN op i [NemHandel](https://nemhandel.dk/vejledning-faq). Vælg den profil, modtageren understøtter.
- **Norge:** Kontroller organisasjonsnummer og dokumenttype før sending via et [EHF-aksesspunkt](https://www.anskaffelser.no/verktoy/veiledere/ehf-fakturering). For registrerte utstedere som skal angi Foretaksregisteret, bruk `seller.taxRegistrationScheme` = `TAX` og `seller.taxRegistrationId` = `Foretaksregisteret`.

## Domestic Dutch and Danish packages

Use separate rule directories for domestic profiles. The following commands download pinned public inputs once. Use a fresh output directory for each build. Keep publisher archives, source stylesheets and examples out of Git and NuGet.

```sh
python3 scripts/prepare-domestic.py nlcius var/nlcius
einvoice issue-xml var/nlcius 2026-11-27 nl.json nl.xml
einvoice validate var/nlcius 2026-11-27 nl.xml
python3 scripts/prepare-domestic.py oioubl var/oioubl --examples
einvoice validate var/oioubl 1.17.2 var/dk-Invoice.xml
einvoice oioubl var/oioubl from-json order.json dk.xml --sellerHouse=12 --buyerHouse=7
```

For CLI issuance set `EINVOICE_VALIDATION_WORKER` to the absolute path of the supplied validation worker. The [Dutch authority release](https://github.com/peppolautoriteit-nl/validation/releases/tag/2026-11-27) supplies SI-UBL 2.0 invoice and credit note and NLCIUS CII stylesheets. Use `NlCius.Prepare(document, cii: false)` or set the customization ID to `urn:cen.eu:en16931:2017#compliant#urn:fdc:nen.nl:nlcius:v1.0` without a process ID. Use the matching configured host's `/v1/invoices/issue-xml` and `/v1/invoices/validate`.

For [OIOUBL 2.1 release 1.17.2](https://nemhandel.dk/oioubl-21-schematron-version-1172), the script fetches the [mirrored archive](https://github.com/phax/phive-rules/tree/7fdd209fb57ca1fd5423de7211501e20faa5d65b/phive-rules-oioubl/docs) by digest. It preserves the original stylesheets and translates the error report into SVRL. The registered NES profile 5 uses the exact process shown in the publisher examples. Use the domestic rule directory with the generic validation endpoint. For `/v1/invoices/oioubl/from-json?sellerHouse=12&buyerHouse=7` or `OioUbl.IssueAsync`, supply house numbers separately from the street names. Provide a DKK order with two domestic CVR endpoints, the seller's matching VAT ID, buyer contact ID in buyerReference, purchase order reference, unadjusted 25% VAT lines and national bank transfer code 42 (account and branch). Credit notes use the original invoice ID and a correction note instead of payment data. This subset rejects unrepresented fields.
