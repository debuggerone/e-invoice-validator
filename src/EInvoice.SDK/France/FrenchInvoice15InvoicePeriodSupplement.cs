using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks header invoicing period date presence and ordering (BR-CO-19 and BR-29).</summary>
public static class FrenchInvoice15InvoicePeriodSupplement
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
            XElement[] periods;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Length == 1 ? tx[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray() : [];
                if (settlements.Length != 1) return Incomplete();
                periods = settlements[0].Elements(ram + "BillingSpecifiedPeriod").Take(2).ToArray();
            }
            else periods = root.Elements(cac + "InvoicePeriod").Take(2).ToArray();
            if (periods.Length > 1) return Incomplete();
            if (periods.Length == 0) return new(true, []);
            var startFields = periods[0].Elements(isCii ? ram + "StartDateTime" : cbc + "StartDate").Take(2).ToArray();
            var endFields = periods[0].Elements(isCii ? ram + "EndDateTime" : cbc + "EndDate").Take(2).ToArray();
            if (startFields.Length == 0 && endFields.Length == 0)
            {
                // UBL also maps BT-8 to InvoicePeriod. The supplied 1.5 mapping
                // does not resolve whether a code-only aggregate uses BG-14;
                // the published 1.4 assertion explicitly permits that case.
                if (!isCii && periods[0].Elements(cbc + "DescriptionCode").Any()) return Incomplete();
                var position = (IXmlLineInfo)periods[0];
                return new(true, [new Issue("france-invoice-1.5", "error", "An invoice period requires a start or end date.", "BR-CO-19")
                {
                    Line = position.HasLineInfo() ? position.LineNumber : null,
                    Column = position.HasLineInfo() ? position.LinePosition : null
                }]);
            }
            bool Read(XName name, out DateOnly? date)
            {
                date = null;
                var fields = periods[0].Elements(name).Take(2).ToArray();
                if (fields.Length == 0) return true;
                if (fields.Length != 1) return false;
                var values = isCii ? fields[0].Elements().Take(2).ToArray() : fields;
                if (values.Length != 1) return false;
                if (isCii && values[0].Name != udt + "DateTimeString" && values[0].Name != udt + "DateTime") return false;
                DateOnly parsed;
                if (!(isCii ? FrenchInvoice15DateSupplement.TryReadCiiDateTime(values[0], out parsed) : FrenchInvoice15DateSupplement.TryReadUblDate(values[0], out parsed))) return false;
                date = parsed;
                return true;
            }
            if (!Read(isCii ? ram + "StartDateTime" : cbc + "StartDate", out var start) ||
                !Read(isCii ? ram + "EndDateTime" : cbc + "EndDate", out var end)) return Incomplete();
            if (start is null || end is null || end >= start) return new(true, []);
            var location = (IXmlLineInfo)periods[0];
            return new(true, [new Issue("france-invoice-1.5", "error", "The invoice period end date cannot precede its start date.", "BR-29")
            {
                Line = location.HasLineInfo() ? location.LineNumber : null,
                Column = location.HasLineInfo() ? location.LinePosition : null
            }]);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "The invoice period could not be assessed unambiguously.")]);
}
