# SDK usage and current boundaries

`EInvoiceSdk` is the public .NET entry point. It provides typed invoice read/write operations, profile-package validation, arithmetic diagnostics, and guarded conversion between the supported UBL Invoice, UBL CreditNote and CII model shapes.

## Trusted rule packages

Invoice XML never selects its own schema or Schematron. Load a package from a trusted local directory with `PortableRulePackage.Load`; the loader verifies declared asset hashes before registering the explicit profile and version. Do not load schemas, stylesheets or manifests supplied by an invoice sender.

```csharp
var sdk = EInvoiceSdk.FromRulePackage("/opt/einvoice/rules/peppol");
var result = sdk.Validate(File.ReadAllBytes("invoice.xml"), "2026-Q4");
if (!result.Complete || !result.IsValid)
{
    foreach (var issue in result.Issues) Console.WriteLine($"{issue.Severity}: {issue.Rule}: {issue.Message}");
}
```

The caller supplies the rule version explicitly. Missing, incomplete or unverified bundles fail closed. Arithmetic checks are cross-profile diagnostics only; they do not replace the exact official rule bundle.

## Typed invoice model

`InvoiceXml.Read` rejects DTDs and external entities, applies byte, character and nesting limits, and parses the mapped fields. `InvoiceReadResult.UnsupportedPaths` lists source fields that the model does not preserve. `InvoiceConverter.Convert` refuses conversion when that list is nonempty unless the caller passes `allowLossy: true`; losses remain in the returned result.

The model currently covers core header identifiers, dates, currency, parties, invoice lines, tax subtotals and monetary totals. It is not a full UBL/CII object model. A successful parse is not a conformance result.

## Peppol identifiers

Participant, document-type and process identifiers are represented as separate scheme/value pairs. `SmpPath` builds SMP resource paths and the SML DNS query name for a caller-supplied SML zone. It does not yet resolve U-NAPTR records or retrieve and verify signed SMP metadata; network discovery must not be treated as available until those checks are implemented.

The current OpenPeppol lookup zones are exposed as `SmpPath.ProductionSmlDomain` and `SmpPath.TestSmlDomain`. Use the production zone only for production participants and the test zone only for test participants.
