using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchVatCategoryEvidenceCases
{
    internal static void Run(Action<bool, string> check)
    {
        const string cii = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:ApplicableTradeTax><a:TypeCode>VAT</a:TypeCode><a:CategoryCode>BAD</a:CategoryCode></a:ApplicableTradeTax><a:ApplicableTradeTax><a:CategoryCode>BAD</a:CategoryCode></a:ApplicableTradeTax><a:ApplicableTradeTax><a:CategoryCode>S</a:CategoryCode></a:ApplicableTradeTax></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        const string ubl = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:CustomizationID>urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr</cbc:CustomizationID><cac:TaxTotal><cac:TaxSubtotal><cac:TaxCategory><cbc:ID>BAD</cbc:ID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal><cac:TaxSubtotal><cac:TaxCategory><cbc:ID>BAD</cbc:ID></cac:TaxCategory></cac:TaxSubtotal><cac:TaxSubtotal><cac:TaxCategory><cbc:ID>S</cbc:ID></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal></Invoice>""";
        foreach (var input in new[] { cii, ubl })
        {
            var xml = Encoding.UTF8.GetBytes(input);
            var hash = Convert.ToHexString(SHA256.HashData(xml));
            var facts = new FrenchVatCategory15Evidence(hash, new Dictionary<int, bool> { [1] = false, [2] = true });
            var bound = FrenchVatCategory15Supplement.CheckWithEvidence(xml, facts);
            var missing = FrenchVatCategory15Supplement.Check(xml);
            var stale = FrenchVatCategory15Supplement.CheckWithEvidence(xml, facts with { InputSha256 = new string('0', 64) });
            var unused = FrenchVatCategory15Supplement.CheckWithEvidence(xml, facts with { IsVatByTaxGroup = new Dictionary<int, bool> { [0] = false, [1] = false, [2] = true } });
            check(bound.Complete && bound.Issues.Count(i => i.Rule == "BR-FR-15" && i.Severity == "error") == 1,
                "Bound VAT classification selects only the ambiguous VAT groups");
            check(!missing.Complete && !stale.Complete && !unused.Complete &&
                stale.Issues.Any(i => i.Rule == "BR-FR-15" && i.Severity == "error") &&
                unused.Issues.Any(i => i.Rule == "BR-FR-15" && i.Severity == "error"),
                "Missing, stale or unused classification stays incomplete without hiding independent errors");
            var allVat = FrenchVatCategory15Supplement.CheckWithEvidence(xml, facts with { IsVatByTaxGroup = new Dictionary<int, bool> { [1] = true, [2] = true } });
            check(allVat.Complete && allVat.Issues.Count(i => i.Rule == "BR-FR-15" && i.Severity == "error") == 2,
                "A classified VAT group is checked against the permitted category set");
            var unknownProfileXml = Encoding.UTF8.GetBytes(input.Replace("urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr", "urn:unknown"));
            var unknownProfileFacts = facts with { InputSha256 = Convert.ToHexString(SHA256.HashData(unknownProfileXml)) };
            check(!FrenchVatCategory15Supplement.CheckWithEvidence(unknownProfileXml, unknownProfileFacts).Complete,
                "Tax classification cannot establish an unknown profile's mapping");
        }
        var duplicateTransaction = Encoding.UTF8.GetBytes(cii.Replace("</r:CrossIndustryInvoice>", "<r:SupplyChainTradeTransaction/></r:CrossIndustryInvoice>"));
        var duplicateFacts = new FrenchVatCategory15Evidence(Convert.ToHexString(SHA256.HashData(duplicateTransaction)), new Dictionary<int, bool> { [1] = false, [2] = true });
        check(!FrenchVatCategory15Supplement.CheckWithEvidence(duplicateTransaction, duplicateFacts).Complete,
            "Tax classification does not resolve duplicate transaction groups");
        var secondBadTax = "<a:ApplicableHeaderTradeSettlement><a:ApplicableTradeTax><a:TypeCode>VAT</a:TypeCode><a:CategoryCode>BAD</a:CategoryCode></a:ApplicableTradeTax></a:ApplicableHeaderTradeSettlement>";
        var baseCii = cii.Replace("<a:CategoryCode>BAD</a:CategoryCode>", "<a:CategoryCode>S</a:CategoryCode>");
        var duplicateHeader = Encoding.UTF8.GetBytes(baseCii.Replace("</r:SupplyChainTradeTransaction>", secondBadTax + "</r:SupplyChainTradeTransaction>"));
        var duplicateWithTax = Encoding.UTF8.GetBytes(baseCii.Replace("</r:CrossIndustryInvoice>", "<r:SupplyChainTradeTransaction>" + secondBadTax + "</r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>"));
        foreach (var duplicate in new[] { duplicateHeader, duplicateWithTax })
        {
            var result = FrenchVatCategory15Supplement.Check(duplicate);
            check(!result.Complete && result.Issues.Any(i => i.Rule == "BR-FR-15" && i.Severity == "error"),
                "Duplicate CII containers remain incomplete while retaining independently classified VAT errors");
        }
        var conflictingCii = cii.Replace("<a:TypeCode>VAT</a:TypeCode>", "<a:TypeCode>VAT</a:TypeCode><a:TypeCode>OTH</a:TypeCode>");
        var conflictingUbl = ubl.Replace("<cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme>",
            "<cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme><cac:TaxScheme><cbc:ID>OTH</cbc:ID></cac:TaxScheme>");
        foreach (var input in new[] { conflictingCii, conflictingUbl })
        {
            var xml = Encoding.UTF8.GetBytes(input);
            var facts = new FrenchVatCategory15Evidence(Convert.ToHexString(SHA256.HashData(xml)), new Dictionary<int, bool> { [0] = true, [1] = false, [2] = true });
            var result = FrenchVatCategory15Supplement.CheckWithEvidence(xml, facts);
            check(!result.Complete && !result.Issues.Any(i => i.Rule == "BR-FR-15" && i.Severity == "error"),
                "Evidence cannot override a conflicting explicit tax type");
        }
    }
}
