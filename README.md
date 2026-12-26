# E-Invoice Validator for .NET

[![Validation batch](https://github.com/debuggerone/e-invoice-validator/actions/workflows/validation-batch.yml/badge.svg?branch=main&v=20261210)](https://github.com/debuggerone/e-invoice-validator/actions/workflows/validation-batch.yml)
[![Release evidence](https://img.shields.io/badge/release_evidence-latest-176b54)](https://github.com/debuggerone/e-invoice-validator/releases/latest)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)](https://dotnet.microsoft.com/download/dotnet/10.0)
[![.NET 11](https://img.shields.io/badge/.NET-11-512BD4)](https://dotnet.microsoft.com/download/dotnet/11.0)
[![.NET SDK 11.0.101](https://img.shields.io/badge/.NET_SDK-11.0.101-512BD4)](global.json)
[![License AGPL v3](https://img.shields.io/badge/license-AGPL_v3-blue)](LICENSE)
[![Commercial licensing](https://img.shields.io/badge/commercial_licensing-available-356650)](https://allinvoice.de/en/e-rechnung/lizenz/)

A supplier sends an XRechnung. The XML opens, the totals look right, and the receiving system rejects it. In the example below, the entire problem fits in three digits. The supplier entered `999` as the invoice type. Rule `BR-CL-01` tells the developer which field to fix before resubmitting the invoice.

E-Invoice Validator is an e-invoicing platform for validation, invoice generation, XML and hybrid PDF processing, and Peppol integration. Its .NET SDK, CLI and REST API can run on your own infrastructure. The validator selects a versioned rule package for the declared profile and reports rule IDs and severity. A Docker REST API lets existing ERP and accounting systems send JSON and receive validated XRechnung XML or a ZUGFeRD hybrid PDF. [Architecture](docs/architecture.md) · [Connect an existing system](docs/legacy-erp-integration.md)

![Modular e-invoicing platform: ERP and accounting systems connect through the .NET SDK, CLI, REST API or batch workflows to validation, invoice formats and Peppol components.](docs/images/e-invoicing-platform.png)

The diagram shows the platform's integration paths, components and formats. Availability and coverage depend on the release and selected rule packages; see the [roadmap](#project-roadmap) and [formats and integrations](#formats-and-integrations).

**[1.0.x LTS](docs/lts-1.0.md)** covers the 17 original NuGet packages on .NET 10 and 11 through 14 December 2031. The library commitment includes security updates, critical fixes and regulatory maintenance. [GitHub Releases](https://github.com/debuggerone/e-invoice-validator/releases) include signed provenance, checksums and validation evidence. The [1.3 series](https://github.com/debuggerone/e-invoice-validator/releases/latest) includes 35 NuGet libraries and the Docker image for self-hosting; it neither extends the 1.0.x designation nor starts a new LTS term. No server deployment is approved.

**Planning an upgrade?** Start with [API compatibility and migration](docs/api-compatibility.md), [platform and profile evidence](docs/release-evidence.md) and [maintenance and LTS](docs/lts.md) · [Betrieb und Wartung auf Deutsch](docs/wartung.md). For LTS deployments use the latest patch on the 1.0.x line.

[Explore the 35 NuGet package guides](docs/nuget-readme.md) · [Standalone MIT diagnostics](diagnostics/README.md)

## Integration paths in this checkout

| Goal | Start here |
| --- | --- |
| Validate invoices from an ERP system | [Five HTTP clients](clients/README.md) · [Stream a validation batch](docs/erp-json-integration.md#validate-a-portfolio-over-http) |
| Explain a rejection and review a change | [Localized guidance](docs/cli-release.md) · [Apply changes to a copy](docs/cli-release.md#review-corrections-on-a-copy) |
| Evaluate new rules before deployment | [Compare a portfolio](docs/cli-release.md#compare-a-portfolio-before-activating-new-rules) · [Recover offline](docs/runtime-recovery.md) |
| Use official KoSIT assessments | [CLI, SDK and HTTP adapter](docs/kosit-compatibility.md) |
| Inspect XML and hybrid PDFs locally | [Browser instructions](docs/browser-validation.md) · [Architecture](docs/architecture.md#selecting-an-integration-path) |

The [evidence archive](https://debuggerone.github.io/e-invoice-validator/evidence/) ties every published measurement to its release. Commercial agreements help fund compatibility maintenance, rule updates and continued development. The [MIT diagnostics library](diagnostics/README.md) ships independently as [EInvoice.Diagnostics](https://www.nuget.org/packages/EInvoice.Diagnostics). Third-party standards and tools retain [their own terms](docs/licensing.md).

## Releases and roadmap

| Release | Highlights |
| --- | --- |
| [1.3.2](https://github.com/debuggerone/e-invoice-validator/releases/tag/v1.3.2) | DGFiP 3.3 UBL and reporting schemas, Taiwan participant checks and [Peppol rule migration](docs/lts/2026-12/peppol.md) |
| [1.3.1](https://github.com/debuggerone/e-invoice-validator/releases/tag/v1.3.1) | 108 international billing routes, CLI country discovery and managed hybrid PDF support |
| [1.3.0](https://github.com/debuggerone/e-invoice-validator/releases/tag/v1.3.0) | 35 NuGet packages, 50 additional cross-border markets, local business identifiers, IBAN checks and settlement diagnostics |
| [1.2.0](https://github.com/debuggerone/e-invoice-validator/releases/tag/v1.2.0) | 35 NuGet packages, KoSIT assessments, reviewable UBL corrections, portfolio comparisons and expanded ERP routing |
| [1.1.0](https://github.com/debuggerone/e-invoice-validator/releases/tag/v1.1.0) | 33 NuGet packages with 11 new country integrations, Swiss QR payments and dedicated government clients |
| [1.0.0 LTS](https://github.com/debuggerone/e-invoice-validator/releases/tag/v1.0.0) | 17 NuGet libraries with 60 months of security fixes, critical fixes and updates to supported standards, catalogues and code lists |
| [0.6.1](https://github.com/debuggerone/e-invoice-validator/releases/tag/v0.6.1) | Offline browser XML inspection regression coverage |
| [0.6.0](https://github.com/debuggerone/e-invoice-validator/releases/tag/v0.6.0) | French e-invoicing, EDIFACT D96A/D22A, JSON integration, CLI/API and Docker |

[Integration backlog](https://github.com/debuggerone/e-invoice-validator/milestone/3) · [Release criteria](docs/lts.md#release-decision)

**Help wanted** — Independent security reviews are welcome. Choose a component in [#103](https://github.com/debuggerone/e-invoice-validator/issues/103) and [report vulnerabilities privately](SECURITY.md).

## Invoice coverage by market

![World map with a European detail view. Blue marks national formats, payment parts or local rules. Orange marks 108 international BIS markets. Purple identifies regional BIS addresses, light blue international addresses and green Peppol PINT profiles.](docs/images/invoice-coverage.svg)

Choose a [European route](docs/europe-coverage.md), check [Peppol PINT profiles](docs/pint-profiles.md) or use [international BIS Billing](docs/international-billing.md) across 108 markets in the Americas, Africa, Asia and Oceania.

The map follows `main`. [Explore the latest 38 routes](docs/international-billing.md#38-additional-markets-on-main), including Uzbekistan, Cambodia, Angola, Panama and Mongolia. The [1.3.0 release](https://github.com/debuggerone/e-invoice-validator/tree/v1.3.0) includes the first 70 international routes. Geography from [Natural Earth](https://www.naturalearthdata.com/).

## Swiss QR-bills, ebInterface and regional Peppol billing

[Connect six European markets](docs/europe-integration.md) from ERP JSON v1. Render Swiss payment slips with receipts, generate Austrian invoices and credit memos, or validate Peppol documents for Belgium, Denmark, the Netherlands and Norway. Dedicated rule packages cover Dutch NLCIUS and Danish OIOUBL.

[European coverage by country](docs/europe-coverage.md) distinguishes invoice formats, payment parts and delivery channels.

## Romania and Spain

[Generate Romanian CIUS-RO and Spanish Facturae invoices](docs/romania-spain.md) from ERP JSON v1, check XML offline and review mapping losses. Add the separate ANAF or FACe client for filing and status queries.

## Hungary and Italy

[Connect ERP JSON to NAV Online Számla and FatturaPA](docs/hungary-italy.md). Generate Hungarian reports or Italian private and public invoices, validate them offline and review conversion losses. The optional NAV and SdI clients handle exchange separately.

## Poland and KSeF 2.0

The [Poland guide](docs/poland.md) covers offline FA(3) validation, JSON v1, UBL and CII conversion, encrypted submission, inbox retrieval and UPO receipts. Use `EInvoice.Countries.Poland` for offline processing and add `EInvoice.KSeF` for Ministry connectivity.

## Docker REST API

Run the REST API on your own infrastructure. Send the existing JSON v1 invoice model to the API to receive XRechnung XML or a ZUGFeRD hybrid PDF. The API returns the generated file to the caller.

```sh
docker pull ghcr.io/debuggerone/e-invoice-validator:1.3.2
```

[Docker and JSON integration guide](docs/erp-json-integration.md#docker-api-json-in-invoice-out) · [Rule package setup](docs/rule-package-updates.md) · [Hybrid PDF dependencies](docs/hybrid-pdf-dependencies.md#docker-compose) · [Validation batch](https://github.com/debuggerone/e-invoice-validator/actions/workflows/validation-batch.yml)

## Try it with an XRechnung

You need Git, Python 3, the .NET SDK version in [global.json](global.json) and the .NET 10 runtime for the default application target. Set `EInvoiceTargetFramework=net11.0` to build and run the applications and tests on .NET 11. These Bash commands fetch the pinned CEN and KoSIT packages, verify their hashes and prepare the XRechnung rules. The downloaded files live under `var/`.

```bash
git clone --recurse-submodules https://github.com/debuggerone/e-invoice-validator.git
cd e-invoice-validator

python3 scripts/fetch-rule-packages.py
python3 scripts/extract-rule-packages.py
rules=var/ci/extracted/xrechnung-3.0.2-validator-configuration-2026-08-31
python3 scripts/prepare-xrechnung-package.py "$rules"

samples=tests/Conformance/generated/xrechnung-ubl-invoice
dotnet run --project src/EInvoice.Cli -- validate "$rules" 2026-08-31 "$samples/positive-complete.xml"
dotnet run --project src/EInvoice.Cli -- validate "$rules" 2026-08-31 tests/Examples/invalid-invoice-type.xml
```

The second command is an intentional failure. Look for `BR-CL-01` in the JSON `Issues` array. The CLI exits with `0` for a valid invoice, `2` for a rejected invoice and `3` for an incomplete or operational failure. The JSON `outcome` reports the same distinction; `Complete` remains false when schema rejection stops later business rules. [Example invoice](tests/Examples/invalid-invoice-type.xml) · [Rule package setup](docs/rule-package-updates.md)

For ZUGFeRD and Factur-X in restricted .NET hosts, see [in-process PDF attachment handling and verified issuance](docs/managed-hybrid-pdf.md).

## CLI from a release

Download `einvoice-cli.tar.gz` and `SHA256SUMS` from a release that includes the CLI archive, verify the release provenance and the archive checksum, and extract it into a writable directory. The archive includes the CLI, rule setup scripts and two examples; it requires the .NET 10 runtime and Python 3.11 or newer. Follow the [release CLI guide](docs/cli-release.md) for rule setup, example commands and rule-update comparisons.

### Find a country command

Run `einvoice countries` for the full list, including national formats, regional Peppol routes and package-based validation. Search by country name or ISO code. Each row shows the command and its required inputs.

```bash
einvoice countries FI
einvoice countries poland
einvoice countries FR
einvoice countries --json
einvoice finland ./peppol-package validate invoice.xml
```

French reporting and CDAR have additional commands in `einvoice --help`. A regional Peppol route covers cross-border billing. Domestic filing and authority connections are separate capabilities. See the [CLI contributor guide](src/EInvoice.Cli/README.md).

## Read an electronic invoice locally

An existing application can send invoice XML to the locally running API and
receive the extracted invoice model as JSON. For example:

```bash
curl --fail-with-body http://127.0.0.1:8080/v1/invoices/inspect \
  -H "Authorization: Bearer $EINVOICE_API_KEY" \
  -H 'Content-Type: application/xml' \
  --data-binary @invoice.xml
```

The response contains `document`, `unsupportedPaths` and `issues`; inspect the
latter two before relying on all extracted values. Parsing and validation are
separate operations. See the [API guide](docs/api.md) for rule validation and
hybrid PDF extraction.

## Install packages

The 1.0.x packages target .NET 10 and .NET 11. To validate invoices in an existing application, install the standalone engine from NuGet.org.

```bash
dotnet add package EInvoice.Validation
```

For invoice models, generation and conversion, install the SDK. It brings the validation and Peppol dependencies into your project.

```bash
dotnet add package EInvoice.Validator.SDK
```

| NuGet package | What it provides |
| --- | --- |
| [EInvoice.Validation](https://www.nuget.org/packages/EInvoice.Validation) | Standalone XML Schema and Schematron validation. SaxonCS-HE brings transitive ASP.NET Core libraries. The validator runs in a console application or service. |
| [EInvoice.Validator.SDK](https://www.nuget.org/packages/EInvoice.Validator.SDK) | Invoice models, profile selection and conversion. The C# namespace is `EInvoice.SDK`. |
| [Peppol.Core](https://www.nuget.org/packages/Peppol.Core) | Shared Peppol identifiers and types. |
| [Peppol.Discovery](https://www.nuget.org/packages/Peppol.Discovery) | Participant and service discovery. |
| [Peppol.Client](https://www.nuget.org/packages/Peppol.Client) | Peppol client and transport integration. |

Use [module ownership](docs/architecture.md#v060-package-boundaries) to choose the smallest package set for your workflow. Upgrade related packages together and select rule editions separately.

For France, the API keeps invoice rules (`EINVOICE_FRANCE_INVOICE_*`) separate from lifecycle and reporting rules (`EINVOICE_FRANCE_*`). Configure each signed snapshot independently. See the [French profile matrix](docs/france-lts.md) and [per-route trust settings](docs/france-e-invoicing.md).

Install the versioned rule assets for the formats you accept. The CLI example above prepares the XRechnung bundle used below. [Rule package setup](docs/rule-package-updates.md) · [Third-party licensing](docs/licensing.md)

GitHub Releases provide the same versioned packages, symbols, checksums and a link to the validation batch. For a local feed, download the release packages and add the feed as a restore source.

```bash
mkdir -p var/nuget-feed
gh release download --repo debuggerone/e-invoice-validator \
  --pattern '*.nupkg' --dir var/nuget-feed
dotnet restore --source ./var/nuget-feed --source https://api.nuget.org/v3/index.json
```

NuGet.org publisher `jochenschultz` uses the `e-invoice-validator-release` trusted publishing policy. The original policy covered the 17 package IDs released in v0.6.0; see the [35-package release inventory](docs/nuget/release-current.txt) and the release procedure for subsequent package additions. The workflow requires a successful validation batch for the tagged commit before publishing. [Release procedure](docs/release.md) · [GitHub Releases](https://github.com/debuggerone/e-invoice-validator/releases)

## Use it in C#

With just `EInvoice.Validation`, load the prepared rules once and reuse the validator across invoices. The registry selects the rules for the document's syntax, profile, process and requested version.

```csharp
using EInvoice.Validation;

var rules = PortableRulePackage.Load(
    "var/ci/extracted/xrechnung-3.0.2-validator-configuration-2026-08-31");
var validator = new Validator(SaxonSchematron.ForVerifiedBatch());
var result = rules.Validate(File.ReadAllBytes("invoice.xml"), "2026-08-31", validator);

foreach (var issue in result.Issues)
    Console.WriteLine($"{issue.Severity} {issue.Rule ?? issue.Stage}  {issue.Message}");
```

## Formats and integrations

| Task | Where to start |
| --- | --- |
| Validate EN 16931, XRechnung, Peppol BIS Billing or one of the five ZUGFeRD 2.5.2 profiles | [Supported rule packages and coverage](docs/validation/ISSUE-33-CROSS-PROFILE-INVENTORY.md) |
| Prepare international PINT packages | [PINT profiles and versions](docs/pint-profiles.md) |
| Prepare Peppol BIS Self-Billing 3.0.2 | [Source lock and local package](resources/peppol-self-billing-3.0.2/README.md) |
| Work with French invoice or lifecycle formats | [France LTS scope](docs/france-lts.md) · [French CLI quickstart](docs/france-cli-quickstart.md) · [French API quickstart](docs/france-api-quickstart.md) · [French profiles and rule versions](docs/france-e-invoicing.md) |
| Use the NativeAOT frontend with a managed validation worker | [NativeAOT frontend](docs/native-aot.md) |
| Read, generate or convert UBL Invoice, UBL CreditNote and CII while tracking fields a conversion would lose | [SDK guide](docs/sdk.md) · [Conversion mapping](docs/invoice-conversion-mapping.md) |
| Exchange the documented bilateral UN/EDIFACT INVOIC and ORDERS subsets | [EDIFACT INVOIC](docs/edifact-invoic.md) |
| Extract or embed invoice XML in a hybrid PDF and check PDF/A | [Hybrid PDF integration](docs/hybrid-pdf-integration.md) |
| Read and print invoice XML or hybrid PDF as HTML | [Invoice HTML rendering](docs/invoice-html-rendering.md) |
| Integrate validation into a service or subscribe to events | [HTTP API](docs/api.md) · [Webhooks](docs/webhooks.md) |
| Run longer stability and recovery workloads | [Soak testing](docs/stability-soak.md) |
| Send or receive over Peppol, configure discovery, and prepare certificates | [Peppol client](docs/peppol/client.md) · [Access Point onboarding](docs/peppol/access-point-onboarding.md) · [Independent AS4 interoperability](docs/peppol/independent-as4-interop.md) |

## C# formatting

The repository uses [`.editorconfig`](.editorconfig) for C# whitespace and indentation. To format all versioned C# files without including local `var/` data, run from the repository root with the SDK specified in `global.json`:

```bash
mapfile -d '' files < <(git ls-files -z '*.cs')
dotnet format whitespace --folder . --include "${files[@]}"
```

The short comment at the top of each file describes its responsibility; API documentation and security boundaries remain in the XML comments and the technical guides.

## License

[`EInvoice.Diagnostics`](diagnostics/README.md) is a standalone [MIT-licensed component](diagnostics/LICENSE), free for commercial use.

The other project contributions are available under AGPL-3.0-only or a [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) for €250 per company per year excluding VAT. See [commercial terms](COMMERCIAL-LICENSING.md) for product distribution, SaaS, renewal and support.

Diese Software ist eine Anwendung der ZUGFeRD-Veröffentlichung. Die hier für die Implementierung wiedergegebenen Profilkennungen und technischen Zuordnungen erfolgen mit der von FeRD beschriebenen Erlaubnis von CEN und DIN. Die originalen FeRD-Schemata, Schematron-Dateien und das Herstellerarchiv werden nicht mit diesem Repository oder den Projektpaketen verteilt; sie sind vom Betreiber nach den [FeRD-Nutzungsbedingungen](https://www.ferd-net.de/ueber-uns/ressourcen-1/veroeffentlichungen/haftungsausschluss-und-nutzungsrechte) gesondert zu beziehen.

For local browser-only XML inspection, see [offline browser inspection](docs/browser-validation.md).

### Website source

The [English and German website](https://debuggerone.github.io/e-invoice-validator/) introduces the platform and Docker API. Its source is maintained in [`website/`](website/). To preview it locally, run `python3 -m http.server 8080 --directory website` and open `http://localhost:8080/`. The website does not receive invoice data.
