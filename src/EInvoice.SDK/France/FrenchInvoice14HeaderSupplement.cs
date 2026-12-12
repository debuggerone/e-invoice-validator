using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks mandatory published 1.4 invoice header fields (BR-02 to BR-05).</summary>
public static class FrenchInvoice14HeaderSupplement
{
    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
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
            var issues = new List<Issue>();
            var complete = true;
            void Require(XElement[] fields, string rule, string message)
            {
                if (fields.Length > 1 || fields.Any(field => field.HasElements)) { complete = false; return; }
                if (fields.Length == 0 || string.IsNullOrWhiteSpace(fields[0].Value)) issues.Add(new Issue("france-invoice-1.4", "error", message, rule));
            }
            if (isCii)
            {
                var documents = root.Elements(cii + "ExchangedDocument").Take(2).ToArray();
                if (documents.Length > 1) complete = false;
                else
                {
                    Require(documents.Elements(ram + "ID").Take(2).ToArray(), "BR-02", "An invoice number is required.");
                    Require(documents.Elements(ram + "TypeCode").Take(2).ToArray(), "BR-04", "An invoice type code is required.");
                    var wrappers = documents.Elements(ram + "IssueDateTime").Take(2).ToArray();
                    if (wrappers.Length > 1) complete = false;
                    else
                    {
                        var values = wrappers.Elements().Take(2).ToArray();
                        if (values.Any(value => value.Name != udt + "DateTimeString" && value.Name != udt + "DateTime")) complete = false;
                        else Require(values, "BR-03", "An invoice issue date is required.");
                    }
                }
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = transactions.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (transactions.Length > 1 || settlements.Length > 1) complete = false;
                else Require(settlements.Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray(), "BR-05", "An invoice currency code is required.");
            }
            else
            {
                Require(root.Elements(cbc + "ID").Take(2).ToArray(), "BR-02", "An invoice number is required.");
                Require(root.Elements(cbc + "IssueDate").Take(2).ToArray(), "BR-03", "An invoice issue date is required.");
                Require(root.Elements(cbc + (isInvoice ? "InvoiceTypeCode" : "CreditNoteTypeCode")).Take(2).ToArray(), "BR-04", "An invoice type code is required.");
                Require(root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray(), "BR-05", "An invoice currency code is required.");
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some mandatory invoice header fields are ambiguous."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Invoice header fields could not be assessed unambiguously.")]);
}
