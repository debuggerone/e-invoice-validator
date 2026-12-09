# CI dependency caches

The reusable validation workflows restore two exact-key caches after checkout.
The NuGet cache key includes the operating system, job, SDK selection, project
and build declarations, lockfiles and reviewed dependency index. Before use and
before saving, `prune-verified-nuget-cache.py` removes unreviewed packages,
symlinks, incomplete extractions and packages whose nupkg SHA-256 or extracted
files do not match `resources/dependency-licenses/index.json`. Missing packages
are restored normally. A cache entry is an optimization, not a trust anchor.
NuGet restore and every build, validator and replay still run.

The second cache contains exactly the three public EN 16931/XRechnung release
ZIP paths listed in `resources/rule-packages.lock.json`; the key hashes that
lockfile. `prune-public-rule-cache.py` checks size and SHA-256 on restore and
before saving, and `fetch-rule-packages.py` checks each reused archive again.
The cache contains no original FeRD archive, private manufacturer examples,
secrets, customer invoices, outputs, compiled rule packages or test reports.
Expired or unavailable caches cause normal downloads. GitHub cache saves may
race between parallel jobs; an already-created key is harmless.

In validation batch 48252345716 the official-asset job took 9:15, including
7:55 for the KoSIT comparison; fetching the three ZIPs took approximately one
second and compiling the Peppol Schematrons took six seconds. The Linux native
performance job took 3:04, including 39 seconds to build the baseline and
candidate harness/API and 74 seconds for the main measured workload. These are
observed step durations, not predicted cache savings. Because compilation is a
small fraction of the critical path and the generated XSLT would require
independent output verification on every reuse, this change does not cache
compiled Peppol artifacts. Subsequent CI runs must measure whether hashing,
compression and cache transfer actually reduce wall time.
