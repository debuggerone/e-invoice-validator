# Security policy

## Supported versions

See the [security response runbook](docs/security-response.md) for severity, escalation and verification. The [1.0.x LTS term](docs/lts-1.0.md) covers all 17 NuGet packages through 14 December 2031 inclusive.

Security fixes cover the latest patch of every active LTS line and the latest release. Earlier patches
are not guaranteed to receive fixes. Upgrade to the latest release and review
its release notes before deploying. Rule packages are versioned separately;
keep their provenance and integrity under review.

## Reporting a vulnerability

Please do not report suspected vulnerabilities in public issues or pull requests.
Use [GitHub private vulnerability reporting](https://github.com/debuggerone/e-invoice-validator/security/advisories/new)
to share a description, affected versions, impact, and steps to reproduce. Use
synthetic documents and omit customer data, credentials and private keys.

We will review reports privately, assess their severity, investigate and prepare
a fix or mitigation where appropriate. We will coordinate disclosure with the
reporter and publish an advisory when appropriate. For 1.0.x LTS, the maximum time to verified remediation or effective mitigation is 72 hours for critical, 14 days for high, 30 days for medium and 90 days for low severity. Please allow time for investigation before public disclosure.

For dependencies, report the issue upstream as well when appropriate, without
exposing sensitive details publicly before mitigation is available. If a signing
or release credential may be compromised, stop relying on affected artifacts,
rotate or revoke the credential and verify replacement releases and provenance.

For the maintainer response and a documented tabletop, see
[docs/security-response.md](docs/security-response.md).
