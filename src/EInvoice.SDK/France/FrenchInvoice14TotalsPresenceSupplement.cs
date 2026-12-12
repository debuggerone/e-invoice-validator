using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks mandatory published 1.4 invoice monetary totals (BR-12 to BR-15).</summary>
public static class FrenchInvoice14TotalsPresenceSupplement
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
            const string basicWl = "urn:factur-x.eu:1p0:basicwl";
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile is (basicWl or "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic" or "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"))) return Incomplete();
            XElement[] totals;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (tx.Length > 1 || settlements.Length > 1) return Incomplete();
                totals = settlements.Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Take(2).ToArray();
            }
            else totals = root.Elements(cac + "LegalMonetaryTotal").Take(2).ToArray();
            if (totals.Length > 1) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            void Require(XName field, string rule, string message)
            {
                var values = totals.Elements(field).Take(2).ToArray();
                if (values.Length > 1 || values.Any(value => value.HasElements)) { complete = false; return; }
                if (values.Length == 0 || string.IsNullOrWhiteSpace(values[0].Value)) issues.Add(new Issue("france-invoice-1.4", "error", message, rule));
            }
            // BASIC-WL does not require the sum of line amounts in 1.4.
            if (profile != basicWl) Require(isCii ? ram + "LineTotalAmount" : cbc + "LineExtensionAmount", "BR-12", "The sum of invoice line net amounts is required.");
            Require(isCii ? ram + "TaxBasisTotalAmount" : cbc + "TaxExclusiveAmount", "BR-13", "The invoice total without VAT is required.");
            Require(isCii ? ram + "GrandTotalAmount" : cbc + "TaxInclusiveAmount", "BR-14", "The invoice total with VAT is required.");
            Require(isCii ? ram + "DuePayableAmount" : cbc + "PayableAmount", "BR-15", "The payable amount is required.");
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some mandatory invoice totals are ambiguous."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Invoice totals could not be assessed unambiguously.")]);
}
