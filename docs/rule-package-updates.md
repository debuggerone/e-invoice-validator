# Rule package preparation and updates

Rule bundles are trusted operator-supplied inputs. Neither an invoice sender nor an unverified download may supply a manifest, stylesheet or schema. The portable loader checks every declared asset hash and limits each schema and stylesheet to its declared dependencies. Hashes establish identity relative to a trusted manifest; they do not authenticate an untrusted manifest or grant redistribution rights.

Portable registration reads each declared asset once, checks its SHA-256, and retains those bytes for schema compilation and stylesheet execution, including declared transitive dependencies. Existing registries therefore keep their original rules after an on-disk update or cache invalidation; load a new registry to activate an update. Each asset is limited to 64 MB. Portable snapshots require the built-in Saxon engine; other schematron implementations fail closed.

The operator must authenticate and protect the manifest independently, or call `PortableRulePackage.LoadSigned` with an externally trusted RSA public key (at least 2048 bits) and a detached RSA-PSS/SHA-256 signature over the exact `manifest.json` bytes. The key must be provisioned through a trusted channel independent of the package; key selection, revocation and rotation are the operator’s responsibility. The existing `Load` method remains unsigned and requires an independently trusted manifest. Neither mode enforces anti-rollback or guarantees an atomic filesystem view during package updates. Asset hashes prevent unmatching bytes from being used, but a concurrent update can make registration fail; publish complete versioned packages atomically and retain a trusted version policy. Reparse-point checks are best-effort path checks, not race-free no-follow handles. Existing registries continue using their verified snapshot when files change; they do not detect or report subsequent disk tampering.

## Pinned inputs

- `resources/rule-packages.lock.json` pins the CEN EN 16931 and KoSIT archives by URL, byte length and SHA-256. `resources/zugferd/2.5.2/NOTICE.md` records the separately obtained ZUGFeRD 2.5.2 archive hash and provenance.
- `resources/validation-rules/resources/validation-rules/peppol/3.0.22/source-lock.json`, `resources/validation-rules/resources/validation-rules/peppol/3.0.22/codelists.lock.json` and `resources/en16931-uncl4451-source.lock.json` pin the Peppol sources, code lists, the CEN source of the UNCL4451 subset and the corresponding license file. The subset is not asserted to be the complete UN/CEFACT list.
- The release-specific [Peppol currency discrepancy](../resources/CodeLists/Peppol/2026-Q4/README.md) records that its separately pinned ISO XML and three Schematron currency lists differ on STN/STD. Only the exact recorded difference under both pinned hashes is accepted; reconciliation reports the complete source and rule sets. A later source or any changed difference requires a fresh review.
- `resources/validation-rules/resources/validation-rules/peppol/3.0.22/compiler.lock.json` pins the Schematron compiler commit and Saxon-HE JAR SHA-256. Saxon-HE is a build-time dependency under MPL-2.0; it is not installed into the production SDK.
- The ZUGFeRD portable manifest and importer are in the pinned `resources/validation-rules` submodule. Upstream terms and redistribution restrictions apply independently of this project's code license; outstanding licensing work is tracked in #96.

## Rebuild with network disabled

Before disconnecting the build machine, retain a trusted copy of the exact locked archives under `var/ci/downloads`, the Peppol rule and codelist files produced by `scripts/fetch-peppol-rules.py` and `scripts/fetch-peppol-codelists.py`, the CEN rule source and license produced by `scripts/fetch-en16931-uncl4451-source.py`, a clean checkout of the exact Schematron commit, the pinned Saxon-HE JAR, a Java 17 runtime and the authorized ZUGFeRD archive where needed. Keep these operational dependencies in the project `var/` tree and preserve any applicable upstream license notices.

With network access disabled:

1. Run `python3 scripts/extract-rule-packages.py` against the pinned archive cache. It rechecks archive hashes and extracts into fresh `var/ci/extracted` directories; select an unused project-local destination for each generated package.
2. Run `scripts/compile-peppol-rules.sh <peppol-rules-dir> <schematron-checkout> <saxon-jar>`. It rejects an incorrect or modified checkout, JAR or rule source and generates the two XSLT files locally.
3. Prepare the required packages using `scripts/prepare-xrechnung-package.py`, `scripts/prepare-en16931-package.py`, and `scripts/prepare-peppol-package.py`; the latter requires the verified codelist and CEN-source directories. For ZUGFeRD use the pinned submodule importer with the authorized original archive and retain the generated manifest.
4. Record the Java runtime version and resulting manifest, XSLT and source SHA-256 values with the deployment. Compare outputs when reproducing a build. Compiled-XSLT byte-for-byte identity across differing Java/runtime environments has not yet been established; the recorded hashes are fingerprints, not an upstream signature of generated output.

## Updating a release

1. Identify the official release, exact profile identifiers and source artifacts. Record versions, immutable URLs, byte lengths, SHA-256 values and upstream license terms before changing a lock file. Treat missing permissions or unavailable assets as unresolved; do not silently substitute another release.
2. Update the relevant lock, manifest/importer and source-to-profile/codelist mapping together. Preserve upstream notices and the existing versions until consumers explicitly migrate. Update the Schematron compiler lock separately if it changes.
3. Rebuild packages from verified local inputs using the offline steps above and review manifest entry points, dependency allowlists, profile IDs and generated hashes. Record any intentionally unsupported artifacts or rule IDs.
4. Run the central validation and reference-comparison evidence tracked in #81 when authorized. Publish or deploy a new version only after its licensing and documented acceptance criteria are satisfied; do not infer coverage or conformance from successful artifact creation alone.

## Monitoring upstream releases

The weekly **Monitor upstream rule releases** workflow compares pinned EN 16931, KoSIT and Peppol releases with the respective official GitHub releases and checks the FeRD and FNFE-MPE publication pages for ZUGFeRD and Factur-X versions. Its JSON artifact records source URLs, release dates where available, upstream asset metadata, the observed publication-page hashes and Peppol Schematron rule-ID/assertion and code-list entry diffs. New source assets still require their own SHA-256 verification and license review before import. Page hashes identify observations and are not approval to redistribute content.

When it finds a version change the workflow prepares a pull request containing the review proposal. GitHub must allow Actions to create pull requests, or the repository must provide an appropriately scoped `RULES_UPDATE_PR_TOKEN`. An existing open proposal is left for its reviewer and the latest report remains available as a workflow artifact. Import the candidate into a new versioned bundle and run the integrated validation batch before activation. Existing bundles remain available for historical replay and rollback. FeRD and FNFE-MPE publish downloads under their own terms; monitor reports do not include the archives.
