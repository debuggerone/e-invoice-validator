// Regression cases for the extended EUR line calculation recommendation.

using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchLineCalculationCases
{
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        foreach (var syntax in new[] { "cii", "invoice", "credit" })
        foreach (var profile in syntax == "cii" ? new[] { Ctc, Fx } : new[] { Ctc })
        {
            var good = Document(syntax, profile, "10.00");
            var valid = Check(good);
            check(valid.Complete && valid.Issues.Count == 0, "Exact line calculation succeeds");
            var boundary = Check(Document(syntax, profile, "10.02"));
            check(boundary.Complete && boundary.Issues.Count == 0, "The two-cent boundary is included");
            var bad = Check(Document(syntax, profile, "10.03"));
            check(bad.Complete && bad.Issues.Any(i => i.Severity == "warning" && i.Rule == (profile == Ctc ? "BR-FREXT-CO-32" : "BR-FXEXT-CO-32")), "An excessive difference is a warning");
            var input = Document(syntax, profile, "8.00", charge: "1.00", allowance: "3.00");
            check(Check(input).Complete && Check(input).Issues.Count == 0, "Charges and allowances use their respective signs");
            var negative = Document(syntax, profile, "-10.00", quantity: "-2");
            check(Check(negative).Complete && Check(negative).Issues.Count == 0, "Negative quantities are included in the calculation");
            var fractional = Document(syntax, profile, "3.33", quantity: "2", basis: "3");
            check(Check(fractional).Complete && Check(fractional).Issues.Count == 0, "Fractional division is compared without intermediate rounding");
            var absentBase = syntax == "cii" ? good.Replace("<ram:BasisQuantity unitCode=\"C62\">1</ram:BasisQuantity>", "") : good.Replace("<cbc:BaseQuantity unitCode=\"C62\">1</cbc:BaseQuantity>", "");
            check(Check(absentBase).Complete && Check(absentBase).Issues.Count == 0, "An absent price basis defaults to one");
            var zeroBase = Check(Document(syntax, profile, "10.00", basis: "0"));
            check(!zeroBase.Complete && zeroBase.Issues.All(i => i.Severity != "warning"), "A zero price basis is incomplete");
            var foreign = Check(good.Replace(">EUR<", ">JPY<"));
            check(!foreign.Complete, "Currency precision is not inferred for other currencies");
            var mixedUnit = Check(good.Replace("unitCode=\"C62\">2", "unitCode=\"KGM\">2"));
            check(!mixedUnit.Complete, "Mismatched quantity units are incomplete");
        }
        var warning = Document("invoice", Ctc, "10.03");
        var combined = composite.CheckInvoice(Encoding.UTF8.GetBytes(warning), false, null);
        check(combined.Issues.Any(i => i.Rule == "BR-FREXT-CO-32" && i.Severity == "warning"), "The composite retains the line calculation warning");
        var withTyped = Document("cii", Fx, "10.00").Replace("<ram:NetPriceProductTradePrice>", "<ram:NetPriceProductTradePrice><ram:TypeCode>AAK</ram:TypeCode><ram:ChargeAmount>20</ram:ChargeAmount></ram:NetPriceProductTradePrice><ram:NetPriceProductTradePrice>");
        check(Check(withTyped).Complete && Check(withTyped).Issues.Count == 0, "Typed net prices do not replace the applied price");
        var groupWithoutAmounts = Document("cii", Fx, "10.00").Replace("<ram:SpecifiedLineTradeAgreement>", "<ram:AssociatedDocumentLineDocument><ram:LineStatusReasonCode>GROUP</ram:LineStatusReasonCode></ram:AssociatedDocumentLineDocument><ram:SpecifiedLineTradeAgreement>");
        var groupStart = groupWithoutAmounts.IndexOf("<ram:SpecifiedLineTradeSettlement>", StringComparison.Ordinal);
        var groupEnd = groupWithoutAmounts.IndexOf("</ram:SpecifiedLineTradeSettlement>", StringComparison.Ordinal) + "</ram:SpecifiedLineTradeSettlement>".Length;
        groupWithoutAmounts = groupWithoutAmounts.Remove(groupStart, groupEnd - groupStart);
        check(Check(groupWithoutAmounts).Complete && Check(groupWithoutAmounts).Issues.Count == 0, "GROUP lines do not require calculation inputs");
    }

    private static FrenchInvoice15BusinessResult Check(string xml) => FrenchInvoice15LineCalculationSupplement.Check(Encoding.UTF8.GetBytes(xml));

    private static string Document(string syntax, string profile, string amount, string quantity = "2", string basis = "1", string? charge = null, string? allowance = null)
    {
        if (syntax == "cii")
        {
            string Adjustment(bool isCharge, string? value) => value is null ? "" : "<ram:SpecifiedTradeAllowanceCharge><ram:ChargeIndicator><udt:Indicator>" + (isCharge ? "true" : "false") + "</udt:Indicator></ram:ChargeIndicator><ram:ActualAmount>" + value + "</ram:ActualAmount></ram:SpecifiedTradeAllowanceCharge>";
            return "<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:ram=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\" xmlns:udt=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\"><rsm:ExchangedDocumentContext><ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>" + profile + "</ram:ID></ram:GuidelineSpecifiedDocumentContextParameter></rsm:ExchangedDocumentContext><rsm:SupplyChainTradeTransaction><ram:IncludedSupplyChainTradeLineItem><ram:SpecifiedLineTradeAgreement><ram:NetPriceProductTradePrice><ram:ChargeAmount>5</ram:ChargeAmount><ram:BasisQuantity unitCode=\"C62\">" + basis + "</ram:BasisQuantity></ram:NetPriceProductTradePrice></ram:SpecifiedLineTradeAgreement><ram:SpecifiedLineTradeDelivery><ram:BilledQuantity unitCode=\"C62\">" + quantity + "</ram:BilledQuantity></ram:SpecifiedLineTradeDelivery><ram:SpecifiedLineTradeSettlement>" + Adjustment(true, charge) + Adjustment(false, allowance) + "<ram:SpecifiedTradeSettlementLineMonetarySummation><ram:LineTotalAmount>" + amount + "</ram:LineTotalAmount></ram:SpecifiedTradeSettlementLineMonetarySummation></ram:SpecifiedLineTradeSettlement></ram:IncludedSupplyChainTradeLineItem><ram:ApplicableHeaderTradeSettlement><ram:InvoiceCurrencyCode>EUR</ram:InvoiceCurrencyCode></ram:ApplicableHeaderTradeSettlement></rsm:SupplyChainTradeTransaction></rsm:CrossIndustryInvoice>";
        }
        string UblAdjustment(bool isCharge, string? value) => value is null ? "" : "<cac:AllowanceCharge><cbc:ChargeIndicator>" + (isCharge ? "true" : "false") + "</cbc:ChargeIndicator><cbc:Amount currencyID=\"EUR\">" + value + "</cbc:Amount></cac:AllowanceCharge>";
        var name = syntax == "credit" ? "CreditNote" : "Invoice";
        return "<" + name + " xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:" + name + "-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:CustomizationID>" + profile + "</cbc:CustomizationID><cbc:ID>INV-1</cbc:ID><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode><cac:" + name + "Line><cbc:" + (syntax == "credit" ? "CreditedQuantity" : "InvoicedQuantity") + " unitCode=\"C62\">" + quantity + "</cbc:" + (syntax == "credit" ? "CreditedQuantity" : "InvoicedQuantity") + "><cbc:LineExtensionAmount currencyID=\"EUR\">" + amount + "</cbc:LineExtensionAmount>" + UblAdjustment(true, charge) + UblAdjustment(false, allowance) + "<cac:Price><cbc:PriceAmount currencyID=\"EUR\">5</cbc:PriceAmount><cbc:BaseQuantity unitCode=\"C62\">" + basis + "</cbc:BaseQuantity></cac:Price></cac:" + name + "Line></" + name + ">";
    }
}
