# European invoice coverage

Coverage on main, 16 December 2026. This is a map of implemented integration paths. For a deployment, select the receiving party's exact profile, version and channel. For national requirements consult the [European Commission country factsheets](https://ec.europa.eu/digital-building-blocks/sites/spaces/einvoicingCFS/pages/956171270/2026%2BeInvoicing%2BCountry%2Bfactsheets).

## National formats and regional packages in 1.1.0

Eleven EU countries have dedicated integration paths. Three use regional Peppol constraints alongside the routes listed for each country. The 1.1 additions below are on main. The table distinguishes invoice processing from delivery or tax reporting.

| Country | Document or report | Separate channel |
| --- | --- | --- |
| Germany | XRechnung, ZUGFeRD | Recipient-specific delivery |
| France | Factur-X, French lifecycle and reporting checks | Operator integration required |
| Poland | FA(3) | KSeF |
| [Hungary](hungary-italy.md) | NAV Online Számla reporting XML | NAV |
| [Italy](hungary-italy.md) | FatturaPA | SdI |
| [Romania](romania-spain.md) | UBL and CII schemas with selected CIUS-RO checks | ANAF RO e-Factura |
| [Spain](romania-spain.md) | Facturae 3.2.2 | FACe public-sector supplier service |
| [Austria](europe-integration.md) | ebInterface 6.1 | USP or connected provider |
| [Belgium](europe-integration.md) | Peppol BIS Billing with KBO/BCE identifiers | Peppol access point |
| [Denmark](europe-integration.md) | Peppol BIS Billing, OIOUBL 2.1 NES profile 5 | Verify the recipient in NemHandel |
| [Netherlands](europe-integration.md) | Peppol BIS Billing, NLCIUS SI-UBL 2.0 and CII | Peppol access point or recipient channel |

## Additional European BIS routes on main

Use the country command as the corresponding REST path segment or the key in `EuropeanBilling.Routes` from `EInvoice.Erp`. The invoice or credit note must include a seller or buyer in that market. Each route accepts GS1 GLN (`0088`) or D-U-N-S (`0060`) and, where listed, a domestic electronic address. Select the scheme the recipient actually registered. VAT schemes check syntax, not the current VAT registration or recipient reachability.

| Route | Country code | Additional participant schemes |
| --- | --- | --- |
| estonia | EE | 0191 registry code, 9931 VAT |
| latvia | LV | 0218 registration number, 9939 VAT |
| lithuania | LT | 0200 legal entity code, 9937 VAT |
| finland | FI | 0216 OVT with optional unit suffix |
| sweden | SE | 0007 organisation number |
| iceland | IS | 0196 kennitala |
| united-kingdom, northern-ireland | GB, XI | 9932 UK VAT |
| ireland | IE | 9935 VAT |
| greece | GR | 9933 nine-digit TIN. The BIS rules also enforce Greek supplier and domestic buyer requirements. |
| croatia | HR | 9934 OIB |
| slovenia, serbia, montenegro | SI, RS, ME | 9949, 9948, 9941 respectively |
| bosnia-herzegovina, north-macedonia | BA, MK | 9924, 9942 respectively |
| kosovo | 1A | International schemes. Use the Peppol country code 1A. |
| albania, bulgaria, cyprus, czechia | AL, BG, CY, CZ | 9923, 9926, 9928, 9929 respectively |
| slovakia | SK | 0158 company number, 0245 tax identifier, 9950 VAT |
| luxembourg | LU | 0240 matricule, 9938 VAT |
| malta, portugal | MT, PT | 9943, 9946 respectively |
| andorra, liechtenstein, monaco | AD, LI, MC | 9922, 9936, 9940 respectively |
| san-marino, vatican-city, turkiye | SM, VA, TR | 9951, 9953, 9952 respectively |
| ukraine, moldova, belarus, russia | UA, MD, BY, RU | International schemes |
| georgia, armenia, azerbaijan, kazakhstan | GE, AM, AZ, KZ | International schemes |

### Issue and read an invoice

Prepare the [verified BIS Billing 3.1.0 package](europe-integration.md). For example, give an Estonian party `countryCode` of `EE`, `endpointScheme` of `0191` and its eight-digit registry code as `endpointId` in [ERP JSON v1](erp-json-integration.md).

```sh
einvoice estonia var/peppol from-json invoice.json invoice.xml
einvoice estonia var/peppol validate invoice.xml
einvoice estonia var/peppol json invoice.xml received.json
curl --fail-with-body -H "Authorization: Bearer $EINVOICE_API_KEY" \
  -H 'Content-Type: application/json' --data-binary @invoice.json \
  http://localhost:8080/v1/invoices/estonia/from-json -o issued.xml
```

The same operations support UBL CreditNote with type 381. Use `from-xml` for XML conversion. Inspect field losses before opting in to lossy conversion. For .NET use `EuropeanBilling.Routes["estonia"].ExecuteAsync` with the [existing validation callback](europe-integration.md). The HTTP host needs the verified Peppol rule bundle. No operation here submits a document to a government portal.

The new routes handle European Peppol BIS documents. Domestic formats such as Finvoice and national clearance services such as Greek myDATA or Serbian SEF require separate integrations. The [OpenPeppol participant list 9.8](https://docs.peppol.eu/edelivery/codelists/v9.8/Peppol%20Code%20Lists%20-%20Participant%20identifier%20schemes%20v9.8.html), [country codes](https://docs.peppol.eu/poacc/billing/3.0/codelist/ISO3166/), [VAT formats](https://www.gov.uk/guidance/vat-eu-country-codes-vat-numbers-and-vat-in-other-languages) and [pinned BIS rules](../resources/peppol-3.1.0/source-lock.json) identify the standards used here.

## Switzerland

Treat three independent requirements separately.

1. **Swiss QR-bill.** Implement the payment part and receipt using [SIX implementation guidelines 2.4](https://www.six-group.com/dam/download/banking-services/standardization/qr-bill/ig-qr-bill-v2.4-de.pdf). The [Swiss module](europe-integration.md) can read and generate the Swiss QR payload, validate structured addresses, account and reference combinations, and render the payment part on a PDF. Use the decoded account, reference, currency and amount to reconcile an invoice. The QR payload alone does not describe the invoice lines or tax breakdowns.
2. **eBill.** Choose a [network partner](https://www.ebill.ch/de/home/business/faq.html) before implementing delivery. Keep its credentials, message format, receipts and status handling separate from QR generation.
3. **Federal customers.** The [Federal Finance Administration](https://www.efv.admin.ch/de/e-rechnungen-zustellen) documents structured ERP exchange via a service provider and a separate PDF submission route. Confirm the recipient's routing and reference requirements.

The offline Swiss QR module includes a PDF renderer. Live eBill integration depends on the selected partner.

## Norway

[Norwegian EHF Billing](europe-integration.md) uses Peppol BIS with organisation number and MVA checks.
