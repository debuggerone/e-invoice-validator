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
        foreach (var input in new[]
        {
            cii.Replace("</r:ExchangedDocumentContext>", "</r:ExchangedDocumentContext><r:ExchangedDocumentContext/>"),
            cii.Replace("</r:ExchangedDocumentContext>", "<a:GuidelineSpecifiedDocumentContextParameter/></r:ExchangedDocumentContext>")
        })
        {
            var xml = Encoding.UTF8.GetBytes(input);
            var facts = new FrenchVatCategory15Evidence(Convert.ToHexString(SHA256.HashData(xml)),
                new Dictionary<int, bool> { [1] = true, [2] = true });
            var result = FrenchVatCategory15Supplement.CheckWithEvidence(xml, facts);
            check(!result.Complete && result.Issues.Count(i => i.Rule == "BR-FR-15" && i.Severity == "error") == 1,
                "Duplicate CII profile containers prevent evidence classification but preserve explicit VAT errors");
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
        DuplicateContainers(check, cii);
        IndexedGroups(check);
        RepeatedTypes(check, cii, ubl);
    }

    private static void DuplicateContainers(Action<bool, string> check, string cii)
    {
        const string unknownBad = "<a:ApplicableTradeTax><a:CategoryCode>BAD</a:CategoryCode></a:ApplicableTradeTax>";
        var secondSettlement = "<a:ApplicableHeaderTradeSettlement>" + unknownBad + "</a:ApplicableHeaderTradeSettlement>";
        var duplicateHeader = cii.Replace("</r:SupplyChainTradeTransaction>", secondSettlement + "</r:SupplyChainTradeTransaction>");
        var duplicateTransaction = cii.Replace("</r:CrossIndustryInvoice>", "<r:SupplyChainTradeTransaction>" + secondSettlement + "</r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>");
        var duplicateLine = cii.Replace("<a:ApplicableHeaderTradeSettlement>",
            "<a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeSettlement>" + unknownBad + "</a:SpecifiedLineTradeSettlement><a:SpecifiedLineTradeSettlement>" + unknownBad + "</a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem><a:ApplicableHeaderTradeSettlement>");
        foreach (var input in new[] { duplicateHeader, duplicateTransaction, duplicateLine })
        {
            var xml = Encoding.UTF8.GetBytes(input);
            var classifications = new Dictionary<int, bool> { [1] = false, [2] = true, [3] = true };
            if (input == duplicateLine) classifications[4] = false;
            var facts = new FrenchVatCategory15Evidence(Convert.ToHexString(SHA256.HashData(xml)), classifications);
            var vat = FrenchVatCategory15Supplement.CheckWithEvidence(xml, facts);
            var nonVatFacts = new Dictionary<int, bool>(classifications) { [3] = false };
            var nonVat = FrenchVatCategory15Supplement.CheckWithEvidence(xml, facts with { IsVatByTaxGroup = nonVatFacts });
            var stale = FrenchVatCategory15Supplement.CheckWithEvidence(xml, facts with { InputSha256 = new string('0', 64) });
            check(!vat.Complete && vat.Issues.Count(i => i.Rule == "BR-FR-15" && i.Severity == "error") == 2 &&
                  !nonVat.Complete && nonVat.Issues.Count(i => i.Rule == "BR-FR-15" && i.Severity == "error") == 1 &&
                  !stale.Complete && stale.Issues.Count(i => i.Rule == "BR-FR-15" && i.Severity == "error") == 1,
                "Duplicated CII containers remain incomplete but retain source-bound and explicit independent category errors");
        }
        var conflicting = Encoding.UTF8.GetBytes(duplicateHeader.Replace(unknownBad,
            "<a:ApplicableTradeTax><a:TypeCode>OTHER</a:TypeCode><a:TypeCode>VAT</a:TypeCode><a:CategoryCode>BAD</a:CategoryCode></a:ApplicableTradeTax>"));
        var conflictFacts = new FrenchVatCategory15Evidence(Convert.ToHexString(SHA256.HashData(conflicting)),
            new Dictionary<int, bool> { [1] = false, [2] = true, [3] = true });
        var conflict = FrenchVatCategory15Supplement.CheckWithEvidence(conflicting, conflictFacts);
        check(!conflict.Complete && conflict.Issues.Count(i => i.Rule == "BR-FR-15" && i.Severity == "error") == 1,
            "Duplicate-container evidence does not override conflicting explicit tax types or hide independent errors");
    }

    private static void IndexedGroups(Action<bool, string> check)
    {
        const string cii = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeSettlement><a:ApplicableTradeTax><a:CategoryCode>BAD</a:CategoryCode></a:ApplicableTradeTax><a:SpecifiedTradeAllowanceCharge><a:CategoryTradeTax><a:CategoryCode>BAD</a:CategoryCode></a:CategoryTradeTax></a:SpecifiedTradeAllowanceCharge></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem><a:ApplicableHeaderTradeSettlement><a:ApplicableTradeTax><a:TypeCode>VAT</a:TypeCode><a:CategoryCode>BAD</a:CategoryCode></a:ApplicableTradeTax><a:SpecifiedTradeAllowanceCharge><a:CategoryTradeTax><a:CategoryCode>BAD</a:CategoryCode></a:CategoryTradeTax></a:SpecifiedTradeAllowanceCharge></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        const string ubl = """<CreditNote xmlns="urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:CustomizationID>urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr</cbc:CustomizationID><cac:AllowanceCharge><cac:TaxCategory><cbc:ID>BAD</cbc:ID></cac:TaxCategory></cac:AllowanceCharge><cac:TaxTotal><cac:TaxSubtotal><cac:TaxCategory><cbc:ID>BAD</cbc:ID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal><cac:CreditNoteLine><cac:AllowanceCharge><cac:TaxCategory><cbc:ID>BAD</cbc:ID></cac:TaxCategory></cac:AllowanceCharge><cac:Item><cac:ClassifiedTaxCategory><cbc:ID>BAD</cbc:ID></cac:ClassifiedTaxCategory></cac:Item></cac:CreditNoteLine></CreditNote>""";
        foreach (var input in new[] { cii, ubl })
        {
            var xml = Encoding.UTF8.GetBytes(input);
            var facts = new FrenchVatCategory15Evidence(Convert.ToHexString(SHA256.HashData(xml)),
                new Dictionary<int, bool> { [1] = true, [2] = false, [3] = true });
            var result = FrenchVatCategory15Supplement.CheckWithEvidence(xml, facts);
            check(result.Complete && result.Issues.Count(i => i.Rule == "BR-FR-15" && i.Severity == "error") == 3,
                "Extended CII and UBL credit-note evidence follows the stable four-part tax-group order");
        }
    }

    private static void RepeatedTypes(Action<bool, string> check, string cii, string ubl)
    {
        var repeatedCii = cii.Replace("<a:ApplicableTradeTax><a:CategoryCode>BAD</a:CategoryCode></a:ApplicableTradeTax>",
            "<a:ApplicableTradeTax><a:TypeCode>VAT</a:TypeCode><a:TypeCode>VAT</a:TypeCode><a:CategoryCode>BAD</a:CategoryCode></a:ApplicableTradeTax>");
        var repeatedUbl = ubl.Replace("<cac:TaxCategory><cbc:ID>BAD</cbc:ID></cac:TaxCategory>",
            "<cac:TaxCategory><cbc:ID>BAD</cbc:ID><cac:TaxScheme><cbc:ID>VAT</cbc:ID><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory>");
        foreach (var input in new[] { repeatedCii, repeatedUbl })
        {
            var xml = Encoding.UTF8.GetBytes(input);
            var facts = new FrenchVatCategory15Evidence(Convert.ToHexString(SHA256.HashData(xml)),
                new Dictionary<int, bool> { [1] = true, [2] = true });
            var consistent = FrenchVatCategory15Supplement.CheckWithEvidence(xml, facts);
            var conflicting = FrenchVatCategory15Supplement.CheckWithEvidence(xml, facts with
                { IsVatByTaxGroup = new Dictionary<int, bool> { [1] = false, [2] = true } });
            check(consistent.Complete && consistent.Issues.Count(i => i.Rule == "BR-FR-15" && i.Severity == "error") == 2 &&
                  !conflicting.Complete && conflicting.Issues.Count(i => i.Rule == "BR-FR-15" && i.Severity == "error") == 1,
                "Repeated consistent tax types accept matching evidence but reject contradictory classification");
        }
    }
}
