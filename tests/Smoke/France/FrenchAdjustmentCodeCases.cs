// Regression cases for extended adjustment reason codes and price units.

using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchAdjustmentCodeCases
{
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    internal static void Run(Action<bool, string> check)
    {
        var descriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"chargeReason":["FC","OVERLAP","BOTH"],"nonVatTaxType":["AAA","VAT","BOTH"],"unit":["C62"]}}""");
        var lists = French15CodeLists.Load(descriptor, Convert.ToHexString(SHA256.HashData(descriptor)));
        French15CodeListCheckResult Check(string xml) => French15CodeListChecks.Check(Encoding.UTF8.GetBytes(xml), lists);
        foreach (var syntax in new[] { "cii-ctc", "cii-fx", "invoice", "credit" })
        foreach (var level in new[] { "document", "line", "price" })
        {
            var good = Document(syntax, level, "<FLAG/>", "<CODE/>");
            string Code(string value, string list = " listID=\"5153\"") => syntax.StartsWith("cii", StringComparison.Ordinal)
                ? "<ram:ReasonCode" + list + ">" + value + "</ram:ReasonCode>"
                : "<cbc:AllowanceChargeReasonCode" + list + ">" + value + "</cbc:AllowanceChargeReasonCode>";
            string Flag(string value) => syntax.StartsWith("cii", StringComparison.Ordinal)
                ? "<ram:ChargeIndicator><udt:Indicator>" + value + "</udt:Indicator></ram:ChargeIndicator>"
                : "<cbc:ChargeIndicator>" + value + "</cbc:ChargeIndicator>";
            string With(string flag, string code) => good.Replace("<FLAG/>", flag).Replace("<CODE/>", code);
            var valid = Check(With(Flag("true"), Code("AAA")));
            var overlap = Check(With(Flag("true"), Code("OVERLAP")));
            var missing = Check(With(Flag("true"), Code("AAA", "")));
            var normalOverlap = Check(With(Flag("true"), Code("OVERLAP", "")));
            var bothDeclared = Check(With(Flag("true"), Code("BOTH")));
            var bothOrdinary = Check(With(Flag("true"), Code("BOTH", "")));
            var prohibited = Check(With(Flag("true"), Code("VAT")));
            var ambiguous = Check(With(Flag("true") + Flag("false"), Code("AAA")));
            check(valid.Complete && valid.Issues.Count == 0 &&
                overlap.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-nonVatTaxType") &&
                missing.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-nonVatTaxList") &&
                normalOverlap.Complete && normalOverlap.Issues.Count == 0 && bothDeclared.Complete && bothDeclared.Issues.Count == 0 &&
                bothOrdinary.Complete && bothOrdinary.Issues.Count == 0 &&
                prohibited.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-nonVatTaxType") && !ambiguous.Complete,
                "Extended adjustment codes respect their declared list and ambiguous indicators");
        }
        var mixed = Document("cii-fx", "line", "<ram:ChargeIndicator><udt:Indicator>invalid</udt:Indicator></ram:ChargeIndicator>", "<ram:ReasonCode>AAA</ram:ReasonCode>")
            .Replace("</ram:SpecifiedLineTradeSettlement>", "<ram:SpecifiedTradeAllowanceCharge><ram:ChargeIndicator><udt:Indicator>true</udt:Indicator></ram:ChargeIndicator><ram:ReasonCode listID=\"5153\">BAD</ram:ReasonCode></ram:SpecifiedTradeAllowanceCharge></ram:SpecifiedLineTradeSettlement>");
        var mixedResult = Check(mixed);
        check(!mixedResult.Complete && mixedResult.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-nonVatTaxType"),
            "An ambiguous indicator does not hide an independent code-list violation");
        var grossUnit = Document("cii-fx", "price", "", "").Replace("<ram:AppliedTradeAllowanceCharge>", "<ram:BasisQuantity unitCode=\"BAD\">1</ram:BasisQuantity><ram:AppliedTradeAllowanceCharge>");
        check(Check(grossUnit).Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-unit"), "Factur-X gross price base units use the trusted unit list");
        var incompleteDescriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"chargeReason":["FC"]}}""");
        var incompleteLists = French15CodeLists.Load(incompleteDescriptor, Convert.ToHexString(SHA256.HashData(incompleteDescriptor)));
        var missingListXml = Document("invoice", "line", "<cbc:ChargeIndicator>true</cbc:ChargeIndicator>", "<cbc:AllowanceChargeReasonCode listID=\"5153\">AAA</cbc:AllowanceChargeReasonCode>");
        var missingListResult = French15CodeListChecks.Check(Encoding.UTF8.GetBytes(missingListXml), incompleteLists);
        check(!missingListResult.Complete && !missingListResult.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-nonVatTaxType"),
            "A declared non-VAT tax list must be supplied before membership is assessed");
    }

    private static string Document(string syntax, string level, string flag, string code)
    {
        if (syntax.StartsWith("cii", StringComparison.Ordinal))
        {
            var adjustment = "<ram:" + (level == "price" ? "AppliedTradeAllowanceCharge" : "SpecifiedTradeAllowanceCharge") + ">" + flag + code + "</ram:" + (level == "price" ? "AppliedTradeAllowanceCharge" : "SpecifiedTradeAllowanceCharge") + ">";
            var content = level == "document" ? "<ram:ApplicableHeaderTradeSettlement>" + adjustment + "</ram:ApplicableHeaderTradeSettlement>" :
                "<ram:IncludedSupplyChainTradeLineItem>" + (level == "price" ? "<ram:SpecifiedLineTradeAgreement><ram:GrossPriceProductTradePrice>" + adjustment + "</ram:GrossPriceProductTradePrice></ram:SpecifiedLineTradeAgreement>" : "<ram:SpecifiedLineTradeSettlement>" + adjustment + "</ram:SpecifiedLineTradeSettlement>") + "</ram:IncludedSupplyChainTradeLineItem>";
            return "<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:ram=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\" xmlns:udt=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\"><rsm:ExchangedDocumentContext><ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>" + (syntax == "cii-fx" ? Fx : Ctc) + "</ram:ID></ram:GuidelineSpecifiedDocumentContextParameter></rsm:ExchangedDocumentContext><rsm:SupplyChainTradeTransaction>" + content + "</rsm:SupplyChainTradeTransaction></rsm:CrossIndustryInvoice>";
        }
        var type = syntax == "credit" ? "CreditNote" : "Invoice";
        var item = "<cac:AllowanceCharge>" + flag + code + "</cac:AllowanceCharge>";
        var body = level == "document" ? item : "<cac:" + type + "Line>" + (level == "price" ? "<cac:Price>" + item + "</cac:Price>" : item) + "</cac:" + type + "Line>";
        return "<" + type + " xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:" + type + "-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:CustomizationID>" + Ctc + "</cbc:CustomizationID>" + body + "</" + type + ">";
    }
}
