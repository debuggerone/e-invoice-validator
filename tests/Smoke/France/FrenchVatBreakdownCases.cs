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
        static string Ubl(string tax) => "<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:CustomizationID>" + Ctc + "</cbc:CustomizationID><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode><cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">" + tax + "</cbc:TaxAmount><cac:TaxSubtotal><cbc:TaxableAmount>8.00</cbc:TaxableAmount><cbc:TaxAmount>" + tax + "</cbc:TaxAmount><cac:TaxCategory><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal></Invoice>";
        var ubl = Ubl("2.00");
        var ublFact = new FrenchInvoice15VatBreakdownFact(true, "tax-first") { UblInclusiveAmount = "10.00" };
        var ublEvidence = new FrenchInvoice15VatBreakdownEvidence(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ubl))), new Dictionary<int, FrenchInvoice15VatBreakdownFact> { [0] = ublFact }) { CurrencyCode = "EUR" };
        check(Check(ubl, ublEvidence) is { Complete: true, Issues.Count: 0 } && !Check(ubl, ublEvidence with { CurrencyCode = "USD" }).Complete && !Check(ubl, null).Complete, "UBL inclusive breakdown uses input- and currency-bound external amount");
        var wrongUbl = ublEvidence with { Breakdowns = new Dictionary<int, FrenchInvoice15VatBreakdownFact> { [0] = ublFact with { UblInclusiveAmount = "10.01" } } };
        check(Check(ubl, wrongUbl).Issues.Any(i => i.Rule == "BR-FREXT-22") && composite.CheckInvoice(Encoding.UTF8.GetBytes(ubl), false, null, context: new FrenchInvoiceContext15Evidence(null, null, null) { VatBreakdowns = wrongUbl }).Issues.Any(i => i.Rule == "BR-FREXT-22"), "UBL mismatch survives composite validation");
        foreach (var profile in new[] { Ctc, Fx })
        {
            var rule = profile == Ctc ? "BR-FREXT-22" : "BR-FXEXT-22";
            var exact = Document(profile, Tax("10.00"));
            var cent = Document(profile, Tax("10.01"));
            var greater = Document(profile, Tax("10.02"));
            check(Check(exact, null) is { Complete: true, Issues.Count: 0 } && !Check(cent, null).Complete,
                "A source-exact inclusive breakdown satisfies every method without applicability evidence");
            var absentMethodEvidence = Evidence(exact, (0, null, null));
            var incompleteMethodEvidence = Evidence(exact, (0, null, "tax-first"));
            check(Check(exact, absentMethodEvidence).Complete && !Check(exact, incompleteMethodEvidence).Complete &&
                !Check(exact, Evidence(cent, (0, null, null))).Complete,
                "Unknown applicability is resolved only by exact source amounts and valid evidence binding");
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
            var exactPair = Document(profile, Tax("10.00") + Tax("10.00"));
            check(Check(exactPair, Evidence(exactPair, (0, true, "tax-first"))).Complete,
                "An independently exact second breakdown does not need calculation-method evidence");
            var two = Document(profile, Tax("10.02") + Tax("10.01"));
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
