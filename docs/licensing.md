# Licensing and redistribution

The original code in this repository is offered under Apache-2.0; see [LICENSE](../LICENSE) and [NOTICE](../NOTICE). This grant does not alter the license of third-party code, test data, specifications, rule packages, logos or other material. On 2026-12-09 the maintainer confirmed holding the necessary rights to the original contributions made under the names debuggerone and Jochen Schultz in this repository and e-invoice-rules, and authorized their release under Apache-2.0. GitHub Actions also appears as an automated author. The confirmation covers original contributions; the independent upstream inventory below governs imported material.

## Dependencies and rule artifacts

| Material | Version or scope | Status and source |
| --- | --- | --- |
| SaxonCS-HE | 13.1.0, runtime NuGet dependency | Saxonica identifies Saxon-HE as MPL-2.0; preserve applicable notices and verify the actual package and transitive dependencies before redistribution. [Saxonica licensing terms](https://www.saxonica.com/license/terms.html), [SaxonCS downloads](https://www.saxonica.com/html/download/dotnet.html). |
| System.Security.Cryptography.Xml | 10.0.13, runtime NuGet dependency | NuGet identifies the package as MIT licensed; preserve applicable notices. [NuGet package](https://www.nuget.org/packages/System.Security.Cryptography.Xml/10.0.13). |
| xUnit | 2.9.2, test dependency | NuGet identifies Apache-2.0; review transitive dependencies and notices separately. [NuGet package](https://www.nuget.org/packages/xunit/2.9.2). |
| Microsoft.NET.Test.Sdk | 17.11.1, test dependency | NuGet identifies MIT; inspect transitive dependencies and notices. [NuGet package](https://www.nuget.org/packages/Microsoft.NET.Test.Sdk/17.11.1). |
| xunit.runner.visualstudio | 2.8.2, test dependency | NuGet identifies Apache-2.0; inspect transitive dependencies and notices. [NuGet package](https://www.nuget.org/packages/xunit.runner.visualstudio/2.8.2). |
| EN 16931 UBL and CII packages | validation-1.3.17 | Repository lock records EUPL-1.2; retain the package's actual license and notices. |
| KoSIT XRechnung configuration | v2026-08-31 | Mixed licensing: inspect each included component and preserve its notices before redistribution. |
| ZUGFeRD/Factur-X | 2.5.2/1.09.2 | `resources/zugferd/2.5.2/NOTICE.md` records Apache-2.0 for technical schemas and Schematron; do not extend that assumption to documentation, examples, logos or other assets. |
| Peppol assets and code lists | Versioned upstream resources | Inspect the precise source release, license and notices before redistributing. The BR-CL-08 UNCL4451 subset is derived from the pinned Peppol Schematron during package preparation; redistribution permission for a standalone list has not been established. |
| `resources/validation-rules` | Separately versioned submodule | Its own licenses and provenance apply; this repository's license does not relicense its contents. |
| qpdf and veraPDF | Optional external tools | Installed separately. QPDF 11.9 documents Apache-2.0, while veraPDF documents GPLv3+ and MPLv2+ options; review the precise chosen versions and distribution terms before shipping. [QPDF documentation](https://qpdf.readthedocs.io/_/downloads/en/11.9/pdf/), [veraPDF licensing](https://docs.verapdf.org/develop/). |

This inventory identifies known direct dependencies and rule sources; it is not a complete transitive or file-by-file clearance. CI inventories restored NuGet package metadata and rejects missing license declarations, and package inspection rejects embedded rule assets until they have an explicit distribution policy. A license expression alone does not establish compatibility, satisfy notice obligations or prove redistribution permission. Review the generated inventory, bundled binaries, upstream notices and the resulting package before release. Missing, ambiguous, custom or mixed terms require individual review; do not redistribute an unreviewed artifact.

The NuGet metadata for the project's own packages uses the SPDX expression `Apache-2.0`, as supported by [NuGet package authoring guidance](https://learn.microsoft.com/nuget/create-packages/package-authoring-best-practices). CI and actual package contents remain to be verified in the consolidated test issue #81.
