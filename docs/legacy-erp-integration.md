# Connecting existing business systems

E-Invoice Validator brings validation, invoice formats, XML generation, hybrid
PDF processing and Peppol components together in one .NET platform. The Docker
REST API provides a way to add XRechnung or ZUGFeRD output to an existing
business system: map its invoice fields to the existing JSON v1 contract, send
the JSON to the local API, and return the resulting file to the originating
system. A small adapter or script performs that mapping; the systems below do
not have prebuilt connectors in this repository.

Before connecting a specific installation, establish how it exports invoice
fields and which extensions are installed. Map the source values without
inventing missing facts, select the appropriate profile and rule package, and
inspect API errors before accepting an output. See the [JSON and API
walkthrough](erp-json-integration.md#docker-api-json-in-invoice-out).
