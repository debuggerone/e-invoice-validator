using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;
using EInvoice.Validation;

namespace SmokeCases.France;

internal static class FrenchDeliveryAddressCases
{
    internal static void Run(Action<bool, string> check, LoadedRulePackage package)
    {
        const string ubl = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cac:Delivery><cac:DeliveryLocation><cac:Address><cbc:StreetName>Main</cbc:StreetName><cbc:CityName>Paris</cbc:CityName><cbc:PostalZone>75001</cbc:PostalZone><cac:Country><cbc:IdentificationCode>FR</cbc:IdentificationCode></cac:Country></cac:Address></cac:DeliveryLocation></cac:Delivery><cac:InvoiceLine><cbc:ID>L1</cbc:ID><cac:Delivery><cac:DeliveryLocation><cac:Address><cbc:CityName>Lyon</cbc:CityName><cbc:PostalZone>69001</cbc:PostalZone><cac:Country><cbc:IdentificationCode>FR</cbc:IdentificationCode></cac:Country></cac:Address></cac:DeliveryLocation></cac:Delivery></cac:InvoiceLine></Invoice>""";
        const string cii = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeDelivery><a:ShipToTradeParty><a:PostalTradeAddress><a:LineOne>Main</a:LineOne><a:CityName>Paris</a:CityName><a:PostcodeCode>75001</a:PostcodeCode><a:CountryID>FR</a:CountryID></a:PostalTradeAddress></a:ShipToTradeParty></a:ApplicableHeaderTradeDelivery><a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>L1</a:LineID></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeDelivery><a:ShipToTradeParty><a:PostalTradeAddress><a:CityName>Lyon</a:CityName><a:PostcodeCode>69001</a:PostcodeCode><a:CountryID>FR</a:CountryID></a:PostalTradeAddress></a:ShipToTradeParty></a:SpecifiedLineTradeDelivery></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var multiple = ubl.Replace("</cac:Delivery><cac:InvoiceLine>", "</cac:Delivery><cac:Delivery><cac:DeliveryLocation><cac:Address><cbc:StreetName>Second</cbc:StreetName><cbc:CityName>Lille</cbc:CityName><cbc:PostalZone>59000</cbc:PostalZone><cac:Country><cbc:IdentificationCode>FR</cbc:IdentificationCode></cac:Country></cac:Address></cac:DeliveryLocation></cac:Delivery><cac:InvoiceLine>");
        var multipleBytes = Encoding.UTF8.GetBytes(multiple);
        var multipleHash = Convert.ToHexString(SHA256.HashData(multipleBytes));
        var multipleContext = new FrenchBusinessContext15Evidence(new DateOnly(2027, 9, 1), "380", true, null, null, null, null, null, null, false, null, false, [])
        { DeliveryAddresses = [new(multipleHash, null, 1, true), new(multipleHash, null, 2, true), new(multipleHash, "L1", 1, true) { RequiresOwnAddress = true }] };
        var allOccurrences = FrenchDeliveryAddress15.Check(multipleBytes, multipleContext);
        var missingOccurrence = FrenchDeliveryAddress15.Check(multipleBytes, multipleContext with { DeliveryAddresses = [new(multipleHash, null, 1, true), new(multipleHash, "L1", 1, true) { RequiresOwnAddress = true }] });
        check(allOccurrences.Complete && allOccurrences.Issues.Count(i => i.Severity == "error") == 1 &&
            !missingOccurrence.Complete && missingOccurrence.Issues.Any(i => i.Severity == "error"),
            "French delivery checks require separately bound evidence for each header occurrence");
        var ambiguousLine = ubl.Replace("<cbc:CityName>Lyon</cbc:CityName>", "<cbc:CityName>Lyon</cbc:CityName><cbc:CityName>Other</cbc:CityName>");
        var ambiguousBytes = Encoding.UTF8.GetBytes(ambiguousLine);
        var ambiguousHash = Convert.ToHexString(SHA256.HashData(ambiguousBytes));
        var ambiguousContext = new FrenchBusinessContext15Evidence(new DateOnly(2027, 9, 1), "380", true, null, null, null, null, null, null, false, null, false, [])
        { DeliveryAddresses = [new(ambiguousHash, null, 1, true), new(ambiguousHash, "L1", 1, true) { RequiresOwnAddress = true }] };
        var ambiguousResult = FrenchDeliveryAddress15.Check(ambiguousBytes, ambiguousContext);
        check(!ambiguousResult.Complete && ambiguousResult.Issues.Any(i => i.Rule == "BR-FR-14" && i.Severity == "error"),
            "A known missing delivery field remains a violation beside a different ambiguous field");
        foreach (var input in new[] { ubl, cii })
        {
            var bytes = Encoding.UTF8.GetBytes(input);
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            var context = new FrenchBusinessContext15Evidence(new DateOnly(2027, 9, 1), "380", true, null, null, null, null, null, null, false, null, false, [])
            { DeliveryAddresses = [new(hash, null, 1, true), new(hash, "L1", 1, true) { RequiresOwnAddress = true }] };
            var checkedBoth = FrenchDeliveryAddress15.Check(bytes, context);
            var missingLine = FrenchDeliveryAddress15.Check(bytes, context with { DeliveryAddresses = [new(hash, null, 1, true)] });
            var wrongHash = FrenchDeliveryAddress15.Check(bytes, context with { DeliveryAddresses = [new(hash, null, 1, true), new(new string('0', 64), "L1", 1, true)] });
            var duplicate = FrenchDeliveryAddress15.Check(bytes, context with { DeliveryAddresses = [new(hash, null, 1, true), new(hash, "L1", 1, true) { RequiresOwnAddress = true }, new(hash, "L1", 1, false)] });
            var viaBusinessContext = FrenchBusinessContext15.Check(bytes, context with { DeliveryAddresses = [new(hash, "L1", 1, true) { RequiresOwnAddress = true }] });
            var lineViolationAndUnknown = FrenchDeliveryAddress15.Check(bytes, context with { DeliveryAddresses = [new(hash, "L1", 1, true) { RequiresOwnAddress = true }] });
            var result = new French15CompositeValidator(package).CheckInvoice(bytes, false, null, businessContext: context with { DeliveryAddresses = [new(hash, "L1", 1, true) { RequiresOwnAddress = true }] });
            check(checkedBoth.Complete && checkedBoth.Issues.Count(i => i.Rule == "BR-FR-14" && i.Severity == "error") == 1 &&
                !missingLine.Complete && !wrongHash.Complete && !duplicate.Complete && !duplicate.Issues.Any(i => i.Severity == "error") &&
                viaBusinessContext.Issues.Any(i => i.Rule == "BR-FR-14" && i.Severity == "error") &&
                !lineViolationAndUnknown.Complete && lineViolationAndUnknown.Issues.Any(i => i.Rule == "BR-FR-14" && i.Severity == "error") &&
                result.Outcome == "rejected" && result.Issues.Any(i => i.Rule == "BR-FR-14" && i.Severity == "error"),
                "French delivery checks bind each header and line and retain independent violations");
        }
    }
}
