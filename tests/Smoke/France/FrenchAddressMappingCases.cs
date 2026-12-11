using System.Text;
using System.Xml.Linq;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchAddressMappingCases
{
    internal static void Run(Action<bool, string> check)
    {
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        const string ubl = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cac:AccountingSupplierParty><cac:Party><cac:PostalAddress><cbc:PostalZone>97300</cbc:PostalZone><cac:Country><cbc:IdentificationCode>FR</cbc:IdentificationCode></cac:Country></cac:PostalAddress></cac:Party></cac:AccountingSupplierParty><cac:Delivery><cac:DeliveryLocation><cac:Address><cbc:AdditionalStreetName>Second</cbc:AdditionalStreetName><cac:Country><cbc:IdentificationCode>GP</cbc:IdentificationCode></cac:Country></cac:Address></cac:DeliveryLocation></cac:Delivery><cac:InvoiceLine><cac:Delivery><cac:DeliveryLocation><cbc:ID schemeID="0088">123</cbc:ID><cac:Address><cbc:PostalZone>97600</cbc:PostalZone><cac:Country><cbc:IdentificationCode>FR</cbc:IdentificationCode></cac:Country></cac:Address></cac:DeliveryLocation></cac:Delivery></cac:InvoiceLine></Invoice>""";
        var mapped = FrenchInvoice15AddressMapping.Map(Encoding.UTF8.GetBytes(ubl));
        var seller = mapped.Element(cac + "AccountingSupplierParty")!.Element(cac + "Party")!.Element(cac + "PostalAddress")!;
        var header = mapped.Element(cac + "Delivery")!.Element(cac + "DeliveryLocation")!.Element(cac + "Address")!;
        var location = mapped.Element(cac + "InvoiceLine")!.Element(cac + "Delivery")!.Element(cac + "DeliveryLocation")!;
        var line = location.Element(cac + "Address")!;
        check((string?)seller.Element(cac + "Country")!.Element(cbc + "IdentificationCode") == "GF" &&
            (string?)header.Element(cac + "Country")!.Element(cbc + "IdentificationCode") == "FR" &&
            (string?)header.Element(cbc + "StreetName") == "-" && (string?)header.Element(cbc + "CityName") == "-" &&
            (string?)header.Element(cbc + "PostalZone") == "-" && (string?)header.Element(cbc + "AdditionalStreetName") == "Second" &&
            header.Elements().First().Name == cbc + "StreetName" && location.Element(cbc + "ID") is null &&
            (string?)line.Element(cac + "Country")!.Element(cbc + "IdentificationCode") == "YT" && (string?)line.Element(cbc + "PostalZone") == "97600",
            "Flow 1 UBL maps delivery placeholders, country codes and line location ID");
        const string cii = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:SpecifiedLineTradeDelivery><a:ShipToTradeParty><a:ID>local</a:ID><a:GlobalID schemeID="0088">123</a:GlobalID><a:PostalTradeAddress><a:LineTwo>Second</a:LineTwo><a:CountryID>MQ</a:CountryID></a:PostalTradeAddress></a:ShipToTradeParty></a:SpecifiedLineTradeDelivery></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        XNamespace r = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace a = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        var ciiRoot = FrenchInvoice15AddressMapping.Map(Encoding.UTF8.GetBytes(cii));
        var party = ciiRoot.Element(r + "SupplyChainTradeTransaction")!.Element(a + "IncludedSupplyChainTradeLineItem")!.Element(a + "SpecifiedLineTradeDelivery")!.Element(a + "ShipToTradeParty")!;
        var address = party.Element(a + "PostalTradeAddress")!;
        check(party.Element(a + "GlobalID") is null && (string?)party.Element(a + "ID") == "local" &&
            (string?)address.Element(a + "PostcodeCode") == "-" && (string?)address.Element(a + "LineOne") == "-" &&
            (string?)address.Element(a + "CityName") == "-" && (string?)address.Element(a + "LineTwo") == "Second" &&
            (string?)address.Element(a + "CountryID") == "FR" && address.Elements().First().Name == a + "PostcodeCode",
            "Flow 1 CII maps line delivery while retaining its local identifier and second address line");
        var failed = false;
        try { FrenchInvoice15AddressMapping.Map(Encoding.UTF8.GetBytes(ubl.Replace("<cbc:PostalZone>97600</cbc:PostalZone>", "<cbc:PostalZone>97600</cbc:PostalZone><cbc:PostalZone>97300</cbc:PostalZone>"))); }
        catch (InvalidDataException) { failed = true; }
        check(failed, "Repeated source address fields cannot be mapped ambiguously");
        var noCountry = FrenchInvoice15AddressMapping.Map(Encoding.UTF8.GetBytes(cii.Replace("<a:CountryID>MQ</a:CountryID>", "")));
        var untouched = noCountry.Descendants(a + "ShipToTradeParty").Single();
        check(untouched.Element(a + "GlobalID") is not null && untouched.Descendants(a + "PostcodeCode").Count() == 0,
            "A delivery without a country does not trigger address mapping");
    }
}
