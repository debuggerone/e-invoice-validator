using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchVatBreakdownCases
{
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        static string Tax(string gross) => "<ram:ApplicableTradeTax><ram:CalculatedAmount>2.00</ram:CalculatedAmount><ram:TypeCode>VAT</ram:TypeCode><ram:BasisAmount>8.00</ram:BasisAmount><ram:GrandTotalAmount>" + gross + "</ram:GrandTotalAmount></ram:ApplicableTradeTax>";
        static string Document(string profile, string taxes) => "<r:CrossIndustryInvoice xmlns:r=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:ram=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\"><r:ExchangedDocumentContext><ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>" + profile + "</ram:ID></ram:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:SupplyChainTradeTransaction><ram:ApplicableHeaderTradeSettlement><ram:InvoiceCurrencyCode>EUR</ram:InvoiceCurrencyCode>" + taxes + "</ram:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>";
        static FrenchInvoice15VatBreakdownEvidence Evidence(string document, params (int Index, bool? Applies, string? Method)[] facts) =>
            new(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(document))), facts.ToDictionary(x => x.Index, x => new FrenchInvoice15VatBreakdownFact(x.Applies, x.Method)));
        static FrenchInvoice15BusinessResult Check(string document, FrenchInvoice15VatBreakdownEvidence? evidence) =>
            FrenchInvoice15VatBreakdownSupplement.Check(Encoding.UTF8.GetBytes(document), evidence);
        foreach (var profile in new[] { Ctc, Fx })
        {
            var rule = profile == Ctc ? "BR-FREXT-22" : "BR-FXEXT-22";
            var exact = Document(profile, Tax("10.00"));
            var cent = Document(profile, Tax("10.01"));
            var greater = Document(profile, Tax("10.02"));
            var exactMethod = Check(exact, Evidence(exact, (0, true, "tax-first")));
            var exactDiscrepancy = Check(cent, Evidence(cent, (0, true, "tax-first")));
            var unknownTolerance = Check(cent, Evidence(cent, (0, true, null)));
            var overMaximum = Check(greater, Evidence(greater, (0, true, null)));
            check(exactMethod.Complete && exactMethod.Issues.Count == 0 && exactDiscrepancy.Issues.Any(i => i.Rule == rule) &&
                overMaximum.Complete && overMaximum.Issues.Any(i => i.Rule == rule) &&
                (profile == Ctc ? unknownTolerance.Issues.Any(i => i.Rule == rule) : !unknownTolerance.Complete),
                "VAT-inclusive breakdown tolerance follows the source profile and authenticated method");
            var independentMethod = Check(cent, Evidence(cent, (0, true, "independent")));
            check(profile == Fx ? independentMethod.Complete && independentMethod.Issues.Count == 0 : !independentMethod.Complete,
                "The one-cent independent calculation method is supported only in the Factur-X source");
            var two = Document(profile, Tax("10.02") + Tax("10.00"));
            var partial = Check(two, Evidence(two, (0, true, "tax-first")));
            var context = new FrenchInvoiceContext15Evidence(null, null, null) { VatBreakdowns = Evidence(two, (0, true, "tax-first")) };
            var combined = composite.CheckInvoice(Encoding.UTF8.GetBytes(two), false, null, context: context);
            check(!partial.Complete && partial.Issues.Any(i => i.Rule == rule) && combined.Issues.Any(i => i.Rule == rule) &&
                !Check(exact, Evidence(cent, (0, true, "tax-first"))).Complete &&
                !Check(exact, Evidence(exact, (0, true, "unknown"))).Complete &&
                Check(exact, Evidence(exact, (0, false, null))).Complete,
                "Independent findings survive missing evidence; stale, unsupported or inapplicable facts are handled explicitly");
        }
    }
}
