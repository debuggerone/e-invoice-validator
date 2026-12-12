using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks published 1.4 AFL and AVV object identifier uniqueness at document and line level.</summary>
public static class FrenchInvoice14ObjectReferenceSupplement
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
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile is ("urn:factur-x.eu:1p0:basicwl" or "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic" or "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"))) return Incomplete();
            XElement[] headerReferences, lines;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var agreements = tx.Elements(ram + "ApplicableHeaderTradeAgreement").Take(2).ToArray();
                if (tx.Length != 1 || agreements.Length > 1) return Incomplete();
                headerReferences = agreements.Elements(ram + "AdditionalReferencedDocument").Take(10001).ToArray();
                lines = tx[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
            }
            else
            {
                headerReferences = root.Elements(cac + "AdditionalDocumentReference").Take(10001).ToArray();
                lines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
            }
            if (headerReferences.Length > 10000 || lines.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            void CheckScope(IEnumerable<XElement> candidates, string rule)
            {
                var references = candidates.Take(10001).ToArray();
                if (references.Length > 10000) { complete = false; return; }
                var counts = new Dictionary<string, int>(StringComparer.Ordinal) { ["AFL"] = 0, ["AVV"] = 0 };
                foreach (var reference in references)
                {
                    var types = reference.Elements(isCii ? ram + "TypeCode" : cbc + "DocumentTypeCode").Take(2).ToArray();
                    var ids = reference.Elements(isCii ? ram + "IssuerAssignedID" : cbc + "ID").Take(2).ToArray();
                    var schemes = isCii ? reference.Elements(ram + "ReferenceTypeCode").Take(2).ToArray() : [];
                    if (types.Length > 1 || ids.Length > 1 || schemes.Length > 1 || types.Any(x => x.HasElements) || ids.Any(x => x.HasElements) || schemes.Any(x => x.HasElements)) { complete = false; continue; }
                    var scheme = isCii ? schemes.SingleOrDefault()?.Value : (string?)ids.SingleOrDefault()?.Attribute("schemeID");
                    if (scheme is not ("AFL" or "AVV")) continue;
                    if (types.Length != 1 || string.IsNullOrWhiteSpace(types[0].Value)) { complete = false; continue; }
                    if (types[0].Value != "130") continue;
                    if (ids.Length == 0 || string.IsNullOrWhiteSpace(ids[0].Value)) { complete = false; continue; }
                    counts[scheme]++;
                }
                if (!counts.Values.Any(count => count > 1)) return;
                if (issues.Count >= 1000) { complete = false; return; }
                issues.Add(new Issue("france-invoice-1.4", "error", "An invoiced-object identifier scheme AFL or AVV appears more than once in the same scope.", rule));
            }
            CheckScope(headerReferences, "BR-FR-29");
            foreach (var line in lines)
            {
                if (isCii)
                {
                    var settlements = line.Elements(ram + "SpecifiedLineTradeSettlement").Take(2).ToArray();
                    if (settlements.Length > 1) { complete = false; continue; }
                    CheckScope(settlements.Elements(ram + "AdditionalReferencedDocument"), "BR-FR-30");
                }
                else CheckScope(line.Elements(cac + "DocumentReference"), "BR-FR-30");
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some invoiced-object references could not be classified unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Invoiced-object references could not be assessed unambiguously.")]);
}
