# EInvoice.Profiles

**Select the exact standard, jurisdiction, profile and rule edition for each invoice.**

An ERP that issues documents under several mandates needs a reproducible way to route each invoice to its agreed rules. Build a catalogue from approved registrations, then store the chosen key with each job. Two rule editions can remain available while customers migrate.

## Install

```sh
dotnet add package EInvoice.Profiles
```

## Validate using an explicit catalogue key

Supply `RegisteredProfile` entries during startup. Each combines an application-facing `ProfileKey`, the XML `ProfileIdentity` and its loaded rule package. The example takes those registrations and a configured validator from the hosting application.

```csharp
using EInvoice.Profiles;
using EInvoice.Validation;

static Result Check(IEnumerable<RegisteredProfile> approved,
    ProfileKey selected, Validator validator, byte[] xml)
{
    var catalog = new ProfileCatalog(approved);
    if (!catalog.Keys.Contains(selected))
        throw new InvalidOperationException("Unknown profile or rule edition.");
    return catalog.Validate(selected, xml, validator);
}
```

An unknown key is a configuration problem. Ask the operator to identify the intended edition. When the key exists, inspect `Complete` and `IsValid` in the returned result. The registered identity ties selection to the document identifiers.

## Introduce a new edition safely

Provision both packages, authenticate each manifest, then construct the two registrations with distinct version keys. Run the same stored examples with both keys and compare failures, warnings and changed severities. Persist the exact package hash alongside each result.

In a long-lived service, construct the immutable catalogue once and inject it into workers. Replace the complete catalogue on a change so requests do not combine an old schema with a new stylesheet.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/rule-package-updates.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.Profiles) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
