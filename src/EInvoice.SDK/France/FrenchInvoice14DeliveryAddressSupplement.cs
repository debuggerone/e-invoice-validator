using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks published 1.4 header deliver-to address countries (BR-57).</summary>
public static class FrenchInvoice14DeliveryAddressSupplement
{
    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            var isUbl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!isCii && !isUbl) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            var profile = profiles[0].Value;
            // The published 1.4 BASIC-WL profile excludes this rule.
            if (isCii && profile == "urn:factur-x.eu:1p0:basicwl") return new(true, []);
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile is ("urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic" or "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"))) return Incomplete();
            XElement[] addresses;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                if (tx.Length != 1) return Incomplete();
                var delivery = tx[0].Elements(ram + "ApplicableHeaderTradeDelivery").Take(2).ToArray();
                var parties = delivery.Elements(ram + "ShipToTradeParty").Take(2).ToArray();
                if (delivery.Length > 1 || parties.Length > 1) return Incomplete();
                addresses = parties.Elements(ram + "PostalTradeAddress").Take(2).ToArray();
            }
            else
            {
                var deliveries = root.Elements(cac + "Delivery").Take(2).ToArray();
                var locations = deliveries.Elements(cac + "DeliveryLocation").Take(2).ToArray();
                if (deliveries.Length > 1 || locations.Length > 1) return Incomplete();
                addresses = locations.Elements(cac + "Address").Take(2).ToArray();
            }
            if (addresses.Length > 1) return Incomplete();
            if (addresses.Length == 0) return new(true, []);
            var countries = isCii ? addresses[0].Elements(ram + "CountryID").Take(2).ToArray() : addresses[0].Elements(cac + "Country").Take(2).ToArray();
            if (!isCii)
            {
                if (countries.Length > 1) return Incomplete();
                countries = countries.Elements(cbc + "IdentificationCode").Take(2).ToArray();
            }
            if (countries.Length > 1 || countries.Any(c => c.HasElements)) return Incomplete();
            if (countries.Length == 1 && !string.IsNullOrWhiteSpace(countries[0].Value)) return new(true, []);
            var location = (IXmlLineInfo)addresses[0];
            return new(true, [new Issue("france-invoice-1.4", "error", "A deliver-to address requires a country code.", "BR-57")
            {
                Line = location.HasLineInfo() ? location.LineNumber : null,
                Column = location.HasLineInfo() ? location.LinePosition : null
            }]);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "The deliver-to address country could not be assessed unambiguously.")]);
}
