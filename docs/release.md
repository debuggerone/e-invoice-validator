# Packaging and deployment

The manually dispatched Package workflow builds the solution, runs the smoke suite and produces versioned NuGet packages, symbols and SHA-256 checksums as a CI artifact. Review the artifact, dependency and license reports, provenance and all applicable conformance and security results before publishing. The workflow does not publish or sign packages. A successful package job alone is not a release approval or a conformance claim. Keep package signing keys and publishing credentials in the release environment, never in the repository.

The root Dockerfile builds the HTTP API for .NET 10 and runs it as the runtime image's unprivileged user. Configure the API's required environment variables described in `api.md`; mount the trusted verified rule package read-only, and supply the API key via the deployment's secret mechanism. Terminate TLS at a trusted proxy and restrict network access. The container does not implement a Peppol Access Point. The Dockerfile pins the SDK and ASP.NET image digests. The build image uses the SDK pinned by `global.json`; the separate runtime image remains pinned to .NET 10. Update their digests when upgrading either version.

`compose.yaml` provides a local deployment starting point: set `EINVOICE_RULE_PACKAGE_PATH` to an absolute host directory containing the trusted rule package, and set `EINVOICE_RULE_VERSION` and `EINVOICE_API_KEY` before starting it. The API binds to host loopback and the rules mount is read-only. Environment variables can be visible to privileged local users and container administrators; use the deployment platform's secret controls and access restrictions in production. Add TLS, network policy and observability appropriate to the target environment.

## Stable decision and candidate notes

The 1.0 release compares all 17 packages with 0.6.1, exercises source and binary consumer upgrades and adds scoped stable approvals. No LTS term starts with a CI build. See [migration](api-compatibility.md), [maintenance](lts.md), [evidence](release-evidence.md) and [German operations](wartung.md).

For an internal candidate dispatch Package with version `1.0.0-rc.1`. For publication run the complete Validation batch with the exact final version on the intended commit. Never promote a differently versioned artifact. Retain the graph, consumer and clean rebuild logs, rule and reference results, upgrade notes and signed evidence. Keep historical release packages available for baseline verification.

For stable versions from 1.0, complete #111 and #126. The maintainer posts a plain JSON decision on #126 and sets the release environment variable `STABLE_APPROVAL_COMMENT` to its numeric comment ID. Replace every placeholder in the following example. Link the component matrix, staffing decision and integrity record. The decision must match the commit, run, version and channel. Approve the exact signing mode. The 1.0.x library line uses signed GitHub provenance and requires explicit approval for its 60-month term. Only select author signing with a trusted certificate. Require independent image signing evidence before authorizing Docker. Clear the variable after publication.

```json
{
  "version": "1.0.0",
  "commit": "<full SHA>",
  "run": "<complete validation run ID>",
  "packages": true,
  "signing": "github-attestation",
  "lts": "1.0.x",
  "term_months": 60,
  "docker": false,
  "matrix": "<HTTPS evidence matrix>",
  "capacity": "<HTTPS capacity decision>",
  "integrity": "<HTTPS build and signing record>",
  "exceptions": []
}
```

Record scope, risk, reason and approver for every exception, with expiry and owner in the linked matrix. A link requires human review of its contents. Keep confidential details in access-controlled records.

## National package rollout

For 1.2.0, include `EInvoice.KoSIT` and `EInvoice.Repair` in the [35-package inventory](nuget/release-current.txt). The separate MIT diagnostics package uses its own tag and workflow.

For 1.1.0, add `EInvoice.Countries.Poland`, `EInvoice.KSeF`, `EInvoice.Countries.Hungary`, `EInvoice.NAV`, `EInvoice.Countries.Italy`, `EInvoice.SdI`, `EInvoice.Countries.Romania`, `EInvoice.ANAF`, `EInvoice.Countries.Spain`, `EInvoice.FACe`, `EInvoice.Countries.Switzerland`, `EInvoice.Countries.Austria`, `EInvoice.Countries.Belgium`, `EInvoice.Countries.Netherlands`, `EInvoice.Countries.Denmark` and `EInvoice.Countries.Norway` to the external NuGet Trusted Publishing policy before publication. The 17 existing libraries retain their 1.0.0 baseline. All sixteen new IDs use the additions graph and cross-target checks until the first release establishes their binary baseline. The Poland workflow checks the official template and an in-memory encrypted exchange. Live TEST submission requires a separate explicit dispatch.

