# Peppol BIS Self-Billing 3.0.2

This is a source lock, not a redistribution of Peppol material. It pins the [May 2026 release](https://docs.peppol.eu/poacc/self-billing/3.0/release-notes/); the official URLs are mutable, so a changed download fails its SHA-256 check. The two published Schematron files include the rule-specific code-list acceptance values. The package uses these files and UBL 2.1 schemas, rather than the ordinary BIS Billing rules. Upstream terms apply; do not redistribute the downloaded or compiled assets without establishing permission.

Prepare a private local package with a clean checkout of the pinned Schematron compiler, pinned Saxon HE 10.9 JAR and the hash-verified KoSIT UBL archive:

```
python3 scripts/prepare-peppol-self-billing.py <kosit.zip> <compiler-checkout> <Saxon-HE-10.9.jar> var/self-billing-3.0.2/package
```

Use version `3.0.2` and the resulting package with the existing SDK, CLI or API validation/issuance configuration. Use UBL Invoice type 389 or 527, or UBL CreditNote type 261, and the exact specification and process identifiers in `PeppolSelfBillingProfile`. Seller remains the supplier and buyer remains the customer. For AS4, configure the separate Self-Billing package on `PeppolAs4Client` or `PeppolInboundMessageVerifier`; the sender is the buyer and the receiver is the seller. SMP discovery uses the corresponding UBL document type and self-billing process identifiers.

The runtime package verifies its recorded asset hashes; it is a trusted local configuration and its manifest must be secured or authenticated separately. Compiled stylesheet hashes are local build fingerprints. Validation covers the two supplied UBL rule layers and schemas, not an independent conformance certification or every Peppol transport requirement. The AS4 routing check implements BR-SBDH-3/4; it does not execute the complete envelope Schematron.

For the optional official example replay, download the upstream examples to private storage, then set `SELF_BILLING_PACKAGE` to the package path and `SELF_BILLING_EXAMPLES` to the directory containing the official `SB-base-example.xml` and `SB-base-creditnote-correction.xml` when running the targeted `PeppolSelfBillingTests`. The examples are not distributed here.
