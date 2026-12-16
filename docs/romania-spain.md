# Romania and Spain

Both adapters implement `IInvoiceFormatAdapter`. They reuse [ERP JSON v1](erp-json-integration.md) and support native XML, UBL and CII interchange. The document libraries are offline. Install the separate transport packages only on hosts that communicate with the authorities.

## Provisioning and operations

From an extracted CLI distribution, fetch the upstream files once. Copy the resulting directory read-only to the processing host. SHA-256 values are pinned in the [manifest](../resources/national-schemas.json) and verified again by the document libraries.

```sh
python3 scripts/prepare-national.py var/national --country romania
python3 scripts/prepare-national.py var/national --country spain
dotnet app/EInvoice.Cli.dll romania var/national from-json ro.json ro.xml
dotnet app/EInvoice.Cli.dll romania var/national validate ro.xml
dotnet app/EInvoice.Cli.dll spain var/national from-json es.json es.xml
dotnet app/EInvoice.Cli.dll spain var/national json es.xml es-out.json --allow-lossy
```

Set `EINVOICE_ROMANIA_SCHEMAS` or `EINVOICE_SPAIN_SCHEMAS` to the mounted directory in the API container. Use the existing authenticated invoice endpoints. No authority call is made by these routes.

```sh
curl -fsS -H "Authorization: Bearer $EINVOICE_API_KEY" -H 'Content-Type: application/json' --data-binary @ro.json \
  "$API/v1/invoices/romania/from-json" -o ro.xml
curl -fsS -H "Authorization: Bearer $EINVOICE_API_KEY" -H 'Content-Type: application/json' --data-binary @es.json \
  "$API/v1/invoices/spain/from-json?office=DIR000001&manager=DIR000002&unit=DIR000003" -o es.xml
```

Use `validate`, `from-json`, `from-xml`, `json`, `ubl` and `cii` as in the [national command guide](hungary-italy.md). Inspect the loss paths before requesting `--allow-lossy` or `allowLossy=true`. Strict mapping returns no file on loss. Lossy HTTP responses return JSON containing the losses and base64 output. Keep original signed bytes unchanged.

## Romania · CIUS-RO

