# ERP CLI distribution

The distribution builder publishes the managed CLI and separate validation worker self-contained, without trimming, and stages them with the existing dependency license inventory, .NET runtime notices, JSON schemas, CycloneDX SBOM and SHA-256 checksums. A previously built NativeAOT validation frontend may be supplied as an additional component; issuance still uses the managed CLI and worker. The Windows distribution also includes the Job Object limiter for PDF processes. It does not require the .NET SDK or Python on the customer's machine.

After the shared integration verification, on a provisioned build machine with the locked SDK, reviewed NuGet cache, a complete CycloneDX inventory under project `var/`, and the .NET runtime notices:

```sh
python3 scripts/build-erp-distribution.py linux-x64 var/distribution/linux --sbom var/ci/security/dependency-sbom.cdx.json --version 0.6.0 --source-commit "$(git rev-parse HEAD)"
python3 scripts/build-erp-distribution.py win-x64 var/distribution/windows --sbom var/ci/security/dependency-sbom.cdx.json --version 0.6.0 --source-commit "$(git rev-parse HEAD)"
```

The command creates a new `portable` directory and zip under the destination. Use a clean checkout of the specified commit: `distribution.json` records the caller-supplied version, commit and RID but cannot itself attest the source. The command verifies that the supplied SBOM covers each published NuGet dependency and uses the existing reviewed license inventory. It does not acquire or redistribute invoice rule packages, Ghostscript, qpdf, pdftotext, veraPDF, Java, fonts or ICC profiles. The operator must provision appropriately licensed trusted assets separately, including in offline installations. Checksums provide integrity relative to a trusted checksum, not publisher authentication. The output is unsigned and must pass the existing release verification and signing or attestation gates before distribution; do not treat the script as a release tool.

## Offline assets

An operator can assemble already obtained rule packages, tools, fonts and ICC profiles without network access. Prepare `offline-assets.json` according to `schemas/offline-assets-v1.schema.json`: list every included file with its SHA-256 and kind, include a nonempty notice for every rule, tool or data asset, and list each complete portable rule-package directory under `rulePackages`. Mark executable tools explicitly. Asset licenses and notices must reflect the actual components and distribution rights; the manifest and hash are not proof of those rights. On the packaging machine:

```sh
python3 scripts/build-offline-assets.py /private/staged-assets /private/offline-assets.json var/distribution/offline-assets.zip
```

Transfer the resulting ZIP and its independently authenticated printed SHA-256 through separate trusted channels. On the offline machine, create a private existing parent directory, then use the self-contained CLI:

```sh
einvoice provision-offline /media/offline-assets.zip EXPECTED_SHA256 /private/einvoice/assets-v1
einvoice doctor /private/einvoice/assets-v1/rules/example
```

The destination must not exist. Installation snapshots and hashes the ZIP, rejects links, traversal, undeclared files, duplicate paths and oversized data, verifies each file hash and notice, loads each declared portable rule package, and atomically renames the staging directory. It never downloads or executes the supplied tools. The parent directory and all ancestors must be protected from other writers; on Windows, provision restrictive ACLs. The operator must independently authenticate the digest, verify component licenses and provenance, configure absolute paths to the installed tools, and manage updates, backups and cleanup of abandoned staging directories. Hashes and license labels do not authenticate their issuer or confer redistribution rights. This is a local administration operation, not a remotely writable API endpoint. No preassembled third-party bundle is included in the release artifacts.

On Windows, compile `installer/einvoice.iss` with a reviewed Inno Setup installation and the absolute staged directory, for example:

```powershell
ISCC.exe "/DStage=C:\build\portable" "/DAppVersion=0.6.0" "/DAppNumericVersion=0.6.0.0" installer\einvoice.iss
```

The resulting installer supports `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART` and defaults to a per-user location. It does not change PATH or install rules. The portable `einvoice.cmd` invokes the self-contained CLI, discovers its adjacent worker and supplies the adjacent Windows PDF process limiter. On Linux use `./einvoice`. For a package built experimentally for 32-bit Windows, compile the installer with `/DX86`; this combination is not yet verified. Review executable provenance, license notices and storage permissions before use.

The validation-batch workflow is wired to build and check the Linux and Windows artifacts, exercise Linux issuance and HTTP parity, and test Windows silent installation and a 32-bit caller. The release workflow retrieves only artifacts from that successful run, checks their checksums, contents, version and commit, and includes them in the existing release attestation. The installer itself does not receive an Authenticode signature from this workflow. These workflow definitions are implementation inputs, not evidence that the build, installer, offline acceptance, 32-bit integration, independent PDF/A validation, reproducibility or artifact attestation has succeeded.

`tests/Smoke/erp-distribution-windows.ps1` is an integration probe for silent installation, issuance, a 32-bit process invoking the 64-bit executable, and silent uninstallation. Run it only after integration on a disposable Windows test account with synthetic invoice data and separately provisioned rules.
