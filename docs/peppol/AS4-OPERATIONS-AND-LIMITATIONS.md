# AS4 operational security and implementation limits

Status: provisional implementation in PR #74. This document describes the current code, **not** a Peppol-certified access point.

## Transport and endpoint configuration

Use `As4HttpSender.CreateClient()` for outbound HTTP: it disables automatic redirects, cookies and decompression and sets a 60-second timeout. `SendAsync` requires an absolute HTTPS endpoint without embedded credentials or fragments and posts a preassembled MIME message. An externally supplied `HttpClient` must independently disable automatic redirects; the sender cannot prevent a handler from following a redirect before returning a response. The default TLS trust behavior is that of the platform. Endpoint discovery, Peppol PKI trust-anchor provisioning, TLS client authentication and environment-specific certificate lifecycle are **not implemented end-to-end**.

A successful HTTP status is **not** evidence of AS4 delivery. Read the bounded response, parse ebMS signals and SOAP faults, verify receipt signatures and correlate receipt identifiers before advancing delivery state. Do not retry merely because a receipt is missing without a persistent idempotency policy.

## Signing and encryption

`As4SoapBodySigner` and `As4SoapBodyVerifier` handle an RSA-SHA256 SOAP Body signature using exclusive XML canonicalization and a caller-supplied certificate. The verifier applies duplicate-ID and structural checks. This is **not a complete Peppol AS4 signature**: required ebMS header and MIME attachment coverage, WS-Security token/profile requirements and external interoperability have not been established. `As4CertificateTrust` uses caller-supplied custom roots, a SHA-256 SPKI pin and configurable revocation mode; production deployments must provision the correct Peppol trust policy and revocation behavior.

Experimental encryption and post-quantum interfaces in the branch must not be interpreted as negotiated, interoperable Peppol AS4 features. Never silently enable hybrid security or downgrade to classical mode after a failed negotiated hybrid exchange.

## MIME and inbound parsing

`As4MimePackage` constructs a two-part `multipart/related` SOAP/payload message; it does not implement full signed MIME attachment handling or compression interoperability. `As4ContentId` enforces a deliberately restricted Content-ID syntax, which can reject legal MIME identifiers from other implementations. Inbound `As4SoapResponseParser` rejects DTDs and duplicate SOAP structures, but is not an ebMS profile validator. `As4HttpResponseReader` imposes a 4 MiB default size limit and rejects encoded responses unless explicit decoding policy is supplied; MIME multipart parsing, attachment integrity and signature coverage remain incomplete.

## Reliability and deployment

Current in-memory duplicate detection is not durable across restarts or instances. Persistent replay protection, delivery-state transitions, signed receipt correlation, bounded retries, error classification, retention and monitoring need integration and verification. Avoid production use for regulated Peppol delivery until these are complete.

## Verification gates before production

1. Build the .NET 10 solution and execute unit, negative-security and integration tests.
2. Pin the normative Peppol AS4 profile version and produce a requirement-to-test matrix.
3. Prove complete signature and encryption coverage including ebMS headers and attachments.
4. Verify certificate identity, trust, revocation and TLS configuration against the target Peppol environment.
5. Exercise signed receipts, ebMS errors, retries and persistent duplicate detection.
6. Verify interoperability with an independent Peppol AS4 access point implementation.
7. Review and merge PR #74 only after recorded evidence; restore CI at the agreed integration stage.

CI is intentionally paused by project decision. No passing CI or interoperability evidence is claimed here.

## Integrated single-payload message profile

The AS4 client constructs signed ebMS Messaging and SOAP Body references, signs the compressed SBDH attachment, encrypts it for the AP certificate discovered through SMP and verifies a correlated signed receipt or ebMS failure. The incoming path authenticates and decompresses the payload and binds AP identities before inbox delivery. G3 root and issuing-CA provisioning is documented in [SML and SMP management](sml-management.md).

The MIME reader honors the start parameter independently of physical part order, defaults to the first part when it is absent, unfolds bounded headers, handles delimiter-line padding and ignores preamble/epilogue. It accepts binary, 7bit, 8bit and base64 transfer encodings. A user message has a SOAP part and one encrypted business payload. A synchronous signal is SOAP or a multipart envelope containing just the SOAP root. An unsigned SOAP fault is exposed as an HTTP-level failure and leaves delivery uncertain. Only a cryptographically authenticated, correlated ebMS result finalizes state.
