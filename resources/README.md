# Official rule bundles
The lock file pins upstream EN 16931 1.3.17 (UBL and CII) and KoSIT XRechnung configuration 2026-08-31 ZIP assets using SHA-256 digests and byte sizes published by the GitHub release API.
Run `python3 scripts/fetch-rule-packages.py` from the repository checkout to download and verify them into the ignored local cache. The archives are not yet installed into the runtime registry. Preserve each package's licensing notices; EN 16931 is EUPL-1.2 and KoSIT includes separately licensed components.
Important: KoSIT 2026-08-31 uses CEN 1.3.16 and custom severity mappings. Do not replace those with standalone CEN 1.3.17 when comparing KoSIT results.
Remaining: execute the download, verify extraction and dependency closure, bind schema and XSLT entry points, import ZUGFeRD/Factur-X and Peppol assets, and verify against official fixtures. Validation must fail closed until the selected profile has complete verified assets.

CI has verified the download and extraction of all three pinned archives (147 files). The official-assets workflow now also attempts to compile the three KoSIT invoice schemas and execute both standalone CEN stylesheets on deliberately invalid empty documents. These integration probes do not demonstrate positive-case conformance, complete runtime registration or production XSLT dependency isolation.
# Rule-package operations

See [rule-package updates](../docs/rule-package-updates.md) for pinned inputs, offline preparation, provenance and the update procedure.
