# Optional hybrid AS4 negotiation policy (design specification)

Scope: Issue #12, criterion 2.1. **This is a proposed extension, not a normative Peppol AS4 feature.** Classical Peppol AS4 behavior must remain independently interoperable. Do not advertise hybrid support until a separately reviewed implementation and test suite exists.

## Capabilities

A local policy consists of: supported protocol profile identifier, exact version, key-establishment suite, signature suite, recipient identity, expiry and a mandatory/optional flag. A peer capability record must be authenticated and bound to the same recipient identity and endpoint as the classical AS4 exchange. Unauthenticated capability metadata must not control security choices.

## Negotiation

1. Default to the applicable classical Peppol AS4 profile for peers with no *authenticated* hybrid capability and no locally configured hybrid requirement.
2. Select a hybrid suite only if both authenticated capability sets have the same exact version and mutually supported algorithms, and local policy permits the suite.
3. Bind the transcript (both capability sets, peer identities, endpoint, message identifier, selected suite and expiry) into the authenticated key derivation/signature context.
4. If local or authenticated peer policy requires hybrid mode, abort on unsupported suites, missing capability, invalid authentication, expired metadata, failed hybrid cryptography or any mismatch. **Never fall back after selecting or requiring hybrid mode.**
5. Reject capability replays, unknown suite identifiers, duplicate fields and contradictory policy flags. Record the negotiated mode and transcript digest with the message's durable delivery state.

## Boundaries

ML-KEM-768/X25519 combination, KDF selection, ML-DSA-65 integration, certificate semantics and secure key lifecycle require separate cryptographic design review and independently verified test vectors. No concrete wire format is defined by this document; negotiation must not be sent over production Peppol AS4 until a standards-compatible extension and interoperability agreement are established.

## Acceptance evidence still required

A machine-readable policy schema, implementation, authenticated peer discovery, downgrade tests, replay tests, independent hybrid test vectors and classical interoperability tests. This specification alone does not close 2.1.
