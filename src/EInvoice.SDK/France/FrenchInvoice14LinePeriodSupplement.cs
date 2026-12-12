using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks published 1.4 line period date presence and ordering.</summary>
public static class FrenchInvoice14LinePeriodSupplement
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
            // Published 1.4 excludes BASIC-WL and BASIC from these line rules.
            if (isCii && profile is ("urn:factur-x.eu:1p0:basicwl" or "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic")) return new(true, []);
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile == "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended")) return Incomplete();
            XElement[] periods;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                if (tx.Length != 1) return Incomplete();
                periods = tx[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Elements(ram + "SpecifiedLineTradeSettlement").Elements(ram + "BillingSpecifiedPeriod").Take(10001).ToArray();
            }
            else periods = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Elements(cac + "InvoicePeriod").Take(10001).ToArray();
            if (periods.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            foreach (var period in periods)
            {
                var starts = period.Elements(isCii ? ram + "StartDateTime" : cbc + "StartDate").Take(2).ToArray();
                var ends = period.Elements(isCii ? ram + "EndDateTime" : cbc + "EndDate").Take(2).ToArray();
                if (starts.Length == 0 && ends.Length == 0) { Add("BR-CO-20", "A line period requires a start or end date."); continue; }
                bool Read(XElement[] fields, out DateOnly? date)
                {
                    date = null;
                    if (fields.Length == 0) return true;
                    if (fields.Length != 1) return false;
                    var values = isCii ? fields[0].Elements().Take(2).ToArray() : fields;
                    if (values.Length != 1 || (isCii && values[0].Name != udt + "DateTimeString" && values[0].Name != udt + "DateTime")) return false;
                    DateOnly parsed;
                    if (!(isCii ? FrenchInvoice15DateSupplement.TryReadCiiDateTime(values[0], out parsed) : FrenchInvoice15DateSupplement.TryReadUblDate(values[0], out parsed))) return false;
                    date = parsed;
                    return true;
                }
                void Add(string rule, string message)
                {
                    if (issues.Count >= 1000) { complete = false; return; }
                    var location = (IXmlLineInfo)period;
                    issues.Add(new Issue("france-invoice-1.4", "error", message, rule)
                    {
                        Line = location.HasLineInfo() ? location.LineNumber : null,
                        Column = location.HasLineInfo() ? location.LinePosition : null
                    });
                }
                if (!Read(starts, out var start) || !Read(ends, out var end)) { complete = false; continue; }
                if (start is not null && end is not null && end < start) Add("BR-30", "A line period end date cannot precede its start date.");
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some line periods could not be assessed unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Invoice line periods could not be assessed unambiguously.")]);
}
