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
            // The published BR-54 profile matrix differs from the French
            // BR-FR-27/28 rules, which also cover Factur-X extended fields.
            if (isCii && profile == "urn:factur-x.eu:1p0:basicwl") return new(true, []);
            var applyBr54 = profile is "urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
            if (!applyBr54 && !(isCii && profile is ("urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic" or "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"))) return Incomplete();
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
                var nameCodes = property.Elements(isCii ? ram + "TypeCode" : cbc + "NameCode").Take(2).ToArray();
                var values = property.Elements(isCii ? ram + "Value" : cbc + "Value").Take(2).ToArray();
                var measures = property.Elements(isCii ? ram + "ValueMeasure" : cbc + "ValueQuantity").Take(2).ToArray();
                void Add(string rule, string message)
                {
                    if (issues.Count >= 1000) { complete = false; return; }
                    var location = (IXmlLineInfo)property;
                    issues.Add(new Issue("france-invoice-1.4", "error", message, rule)
                    {
                        Line = location.HasLineInfo() ? location.LineNumber : null,
                        Column = location.HasLineInfo() ? location.LinePosition : null
                    });
                }
                var namesKnown = names.Length <= 1 && nameCodes.Length <= 1 && !names.Any(x => x.HasElements) && !nameCodes.Any(x => x.HasElements);
                var valuesKnown = values.Length <= 1 && measures.Length <= 1 && !values.Any(x => x.HasElements) && !measures.Any(x => x.HasElements);
                if (!namesKnown || !valuesKnown) complete = false;
                if (namesKnown)
                {
                    var hasName = names.Length == 1 && !string.IsNullOrWhiteSpace(names[0].Value);
                    var hasCode = nameCodes.Length == 1 && !string.IsNullOrWhiteSpace(nameCodes[0].Value);
                    if ((!hasName && !hasCode) || (names.Length == 1 && !hasName) || (nameCodes.Length == 1 && !hasCode))
                        Add("BR-FR-27", "An item attribute requires a name or code, and supplied names and codes must not be empty.");
                }
                if (valuesKnown)
                {
                    var hasText = values.Length == 1 && !string.IsNullOrWhiteSpace(values[0].Value);
                    var hasMeasure = measures.Length == 1 && !string.IsNullOrWhiteSpace(measures[0].Value);
                    if ((values.Length == 1 && measures.Length == 1) || hasText == hasMeasure || (hasMeasure && string.IsNullOrWhiteSpace((string?)measures[0].Attribute("unitCode"))))
                        Add("BR-FR-28", "An item attribute requires either a text value or a measured value with a unit.");
                }
                if (applyBr54 && namesKnown && valuesKnown &&
                    (names.Length == 0 || string.IsNullOrWhiteSpace(names[0].Value) || values.Length == 0 || string.IsNullOrWhiteSpace(values[0].Value)))
                    Add("BR-54", "An item attribute requires both a name and a text value.");
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some item attributes could not be assessed unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Item attributes could not be assessed unambiguously.")]);
}
