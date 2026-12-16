# NuGet Trusted Publishing package IDs

Use one ID per line for owner `jochenschultz`, repository `debuggerone/e-invoice-validator`, environment `release`. Keep the two workflows separate.

| Workflow | Exact IDs |
| --- | --- |
| `release.yml` | [33 published libraries](release-current.txt) |
| `release.yml` planning | [52 proposed additions](release-planned.txt) or [combined list of 85](release-with-planned.txt) |
| `diagnostics.yml` | [Standalone MIT package](diagnostics.txt) |

The planned list includes optional KoSIT compatibility, repair and the next 50 country modules. These names are proposals for advance configuration. They do not reserve names on NuGet.org, grant rights over existing packages or change the release inventory. Only add the combined list if you intend to authorize future IDs. Shared regional routes continue to ship inside EInvoice.Erp until a distinct country package provides its own functionality.

A package must enter the release manifest, pass dependency and compatibility checks and be explicitly selected for a release before publication. No wildcard is needed.
