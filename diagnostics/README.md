# EInvoice.Diagnostics

**Turn a validation rule number into an explanation and a practical next step.**

A customer sends a support ticket with a Peppol rule ID and a long XML path. The help desk needs to identify the relevant field in the invoicing application. EInvoice.Diagnostics connects known findings to business terms, explanations and suggested fixes in English and German. It runs locally on .NET 10 and 11 without NuGet dependencies.

## Install

```sh
dotnet add package EInvoice.Diagnostics
```

The standalone library accepts findings from your existing validator. You can use it in a desktop client, an import queue or a customer portal. No invoice upload or network service is required.

## Explain a single finding

Pass the original rule ID and message. Preserve the location and severity if the validator provides them. This example uses a buyer electronic address rule and selects German through an Austrian locale.

```csharp
using EInvoice.Diagnostics;

var finding = new Finding("PEPPOL-EN16931-R010",
    "Buyer electronic address must be provided",
    Severity: "fatal", Location: "/Invoice/AccountingCustomerParty");
var advice = Diagnostics.ExplainLocalized(finding, "de-AT");
Console.WriteLine(advice.Explanation);
if (advice.SuggestedFix is { } fix)
    Console.WriteLine(fix);
Console.WriteLine($"{advice.Source.Rule} {advice.Source.Location}");
```

Show the explanation and action near the affected field. Keep the original message in a details view so the user can compare it with a recipient’s report. For an unknown rule the original message is preserved and the suggested fix is null. Hide the correction action in that case.

## Read an existing SVRL report

The same mapping works for reports produced by Schematron processors. Open the report stream and consume the returned advice in the order you want to display it.

```csharp
using EInvoice.Diagnostics;

using var input = File.OpenRead("report.svrl");
foreach (var advice in Diagnostics.ReadSvrl(input, Language.English))
{
    var finding = advice.Source;
    Console.WriteLine($"{finding.Severity} {finding.Rule}: {advice.Explanation}");
    if (RuleCatalogue.Rules.TryGetValue(finding.Rule, out var guide))
        Console.WriteLine($"{guide.Term} • {guide.Source}");
}
```

The reader processes failed assertions and successful reports. Use the originating validator’s completion status and overall verdict when deciding whether to accept the invoice. A report can contain informational findings. A parsing failure needs a separate technical error path.

## Link the finding to an editor

Use the catalogue’s UBL or CII path for the appropriate document syntax. Braces denote alternative paths such as invoice and credit note elements. For repeated lines, retain the exact XPath from the source report so a correction opens the affected occurrence. Record `RuleCatalogue.Edition` alongside stored explanations when you need reproducible support responses.

Use the translation callback on `ExplainLocalized` for your own language or ERP field names. A null callback result falls back to the built-in language selection. [Worked examples](https://github.com/debuggerone/e-invoice-validator/blob/main/diagnostics/examples.md) explain how to handle field mappings. Use synthetic data for [issue reports](https://github.com/debuggerone/e-invoice-validator/issues).

## Licence

**MIT**, including commercial use and redistribution in proprietary applications. Retain the [copyright and permission notice](https://github.com/debuggerone/e-invoice-validator/blob/main/diagnostics/LICENSE). This standalone package requires no subscription. The [commercial SDK licence](https://allinvoice.de/en/e-rechnung/lizenz/) applies separately to the wider validator suite.

## About Allinvoice

[Allinvoice](https://allinvoice.de/en/) is operated by **Mariya Kitsis**, sole proprietor, Zündorfer Str. 26, 51145 Köln, Germany. [Legal notice and contact details](https://allinvoice.de/en/impressum/).
