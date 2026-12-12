// Exercises French business-context findings and diagnostic limits.

internal static class FrenchBusinessContextSmokeCases
{
    internal static void Run(Action<bool, string> check)
    {
        var facts = new EInvoice.SDK.France.FrenchBusinessContext15Evidence(new DateOnly(2027, 9, 1), "386", true, true,
            null, null, null, null, true, false, true, false, [new("S8", true, true, false)]);
        var factResult = EInvoice.SDK.France.FrenchBusinessContext15.Check(facts);
        var partialFacts = EInvoice.SDK.France.FrenchBusinessContext15.Check(facts with { DeliveryDateKnownAndDifferent = null });
        check(factResult.Complete && new[] { "BR-FR-14", "BR-FR-CO-06", "BR-FR-CO-17", "BR-FR-MV-04" }.All(rule => factResult.Issues.Any(i => i.Rule == rule)),
              "French business-context checks apply the supplied delivery, deposit and line-seller facts");
        check(!partialFacts.Complete && partialFacts.Issues.Any(i => i.Rule == "BR-FR-14" && i.Severity == "error"),
              "French established business-context violations remain visible alongside missing facts");
        var manySellerFacts = facts with { LineSellers = Enumerable.Repeat(new EInvoice.SDK.France.FrenchBusinessLineSeller15("S8", true, true, false), 1001).ToArray() };
        var limitedSellerFacts = EInvoice.SDK.France.FrenchBusinessContext15.Check(manySellerFacts);
        check(!limitedSellerFacts.Complete && limitedSellerFacts.Issues.Count == 1000 && limitedSellerFacts.Issues.Any(i => i.Rule == "BR-FR-14"),
              "French business-context diagnostics retain earlier violations at the limit");
    }
}
