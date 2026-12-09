# AS4 transport and operational requirements

## Integrated single-payload message profile

The AS4 client constructs signed ebMS Messaging and SOAP Body references, signs the compressed SBDH attachment, encrypts it for the AP certificate discovered through SMP and verifies a correlated signed receipt or ebMS failure. The incoming path authenticates and decompresses the payload and binds AP identities before inbox delivery. G3 root and issuing-CA provisioning is documented in [SML and SMP management](sml-management.md).

The MIME reader honors the start parameter independently of physical part order, defaults to the first part when it is absent, unfolds bounded headers, handles delimiter-line padding and ignores preamble/epilogue. It accepts binary, 7bit, 8bit and base64 transfer encodings. A user message has a SOAP part and one encrypted business payload. A synchronous signal is SOAP or a multipart envelope containing just the SOAP root. An unsigned SOAP fault is exposed as an HTTP-level failure and leaves delivery uncertain. Only a cryptographically authenticated, correlated ebMS result finalizes state.

The Peppol receiving path requires the SBDH payload immediately after the SOAP root, the default MPC, the agreed AP roles and an untyped TIA agreement. Both AP addresses and SMP REST requests use HTTPS port 443. The default AS4 client enables online TLS revocation checks and TLS 1.2/1.3. A custom HTTP handler is responsible for equivalent TLS, redirect and trust settings. [OpenPeppol AS4 profile](https://docs.peppol.eu/edelivery/as4/specification/)

The AP needs a protected state directory with cross-process locking and atomic renames, an explicitly trusted DNS resolver, environment-specific AP keys, routing registration, a supervised HTTP host and HTTPS termination. Correlate stored signed signals before resolving uncertain sends. Run the independent AP interoperation and replay scenarios in #81 before making conformance claims.
