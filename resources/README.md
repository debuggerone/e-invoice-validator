# Official rule bundles
The lock file pins upstream EN 16931 1.3.17 (UBL and CII) and KoSIT XRechnung configuration 2026-08-31 ZIP assets using SHA-256 digests and byte sizes published by the GitHub release API.
Run `python3 scripts/fetch-rule-packages.py` from the repository checkout to download and verify them into the ignored local cache. The archives are not yet installed into the runtime registry. Preserve each package's licensing notices; EN 16931 is EUPL-1.2 and KoSIT includes separately licensed components.
Important: KoSIT 2026-08-31 uses CEN 1.3.16 and custom severity mappings. Do not replace those with standalone CEN 1.3.17 when comparing KoSIT results.
Remaining: execute the download, verify extraction and dependency closure, bind schema and XSLT entry points, import ZUGFeRD/Factur-X and Peppol assets, and verify against official fixtures. Validation must fail closed until the selected profile has complete verified assets.
