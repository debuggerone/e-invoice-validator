// Reconcile invoice and credit-note amounts across independent arithmetic and evidence failures.
using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchLtsAmountsCases
{
    internal static void Run(Action<bool, string> check)
    {
        foreach (var syntax in new[] { "Invoice", "CreditNote" })
        {
            CheckTotals(syntax, check);
            CheckGroups(syntax, check);
        }
        CheckThirdPartyPayments(check);
    }

    private static void CheckTotals(string syntax, Action<bool, string> check)
    {
        var document = $"""
            <{syntax} xmlns="urn:oasis:names:specification:ubl:schema:xsd:{syntax}-2"
                xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"
                xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2">
              <cbc:CustomizationID>urn:cen.eu:en16931:2017</cbc:CustomizationID>
              <cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode>
              <cac:AllowanceCharge><cbc:ChargeIndicator>false</cbc:ChargeIndicator><cbc:Amount>5.00</cbc:Amount></cac:AllowanceCharge>
              <cac:AllowanceCharge><cbc:ChargeIndicator>true</cbc:ChargeIndicator><cbc:Amount>2.00</cbc:Amount></cac:AllowanceCharge>
              <cac:TaxTotal>
                <cbc:TaxAmount currencyID="EUR">15.00</cbc:TaxAmount>
                {Subtotal("VAT", "10.00")}
                {Subtotal("VAT", "5.00")}
                {Subtotal("GST", "0.00")}
              </cac:TaxTotal>
              <cac:TaxTotal><cbc:TaxAmount currencyID="USD">16.00</cbc:TaxAmount></cac:TaxTotal>
              <cac:LegalMonetaryTotal>
                <cbc:LineExtensionAmount>103.00</cbc:LineExtensionAmount>
                <cbc:TaxExclusiveAmount>100.00</cbc:TaxExclusiveAmount>
                <cbc:TaxInclusiveAmount>115.00</cbc:TaxInclusiveAmount>
                <cbc:AllowanceTotalAmount>5.00</cbc:AllowanceTotalAmount>
                <cbc:ChargeTotalAmount>2.00</cbc:ChargeTotalAmount>
                <cbc:PrepaidAmount>15.00</cbc:PrepaidAmount>
                <cbc:PayableRoundingAmount>-0.01</cbc:PayableRoundingAmount>
                <cbc:PayableAmount currencyID="EUR">99.99</cbc:PayableAmount>
              </cac:LegalMonetaryTotal>
              <cac:{syntax}Line><cbc:LineExtensionAmount>50.00</cbc:LineExtensionAmount></cac:{syntax}Line>
              <cac:{syntax}Line><cbc:LineExtensionAmount>53.00</cbc:LineExtensionAmount></cac:{syntax}Line>
            </{syntax}>
            """;
        static FrenchInvoice15BusinessResult Totals(string xml) => FrenchInvoice15TotalsSupplement.Check(Encoding.UTF8.GetBytes(xml));
        static FrenchInvoice15BusinessResult Payable(string xml) => FrenchInvoice15PayableSupplement.Check(Encoding.UTF8.GetBytes(xml));
        check(Totals(document) is { Complete: true, Issues.Count: 0 },
            $"{syntax} reconciles lines, both adjustments and two VAT subtotals independently of accounting currency");
        check(Payable(document) is { Complete: true, Issues.Count: 0 },
            $"{syntax} deducts prepayment and applies negative rounding");

        foreach (var (before, after, rule) in new[]
        {
            ("53.00", "53.01", "BR-CO-10"),
            ("<cbc:Amount>5.00", "<cbc:Amount>5.01", "BR-CO-11"),
            ("<cbc:Amount>2.00", "<cbc:Amount>1.99", "BR-CO-12"),
            ("100.00", "100.01", "BR-CO-13"),
            (Subtotal("VAT", "10.00"), Subtotal("VAT", "9.99"), "BR-CO-14"),
            ("115.00", "114.99", "BR-CO-15"),
            ("99.99", "100.00", "BR-CO-16")
        })
        {
            var changed = document.Replace(before, after);
            var result = rule == "BR-CO-16" ? Payable(changed) : Totals(changed);
            check(result.Complete && result.Issues.Count(i => i.Rule == rule) == 1,
                $"{syntax} detects a one-cent discrepancy under {rule}");
        }

        var mixed = document.Replace(Subtotal("GST", "0.00"), Subtotal("GST", "1.00")).Replace("53.00", "52.00");
        var ambiguous = Totals(mixed);
        check(!ambiguous.Complete && ambiguous.Issues.Any(i => i.Rule == "BR-CO-10") &&
            !ambiguous.Issues.Any(i => i.Rule is "BR-CO-14" or "BR-CO-15"),
            $"{syntax} retains an independent line error when nonzero GST prevents VAT attribution");
        foreach (var (before, after, reason) in new[]
        {
            ("currencyID=\"EUR\">99.99", "currencyID=\"USD\">99.99", "foreign payable currency"),
            ("<cbc:PrepaidAmount>", "<cbc:PrepaidAmount>0</cbc:PrepaidAmount><cbc:PrepaidAmount>", "duplicate prepayment"),
            ("-0.01", "-0.001", "excessive rounding precision")
        })
        {
            var result = Payable(document.Replace(before, after));
            check(!result.Complete && !result.Issues.Any(i => i.Rule == "BR-CO-16"),
                $"{syntax} leaves {reason} unresolved without inventing a payable mismatch");
        }
    }

    private static string Subtotal(string scheme, string amount) => $"""
        <cac:TaxSubtotal><cbc:TaxAmount currencyID="EUR">{amount}</cbc:TaxAmount>
          <cac:TaxCategory><cac:TaxScheme><cbc:ID>{scheme}</cbc:ID></cac:TaxScheme></cac:TaxCategory>
        </cac:TaxSubtotal>
        """;

    private static void CheckGroups(string syntax, Action<bool, string> check)
    {
        string Line(string id, string kind, string? parent, string amount)
        {
            var link = parent is null ? "" : $"<cac:BillingReferenceLine><cbc:ID>{parent}</cbc:ID></cac:BillingReferenceLine>";
            return $"""
                <cac:{syntax}Line><cbc:ID>{id}</cbc:ID><cbc:LineExtensionAmount>{amount}</cbc:LineExtensionAmount>
                  <cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>FR-1</cbc:ID>
                    <cbc:DocumentStatusCode>{kind}</cbc:DocumentStatusCode>
                  </cac:InvoiceDocumentReference>{link}</cac:BillingReference>
                </cac:{syntax}Line>
                """;
        }
        FrenchInvoice15BusinessResult Groups(string outer, string inner, string detail, string? parent = null)
        {
            var xml = $"""
                <{syntax} xmlns="urn:oasis:names:specification:ubl:schema:xsd:{syntax}-2"
                    xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"
                    xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2">
                  <cbc:CustomizationID>urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr</cbc:CustomizationID>
                  <cbc:ID>FR-1</cbc:ID>
                  {Line("A", "GROUP", parent, outer)}
                  {Line("B", "GROUP", "A", inner)}
                  {Line("C", "DETAIL", "B", detail)}
                  {Line("D", "INFORMATION", "B", "1000.00")}
                  {Line("E", "DETAIL", "A", "-2.00")}
                </{syntax}>
                """;
            return FrenchExtendedGroupTotals15Supplement.Check(Encoding.UTF8.GetBytes(xml));
        }

        check(Groups("8.00", "10.00", "10.00") is { Complete: true, Issues.Count: 0 },
            $"{syntax} counts a nested group once and excludes informational children");
        check(Groups("8.00", "10.01", "10.00").Issues.Count(i => i.Rule == "BR-FREXT-08") == 2,
            $"{syntax} identifies each group affected by an incorrect intermediate amount");
        check(!Groups("8.00", "10.00", "10.00", "B").Complete, $"{syntax} rejects cyclic group ancestry");
        check(!Groups("8.00", "10.00", "10.00", "missing").Complete, $"{syntax} rejects orphan group ancestry");
    }

    private static void CheckThirdPartyPayments(Action<bool, string> check)
    {
        const string cii = """
            <rsm:CrossIndustryInvoice xmlns:rsm="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100"
                xmlns:ram="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100">
              <rsm:ExchangedDocumentContext><ram:GuidelineSpecifiedDocumentContextParameter>
                <ram:ID>urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended</ram:ID>
              </ram:GuidelineSpecifiedDocumentContextParameter></rsm:ExchangedDocumentContext>
              <rsm:SupplyChainTradeTransaction><ram:ApplicableHeaderTradeSettlement>
                <ram:InvoiceCurrencyCode>EUR</ram:InvoiceCurrencyCode>
                <ram:SpecifiedFinancialAdjustment><ram:ActualAmount currencyID="EUR">-5.00</ram:ActualAmount></ram:SpecifiedFinancialAdjustment>
                <ram:SpecifiedFinancialAdjustment><ram:ActualAmount>2.00</ram:ActualAmount></ram:SpecifiedFinancialAdjustment>
                <ram:SpecifiedTradeSettlementHeaderMonetarySummation>
                  <ram:GrandTotalAmount>100.00</ram:GrandTotalAmount><ram:TotalPrepaidAmount>25.00</ram:TotalPrepaidAmount>
                  <ram:RoundingAmount>0.01</ram:RoundingAmount><ram:DuePayableAmount>72.01</ram:DuePayableAmount>
                </ram:SpecifiedTradeSettlementHeaderMonetarySummation>
              </ram:ApplicableHeaderTradeSettlement></rsm:SupplyChainTradeTransaction>
            </rsm:CrossIndustryInvoice>
            """;
        static FrenchInvoice15BusinessResult Result(string xml) => FrenchInvoice15PayableSupplement.Check(Encoding.UTF8.GetBytes(xml));
        check(Result(cii) is { Complete: true, Issues.Count: 0 }, "Factur-X reconciles signed third-party payments with prepayment and rounding");
        check(Result(cii.Replace("72.01", "75.01")).Issues.Any(i => i.Rule == "BR-FXEXT-CO-16"),
            "Factur-X detects a payable total that ignores third-party adjustments");
        check(!Result(cii.Replace("currencyID=\"EUR\"", "currencyID=\"USD\"")).Complete,
            "Factur-X refuses to aggregate third-party adjustments in a different currency");
    }
}
