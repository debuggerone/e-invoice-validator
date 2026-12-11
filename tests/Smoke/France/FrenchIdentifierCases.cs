using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchIdentifierCases
{
    internal static void Run(Action<bool, string> check)
    {
        const string ubl = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:ID>GOOD-1</cbc:ID><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cbc:InvoiceTypeCode>381</cbc:InvoiceTypeCode><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>bad id</cbc:ID></cac:InvoiceDocumentReference></cac:BillingReference><cac:InvoiceLine><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>123456789012345678901234567890123456</cbc:ID></cac:InvoiceDocumentReference></cac:BillingReference></cac:InvoiceLine></Invoice>""";
        const string cii = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocument><a:ID>GOOD-1</a:ID><a:TypeCode>380</a:TypeCode><a:TypeCode>381</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:InvoiceReferencedDocument><a:IssuerAssignedID>bad id</a:IssuerAssignedID></a:InvoiceReferencedDocument></a:ApplicableHeaderTradeSettlement><a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeSettlement><a:InvoiceReferencedDocument><a:IssuerAssignedID>123456789012345678901234567890123456</a:IssuerAssignedID></a:InvoiceReferencedDocument></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        foreach (var xml in new[] { ubl, cii })
        {
            var result = FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(xml));
            check(!result.Complete && result.Issues.Any(i => i.Rule == "BR-FR-01" && i.Severity == "error") &&
                result.Issues.Any(i => i.Rule == "BR-FR-02" && i.Severity == "error"),
                "French invoice identifiers retain header and line violations alongside unrelated identity ambiguity");
        }
        var ublTypes = ubl.Replace("<cbc:ID>bad id</cbc:ID>", "<cbc:ID>GOOD-1</cbc:ID><cbc:DocumentStatusCode>GROUP</cbc:DocumentStatusCode><cbc:DocumentTypeCode>999</cbc:DocumentTypeCode>")
            .Replace("<cbc:ID>123456789012345678901234567890123456</cbc:ID>", "<cbc:ID>GOOD-1</cbc:ID><cbc:DocumentStatusCode>GROUP</cbc:DocumentStatusCode><cbc:DocumentTypeCode>999</cbc:DocumentTypeCode>");
        var ublTypesResult = FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(ublTypes));
        check(!ublTypesResult.Complete && ublTypesResult.Issues.Count(i => i.Rule == "BR-FR-04" && i.Severity == "error") == 1,
            "Header preceding document type is checked while self-referential line group metadata is excluded");
        var ciiTypes = cii.Replace("<a:IssuerAssignedID>bad id</a:IssuerAssignedID>", "<a:IssuerAssignedID>bad id</a:IssuerAssignedID><a:TypeCode>999</a:TypeCode>")
            .Replace("<a:IssuerAssignedID>123456789012345678901234567890123456</a:IssuerAssignedID>", "<a:IssuerAssignedID>PRIOR</a:IssuerAssignedID><a:TypeCode>998</a:TypeCode>");
        var ciiTypesResult = FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(ciiTypes));
        check(!ciiTypesResult.Complete && ciiTypesResult.Issues.Count(i => i.Rule == "BR-FR-04" && i.Severity == "error") == 2,
            "CII header and line preceding document type violations survive ambiguous current type");
        var ambiguousType = ublTypes.Replace("<cbc:DocumentTypeCode>999</cbc:DocumentTypeCode>", "<cbc:DocumentTypeCode>999</cbc:DocumentTypeCode><cbc:DocumentTypeCode>380</cbc:DocumentTypeCode>");
        var ambiguousTypeResult = FrenchInvoice15DocumentTypeRules.Check(Encoding.UTF8.GetBytes(ambiguousType));
        check(!ambiguousTypeResult.Complete && !ambiguousTypeResult.Issues.Any(i => i.Rule == "BR-FR-04"),
            "Duplicate type codes remain incomplete without selecting one");
        var ambiguous = ubl.Replace("<cbc:ID>bad id</cbc:ID>", "<cbc:ID>bad id</cbc:ID><cbc:ID>valid</cbc:ID>");
        var ambiguousResult = FrenchInvoice15IdentifierRules.Check(Encoding.UTF8.GetBytes(ambiguous));
        check(!ambiguousResult.Complete && ambiguousResult.Issues.Any(i => i.Rule == "BR-FR-01") && !ambiguousResult.Issues.Any(i => i.Rule == "BR-FR-02"),
            "Ambiguous reference IDs remain incomplete without suppressing a separate line finding");
        var mixed = ubl.Replace("<cbc:ID>bad id</cbc:ID>", "<cbc:ID>bad<cbc:ID>nested</cbc:ID></cbc:ID>");
        var mixedResult = FrenchInvoice15IdentifierRules.Check(Encoding.UTF8.GetBytes(mixed));
        check(!mixedResult.Complete && mixedResult.Issues.Any(i => i.Rule == "BR-FR-01") && !mixedResult.Issues.Any(i => i.Rule == "BR-FR-02"),
            "Mixed identifier content is inconclusive while another identifier remains assessable");
        var valid = ubl.Replace("bad id", "ABC_1-2+3/4").Replace("123456789012345678901234567890123456", new string('A', 35));
        var validResult = FrenchInvoice15IdentifierRules.Check(Encoding.UTF8.GetBytes(valid));
        check(validResult.Complete && validResult.Issues.Count == 0, "French invoice identifier boundaries and allowed characters are accepted");
    }
}
