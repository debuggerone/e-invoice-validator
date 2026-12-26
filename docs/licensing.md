# Licensing and redistribution

The entire [diagnostics directory](../diagnostics/README.md), including its source, tests and documentation, is independently licensed under [MIT](../diagnostics/LICENSE). It can be copied and built separately. The following licensing policy applies to the rest of the repository.

## Author and licensor

**Jochen Schultz** is the author of the project. **Mariya Kitsis, trading as [Allinvoice](https://allinvoice.de/en/impressum/), is the licensor** for the project's own contributions.

The project's own contributions in this repository and the pinned [rules submodule](https://github.com/debuggerone/e-invoice-rules) are available under [AGPL-3.0-only](../LICENSE). Earlier versions were released under Apache-2.0. Third-party materials retain their own terms. See the [copyright notice](../NOTICE) and the inventories below.

The [annual SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) covers one company's own products and SaaS. See the [commercial terms](../COMMERCIAL-LICENSING.md) for pricing, renewal and support.

## Redistribution

When distributing this project's software, include the applicable license and notices and provide the corresponding source as required by the AGPL. Section 13 also addresses users interacting with a modified version over a network. Consult the license text for the conditions and preserve separately licensed third-party material and its notices.

The [rule-data and fixture inventory](../resources/THIRD-PARTY-DATA.md) records the source and distribution boundary for stored and separately obtained validation material. The FeRD notice accompanies the project packages.

## Dependencies and rule artifacts

| Material | Version or scope | Status and source |
| --- | --- | --- |
| SaxonCS-HE | 13.1.0, runtime NuGet dependency | Saxonica identifies Saxon-HE as MPL-2.0; the package license identifies SaxonCS-HE as an executable form of SaxonJ-HE. The release includes the original MPL text and a link to the corresponding SaxonJ-HE 13.1 source. [Saxonica licensing terms](https://www.saxonica.com/license/terms.html), [SaxonCS downloads](https://www.saxonica.com/html/download/dotnet.html). |
| indice.Edi | 1.12.0, runtime dependency of the separate EDIFACT package | MIT; retain the [Indice and James Newton-King notices](../resources/dependency-licenses/indice-edi-MIT.txt). The package SHA-256 and notices are pinned in the dependency inventory; integration must verify the resolved dependency graph. [Upstream release](https://github.com/indice-co/EDI.Net/releases/tag/v1.12.0). |
| System.Security.Cryptography.Xml | 10.0.13, runtime NuGet dependency | NuGet identifies the package as MIT licensed; preserve applicable notices. [NuGet package](https://www.nuget.org/packages/System.Security.Cryptography.Xml/10.0.13). |
| Codecrete.SwissQRBill.Core and Net.Codecrete.QrCodeGenerator | 3.5.1 and 3.2.1 | [SwissQRBill.NET](https://github.com/manuelbl/SwissQRBill.NET) and [QrCodeGenerator](https://github.com/manuelbl/QrCodeGenerator) use MIT licensing. Preserve Manuel Bleichenbacher’s copyright and MIT notices. |
| ebInterface, NLCIUS and OIOUBL | 6.1, 2026-11-27 and 1.17.2 | Download separately using the [integration guide](europe-integration.md). Preserve AUSTRIAPRO, NPa, CEN, NemHandel and individual schema notices. The NPa repository uses MIT for its own material. |
| xUnit | 2.9.2, test dependency | NuGet identifies Apache-2.0; review transitive dependencies and notices separately. [NuGet package](https://www.nuget.org/packages/xunit/2.9.2). |
| Microsoft.NET.Test.Sdk | 17.11.1, test dependency | NuGet identifies MIT; inspect transitive dependencies and notices. [NuGet package](https://www.nuget.org/packages/Microsoft.NET.Test.Sdk/17.11.1). |
| xunit.runner.visualstudio | 2.8.2, test dependency | NuGet identifies Apache-2.0; inspect transitive dependencies and notices. [NuGet package](https://www.nuget.org/packages/xunit.runner.visualstudio/2.8.2). |
| EN 16931 UBL and CII packages | validation-1.3.17 | Repository lock records EUPL-1.2; retain the package's actual license and notices. |
| KoSIT XRechnung configuration | v2026-08-31 | Mixed licensing: inspect each included component and preserve its notices before redistribution. |
| ZUGFeRD/Factur-X | 2.5.2/1.09.2 | `resources/zugferd/2.5.2/NOTICE.md` records Apache-2.0 for technical schemas and Schematron; do not extend that assumption to documentation, examples, logos or other assets. |
| Peppol assets and code lists | Versioned upstream resources | Inspect the precise source release, license and notices before redistributing. The BR-CL-08 UNCL4451 subset is derived from the pinned Peppol Schematron during package preparation; redistribution permission for a standalone list has not been established. |
| `resources/validation-rules` | Separately versioned submodule | Its own licenses and provenance apply; this repository's license does not relicense its contents. |
| qpdf and veraPDF | Optional external tools | Installed separately. QPDF 11.9 documents Apache-2.0, while veraPDF documents GPLv3+ and MPLv2+ options; review the precise chosen versions and distribution terms before shipping. [QPDF documentation](https://qpdf.readthedocs.io/_/downloads/en/11.9/pdf/), [veraPDF licensing](https://docs.verapdf.org/develop/). |

The [dependency review](../resources/dependency-licenses/index.json) identifies reviewed package versions from the direct and transitive NuGet dependency graph. Each entry pins the original package SHA-256, attribution, redistribution scope, notice texts and applicable terms. MIT, BSD-3-Clause and ISC notices travel with the respective unmodified libraries. Apache-2.0 packages retain their upstream notices. J2N carries its full upstream license file. XmlResolverData includes the upstream W3C notice for its bundled XML resources.

Saxon's DotNet.Bundle dependency declares no license and contains a build task and MSBuild targets. The Saxon dependency excludes build assets. The release inventory rejects any published DotNet.Bundle runtime asset or task binary. A local restore obtains the build package from NuGet. The project publishes its own NuGet assemblies with dependency references. For the worker and Linux API image, the packaging step reads the actual published dependency manifests, checks exact hashes and places each distributed library's license, attributions and source information under `licenses/`. The base image retains its own runtime and OS notices. New package versions require a matching review before packaging.

The 35 SDK and library packages declare the SPDX expression `AGPL-3.0-only` in their [NuGet metadata](https://learn.microsoft.com/nuget/create-packages/package-authoring-best-practices). [EInvoice.Diagnostics](../diagnostics/README.md) declares `MIT` and is published separately. The [package workflow](../.github/workflows/package.yml) verifies the licence metadata and the contents of the release packages.
