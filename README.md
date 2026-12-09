# E-Invoicing SDK for .NET

Available under AGPL-3.0-only or a separately negotiated [commercial license](COMMERCIAL-LICENSING.md) for the project’s own contributions.
Independent C# SDK for invoice processing, validation and Peppol connectivity. Target .NET 10; SaxonCS-HE 13.1.0 dependency pinned.
Initial implementation only; not production-ready. See [architecture](docs/architecture.md) and [onboarding](docs/peppol/access-point-onboarding.md).
Build: `dotnet build EInvoice.slnx`. Smoke check: `dotnet run --project tests/Smoke`.

## SDK and CLI

The public .NET entry point is `EInvoiceSdk`. It reads and writes the invoice fields currently represented by the neutral model, reports unsupported fields, refuses lossy conversion by default, and validates XML only with an explicitly loaded trusted rule package:

```csharp
using EInvoice.SDK;
using EInvoice.Validation;

var rules = PortableRulePackage.Load("/path/to/trusted/rule-package");
var sdk = new EInvoiceSdk(rules);
var result = sdk.Validate(File.ReadAllBytes("invoice.xml"), "2026-08-31");
```

The CLI supports inspection, conversion and validation:

```sh
dotnet run --project src/EInvoice.Cli -- inspect invoice.xml
dotnet run --project src/EInvoice.Cli -- convert UblInvoice input.xml output.xml
dotnet run --project src/EInvoice.Cli -- validate /path/to/trusted/rule-package 2026-08-31 invoice.xml
```

`convert` returns an error when the source includes fields the model cannot preserve. Add `--allow-lossy` only when the printed loss list is acceptable. A successful parse or conversion does not establish EN 16931, XRechnung or Peppol conformance; use a complete, hash-verified profile package for validation.

The initial versioned HTTP service is documented in [docs/api.md](docs/api.md).

Additional integration guidance covers [local persistence and audit](docs/persistence.md), [outbound webhooks](docs/webhooks.md), and [packaging and deployment](docs/release.md). Each describes its operational boundaries and the controls an application must supply.

Original project code is licensed under [AGPL-3.0-only](LICENSE); third-party components and rule artifacts have separate terms described in [licensing](docs/licensing.md).

Diese Software ist eine Anwendung der ZUGFeRD-Veröffentlichung. Die hier für die Implementierung wiedergegebenen Profilkennungen und technischen Zuordnungen erfolgen mit der von FeRD beschriebenen Erlaubnis von CEN und DIN. Die originalen FeRD-Schemata, Schematron-Dateien und das Herstellerarchiv werden nicht mit diesem Repository oder den Projektpaketen verteilt; sie sind vom Betreiber nach den [FeRD-Nutzungsbedingungen](https://www.ferd-net.de/ueber-uns/ressourcen-1/veroeffentlichungen/haftungsausschluss-und-nutzungsrechte) gesondert zu beziehen.

For common configuration and integration problems, see [troubleshooting](docs/troubleshooting.md).

Versioning and compatibility expectations are described in [API compatibility](docs/api-compatibility.md).