[Order 4092 of 14 November 2022](https://static.anaf.ro/static/10/Anaf/legislatie/OMF_4092_2022.pdf) specifies entry into force 30 days after publication (Monitorul Oficial 1148, 29 November 2022). The profile identifier is `urn:cen.eu:en16931:2017#compliant#urn:efactura.mfinante.ro:CIUS-RO:1.0.1`. The library supplies it if missing during generation and reports replacement of a different identifier. Choose UBL Invoice, UBL CreditNote or CII D16B via the model syntax and type. Include a digit in the invoice ID, full addresses, Romanian county codes such as RO-CJ, a sector for RO-B, seller tax identity and buyer legal or VAT identity. Foreign-currency invoices require VAT accounting in RON.

The adapter validates the syntax and applies local checks for profile, identity, dates, currency, address limits, attachments and accounting. It uses only the UBL 2.1 and CII 16B syntax trees in the [KoSIT 2026-08-31 archive](https://github.com/itplr-kosit/validator-configuration-xrechnung/releases/tag/v2026-08-31). No XRechnung business rules apply. The national checks implement selected published requirements. They are separate from the full ANAF validator and cannot predict every server rejection.

```csharp
var ro = new EInvoice.Countries.Romania.RoFactura(directory);
var xml = ro.Write(invoice);
using var anaf = new EInvoice.ANAF.ANAFClient(directory);
var index = await anaf.UploadAsync(accessToken, cif, xml);
var status = await anaf.StatusAsync(accessToken, index);
if (status.DownloadId is { } id)
{
    var archive = await anaf.DownloadAsync(accessToken, id);
    // Persist the original ZIP and check the ministry signature separately.
}
```

Register the application and manage [ANAF OAuth](https://static.anaf.ro/static/10/Anaf/Informatii_R/API/Oauth_procedura_inregistrare_aplicatii_portal_ANAF.pdf) credentials and SPV rights for the numeric CIF outside the SDK. TEST is the default. Production requires explicit selection. The client selects UBL, CN or CII, supports uploadb2c and foreign-buyer, self-billing and enforcement flags. Store the upload index before polling. A download can contain an error report when state is `nok`. Query the message list with `MessagesAsync` and reconcile uncertain submissions before retrying. [ANAF services](https://static.anaf.ro/static/10/Anaf/Informatii_R/Servicii_web/url_eFactura.html).

## Spain · Facturae and FACe

[Resolution BOE-A-2017-9982](https://www.boe.es/buscar/doc.php?id=BOE-A-2017-9982) introduced [Facturae 3.2.2](https://www.facturae.gob.es/formato/ultima-version), effective 25 February 2018. The schema imports W3C XML Signature. The SDK reads native batches and generates individual EUR invoices for resident legal entities with ES-prefixed VAT IDs, five-digit postal codes, provinces, numeric line IDs, IVA breakdowns and totals. Use 380 for original invoices. For type 384 provide the original number, reason and correction method codes and tax-period dates, for example `--reason=16 --method=02 --start=2026-11-01 --end=2026-11-30`. Provide DIR3 accounting office, managing body and processing unit through `office`, `manager` and `unit` when all three use the buyer address. For distinct centre addresses, individuals, batches, other currencies or other tax regimes use native XML. The SDK never collapses a batch into a single model.

```csharp
var es = new EInvoice.Countries.Spain.Facturae(directory, new(new(office, manager, unit)));
var xml = es.Write(invoice);
var signed = await SignFacturaeWithXades(xml);
using var face = new EInvoice.FACe.FACeClient(directory, endpoint, SignSoapEnvelope);
var receipt = await face.SubmitAsync(contactEmail, "invoice.xsig", signed);
if (receipt.Registration is { } registration)
    Console.WriteLine((await face.StatusAsync(registration)).ProcessingCode);
```

Supply the operator’s registered HTTPS endpoint and WS-Security signer for the [FacturaSSPP2 binding](https://webservice.face.gob.es/facturasspp2?wsdl). The signing functions above belong to your certificate provider. Register with [FACe Proveedores](https://proveedores.face.gob.es/inicio), confirm channel availability and verify the invoice signature before submission. The client checks the signature structure and DIR3 roles, transports signed bytes, and returns result codes and status. It does not certify trust, legal validity or delivery. This is the public-sector supplier channel, separate from other Spanish tax-reporting or B2B systems.

## Sources and evidence

Keep publisher files outside Git and NuGet. The KoSIT distribution has mixed licenses, including OASIS and UN/CEFACT notices for its schemas. Preserve the archive notices. The Spanish ministry publishes the XSD for download. No separate redistribution grant is assumed. The [XML Signature schema](https://www.w3.org/TR/2002/REC-xmldsig-core-20020212/xmldsig-core-schema.xsd) carries a W3C Software License notice. The authored adapters retain the repository license. [Integration evidence](https://github.com/debuggerone/e-invoice-validator/issues/636) separates synthetic protocol simulations from live filings.

## Română

Descărcați schemele cu `python3 scripts/prepare-national.py var/national --country romania`. Trimiteți datele JSON v1 la `/v1/invoices/romania/from-json` și verificați XML-ul prin `validate`. Completați codul județului și, pentru RO-B, sectorul. Folosiți un token OAuth cu drepturi SPV pentru CIF-ul respectiv. Păstrați indexul de încărcare, verificați starea și salvați arhiva originală. Un răspuns `nok` indică erori.

## Español

Descargue los esquemas con `python3 scripts/prepare-national.py var/national --country spain`. Envíe el JSON v1 a `/v1/invoices/spain/from-json`. Para FACe indique los códigos DIR3 de la oficina contable, el órgano gestor y la unidad tramitadora. Revise las pérdidas de conversión antes de autorizar una salida parcial. Firme el XML con XAdES y el mensaje SOAP con el certificado registrado. Conserve el número de registro y consulte el estado de tramitación.
