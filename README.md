# E-Invoicing SDK for .NET

Independent C# implementation of invoice validation, document processing and Peppol connectivity. No King or Java runtime dependency is intended.

## Status
Development scaffold; not production-ready or Peppol-certified. XSD and Schematron validation, official rule bundles, conformance tests, AS4 and access-point functionality must pass their respective acceptance gates before release.

## Architecture
See [architecture](docs/architecture.md) and [Peppol onboarding](docs/peppol/access-point-onboarding.md).

## Build
Target: .NET 10 LTS. Run `dotnet test` against the test project once dependencies are restored.
