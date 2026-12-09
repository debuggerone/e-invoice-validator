# Official rule bundles
See [third-party rule data and fixture provenance](THIRD-PARTY-DATA.md) for what is stored, what is generated only in `var/`, and the applicable source notices.
The lock file pins EN 16931 1.3.17 and KoSIT XRechnung configuration 2026-08-31 archives using upstream SHA-256 digests and byte sizes. The preparation scripts download them into ignored project-local `var/`, verify them and build explicit portable rule packages for the runtime registry. Peppol and FeRD source versions and import boundaries are recorded in their respective locks and notices. No original FeRD archive is stored in this repository. Preserve each package's applicable licensing notices; EN 16931 is EUPL-1.2 and KoSIT includes separately licensed components.

KoSIT 2026-08-31 uses CEN 1.3.16 and custom severity mappings. Do not substitute standalone CEN 1.3.17 when comparing KoSIT results. Packages must be selected explicitly; incomplete or unverified bundles fail closed. Execution and independent conformance evidence are tracked in issue #81.
# Rule-package operations

See [rule-package updates](../docs/rule-package-updates.md) for pinned inputs, offline preparation, provenance and the update procedure.
