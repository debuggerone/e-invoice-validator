using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks that the VAT tax point date and date code are not both supplied (BR-CO-03).</summary>
public static class FrenchInvoice15TaxPointSupplement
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
            XElement[] dates, codes;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Length == 1 ? tx[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray() : [];
                if (settlements.Length != 1) return Incomplete();
                var taxes = settlements[0].Elements(ram + "ApplicableTradeTax").Take(10001).ToArray();
                if (taxes.Length > 10000) return Incomplete();
                dates = taxes.Elements(ram + "TaxPointDate").Take(10001).ToArray();
                codes = taxes.Elements(ram + "DueDateTypeCode").Take(10001).ToArray();
            }
            else
            {
                dates = root.Elements(cbc + "TaxPointDate").Take(10001).ToArray();
                codes = root.Elements(cac + "InvoicePeriod").Elements(cbc + "DescriptionCode").Take(10001).ToArray();
            }
            if (dates.Length > 10000 || codes.Length > 10000) return Incomplete();
            var unknown = false;
            var hasDate = false;
            foreach (var date in dates)
            {
                var values = isCii ? date.Elements(udt + "DateString").Take(2).ToArray() : [date];
                if (values.Length != 1 || values[0].HasElements || string.IsNullOrWhiteSpace(values[0].Value)) { unknown = true; continue; }
                hasDate = true;
            }
            var hasCode = false;
            foreach (var code in codes)
            {
                if (code.HasElements || string.IsNullOrWhiteSpace(code.Value)) { unknown = true; continue; }
                hasCode = true;
            }
            if (hasDate && hasCode)
                return new(true, [new Issue("france-invoice-1.5", "error", "The VAT tax point date and date code cannot both be supplied.", "BR-CO-03")]);
            return unknown ? Incomplete() : new(true, []);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "The VAT tax point date and code could not be assessed unambiguously.")]);
}
