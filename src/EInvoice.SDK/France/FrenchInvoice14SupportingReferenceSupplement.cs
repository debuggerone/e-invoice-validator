using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks published 1.4 supporting-document reference identifiers (BR-52).</summary>
public static class FrenchInvoice14SupportingReferenceSupplement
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
            // The 1.4 profile matrix applies BR-52 only to the extended profiles.
            if (profile == "urn:cen.eu:en16931:2017" || (isCii && profile is ("urn:factur-x.eu:1p0:basicwl" or "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic"))) return new(true, []);
            if (profile != "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr" &&
                !(isCii && profile == "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended")) return Incomplete();
            XElement[] documents;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var agreements = tx.Length == 1 ? tx[0].Elements(ram + "ApplicableHeaderTradeAgreement").Take(2).ToArray() : [];
                if (agreements.Length != 1) return Incomplete();
                documents = agreements[0].Elements(ram + "AdditionalReferencedDocument").Take(10001).ToArray();
            }
            else documents = root.Elements(cac + "AdditionalDocumentReference").Take(10001).ToArray();
            if (documents.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            foreach (var document in documents)
            {
                var types = document.Elements(isCii ? ram + "TypeCode" : cbc + "DocumentTypeCode").Take(2).ToArray();
                if (types.Length > 1 || types.Any(t => t.HasElements)) { complete = false; continue; }
                var type = types.SingleOrDefault()?.Value.Trim();
                if (isCii && string.IsNullOrWhiteSpace(type)) { complete = false; continue; }
                if (isCii && type != "916") continue;
                if (!isCii && type is "130" or "50") continue;
                if (!isCii && type is not null and not "916") { complete = false; continue; }
                var ids = document.Elements(isCii ? ram + "IssuerAssignedID" : cbc + "ID").Take(2).ToArray();
                if (ids.Length > 1 || ids.Any(id => id.HasElements)) { complete = false; continue; }
                if (ids.Length == 1 && !string.IsNullOrWhiteSpace(ids[0].Value)) continue;
                if (issues.Count >= 1000) { complete = false; break; }
                var location = (IXmlLineInfo)document;
                issues.Add(new Issue("france-invoice-1.4", "error", "A supporting document requires a reference identifier.", "BR-52")
                {
                    Line = location.HasLineInfo() ? location.LineNumber : null,
                    Column = location.HasLineInfo() ? location.LinePosition : null
                });
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some supporting-document references could not be classified unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Supporting-document references could not be assessed unambiguously.")]);
}
