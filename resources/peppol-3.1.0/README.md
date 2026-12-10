# Peppol BIS Billing 3.1.0 source locks

This directory contains project-authored package definitions and SHA-256/Git-blob locks for OpenPeppol's [3.1.0 release](https://docs.peppol.eu/poacc/billing/3.0/2026-Q4/release-notes/), tag commit `35f81dfd97a01043af84e4c546686fd6ff824877`. It does not contain the upstream rules or code lists. The build downloads and checks those resources separately; consult the upstream terms before redistributing them.

Set `PEPPOL_RULE_VERSION=3.1.0` when invoking the existing Peppol fetch, compilation and package preparation scripts. The default stays 3.0.22, so existing callers continue to select their original rule release. A hash protects against unexpected bytes; it does not by itself authenticate the source or decide a release's effective date. The result of the acceptance comparison is recorded in #81.
