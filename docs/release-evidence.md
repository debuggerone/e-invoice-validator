# Release evidence and support matrix

[Policy](lts.md) · [Deutsch](wartung.md) · [Compatibility](api-compatibility.md) · [Release history](https://github.com/debuggerone/e-invoice-validator/releases)

**[1.0.x library LTS](lts-1.0.md)** covers the 17 modules below. The [1.0.0 batch](https://github.com/debuggerone/e-invoice-validator/actions/runs/49614484800) passed all 39 jobs. The [release](https://github.com/debuggerone/e-invoice-validator/releases/tag/v1.0.0) includes the validation index and rule matrix. The CEN and KoSIT comparisons recorded zero mismatches across 1,140 and 94 cases respectively. Historical benchmark and profile observations use the [0.6.1 validation batch](https://github.com/debuggerone/e-invoice-validator/actions/runs/48981393269) at `e5534b6599a6d42661ae54e20db9d0023e871647`. Independent security reviews are voluntary contributions tracked in [#103](https://github.com/debuggerone/e-invoice-validator/issues/103). Evidence from a different revision cannot approve a candidate.

## 1.3.0 feature release

The [release decision of 16 December 2026](https://github.com/debuggerone/e-invoice-validator/issues/126#issuecomment-7763535636) approves 35 NuGet libraries and the Docker image for self-hosting on commit `8f708d08a261250fc28ffc5afc1734374c685be4`. The existing LTS term applies only to the 17 original libraries on 1.0.x. No server deployment or new LTS term is approved. The maintenance and exception scope is carried forward from 1.2.0. See the [package inventory](nuget/release-current.txt), [container attestation](https://github.com/debuggerone/e-invoice-validator/attestations/82099062) and [container archive](https://github.com/debuggerone/e-invoice-validator/actions/runs/49749407505).

[All 41 jobs passed](https://github.com/debuggerone/e-invoice-validator/actions/runs/49747525812) on `8f708d08`. The [regional suite](https://github.com/debuggerone/e-invoice-validator/actions/runs/49746960654) validated 218 invoices and credit notes across 39 European and 70 international routes using Peppol BIS Billing 3.1.0. The [50 new markets](international-billing.md#additional-markets-in-130) each contributed a local-currency invoice and a EUR credit note. The separate [18-profile matrix](../website/evidence/v1.3.0.json) retains its 3.0.22 Peppol corpus and records zero unresolved entries. CEN and KoSIT comparisons recorded zero differences across 1,140 and 94 cases respectively.

[Time and quantity regression tests](https://github.com/debuggerone/e-invoice-validator/actions/runs/49742978464) cover fractional hours, price bases in minutes, issue times and invalid decimal separators on invoices, negative invoices and credit notes for both Peppol versions.

## 1.2.0 feature release

[All 41 jobs passed](https://github.com/debuggerone/e-invoice-validator/actions/runs/49737067534) on `99631ffc`. The [35 libraries](nuget/release-current.txt) include standalone KoSIT assessments and UBL repair. [Diagnostics 0.2.0](https://github.com/debuggerone/e-invoice-validator/actions/runs/49738609145) follows the independent MIT release process.

The [release snapshot](../website/evidence/v1.2.0.json) records 13,079 directly verified entries and 1,721 replay matches across 18 profiles. Another 158 entries are unreachable and 118 are inapplicable. No entries remain unresolved or unsupported. The reference comparisons recorded zero differences across 1,140 CEN and 94 KoSIT cases. These counts describe the recorded corpus.

## 1.1.0 feature release

The [package graph](../resources/compatibility/packages.json) adds 11 country libraries and five government clients to the 17 baseline packages. The [coverage table](europe-coverage.md) distinguishes offline checks, payment parts and provider requirements. See the [tagged release](https://github.com/debuggerone/e-invoice-validator/releases/tag/v1.1.0) for commit-specific checksums and CI evidence. The 1.0.x support term applies to its original library line. [MIT diagnostics](../diagnostics/README.md) has independent versioning, testing and distribution.

## Package scope

All rows target net10.0 and net11.0. LTS denotes library maintenance on the 1.0.x line only. This table lists the original 17 libraries, not the full 35-library feature-release inventory. The final column identifies additional qualification work beyond that commitment. Qualify every direct and transitive runtime dependency before designating a row. Package IDs below omit the EInvoice prefix for readability. The [machine-readable graph](../resources/compatibility/packages.json) includes external dependency floors and baseline hashes.

| Module | Maturity | Direct dependencies | Additional evidence required |
| --- | --- | --- | --- |
| Core | LTS | Validation.Abstractions | Round trips, losses and generation budgets |
| Countries.France | LTS | Formats.Xml, Validation | French profile and lifecycle |
| Countries.France.Pdf | LTS | Countries.France, Pdf | French profile and lifecycle plus PDF integrity |
| Edifact | LTS | Formats.Xml, indice.Edi | EDI partner fixtures |
| Erp | LTS | Formats.Xml | Round trips, losses and generation budgets |
| Formats.Xml | LTS | Core | Round trips, losses and generation budgets |
| Pdf | LTS | Formats.Xml | PDF and hybrid integrity |
| Profiles | LTS | Validation | Profile replay and XML budgets |
| Schematron | LTS | Validation.Abstractions, SaxonCS-HE | Profile replay and XML budgets |
| Testing | LTS | Validation.Abstractions | Consumer and result parity |
| Validation | LTS | Schematron, Validation.Abstractions, Validation.Engine | Profile replay and XML budgets |
| Validation.Abstractions | LTS | None | Consumer and result parity |
| Validation.Engine | LTS | Validation.Abstractions | Profile replay and XML budgets |
| Validator.SDK | LTS | Core, Countries.France.Pdf, Countries.France, Erp, Formats.Xml, Pdf, Profiles, Validation, Peppol.Client, Peppol.Discovery | All included components |
| Peppol.Client | LTS | Validation, Peppol.Core, Peppol.Discovery, System.Security.Cryptography.Xml | Transport and independent interoperability |
| Peppol.Core | LTS | None | Transport and independent interoperability |
| Peppol.Discovery | LTS | Peppol.Core | Transport and independent interoperability |

## Runtime scope

| Target | Components and historical evidence | Outstanding qualification |
| --- | --- | --- |
| Linux x64 | Managed libraries, CLI, worker, NativeAOT frontend, API container, offline ERP bundle | Fresh clean upgrade and offline restore |
| Windows x64 | Managed smoke, NativeAOT frontend, ERP bundle and isolation checks | Installed consumer upgrade and recovery |
| macOS x64 and ARM64, Linux and Windows ARM64 | Target platforms | Native dependencies, installation, isolation, performance and recovery unverified |
| Linux Docker | Local REST API and mounted rule bundle | Image signature, isolated hosting review and recovery |
| 32-bit callers | HTTP/JSON v1 adapter boundary | Verify with a representative x86 caller before qualification |
| Browser | Offline browser inspection | Separate WebAssembly and engine parity assessment |

The historical run does not qualify every module on every platform. Test each proposed combination with the installed package and exact runtime. Exclude unsupported combinations explicitly.

## Profile evidence

The historical matrix covers EN 16931 1.3.17, XRechnung 3.0.2 configuration 2026-08-31, ZUGFeRD 2.5.2 and Peppol BIS Billing 3.0.22. See the [inventory definitions](conformance-inventory.md) and [fixture and rule provenance](validation/ISSUE-33-CROSS-PROFILE-INVENTORY.md). Replay matched includes constrained observations. Unreachable rules require a recorded schema or source constraint and review for changed assumptions. A rule outside the syntax needs an applicability decision.


| Profile | Native verified | Replay matched | Unresolved | Unreachable | Not applicable |
| --- | ---: | ---: | ---: | ---: | ---: |
| en16931-ubl-invoice | 930 | 45 | 0 | 7 | 0 |
| en16931-ubl-creditnote | 922 | 51 | 0 | 9 | 0 |
| en16931-cii | 719 | 74 | 0 | 17 | 0 |
| en16931-xrechnung-ubl-invoice | 969 | 58 | 0 | 7 | 22 |
| en16931-xrechnung-extension-ubl-invoice | 977 | 64 | 0 | 7 | 8 |
| en16931-xrechnung-cvd-ubl-invoice | 976 | 59 | 0 | 7 | 14 |
| en16931-xrechnung-ubl-creditnote | 961 | 64 | 0 | 9 | 22 |
| en16931-xrechnung-cvd-ubl-creditnote | 968 | 65 | 0 | 9 | 14 |
| en16931-xrechnung-cii | 777 | 77 | 0 | 11 | 15 |
| en16931-xrechnung-extension-cii | 784 | 77 | 0 | 11 | 8 |
| en16931-xrechnung-cvd-cii | 785 | 77 | 0 | 11 | 7 |
| zugferd-minimum | 25 | 28 | 0 | 2 | 0 |
| zugferd-basic-wl | 158 | 113 | 0 | 7 | 0 |
| zugferd-basic | 225 | 147 | 0 | 13 | 0 |
| zugferd-comfort | 252 | 172 | 0 | 9 | 0 |
| zugferd-extended | 559 | 379 | 0 | 5 | 0 |
| peppol-bis-billing-invoice | 1053 | 82 | 0 | 8 | 1 |
| peppol-bis-billing-creditnote | 1039 | 89 | 0 | 9 | 7 |

CEN recorded 1,140 assertions and KoSIT 94 comparisons with zero mismatches at run level. No independent per-rule conclusion follows. Other editions and flows require their own rows before designation, including [PINT](pint-profiles.md), Self-Billing, French flows and EDIFACT. See [France](france-lts.md) and its [separate example run](https://github.com/debuggerone/e-invoice-validator/actions/runs/49560638501). Uncompared decisions may diverge from receiving systems.

## Measured baseline

GitHub-hosted runners, four logical processors, .NET 10.0.16, XRechnung configuration 2026-08-31. The [performance procedure](performance.md) describes the workloads and limitations. Retrieve performance-native-raw-* and stability-soak from the historical batch while retained. Latencies are milliseconds. RSS is in MiB.

| Workload | Concurrency | Documents/s | p95 | Peak RSS |
| --- | ---: | ---: | ---: | ---: |
| XML Ubuntu 26.04.1 LTS | 1 | 114.46 | 10.36 | 231.5 |
| XML Ubuntu 26.04.1 LTS | 4 | 298.08 | 22.95 | 228.0 |
| XML Microsoft Windows 10.0.26100 | 1 | 58.30 | 43.04 | 259.9 |
| XML Microsoft Windows 10.0.26100 | 4 | 105.59 | 109.70 | 247.3 |
| Linux HTTP loopback | concurrent | 282.06 | 20.39 | 335.3 |

The [short soak](stability-soak.md) completed 168 validations in 60 seconds with 12 reloads, 43 worker runs and one injected fault. The API exercised 384 requests in 30 seconds with one restart and one fault. Long-duration qualification is outstanding.

## Acceptance budgets for separate operational qualification

Compare on the same runner, input hashes, runtime and concurrency against the previous qualified build or recorded 0.6.1 baseline. Record processor model, core count, RAM, OS, tool digests, cold start, throughput, p50/p95/p99, peak RSS, CPU, errors and recovery time. Run three paired trials and compare medians. Require identical expected outcomes before comparing timings. Missing measurements block the affected performance or service claim.

| Component | Fixed workload | Maximum p95 ratio / minimum throughput ratio / maximum RSS ratio |
| --- | --- | --- |
| XML validation | Existing 40-document harness at 1 and 4 workers | 2.0 / 0.50 / 1.50 |
| Generation | 100 UBL and CII invoice/credit-note pairs at 1 and 100 lines, schema check outputs | 1.30 / 0.80 / 1.25 |
| PDF | 30 one-page and ten-page hybrid round trips with identical fonts, tools and attachments | 1.50 / 0.70 / 1.30 |
| HTTP | Authenticated loopback harness, same worker limits | 2.0 / 0.50 / 1.50 |
| Transport | 100 local independent-peer messages each way with receipts, duplicates and retry injection | 1.50 / 0.75 / 1.30 |

Generation, PDF and transport budgets await paired measurements. Run each proposed service for 24 hours at half measured sustainable throughput. Require no lost or duplicate accepted business operations, no unexplained outcome changes, recovery within 60 seconds after injected restart and last-hour median RSS within 20% of the second hour. Publish raw data and review variance. These are engineering thresholds for qualification.

## Decision record for each candidate

Archive a row per package × profile/edition × platform with commit, artifact digest, rule manifest digest, fixture source and rights, exact runtime, CI run, applicable gate results, unavailable evidence and risks, applicable retest links, documentation languages, decision owner and date. Include signing and restore evidence, capacity, exceptions and term dates. Preserve the previous record when advancing the baseline. An empty field blocks the corresponding claim.

## Reproduce the public evidence archive

The [versioned dashboard](https://debuggerone.github.io/e-invoice-validator/evidence/) exposes aggregate JSON and HTML for each recorded release. Each snapshot identifies the commit and workflow run, source digests, rule versions, platform jobs, coverage categories, reference differences and paired benchmark summaries. Results for unrecorded commits remain available in Actions while their artifacts are retained.

Use the successful validation batch for the release tag. The v1.3.0 example below captures all inputs under the ignored `var/` directory. Run the publication command once for a new version. To regenerate an existing release independently, use a fresh output directory with a copy of the scripts. The publisher refuses to replace an existing JSON snapshot.

```bash
run=49747525812
out=var/evidence/$run
mkdir -p "$out/cen"
gh run view "$run" --json name,headSha,conclusion,jobs,url,databaseId > "$out/run.json"
gh run download "$run" -n cen-official-rule-comparison -D "$out/cen"
gh run download "$run" -p 'performance-native-raw-*' -p 'performance-external-*' \
  -p 'native-rule-witnesses-*' -p 'kosit-reference-comparison' -p 'conformance-matrix' -D "$out"
python3 scripts/publish_evidence.py v1.3.0 "$out" "$out/conformance-matrix/conformance-matrix.json"
python3 scripts/render_evidence.py
```

[Run 49723286905](https://github.com/debuggerone/e-invoice-validator/actions/runs/49723286905) recorded 1,140 CEN cases and 94 KoSIT cases with zero reported differences in those comparisons. The [JSON snapshot](../website/evidence/v1.1.0.json) includes the four matched Windows and Linux comparisons. On Ubuntu with one worker, the measured warm median was 10.74 ms and the first validation took 1,882 ms. The same runner measured 405.38 ms and 1,859 ms respectively for baseline `9ad4858b`. This comparison spans multiple changes and cannot attribute the improvement to an individual patch.
