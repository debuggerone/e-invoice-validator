# EInvoice.KoSIT

**Run a pinned KoSIT XRechnung scenario from a .NET application.**

If your trading partner uses the KoSIT validator, retaining its original assessment helps resolve disagreements about an invoice. This adapter invokes the local Java validator with its scenario configuration and gives you the selected scenario, acceptance flag and assessment documents.

## Install

```sh
dotnet add package EInvoice.KoSIT
```

## Keep the original assessment alongside the invoice

Provision the supported standalone validator JAR and configuration ZIP using the integration guide. Supply absolute paths to Java and to a private, writable working directory. Arguments are Java, JAR, configuration ZIP, working directory and invoice, in that order.

```csharp
using EInvoice.KoSIT;

var kosit = new KositValidator(args[0], args[1], args[2], args[3]);
using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
var assessment = await kosit.ValidateAsync(File.ReadAllBytes(args[4]), timeout.Token);
Console.WriteLine($"{assessment.Scenario}: {assessment.Accepted}");
File.WriteAllBytes("assessment.xml", assessment.Xml);
File.WriteAllText("assessment.html", assessment.Html);
```

Use `Accepted` for the scenario decision and XML for machine processing. Store the HTML in an access-controlled location because a report can contain invoice values. In production, choose unique output paths per job. A cancelled Java process has no business verdict.

## Investigate conflicting decisions

Compare the input digest, scenario and configuration date before comparing messages. The adapter verifies its supported files against pinned digests. A different configuration requires a deliberate update. Retain the previous assessment while testing the new edition. If you also use `EInvoice.Validation`, record the two engines’ outcomes separately to preserve the origin of each finding.

[Integration guide](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/kosit-compatibility.md) · [Source and public API](https://github.com/debuggerone/e-invoice-validator/tree/main/src/EInvoice.KoSIT) · [All packages](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/nuget-readme.md)

## Licensing and support

[AGPL-3.0-only](https://github.com/debuggerone/e-invoice-validator/blob/main/LICENSE) permits commercial use under its terms. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) lets one company integrate the software into its own closed-source products and SaaS for **€250 per year plus applicable taxes**. The paid invoice covers the year shown. It renews annually unless cancelled. Standalone resale is excluded. Third-party components and official rule assets retain their own terms.

[Licence details](https://github.com/debuggerone/e-invoice-validator/blob/main/COMMERCIAL-LICENSING.md) · [Supported versions and maintenance dates](https://github.com/debuggerone/e-invoice-validator/blob/main/docs/lts-1.0.md) · [Report a problem](https://github.com/debuggerone/e-invoice-validator/issues)

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
