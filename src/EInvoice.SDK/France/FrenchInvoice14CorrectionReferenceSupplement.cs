using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks published 1.4 corrective-invoice prior reference presence (BR-FR-CO-04).</summary>
public static class FrenchInvoice14CorrectionReferenceSupplement
{
    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            var isInvoice = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2");
            var isCredit = root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!isCii && !isInvoice && !isCredit) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            var profile = profiles[0].Value;
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile is ("urn:factur-x.eu:1p0:basicwl" or "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic" or "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"))) return Incomplete();
            var types = isCii ? root.Elements(cii + "ExchangedDocument").Elements(ram + "TypeCode").Take(2).ToArray() : root.Elements(cbc + (isInvoice ? "InvoiceTypeCode" : "CreditNoteTypeCode")).Take(2).ToArray();
            if (types.Length != 1 || types[0].HasElements || string.IsNullOrWhiteSpace(types[0].Value)) return Incomplete();
            if (types[0].Value is not ("384" or "471" or "472" or "473")) return new(true, []);
            XElement[] references;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (tx.Length != 1 || settlements.Length > 1) return Incomplete();
                references = settlements.Elements(ram + "InvoiceReferencedDocument").Take(10001).ToArray();
            }
            else references = root.Elements(cac + "BillingReference").Elements(cac + "InvoiceDocumentReference").Take(10001).ToArray();
            if (references.Length > 10000) return Incomplete();
            var known = new List<XElement>();
            var unknown = false;
            foreach (var reference in references)
            {
                var ids = reference.Elements(isCii ? ram + "IssuerAssignedID" : cbc + "ID").Take(2).ToArray();
                if (ids.Length > 1 || ids.Any(id => id.HasElements)) { unknown = true; continue; }
                if (ids.Length == 1 && !string.IsNullOrWhiteSpace(ids[0].Value)) known.Add(reference);
            }
            var issues = new List<Issue>();
            if (known.Count > 1 || (known.Count == 0 && !unknown))
                issues.Add(new Issue("france-invoice-1.4", "error", "A corrective invoice requires exactly one preceding invoice reference.", "BR-FR-CO-04"));
            if (known.Count == 1)
            {
                var wrappers = isCii ? known[0].Elements(ram + "FormattedIssueDateTime").Take(2).ToArray() : [known[0]];
                var dates = wrappers.Elements(isCii ? qdt + "DateTimeString" : cbc + "IssueDate").Take(2).ToArray();
                if (wrappers.Length > 1 || dates.Length > 1 || dates.Any(date => date.HasElements) ||
                    (isCii && wrappers.Any(wrapper => wrapper.Elements().Any(child => child.Name != qdt + "DateTimeString")))) unknown = true;
                else if (dates.Length == 0 || string.IsNullOrWhiteSpace(dates[0].Value))
                    issues.Add(new Issue("france-invoice-1.4", "error", "A corrective invoice requires the preceding invoice date.", "BR-FR-CO-04"));
            }
            if (unknown) issues.Add(new Issue("france-invoice-1.4", "information", "A corrective invoice reference could not be assessed unambiguously."));
            return new(!unknown, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Corrective invoice references could not be assessed unambiguously.")]);
}
