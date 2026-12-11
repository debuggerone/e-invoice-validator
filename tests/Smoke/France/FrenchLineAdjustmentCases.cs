// Focused regression cases for the French line adjustment supplement.

using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchLineAdjustmentCases
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string Extended = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        foreach (var syntax in new[] { "cii", "invoice", "credit" })
        foreach (var profile in new[] { En, Extended })
        foreach (var charge in new[] { false, true })
        {
            var good = Document(syntax, profile, Adjustment(syntax, charge ? "true" : "false", true, "code"));
            var valid = Check(good);
            check(valid.Complete && valid.Issues.Count == 0, "Line adjustment with amount and code is accepted");
            var missing = Document(syntax, profile, Adjustment(syntax, charge ? "1" : "0", false, null));
            var invalid = Check(missing);
            var amountRule = charge ? "BR-43" : "BR-41";
            var reasonRule = charge ? (profile == Extended ? "BR-FREXT-BR-44" : "BR-44") : "BR-42";
            check(invalid.Complete && Has(invalid, amountRule) && Has(invalid, reasonRule), "Missing line amount and reason are reported");
            var textReason = Check(Document(syntax, profile, Adjustment(syntax, charge ? "true" : "false", true, "text")));
            check(textReason.Complete && textReason.Issues.Count == 0, "A text reason is sufficient");
        }
        var fx = Check(Document("cii", Fx, Adjustment("cii", "true", true, "code")));
        check(fx.Complete && fx.Issues.Count == 0, "Factur-X Extended line charge code is accepted");
        check(Has(Check(Document("cii", Basic, Adjustment("cii", "true", false, null))), "BR-43"), "Factur-X Basic line adjustment rules apply");
        check(Has(Check(Document("cii", Fx, Adjustment("cii", "true", true, null))), "BR-FXEXT-BR-44"), "Factur-X Extended uses its own charge reason rule");
        var badFlag = Adjustment("cii", "invalid", false, null);
        var missingAmount = Adjustment("cii", "false", false, "text");
        var mixedXml = Document("cii", En, badFlag + missingAmount);
        var mixed = Check(mixedXml);
        check(!mixed.Complete && Has(mixed, "BR-41") && !Has(mixed, "BR-43"), "An ambiguous indicator does not hide an independent violation");
        var combined = composite.CheckInvoice(Encoding.UTF8.GetBytes(mixedXml), false, null);
        check(combined.Outcome == "rejected" && combined.Issues.Any(i => i.Rule == "BR-41"), "The composite retains an established line adjustment violation");
        var duplicateIndicator = Adjustment("cii", "true", false, null).Replace("<ram:ChargeIndicator>", "<ram:ChargeIndicator/><ram:ChargeIndicator>");
        check(!Check(Document("cii", En, duplicateIndicator)).Complete, "Duplicate CII indicator groups remain ambiguous");
        check(!Check(Document("invoice", "unknown", Adjustment("invoice", "false", false, null))).Complete, "Unknown profiles are incomplete");
        check(!Check(Document("invoice", Fx, "")).Complete, "A Factur-X profile is not inferred for UBL");
        check(!Check("<Invoice>").Complete, "Malformed XML is incomplete");
        var priceOnly = Document("invoice", En, "").Replace("</cac:InvoiceLine>", "<cac:Price>" + Adjustment("invoice", "false", false, null) + "</cac:Price></cac:InvoiceLine>");
        check(Check(priceOnly).Issues.Count == 0, "Price-level adjustments are not treated as line-level adjustments");
        foreach (var syntax in new[] { "cii", "invoice", "credit" })
        foreach (var subtype in new[] { "GROUP", "INFORMATION", "DETAIL" })
        {
            var doc = Document(syntax, Extended, "");
            if (syntax == "cii")
                doc = doc.Replace("<ram:SpecifiedLineTradeSettlement>", "<ram:AssociatedDocumentLineDocument><ram:LineStatusReasonCode>" + subtype + "</ram:LineStatusReasonCode></ram:AssociatedDocumentLineDocument><ram:SpecifiedLineTradeSettlement>");
            else
                doc = doc.Replace("<cbc:CustomizationID>", "<cbc:ID>INV-1</cbc:ID><cbc:CustomizationID>")
                    .Replace("</cac:" + (syntax == "credit" ? "CreditNote" : "Invoice") + "Line>", "<cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>INV-1</cbc:ID><cbc:DocumentStatusCode>" + subtype + "</cbc:DocumentStatusCode></cac:InvoiceDocumentReference></cac:BillingReference></cac:" + (syntax == "credit" ? "CreditNote" : "Invoice") + "Line>");
            var result = FrenchInvoice15CardinalitySupplement.Check(Encoding.UTF8.GetBytes(doc));
            check(Has(result, "AFNOR-CARDINALITY-BT-129") == (subtype == "DETAIL") &&
                Has(result, "AFNOR-CARDINALITY-BT-131") == (subtype == "DETAIL") &&
                Has(result, "AFNOR-CARDINALITY-BT-146") == (subtype == "DETAIL"),
                "Extended group and information lines may omit detail quantity, net amount and price");
        }
        var duplicateSubtype = Document("cii", Extended, "").Replace("<ram:SpecifiedLineTradeSettlement>", "<ram:AssociatedDocumentLineDocument><ram:LineStatusReasonCode>GROUP</ram:LineStatusReasonCode><ram:LineStatusReasonCode>DETAIL</ram:LineStatusReasonCode></ram:AssociatedDocumentLineDocument><ram:SpecifiedLineTradeSettlement>");
        check(!FrenchInvoice15CardinalitySupplement.Check(Encoding.UTF8.GetBytes(duplicateSubtype)).Complete, "Conflicting subtypes are incomplete");
        var unknownCardinality = FrenchInvoice15CardinalitySupplement.Check(Encoding.UTF8.GetBytes(Document("invoice", "unknown", "")));
        check(!unknownCardinality.Complete && !Has(unknownCardinality, "AFNOR-CARDINALITY-BT-129") && !Has(unknownCardinality, "AFNOR-CARDINALITY-BT-131"),
            "An unknown profile cannot establish conditional line requirements");
    }

    private static bool Has(FrenchInvoice15BusinessResult result, string rule) => result.Issues.Any(i => i.Rule == rule);
    private static FrenchInvoice15BusinessResult Check(string xml) => FrenchInvoice15LineAdjustmentSupplement.Check(Encoding.UTF8.GetBytes(xml));

    private static string Adjustment(string syntax, string flag, bool amount, string? reason)
    {
        if (syntax == "cii")
            return "<ram:SpecifiedTradeAllowanceCharge><ram:ChargeIndicator><udt:Indicator>" + flag + "</udt:Indicator></ram:ChargeIndicator>" +
                (amount ? "<ram:ActualAmount>1.00</ram:ActualAmount>" : "") +
                (reason == "code" ? "<ram:ReasonCode listID=\"5153\">ENV</ram:ReasonCode>" : reason == "text" ? "<ram:Reason>Reason</ram:Reason>" : "") + "</ram:SpecifiedTradeAllowanceCharge>";
        return "<cac:AllowanceCharge><cbc:ChargeIndicator>" + flag + "</cbc:ChargeIndicator>" +
            (amount ? "<cbc:Amount currencyID=\"EUR\">1.00</cbc:Amount>" : "") +
            (reason == "code" ? "<cbc:AllowanceChargeReasonCode listID=\"5153\">ENV</cbc:AllowanceChargeReasonCode>" : reason == "text" ? "<cbc:AllowanceChargeReason>Reason</cbc:AllowanceChargeReason>" : "") + "</cac:AllowanceCharge>";
    }

    private static string Document(string syntax, string profile, string adjustments)
    {
        if (syntax == "cii") return "<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:ram=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\" xmlns:udt=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\"><rsm:ExchangedDocumentContext><ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>" + profile + "</ram:ID></ram:GuidelineSpecifiedDocumentContextParameter></rsm:ExchangedDocumentContext><rsm:SupplyChainTradeTransaction><ram:IncludedSupplyChainTradeLineItem><ram:SpecifiedLineTradeSettlement>" + adjustments + "</ram:SpecifiedLineTradeSettlement></ram:IncludedSupplyChainTradeLineItem></rsm:SupplyChainTradeTransaction></rsm:CrossIndustryInvoice>";
        var name = syntax == "credit" ? "CreditNote" : "Invoice";
        return "<" + name + " xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:" + name + "-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:CustomizationID>" + profile + "</cbc:CustomizationID><cac:" + name + "Line>" + adjustments + "</cac:" + name + "Line></" + name + ">";
    }
}
