# Connecting existing business systems

E-Invoice Validator brings validation, invoice formats, XML generation, hybrid
PDF processing and Peppol components together in one .NET platform. The Docker
REST API provides a way to add XRechnung or ZUGFeRD output to an existing
business system: map its invoice fields to the existing JSON v1 contract, send
the JSON to the local API, and return the resulting file to the originating
system. A small adapter or script performs that mapping; the systems below do
not have prebuilt connectors in this repository.

These examples identify specific older releases or installations where the
vendor describes a missing built-in function or a later prerequisite. They are
integration candidates, not a claim about every installation: an add-on or a
customer-specific extension can change the capabilities of an individual system.

| Existing system | Vendor evidence for the relevant older installation |
| --- | --- |
| Faktura-XP before 5.0.0766 | The vendor describes XRechnung and ZUGFeRD support starting with 5.0.0766. [Faktura-XP manual](https://handbuch.faktura-xp.de/index.php?printable=yes&title=E-Rechnung) |
| Pleasant Office before 8.00.00.0105 | The vendor lists version 8.00.00.0105 and its interface package as prerequisites for creating e-invoices. [Pleasant Office manual](https://pleasantsoft.com/fileadmin/user_upload/E-Rechnung_2025.pdf) |
| SigmaFaktura Linux 2.4.4.2 preview | The vendor labels this specific Linux preview as having no e-invoicing function. [SigmaFaktura downloads](https://sigma-faktura.de/kaufen/download.html) |
| WERBAS/KSR VCS before 2.80.46 | The vendor dates the integrated e-invoice service to version 2.80.46. Earlier/custom workflows are not ruled out. [VCS e-invoice FAQ](https://help.ksredv.de/produkte-vcs/e-rechnung-fragen-antworten) |
| Renostar before 21.010 | The vendor states the standard e-invoicing module is included starting with 21.010. This does not exclude external solutions. [Renostar release notes](https://update.renostar.de/pdf/ReNoStar/update/Lieferumfang_RNS_21.010.pdf) |

Before connecting a specific installation, establish how it exports invoice
fields and which extensions are installed. Map the source values without
inventing missing facts, select the appropriate profile and rule package, and
inspect API errors before accepting an output. See the [JSON and API
walkthrough](erp-json-integration.md#docker-api-json-in-invoice-out).
