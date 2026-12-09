# AS4 security and post-quantum extension status (Issue #12)

The current implementation provides an SBDH builder, an ebMS3 SOAP-envelope builder, and an explicit security-provider boundary. **Neither AS4 interoperability nor production cryptographic protection is implemented or verified.** Do not transmit invoices using these builders alone.

The `HybridPostQuantum` option is intentionally fail-closed unless a configured provider implements it. No post-quantum cryptography is claimed by this PR.

A production implementation must implement and test the applicable Peppol AS4 profile (including WS-Security signatures, encryption, certificate handling, MIME packaging, reliable receipts, retries, duplicate detection and interoperable error handling) before any hybrid PQC extension. A hybrid design should negotiate capabilities and preserve classical protection, using vetted standards-based KEM/signature implementations rather than homemade cryptography. Peppol interoperability must be confirmed independently; a non-standard PQC-only wire format must not silently replace the mandated profile.

If “Postscript” refers to a separate protocol or file format, it has not been implemented here.
