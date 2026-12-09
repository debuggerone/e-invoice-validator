# Troubleshooting

- **Service fails at startup:** supply `EINVOICE_API_KEY`, an existing trusted rule package path and its exact `EINVOICE_RULE_VERSION`. Webhooks, if enabled, also require all three webhook settings and a writable private project-local outbox directory.
- **HTTP 401:** send `Authorization: Bearer <key>` with the configured API key. Do not put keys in URLs or logs.
- **HTTP 415 or 413:** use an XML media type and keep the request within the documented 40 MB limit.
- **Incomplete validation:** inspect diagnostics and confirm the package contains the requested profile, syntax, version and verified dependencies. Missing or changed assets are not silently substituted. An incomplete result is not a successful validation.
- **Invalid invoice:** inspect the returned rule IDs and severity against the chosen profile. A parseable XML document is not necessarily a valid invoice.
- **Conversion refused:** inspect `UnsupportedPaths` or losses. The partial model refuses unsupported or ambiguous fields by default; use lossy conversion only after reviewing the reported losses.
- **Hybrid PDF rejected:** confirm the selected invoice profile, PDF/A-3b template, Factur-X XMP, catalog association and single recognized XML attachment. Check qpdf/veraPDF paths, their permissions and the private runtime directory. The PDF writer needs a compliant template and does not create its extension schema.
- **Webhook remains queued:** check the configured HTTPS endpoint, network policy and receiver response; verify the receiver's signature key and clock. The queue retains unsuccessful deliveries and retries; receivers must deduplicate event IDs.
- **Peppol discovery or delivery fails:** check environment-specific participant IDs, SML/SMP settings, certificate trust, identity policy and endpoint reachability. Investigate uncertain delivery and reconcile the message ID before resending. Test credentials and production credentials are separate.

Do not include invoice payloads, private keys or bearer tokens in support logs. For deployment, persistence, licensing and operational limitations, follow the linked guides in the repository README and `docs/peppol/`.
