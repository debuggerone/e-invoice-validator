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

An operator can combine a previously verified portable distribution and their separately licensed asset ZIP into one local transfer kit:

```sh
python3 scripts/build-offline-kit.py var/distribution/linux linux-x64 var/distribution/offline-assets.zip EXPECTED_SHA256 var/distribution/operator-kit.zip --version 0.6.0 --source-commit COMMIT_SHA
```

The kit includes the portable ZIP, the asset ZIP, checksums and installation instructions; for Windows it also includes the verified installer. The command checks the distribution's version, commit and inventory, snapshots each input against its expected digest, and verifies asset hashes and referenced license notices. To check a particular offline configuration before constructing the kit, add for example `--runtime-profile profiles/runtime.json --require xml --require pdf`. The repeatable `--require` option also accepts `existing-pdf`, `embed-pdf`, `compare-pdf`, `extract-pdf` and `render-pdf`. It checks the declared package version and the asset kinds and executable flags for the selected operations; `--require` requires `--runtime-profile`. It does not execute tools, validate a rule package or prove a license. Asset installation still loads and validates each declared rule package, and the offline wrapper rechecks the installed inventory. The resulting kit is a local operator artifact, not an authenticated or signed release; the operator must verify provenance and actual redistribution rights independently. Release workflows do not automatically include third-party asset bundles.

The destination must not exist. Installation snapshots and hashes the ZIP, rejects links, traversal, undeclared files, duplicate paths and oversized data, verifies each file hash and notice, loads each declared portable rule package, and atomically renames the staging directory. It never downloads or executes the supplied tools. The parent directory and all ancestors must be protected from other writers; on Windows, provision restrictive ACLs. The operator must independently authenticate the digest, verify component licenses and provenance, configure absolute paths to the installed tools, and manage updates, backups and cleanup of abandoned staging directories. Hashes and license labels do not authenticate their issuer or confer redistribution rights. This is a local administration operation, not a remotely writable API endpoint. No preassembled third-party bundle is included in the release artifacts.

For repeatable offline use, include a profile such as the following as a `data` entry in the asset inventory, with its own hash and reviewed license notice. All paths are relative to the installed asset root; tool paths must be declared executable `tool` entries and ICC/font paths must be `data` entries. Include each tool's runtime dependencies and applicable notices in the inventory too. `java` is optional and, when supplied, must identify `bin/java` or `bin/java.exe` inside the bundle; it sets `JAVA_HOME` for the trusted PDF tools.

```json
{
  "schemaVersion": 1,
  "rulePackage": "rules/example",
  "ruleVersion": "2026-08-31",
  "qpdf": "tools/qpdf/bin/qpdf",
  "veraPdf": "tools/verapdf/verapdf",
  "ghostscript": "tools/ghostscript/bin/gs",
  "pdfText": "tools/poppler/bin/pdftotext",
  "icc": "data/srgb.icc",
  "font": "data/font.ttf",
  "java": "tools/java/bin/java"
}
```

After provisioning, the self-contained CLI resolves this profile without a development environment:

```sh
einvoice offline /private/einvoice/assets-v1 profiles/runtime.json /private/einvoice/work doctor
einvoice offline /private/einvoice/assets-v1 profiles/runtime.json /private/einvoice/work issue-xml invoice.json invoice.xml
einvoice offline /private/einvoice/assets-v1 profiles/runtime.json /private/einvoice/work issue-pdf invoice.json invoice.pdf "EN 16931"
```

