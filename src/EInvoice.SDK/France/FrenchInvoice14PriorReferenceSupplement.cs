using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks published 1.4 preceding invoice references (BR-55).</summary>
public static class FrenchInvoice14PriorReferenceSupplement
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
            var isUbl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                        root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!isCii && !isUbl) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            var profile = profiles[0].Value;
            // BR-55 is not applicable to the 1.4 BASIC-WL profile.
            if (isCii && profile == "urn:factur-x.eu:1p0:basicwl") return new(true, []);
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile is ("urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic" or "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"))) return Incomplete();
            XElement[] references;
            if (isCii)
            {
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = transactions.Length == 1 ? transactions[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray() : [];
                if (settlements.Length != 1) return Incomplete();
                references = settlements[0].Elements(ram + "InvoiceReferencedDocument").Take(10001).ToArray();
            }
            else references = root.Elements(cac + "BillingReference").Take(10001).ToArray();
            if (references.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            foreach (var reference in references)
            {
                // BG-3 maps to BillingReference; its invoice-reference wrapper may itself be absent.
                var parents = isCii ? [reference] : reference.Elements(cac + "InvoiceDocumentReference").Take(2).ToArray();
                if (parents.Length > 1) { complete = false; continue; }
                var ids = parents.Elements(isCii ? ram + "IssuerAssignedID" : cbc + "ID").Take(2).ToArray();
                if (ids.Length > 1 || ids.Any(id => id.HasElements)) { complete = false; continue; }
                if (ids.Length == 1 && !string.IsNullOrWhiteSpace(ids[0].Value)) continue;
                if (issues.Count >= 1000) { complete = false; break; }
                var location = (IXmlLineInfo)reference;
                issues.Add(new Issue("france-invoice-1.4", "error", "A preceding invoice reference requires its invoice identifier.", "BR-55")
                {
                    Line = location.HasLineInfo() ? location.LineNumber : null,
                    Column = location.HasLineInfo() ? location.LinePosition : null
                });
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some preceding invoice identifiers could not be assessed unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Preceding invoice references could not be assessed unambiguously.")]);
}
