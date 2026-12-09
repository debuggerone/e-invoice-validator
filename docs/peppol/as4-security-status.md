# Peppol AS4 security

The outgoing access point resolves the service through signed SMP metadata, validates the environment-specific AP certificate, signs the ebMS Messaging header, SOAP Body and compressed attachment, encrypts the attachment and sends a one-way push over HTTPS. Delivery requires a correlated, authenticated receipt with the expected message-part digests. The durable outbox retains the original wire bytes for retransmission and records signed errors separately.

Outgoing applications supply `Message.SenderCountry` or configure `PeppolProtectedPackageFactory.ResolveSenderCountry` from their participant directory. The receiver checks the mandatory COUNTRY_C1 business-sender country in the signed envelope.

The receiver checks the addressed certificate, decrypts the attachment, verifies the sender and signed routing metadata, and binds them to the SBDH before inbox delivery. The receiver can retain overlapping keys during a certificate rollover. The duplicate ledger and retained receipt cover retries. Authenticated routing and processing failures produce correlated error signals. Operators must provision trust roots, keys, recipient routes and the rule packages applicable to the traffic.

Bilateral endpoints can additionally require a TLS 1.3 hybrid key exchange and ML-DSA handshake authentication. See the [negotiation policy](AS4-HYBRID-NEGOTIATION-POLICY.md). Independent interoperability and operational evidence are tracked in [#81](https://github.com/debuggerone/e-invoice-validator/issues/81).
