# EInvoice.Diagnostics

Explain invoice validation findings in English or German. Pass a rule ID from your application or read an existing SVRL report. Everything runs locally on .NET 10 or 11 with no package dependencies.

```csharp
using EInvoice.Diagnostics;

var advice = Diagnostics.Explain(new Finding("PEPPOL-EN16931-R010", "Missing endpoint"), Language.German);
Console.WriteLine(advice.SuggestedFix);

using var input = File.OpenRead("report.svrl");
foreach (var item in Diagnostics.ReadSvrl(input))
    Console.WriteLine($"{item.Source.Rule} {item.Source.Location} {item.Explanation}");
```

The catalogue in this source tree expands the original seven mappings. Use `RuleCatalogue.Rules` to obtain the source edition, business term, group, UBL and CII field paths. Braces mark alternatives for Invoice and CreditNote. Bind paths to the actual syntax and preserve the validator’s exact XPath for repeated fields. Use `Diagnostics.ExplainLocalized(finding, "de-AT")` for locale fallback or supply a translation callback. [Worked examples](examples.md) show how to isolate the affected field. Other findings keep their original message with no suggested fix. The component reads failed assertions and successful reports. Use the originating validator for the overall verdict.

Build the NuGet package from this directory with `dotnet pack src/EInvoice.Diagnostics.csproj -c Release`.

## License

MIT. Free for commercial use and redistribution, including proprietary applications. Retain the copyright and permission notice in LICENSE. The package does not include a validator, rule bundles or third-party message catalogues.
