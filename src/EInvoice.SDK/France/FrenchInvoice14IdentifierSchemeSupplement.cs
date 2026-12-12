using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks published 1.4 scheme identifiers on mapped electronic and item identifiers.</summary>
public static class FrenchInvoice14IdentifierSchemeSupplement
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
            const string basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
            if (isCii && profile == "urn:factur-x.eu:1p0:basicwl") return new(true, []);
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile is (basic or "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"))) return Incomplete();
            XElement[] seller, buyer, standard, classification;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var agreement = tx.Elements(ram + "ApplicableHeaderTradeAgreement").Take(2).ToArray();
                if (tx.Length != 1 || agreement.Length > 1) return Incomplete();
                seller = agreement.Elements(ram + "SellerTradeParty").Elements(ram + "URIUniversalCommunication").Elements(ram + "URIID").Take(10001).ToArray();
                buyer = agreement.Elements(ram + "BuyerTradeParty").Elements(ram + "URIUniversalCommunication").Elements(ram + "URIID").Take(10001).ToArray();
                var products = tx[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Elements(ram + "SpecifiedTradeProduct");
                standard = products.Elements(ram + "GlobalID").Take(10001).ToArray();
                classification = products.Elements(ram + "DesignatedProductClassification").Elements(ram + "ClassCode").Take(10001).ToArray();
            }
            else
            {
                seller = root.Elements(cac + "AccountingSupplierParty").Elements(cac + "Party").Elements(cbc + "EndpointID").Take(10001).ToArray();
                buyer = root.Elements(cac + "AccountingCustomerParty").Elements(cac + "Party").Elements(cbc + "EndpointID").Take(10001).ToArray();
                var products = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Elements(cac + "Item");
                standard = products.Elements(cac + "StandardItemIdentification").Elements(cbc + "ID").Take(10001).ToArray();
                classification = products.Elements(cac + "CommodityClassification").Elements(cbc + "ItemClassificationCode").Take(10001).ToArray();
            }
            if (seller.Length > 10000 || buyer.Length > 10000 || standard.Length > 10000 || classification.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            void Require(IEnumerable<XElement> identifiers, string attribute, string rule)
            {
                foreach (var identifier in identifiers)
                {
                    if (identifier.HasElements) { complete = false; continue; }
                    if (!string.IsNullOrWhiteSpace((string?)identifier.Attribute(attribute))) continue;
                    if (issues.Count >= 1000) { complete = false; break; }
                    var location = (IXmlLineInfo)identifier;
                    issues.Add(new Issue("france-invoice-1.4", "error", "An identifier requires its scheme identifier.", rule)
                    {
                        Line = location.HasLineInfo() ? location.LineNumber : null,
                        Column = location.HasLineInfo() ? location.LinePosition : null
                    });
                }
            }
            Require(seller, "schemeID", "BR-62");
            Require(buyer, "schemeID", "BR-63");
            // BASIC excludes the item identification rules in the 1.4 matrix.
            if (profile != basic)
            {
                Require(standard, "schemeID", "BR-64");
                Require(classification, "listID", "BR-65");
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some identifier schemes could not be assessed unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Identifier schemes could not be assessed unambiguously.")]);
}
