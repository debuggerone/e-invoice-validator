// Maps selected source invoice addresses to their same-syntax flow 1 form.
using System.Xml.Linq;

namespace EInvoice.SDK.France;

/// <summary>Selected address transformations for a same-syntax flow 1 invoice extract.</summary>
/// <remarks>The returned XML is a partial mapping, not a complete or validated flow 1 document.</remarks>
public static class FrenchInvoice15AddressMapping
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    /// <summary>Applies MAP-10, MAP-11 and MAP-14 to selected UBL or CII invoice addresses.</summary>
    public static XElement Map(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var root = FrenchBoundedXml.Load(xml);
        if (root.Name == Cii + "CrossIndustryInvoice")
        {
            var transaction = One(root, Cii + "SupplyChainTradeTransaction");
            if (transaction is null) throw new InvalidDataException("Invoice transaction is missing.");
            var agreement = One(transaction, Ram + "ApplicableHeaderTradeAgreement");
            foreach (var name in new[] { "SellerTradeParty", "BuyerTradeParty" })
                MapCiiAddress(One(One(agreement, Ram + name), Ram + "PostalTradeAddress"), false);
            var headerDelivery = One(transaction, Ram + "ApplicableHeaderTradeDelivery");
            MapCiiAddress(One(One(headerDelivery, Ram + "ShipToTradeParty"), Ram + "PostalTradeAddress"), true);
            foreach (var line in transaction.Elements(Ram + "IncludedSupplyChainTradeLineItem"))
            {
                var party = One(One(line, Ram + "SpecifiedLineTradeDelivery"), Ram + "ShipToTradeParty");
                var address = One(party, Ram + "PostalTradeAddress");
                if (MapCiiAddress(address, true)) party!.Elements(Ram + "GlobalID").Remove();
            }
        }
        else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
            root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
        {
            foreach (var name in new[] { "AccountingSupplierParty", "AccountingCustomerParty" })
                MapUblAddress(One(One(One(root, Cac + name), Cac + "Party"), Cac + "PostalAddress"), false);
            var delivery = One(root, Cac + "Delivery");
            MapUblAddress(One(One(delivery, Cac + "DeliveryLocation"), Cac + "Address"), true);
            var lineName = root.Name.LocalName == "Invoice" ? Cac + "InvoiceLine" : Cac + "CreditNoteLine";
            foreach (var line in root.Elements(lineName))
            {
                var location = One(One(line, Cac + "Delivery"), Cac + "DeliveryLocation");
                if (MapUblAddress(One(location, Cac + "Address"), true)) location!.Elements(Cbc + "ID").Remove();
            }
        }
        else throw new InvalidDataException("Unsupported invoice syntax.");
        return root;
    }

    private static XElement? One(XElement? parent, XName name)
    {
        var values = parent?.Elements(name).Take(2).ToArray() ?? [];
        if (values.Length > 1) throw new InvalidDataException("Ambiguous invoice address field.");
        return values.SingleOrDefault();
    }

    private static bool MapUblAddress(XElement? address, bool delivery)
    {
        if (address is null) return false;
        var country = One(One(address, Cac + "Country"), Cbc + "IdentificationCode");
        var postcode = One(address, Cbc + "PostalZone");
        MapCountry(country, postcode);
        if (!delivery || country is null || string.IsNullOrWhiteSpace(country.Value)) return false;
        Fill(address, Cbc + "StreetName", [Cbc + "AdditionalStreetName", Cbc + "CityName", Cbc + "PostalZone", Cbc + "CountrySubentity", Cac + "AddressLine", Cac + "Country"]);
        Fill(address, Cbc + "CityName", [Cbc + "PostalZone", Cbc + "CountrySubentity", Cac + "AddressLine", Cac + "Country"]);
        Fill(address, Cbc + "PostalZone", [Cbc + "CountrySubentity", Cac + "AddressLine", Cac + "Country"]);
        return true;
    }

    private static bool MapCiiAddress(XElement? address, bool delivery)
    {
        if (address is null) return false;
        var country = One(address, Ram + "CountryID");
        var postcode = One(address, Ram + "PostcodeCode");
        MapCountry(country, postcode);
        if (!delivery || country is null || string.IsNullOrWhiteSpace(country.Value)) return false;
        Fill(address, Ram + "PostcodeCode", [Ram + "LineOne", Ram + "LineTwo", Ram + "LineThree", Ram + "CityName", Ram + "CountryID", Ram + "CountrySubDivisionName"]);
        Fill(address, Ram + "LineOne", [Ram + "LineTwo", Ram + "LineThree", Ram + "CityName", Ram + "CountryID", Ram + "CountrySubDivisionName"]);
        Fill(address, Ram + "CityName", [Ram + "CountryID", Ram + "CountrySubDivisionName"]);
        return true;
    }

    private static void MapCountry(XElement? country, XElement? postcode)
    {
        if (country?.HasElements == true || postcode?.HasElements == true) throw new InvalidDataException("Mixed address field content.");
        if (country is not null) country.Value = FrenchReporting15Mapping.MapCountry(country.Value, postcode?.Value) ?? country.Value;
    }

    private static void Fill(XElement address, XName name, XName[] following)
    {
        var element = One(address, name);
        if (element?.HasElements == true) throw new InvalidDataException("Mixed address field content.");
        if (element is not null)
        {
            if (string.IsNullOrWhiteSpace(element.Value)) element.Value = "-";
            return;
        }
        element = new XElement(name, "-");
        var next = address.Elements().FirstOrDefault(e => following.Contains(e.Name));
        if (next is null) address.Add(element); else next.AddBeforeSelf(element);
    }
}
