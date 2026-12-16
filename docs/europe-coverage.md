# European invoice coverage

Snapshot of main on 16 December 2026. This is a map of implemented integration paths. For a deployment, select the receiving party's exact profile, version and channel. For national requirements consult the [European Commission country factsheets](https://ec.europa.eu/digital-building-blocks/sites/spaces/einvoicingCFS/pages/956171270/2026%2BeInvoicing%2BCountry%2Bfactsheets).

## EU member states

Seven countries have dedicated formats or national rules. The 1.1 additions below are on main. The table distinguishes invoice processing from delivery or tax reporting.

| Country | Document or report | Separate channel |
| --- | --- | --- |
| Germany | XRechnung, ZUGFeRD | Recipient-specific delivery |
| France | Factur-X, French lifecycle and reporting checks | Operator integration required |
| Poland | FA(3) | KSeF |
| [Hungary](hungary-italy.md) | NAV Online Számla reporting XML | NAV |
| [Italy](hungary-italy.md) | FatturaPA | SdI |
| [Romania](romania-spain.md) | UBL and CII schemas with selected CIUS-RO checks | ANAF RO e-Factura |
| [Spain](romania-spain.md) | Facturae 3.2.2 | FACe public-sector supplier service |

Twenty EU countries lack a dedicated national implementation. Some checks are already available when the invoice actually uses the specified Peppol profile.

| Existing coverage | Countries |
| --- | --- |
| Country-specific assertions in the pinned Peppol BIS Billing 3.1.0 UBL rules | Denmark, Greece, the Netherlands, Slovakia, Sweden |
| No dedicated national adapter or matching country assertion prefix in that file | Austria, Belgium, Bulgaria, Croatia, Cyprus, Czechia, Estonia, Finland, Ireland, Latvia, Lithuania, Luxembourg, Malta, Portugal, Slovenia |

The [pinned Schematron](https://github.com/OpenPEPPOL/peppol-bis-invoice-3/blob/35f81dfd97a01043af84e4c546686fd6ff824877/rules/sch/PEPPOL-EN16931-UBL.sch) also contains German, Italian, Icelandic and Norwegian assertions. See the [source lock](../resources/peppol-3.1.0/source-lock.json). An assertion prefix indicates a conditional rule within BIS Billing. It establishes neither support for a separate domestic format nor connectivity to a government portal. Shared EN 16931 and Peppol processing can still be useful in every row.

## Switzerland

Treat three independent requirements separately.

1. **Swiss QR-bill.** Implement the payment part and receipt using [SIX implementation guidelines 2.4](https://www.six-group.com/dam/download/banking-services/standardization/qr-bill/ig-qr-bill-v2.4-de.pdf). A first module could read and generate the Swiss QR payload, validate structured addresses, account and reference combinations, and render the payment part on a PDF. Compare the decoded result with invoice data. The QR payload alone does not describe the invoice lines or tax breakdowns.
2. **eBill.** Choose a [network partner](https://www.ebill.ch/de/home/business/faq.html) before implementing delivery. Keep its credentials, message format, receipts and status handling separate from QR generation.
3. **Federal customers.** The [Federal Finance Administration](https://www.efv.admin.ch/de/e-rechnungen-zustellen) documents structured ERP exchange via a service provider and a separate PDF submission route. Confirm the recipient's routing and reference requirements.

There is currently no dedicated Swiss QR-bill implementation or eBill connector.

## Other European markets

Within EFTA, Iceland and Norway have the Peppol assertions above. Liechtenstein and Switzerland have no dedicated integration. The United Kingdom also has no dedicated adapter.

The wider inventory includes Albania, Andorra, Belarus, Bosnia and Herzegovina, Kosovo, Moldova, Monaco, Montenegro, North Macedonia, Russia, San Marino, Serbia, Ukraine and Vatican City. For cross-regional planning also consider Armenia, Azerbaijan, Georgia, Kazakhstan and Türkiye. None has a dedicated national adapter in this snapshot.