## Release procedure

Choose a SemVer package version; use a prerelease suffix until compatibility and release gates are satisfied. Run the package workflow only after the integrated implementation is ready for validation. Retain the package artifact and checksum list together with the source commit, CI run, SDK version, dependency inventory and applicable rule-package provenance. Verify the release artifact independently before signing and publishing all related packages at the same version. Never place registry credentials or signing keys in workflow output. Record published package hashes and maintain a revocation and rollback procedure.

Version SDK API changes independently from rule packages: callers must select an explicit rule version, and a new official rule release must not silently change a previously pinned bundle. Keep source URLs, licenses, checksums and effective-version information with each bundle. Changes to exported .NET APIs require compatibility review; until the public surface is declared stable, consumers should pin a package version and review release notes before upgrading.

The package job also publishes the Linux x64 validation-worker artifact. Deploy the worker alongside the service and set `EINVOICE_VALIDATION_WORKER` to its absolute executable path when subprocess validation is desired. The container includes and enables it. Enforce operating-system memory and CPU boundaries separately; see `api.md`.

## Signing and publishing

The manually dispatched `Sign and release` workflow accepts a completed `Validation batch` run ID, the exact version, an HTTPS RFC 3161 timestamp service, and a publish flag. Run it against tag `v<version>` after the matching commit's complete validation run succeeds and the licensing work in #96 is closed. Set `package_version` to the intended version when starting the validation batch. The workflow retrieves that run's artifacts, verifies checksums, package IDs, versions, notices and licensing inventory, either signs and verifies the packages or creates GitHub provenance attestations, uploads the resulting artifact, and creates a GitHub Release for the existing verified tag containing the packages and accompanying assets. Prerelease versions create prereleases. It publishes to NuGet only when the explicit publish flag is set.

The [35 release libraries](nuget/release-current.txt) declare `jochenschultz` as their NuGet author. Use the [Trusted Publishing inventory](nuget/README.md) for owner `debuggerone`, repository `e-invoice-validator`, workflow `release.yml` and environment `release`. The standalone MIT package uses `diagnostics.yml` and its own policy. The policy is managed on NuGet.org. The publish step exchanges the GitHub identity for a short-lived NuGet API key. [NuGet trusted publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing)

For author signatures, configure `NUGET_SIGNING_PFX_BASE64` and `NUGET_SIGNING_PASSWORD` as protected secrets. The private key file is created with restricted permissions under the job's project-local `var/` and removed after signing. The timestamp service and code-signing certificate must be trusted by the release environment. The release workflow can also publish packages with GitHub provenance attestation as described below. See [Microsoft's NuGet signing documentation](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-nuget-sign) for certificate and trust requirements.

## Deploying a validated API image

The default `author-signature` mode requires the configured signing certificate and an HTTPS timestamp service. The explicitly selected `github-attestation` mode copies the validated NuGet packages unchanged and creates GitHub provenance attestations for their digests using `actions/attest-build-provenance`; it requires no PFX. The attestation records GitHub provenance. NuGet.org publishing is a separate opt-in in either mode and follows the signing policy of the package owner. Verify a downloaded package with `gh attestation verify <package.nupkg> --repo debuggerone/e-invoice-validator`; this verifies the release workflow attestation, while the workflow gates separately bind the downloaded package artifacts to the successful validation batch for the same commit. Both modes require the same existing tag, batch and artifact checks. To publish an existing GitHub-attested release to NuGet.org later, select the same tag, version, batch ID and mode, then enable `publish`. The workflow compares the existing release checksums before pushing.

The package job saves the Linux x64 image, its image ID and SHA-256 checksums in the `api-container` artifact. The image carries the source commit as an OCI revision label. The release workflow consumes the successful validation run for the same tagged commit. A release therefore deploys the archived bytes even if an upstream tag changes later. Timestamped package signatures can differ across signing operations. Retain the signed artifact and its checksums for replay.

