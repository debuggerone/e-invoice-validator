# Performance measurements

`performance.yml` runs within `validation-batch.yml` and uses the same pinned
XRechnung package, three repository fixtures, .NET SDK, runner and harness for
both the checked-out revision `9ad4858b8a27efc63b2d90c6e8dad73a59460b08` and the candidate. Linux and Windows run separately and publish distinct artifacts. It records
package initialization and first validation separately from a five-document
warmup and a 40-document measured batch at concurrency 1 and 4. Every sample
contains the fixture SHA-256, elapsed time, decision and a fingerprint of sorted
stage/rule/severity diagnostics. A missing or nondeterministic result fails the
run; different input, validity or diagnostic fingerprints invalidate the
comparison and fail the gate instead of being called a speedup.

The report includes p50, p95 and p99 (nearest-rank), throughput, allocated
managed bytes per document, process-wide GC pause time, process CPU time,
sampled RSS and thread peaks, cold initialization and first-validation time.
Allocations and GC pauses exclude cold initialization and warmup; their cold
values are retained separately in the raw report. RSS and thread count are
sampled at 20 ms and can miss shorter peaks. CPU, allocation and GC pause are
process totals, not per-request attribution. The cold process does not clear OS
file caches. The single runner builds both versions sequentially, so JIT,
thermal and hosted-runner noise remain. A twofold paired regression budget and
20 ms minimum GC-pause threshold provide a deliberately loose initial gate,
not an established service-level objective. A failing gate requires review of
raw samples and parity; no prior successful benchmark is implied.

`benchmark-http.py` additionally starts each revision's actual API with the
same package, sends authenticated XML over loopback HTTP, captures startup,
first response, concurrent request samples, throughput, server high-water RSS
and response diagnostics, then gates matched results at the same twofold p95
and throughput tolerance. This is not a production network or TLS load test.
Fixture and report paths are project-local; the API key is an ephemeral local
benchmark value. Raw JSON and server logs are retained as CI artifacts even on
failure. The standard validation, conformance and security jobs in the same
batch remain required independently.

The external matrix runs KoSIT 1.6.3, Mustang 2.26.0, PHIVE rules 5.1.1,
Rust einvoice-cli 0.4.0 and the pinned Go commit on the same fixtures, each in
a fresh process. PHIVE uses its XRechnung 3.0.2 UBL/CII validation sets;
its adapter is built from the declared Maven coordinates (upstream release
tag `phive-rules-parent-pom-5.1.1`, commit
`0f6050b613195bcc07dcd9107290164e8ffc4c51`). KoSIT uses the pinned 2026-08-31
configuration. Other engines select their own packaged or fetched XRechnung
rules; their exact effective rules are not assumed equal. Go explicitly skips
calculation. Decision matches, raw stdout/stderr, per-process elapsed/CPU/RSS
and p50/p95/p99 are reported separately and **never marked equivalent** merely
because a boolean decision matches. External allocation and GC pauses are not
inferred from other processes. Fresh-process runs are not warm engine
measurements. PHIVE also runs in a persistent JVM with one registry: setup,
first validation, warmup and individual subsequent requests are separately
recorded on Linux and Windows. Registry reuse does not by itself prove a
compiled-rule cache. External CPU, RSS and thread peaks use psutil 7.0.0 to
sample the process tree every 20 ms; brief peaks and final CPU increments may be
missed. Maven checksum validation and the resolved PHIVE
dependency tree are retained with the observations. No results exist until the
batch runs. Persistent warm measurements for the other external engines,
stable hardware budgets and verified equal-scope throughput comparisons remain open.
When a native report is unavailable, the external run can still record its own
observations; it records `nativeReferenceAvailable=false` and leaves decision
matches unset instead of manufacturing a comparison.
PHIVE's [upstream registry and rule-module documentation](https://github.com/phax/phive-rules/tree/0f6050b613195bcc07dcd9107290164e8ffc4c51)
describes the registered XRechnung sets and their separate rule-asset notices.

### Sample quality and attribution

Matched native runs must use the same OS, framework, processor count, concurrency, version and document sequence. For each distinct input, both runs require at least five observations and a median absolute deviation no greater than 75% of the median. An incomplete or excessively noisy run fails the comparison. The latency, throughput, memory and diagnostic gates still apply independently. Large-input percentiles based on five observations are descriptive only.

Candidate raw JSON records manifest identity, build identity, input lengths, phase timings and the managed heap estimate at the end of sampling. Timings are grouped by cold start, warmup and steady operation. XML reading includes XSD checks. XSLT compilation, snapshot copying and hashing, transform execution and schema compilation are separate activities. Parent activities include child time. The SDK benchmark runs in-process, so worker launch is available only to listeners in an isolated host. No worker survives its configured lifetime. External fresh-process observations retain their own machine and input metadata and cannot establish equivalent validation.

### Compilation reuse

[Run 49733392406](https://github.com/debuggerone/e-invoice-validator/actions/runs/49733392406) measured two initial stylesheet compilations at 1,657 ms on Linux and 2,318 ms on Windows. The same one-worker runs spent 50 ms and 19 ms respectively capturing and hashing snapshots. For 40 warm validations XSLT execution took 687 ms and 678 ms in aggregate. The instrumented invoice activities include child time.

Verified snapshot compilation now shares a bounded eight-entry cache within the process. Keys separate source modes, generations, canonical resource URIs, content digests, engine and policy. Each evaluation creates its own transformer. Explicit invalidation prevents reuse across generations. The reload experiment runs after the main measurement, compares a second SDK with a fresh cache, and rejects changes in findings. It records wall time, allocations and managed heap size. A warm cache retains compiled stylesheets and their resource closures. The historical baseline predates explicit invalidation and has no reload measurement.

The paired performance workflow also invokes the candidate worker five times on the first input in the one-worker workload. The worker JSON records process-launch time separately from the entire isolated request including loading, compilation, validation and IPC. Every worker must reproduce the native decision and ordered stage, rule and severity triples. This measures a fresh process for every request. There is no cross-process cache.
