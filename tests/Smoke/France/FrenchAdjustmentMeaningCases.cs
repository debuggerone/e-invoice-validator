// Regression cases for caller-reviewed line adjustment meanings.

using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchAdjustmentMeaningCases
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        FrenchInvoice15AdjustmentMeaningEvidence Evidence(string xml, params (int Index, bool Matches)[] reviews) =>
            new(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(xml))),
                new Dictionary<string, IReadOnlyDictionary<int, bool>> { ["L1"] = reviews.ToDictionary(x => x.Index, x => x.Matches) });
        FrenchInvoice15BusinessResult Check(string xml, FrenchInvoice15AdjustmentMeaningEvidence? evidence) =>
            FrenchInvoice15AdjustmentMeaningSupplement.Check(Encoding.UTF8.GetBytes(xml), evidence);
        foreach (var (syntax, profile) in new[] { ("cii", En), ("cii", Basic), ("cii", Ctc), ("cii", Fx), ("invoice", En), ("credit", En), ("invoice", Ctc), ("credit", Ctc) })
        foreach (var charge in new[] { false, true })
        {
            var xml = Document(syntax, profile, Adjustment(syntax, charge ? "true" : "false", true, true));
            var match = Check(xml, Evidence(xml, (0, true)));
            var mismatch = Check(xml, Evidence(xml, (0, false)));
            var rule = !charge ? "BR-CO-07" : profile == Ctc ? "BR-FREXT-CO-08" : profile == Fx ? "BR-FXEXT-CO-08" : "BR-CO-08";
            check(match.Complete && match.Issues.Count == 0 && mismatch.Complete && mismatch.Issues.Any(i => i.Rule == rule) &&
                !Check(xml, null).Complete && !Check(xml, Evidence(xml.Replace("L1", "L2"), (0, false))).Complete,
                "Reviewed reason/code meanings use the applicable line rule and exact invoice hash");
            var single = Document(syntax, profile, Adjustment(syntax, charge ? "true" : "false", true, false));
            check(Check(single, null).Complete && !Check(single, Evidence(single, (0, true))).Complete,
                "A reason without a code needs no semantic comparison and rejects extraneous review");
        }
        var mixed = Document("cii", Fx, Adjustment("cii", "true", true, true) + Adjustment("cii", "false", true, true));
        var partial = Evidence(mixed, (0, false));
        var result = Check(mixed, partial);
        var context = new FrenchInvoiceContext15Evidence(null, null, null) { AdjustmentMeanings = partial };
        var combined = composite.CheckInvoice(Encoding.UTF8.GetBytes(mixed), false, null, context: context);
        check(!result.Complete && result.Issues.Any(i => i.Rule == "BR-FXEXT-CO-08") &&
            combined.Outcome == "rejected" && combined.Issues.Any(i => i.Rule == "BR-FXEXT-CO-08"),
            "A reviewed mismatch survives an unrelated missing review in the composite");
        var duplicateId = mixed.Replace("</rsm:SupplyChainTradeTransaction>", mixed.Substring(mixed.IndexOf("<ram:IncludedSupplyChainTradeLineItem>", StringComparison.Ordinal),
            mixed.IndexOf("</ram:IncludedSupplyChainTradeLineItem>", StringComparison.Ordinal) + "</ram:IncludedSupplyChainTradeLineItem>".Length - mixed.IndexOf("<ram:IncludedSupplyChainTradeLineItem>", StringComparison.Ordinal)) + "</rsm:SupplyChainTradeTransaction>");
        var duplicateResult = Check(duplicateId, Evidence(duplicateId, (0, false)));
        check(!duplicateResult.Complete && !duplicateResult.Issues.Any(i => i.Rule == "BR-FXEXT-CO-08"),
            "Duplicate line identifiers do not bind a review to either line");
        var ambiguous = Document("invoice", Ctc, Adjustment("invoice", "invalid", true, true));
        check(!Check(ambiguous, Evidence(ambiguous, (0, false))).Complete, "An ambiguous indicator cannot establish a semantic rule");
    }

    private static string Adjustment(string syntax, string flag, bool reason, bool code) => syntax == "cii"
        ? "<ram:SpecifiedTradeAllowanceCharge><ram:ChargeIndicator><udt:Indicator>" + flag + "</udt:Indicator></ram:ChargeIndicator>" +
          (reason ? "<ram:Reason>Reviewed text</ram:Reason>" : "") + (code ? "<ram:ReasonCode>FC</ram:ReasonCode>" : "") + "</ram:SpecifiedTradeAllowanceCharge>"
        : "<cac:AllowanceCharge><cbc:ChargeIndicator>" + flag + "</cbc:ChargeIndicator>" +
          (reason ? "<cbc:AllowanceChargeReason>Reviewed text</cbc:AllowanceChargeReason>" : "") + (code ? "<cbc:AllowanceChargeReasonCode>FC</cbc:AllowanceChargeReasonCode>" : "") + "</cac:AllowanceCharge>";

    private static string Document(string syntax, string profile, string adjustments)
    {
        if (syntax == "cii") return "<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:ram=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\" xmlns:udt=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\"><rsm:ExchangedDocumentContext><ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>" + profile + "</ram:ID></ram:GuidelineSpecifiedDocumentContextParameter></rsm:ExchangedDocumentContext><rsm:SupplyChainTradeTransaction><ram:IncludedSupplyChainTradeLineItem><ram:AssociatedDocumentLineDocument><ram:LineID>L1</ram:LineID></ram:AssociatedDocumentLineDocument><ram:SpecifiedLineTradeSettlement>" + adjustments + "</ram:SpecifiedLineTradeSettlement></ram:IncludedSupplyChainTradeLineItem></rsm:SupplyChainTradeTransaction></rsm:CrossIndustryInvoice>";
        var type = syntax == "credit" ? "CreditNote" : "Invoice";
        return "<" + type + " xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:" + type + "-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:CustomizationID>" + profile + "</cbc:CustomizationID><cac:" + type + "Line><cbc:ID>L1</cbc:ID>" + adjustments + "</cac:" + type + "Line></" + type + ">";
    }
}
