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
            var complete = true;
            IEnumerable<XElement> Children(IEnumerable<XElement> parents, XName name)
            {
                foreach (var parent in parents)
                {
                    var first = true;
                    foreach (var child in parent.Elements(name))
                    {
                        if (!first) complete = false;
                        first = false;
                        yield return child;
                    }
                }
            }

            IEnumerable<XElement> addresses;
            if (isCii)
            {
                if (!root.Elements(cii + "SupplyChainTradeTransaction").Any()) return Incomplete();
                var transactions = Children([root], cii + "SupplyChainTradeTransaction");
                var deliveries = Children(transactions, ram + "ApplicableHeaderTradeDelivery");
                var parties = Children(deliveries, ram + "ShipToTradeParty");
                addresses = Children(parties, ram + "PostalTradeAddress");
            }
            else
            {
                var deliveries = Children([root], cac + "Delivery");
                var locations = Children(deliveries, cac + "DeliveryLocation");
                addresses = Children(locations, cac + "Address");
            }

            // BR-57 applies to each mapped address. One delivery cannot supply another's country.
            var issues = new List<Issue>();
            var count = 0;
            foreach (var address in addresses)
            {
                if (++count > 10000 || issues.Count >= 999) { complete = false; break; }
                var parents = isCii ? new[] { address } : address.Elements(cac + "Country").Take(2).ToArray();
                var codes = parents.Elements(isCii ? ram + "CountryID" : cbc + "IdentificationCode").Take(2).ToArray();
                if (parents.Length > 1 || codes.Length > 1 || codes.Any(code => code.HasElements))
                {
                    complete = false;
                    continue;
                }
                if (codes.Length == 1 && !string.IsNullOrWhiteSpace(codes[0].Value)) continue;
                var location = (IXmlLineInfo)address;
                issues.Add(new Issue("france-invoice-1.4", "error", "A deliver-to address requires a country code.", "BR-57")
                {
                    Line = location.HasLineInfo() ? location.LineNumber : null,
                    Column = location.HasLineInfo() ? location.LinePosition : null
                });
            }
            if (!complete) issues.AddRange(Incomplete().Issues);
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "The deliver-to address country could not be assessed unambiguously.")]);
}