The same wrapper accepts `issue-xml-batch`, `issue-existing-pdf`, `embed-pdf`, `compare-pdf`, `extract-pdf` and `render-html`; omit the rule, tool and work-directory arguments shown in the regular command examples. The [profile schema](../schemas/offline-runtime-v1.schema.json) defines the optional roles. Before each operation, `OfflineRuntime.Load` verifies the installed inventory, hashes of declared files, notices, package registration and selected rule version. It rejects links within the installation and requires a private root on Unix; protect the root, its ancestors and Windows ACLs against other writers throughout execution. The inventory is trusted local state after installation, not a substitute for an authenticated bundle digest or rule signature. Existing signed-rule, resource limits, idempotency and PDF tool sandbox requirements continue to apply. The CLI authenticates configured signed rules before loading them. The SDK overload accepts an authenticated package loader; its default overload accepts a trusted local unsigned package. Tool executables and their dependencies remain trusted operator inputs; integrity checks do not prevent a trusted tool from accessing the network or other files. The HTTP service can be configured with those resolved paths by its operator; it does not expose installation or profile selection as a remote endpoint.

On Windows, compile `installer/einvoice.iss` with a reviewed Inno Setup installation and the absolute staged directory, for example:

```powershell
ISCC.exe "/DStage=C:\build\portable" "/DAppVersion=0.6.0" "/DAppNumericVersion=0.6.0.0" installer\einvoice.iss
```

The resulting installer supports `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART` and defaults to a per-user location. It does not change PATH or install rules. The portable `einvoice.cmd` invokes the self-contained CLI, discovers its adjacent worker and supplies the adjacent Windows PDF process limiter. On Linux use `./einvoice`. For a package built experimentally for 32-bit Windows, compile the installer with `/DX86`; this combination is not yet verified. Review executable provenance, license notices and storage permissions before use.

The validation-batch workflow is wired to build and check the Linux and Windows artifacts, exercise Linux issuance and HTTP parity, and test Windows silent installation and a 32-bit caller. The release workflow retrieves only artifacts from that successful run, checks their checksums, contents, version and commit, and includes them in the existing release attestation. The installer is unsigned by default. To require Authenticode signing, explicitly select `sign_windows_installer` for the validation batch and configure the dedicated trusted Windows runner label in `ERP_WINDOWS_SIGNING_RUNNER`, an absolute trusted SignTool path in `ERP_WINDOWS_SIGNTOOL_PATH`, the public SHA-1 certificate thumbprint in `ERP_WINDOWS_SIGNING_THUMBPRINT` and a trusted HTTPS RFC 3161 service in `ERP_WINDOWS_TIMESTAMP_URL`. The runner must already have Python, PowerShell and a code-signing certificate with an accessible private key in its current-user `My` store; the workflow does not create or install one. Configure the `windows-code-signing` environment and protected-tag rules to restrict which trusted release tags can use the runner and key. The separate signing job requires the protected tag matching the validated version, verifies the unsigned distribution, signs the installer, checks its timestamp and Windows signature, and recalculates checksums. A separate Windows runner checks the signed artifact and exercises silent installation and removal without access to the signing key. The subsequent release retrieves those exact checked bytes. Signing the installer does not sign the portable executables or the generated uninstaller. Runner trust, key protection and independently checking the final release remain operator responsibilities. These workflow definitions are implementation inputs, not evidence that the build, signature, installer, offline acceptance, 32-bit integration, independent PDF/A validation, reproducibility or artifact attestation has succeeded.

`tests/Smoke/erp-distribution-windows.ps1` is an integration probe for silent installation, issuance, a 32-bit process invoking the 64-bit executable, and silent uninstallation. Run it only after integration on a disposable Windows test account with synthetic invoice data and separately provisioned rules.

The self-contained distribution also contains the local API and invoice reader.
Set `EINVOICE_API_KEY`, `EINVOICE_RULE_PACKAGE_PATH` and `EINVOICE_RULE_VERSION`
to your locally provisioned values, then start `einvoice-server.cmd` on Windows
or `./einvoice-server` on Linux. The launcher defaults to
`http://127.0.0.1:8080`; open that address to inspect an XML invoice. The rule
package is provisioned separately. The Windows installer is built unsigned
unless a configured trusted signing process signs it after validation.
