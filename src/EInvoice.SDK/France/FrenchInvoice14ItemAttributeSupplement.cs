using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks published 1.4 item attribute name and value presence (BR-54).</summary>
public static class FrenchInvoice14ItemAttributeSupplement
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
            // In the published 1.4 annex this rule applies to EN 16931 and CTC-FR,
            // while the Factur-X BASIC-WL, BASIC and EXTENDED columns exclude it.
            if (isCii && profile is ("urn:factur-x.eu:1p0:basicwl" or "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic" or "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended")) return new(true, []);
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr")) return Incomplete();
            XElement[] properties;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                if (tx.Length != 1) return Incomplete();
                properties = tx[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Elements(ram + "SpecifiedTradeProduct").Elements(ram + "ApplicableProductCharacteristic").Take(10001).ToArray();
            }
            else properties = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Elements(cac + "Item").Elements(cac + "AdditionalItemProperty").Take(10001).ToArray();
            if (properties.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            foreach (var property in properties)
            {
                var names = property.Elements(isCii ? ram + "Description" : cbc + "Name").Take(2).ToArray();
                var values = property.Elements(isCii ? ram + "Value" : cbc + "Value").Take(2).ToArray();
                if (names.Length > 1 || values.Length > 1 || names.Any(x => x.HasElements) || values.Any(x => x.HasElements)) { complete = false; continue; }
                if (names.Length == 1 && values.Length == 1 && !string.IsNullOrWhiteSpace(names[0].Value) && !string.IsNullOrWhiteSpace(values[0].Value)) continue;
                if (issues.Count >= 1000) { complete = false; break; }
                var location = (IXmlLineInfo)property;
                issues.Add(new Issue("france-invoice-1.4", "error", "An item attribute requires both a name and a text value.", "BR-54")
                {
                    Line = location.HasLineInfo() ? location.LineNumber : null,
                    Column = location.HasLineInfo() ? location.LinePosition : null
                });
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some item attributes could not be assessed unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Item attributes could not be assessed unambiguously.")]);
}
