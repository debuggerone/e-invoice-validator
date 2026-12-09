# Peppol access point onboarding
Planning checklist, not an approved certification guide. Confirm current requirements with the applicable Peppol Authority.
1. Identify jurisdiction and authority; apply as service provider and execute applicable agreements.
2. Obtain test PKI credentials; keep private keys outside the repository.
3. Implement the applicable eDelivery AS4 profile, SMP/SML discovery, SBDH, certificate trust/revocation and required reporting.
4. Complete authority-required conformance and interoperability testing; retain evidence.
5. Obtain production approval and production credentials; configure participant registration, monitoring, incident handling, certificate renewal and reporting.
Official specifications: https://docs.peppol.eu/edelivery/ and https://peppol.org/.

## Environment setup and evidence

Keep test and production identities, trust stores, credentials, endpoints, queues and participant registrations separate. Record the applicable Peppol Authority, contractual status, specification versions, test cases and their results, software version, certificate fingerprints and expiry dates. Confirm the authority's current approval process and service-provider obligations before committing to a deployment date. Never copy a test certificate into production or store private keys in the repository.

For each environment, configure the applicable SML zone and SMP publishing arrangement, validate signed discovery metadata and certificate trust, and restrict outbound and inbound network access. Provision secrets through an operator-controlled secret store. Record the responsible owners and procedures for certificate issuance, renewal, revocation, compromise and recovery. Confirm applicable revocation requirements and behavior when revocation information is unavailable with the relevant specification and authority.

## Interoperability and production readiness

Exercise discovery and metadata validation for representative participants; send and receive supported documents through an independently operated partner; verify signed and encrypted AS4 messages and receipts; and test rejection, replay, duplicates, temporary failures, restart and recovery. Preserve evidence of message identifiers, timestamps and outcomes without retaining invoice payloads in operational logs unnecessarily. Test reporting and participant registration according to the current authority requirements.

Before enabling production traffic, verify approval and production credentials, partner routing, durable storage and backups, monitoring and alerts, capacity, incident response, certificate rotation and rollback. Assign an operator to investigate uncertain delivery before resending. Verify that support, privacy and retention procedures cover both messages and metadata. Production approval is an external decision: successful SDK tests or a completed deployment checklist do not establish Peppol authorization.
