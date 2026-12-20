# 1.0.x long-term support

The designation takes effect only upon publication of the final 1.0.0 release. Patches retain the original end date. Install the latest 1.0.x patch for support. See [maintenance](lts.md), [security reporting](../SECURITY.md) and [migration](api-compatibility.md).

**Term** — 15 December 2026 through 14 December 2031 inclusive (UTC). The exclusive end is 15 December 2031 at 00:00 UTC. Publish migration reminders on 15 December 2030, 15 June 2031 and 15 September 2031.

**Owner** — debuggerone is the sole maintainer responsible for funding, security response, releases, regulatory tracking and documentation for the entire term. There is no separate standby team. The owner accepts the continuity risk and must arrange cover if unavailable. All [remediation deadlines](security-response.md) remain binding.

## Coverage

All 17 original NuGet IDs in the [module matrix](release-evidence.md#package-scope) are covered on the 1.0.x line only, including their public contracts and dependency compatibility. Distribution uses NuGet.org and GitHub Releases. GitHub signs the provenance of the release assets. No separate NuGet author signature is claimed. The [1.3.0 feature release](https://github.com/debuggerone/e-invoice-validator/issues/126#issuecomment-7763535636) does not extend this designation to later release lines or additional package IDs and does not change the original term.

The supported rule scope is the [documented EN 16931, XRechnung, ZUGFeRD and Peppol BIS profiles](release-evidence.md#profile-evidence), [PINT editions](pint-profiles.md) and [French flows](france-lts.md) within their documented boundaries. EDIFACT support follows the documented INVOIC and ORDERS subsets. Other profiles and partner customizations require a separate scope decision.

For every supported standard and profile, new upstream editions, catalogues, code lists, schemas and business rules are part of maintenance. Review official sources and notices weekly, test updates against the supported line and deliver required changes before mandatory cutovers. Keep existing versions selectable where licensing permits.

Server operation, hosted services, standalone deployments, CLI binaries, Docker images and throughput, availability or latency guarantees are outside this library commitment. Service endurance and deployment qualification remain separate. Peppol libraries do not confer operator credentials or certification.

Maintenance covers security updates, critical defects and regulatory changes for the documented profiles within the supported library scope. Rule assets follow separate upstream versioning and licensing. A profile registration does not establish approval by a tax authority or network operator.

The initial managed targets are net10.0 and net11.0 on Linux x64 and Windows x64. Keep the runtime patched and migrate to a supported successor when required. Hardware, external PDF programs, operating systems, certificates, network services and downstream applications have separate maintenance lifecycles.

## Evidence and recovery

The release includes a validation job index and artifact digests in `validation-evidence.json`, conformance summaries, SBOM, checksums and signed provenance. The index preserves evidence after temporary CI storage expires. It contains no customer documents or private upstream archives. Retain the exact feed, rule manifests, configuration and approved runtime for each installation.

Restore from the last trusted compatible package set and matching rule selection if an upgrade fails. Respect mandatory rule cutovers and minimum trusted versions. Stop affected processing if recovery would require an unsafe downgrade. Report security issues through the private channel in SECURITY.md.