Select `deploy` on the release workflow to roll out that image. Configure a dedicated production runner with labels `self-hosted`, `linux`, `x64` and `einvoice-deploy`, Docker with Compose v2, curl, a production environment secret `EINVOICE_API_KEY` and environment variables `EINVOICE_RULE_PACKAGE_PATH` and `EINVOICE_RULE_VERSION`. Keep the persistent rule package in the deployment project's private directory outside the disposable Actions checkout. Restrict access to the runner and the release and production environments to trusted releases. The runner needs access to its host Docker daemon.

The deployment verifies the artifact checksum, image ID and source revision before replacing the `api` service. It polls the local health endpoint and restores the previous image if startup fails. On an unsuccessful first installation it stops the service. Rollback reuses the supplied rule package and service configuration. Keep previous versions of both when changing rules or configuration.

The package job restores the application and test dependency graphs in locked mode, inventories production NuGet dependencies as CycloneDX (with resolved package SHA-512 hashes), and fails on advisory findings from the NuGet vulnerability report. The generated SBOM, advisory report and license inventory are included in the checksum-verified release artifacts. The GitHub-attested release mode attests the output files; downstream users should verify the attestation and checksums before consuming them. The inventory covers the restored .NET dependency graph, not OS packages in the container or separately installed rule assets. Restore a fresh graph for new runtimes or dependency updates and review the changed lock files and licenses.

The package release gate must rebuild all 35 release libraries from two clean source archives and compare every ZIP member's name and content hash. NuGet ZIP timestamps can differ, so this is not byte-for-byte archive reproducibility or an independent toolchain audit. The release attestation and `SHA256SUMS` refer to the exact published bytes, not the normalized comparison.

The libraries target both `net10.0` and `net11.0`. The pinned .NET 11 SDK builds both; the .NET 10 runtime is also required to execute the default application and test target. CI tests both targets on Linux and Windows by setting `EInvoiceTargetFramework` to `net10.0` or `net11.0`. The packaged API container deliberately uses .NET 10.

When target frameworks or dependencies change, dispatch `framework-locks.yml` at the intended revision. Review the `framework-nuget-locks` artifact, including package hashes and license metadata, and copy its `src/` and `tests/` lock files into the matching repository paths. The lock generator restores in a project-local isolated copy. Commit the reviewed locks before running the locked-restore validation batch. The `packages.net11.lock.json` files apply to single-target applications and tests when `EInvoiceTargetFramework=net11.0`; library lock files cover both frameworks. Never replace lock files from an unreviewed download.

A separate [hardened Compose profile](hardened-compose.md) adds container limits and requires a bubblewrap preflight and worker namespace. It builds a derived image and is not deployed by the release script; review, inventory and deploy that image separately as described there.

The EDIFACT package is a v0.6.0 addition. The package workflow includes EDIFACT and the dependency inventory pins its package and notices. Verify locked restores for both target frameworks on each candidate. Directory archives are supplied separately; see [EDIFACT directory licensing](edifact-directories.md).

For a Docker-only release, the `Publish validated Docker image` workflow
requires a successful complete validation batch for the same commit, verifies
its container artifact and source revision, and pushes the validated image to
`ghcr.io/debuggerone/e-invoice-validator:<version>`. It does not publish NuGet
packages or Windows installers. Configure the GitHub Container Registry package
visibility for the intended audience separately.

## Documentation shipped on NuGet

Each [package guide](nuget-readme.md) is shipped as the package’s root README. The filename matches its MSBuild project. The project named `EInvoice.SDK` publishes as `EInvoice.Validator.SDK`. Each example is compiled in a separate consumer with only that package referenced. Its transitive dependencies must provide everything else. The examples are compiled without executing application code, calling tax authorities or sending documents.

The NuGet project link opens [Allinvoice licensing](https://allinvoice.de/en/e-rechnung/lizenz/). The repository field identifies the Git source. These links serve different purposes and CI checks both. The [MIT diagnostics guide](../diagnostics/README.md) is compiled and published through its independent workflow.
