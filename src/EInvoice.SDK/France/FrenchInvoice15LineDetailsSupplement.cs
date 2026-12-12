// Checks selected line period, item identifier and item attribute requirements.

using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks line periods, item identifier schemes and core-profile item attributes.</summary>
public static class FrenchInvoice15LineDetailsSupplement
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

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
            XElement[] profiles, periods, standardIds, classificationIds, attributes, invoiceLines;
            bool isCii;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                isCii = true;
                profiles = root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray();
                invoiceLines = root.Elements(cii + "SupplyChainTradeTransaction").Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
                var lines = invoiceLines;
                periods = lines.Elements(ram + "SpecifiedLineTradeSettlement").Elements(ram + "BillingSpecifiedPeriod").Take(10001).ToArray();
                var products = lines.Elements(ram + "SpecifiedTradeProduct");
                standardIds = products.Elements(ram + "GlobalID").Take(10001).ToArray();
                classificationIds = products.Elements(ram + "DesignatedProductClassification").Elements(ram + "ClassCode").Take(10001).ToArray();
                attributes = products.Elements(ram + "ApplicableProductCharacteristic").Take(10001).ToArray();
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                isCii = false;
                profiles = root.Elements(cbc + "CustomizationID").Take(2).ToArray();
                invoiceLines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
                var lines = invoiceLines;
                periods = lines.Elements(cac + "InvoicePeriod").Take(10001).ToArray();
                var products = lines.Elements(cac + "Item");
                standardIds = products.Elements(cac + "StandardItemIdentification").Elements(cbc + "ID").Take(10001).ToArray();
                classificationIds = products.Elements(cac + "CommodityClassification").Elements(cbc + "ItemClassificationCode").Take(10001).ToArray();
                attributes = products.Elements(cac + "AdditionalItemProperty").Take(10001).ToArray();
            }
            else return Incomplete();
            if (profiles.Length != 1 || profiles[0].HasElements ||
                (isCii ? profiles[0].Value is not (En or Basic or Ctc or Fx) : profiles[0].Value is not (En or Ctc)) ||
                periods.Length > 10000 || standardIds.Length > 10000 || classificationIds.Length > 10000 || attributes.Length > 10000 || invoiceLines.Length > 10000)
                return Incomplete();

            var complete = true;
            var issues = new List<Issue>();
            void Add(XElement element, string rule, string message)
            {
                var location = (IXmlLineInfo)element;
                issues.Add(new Issue("france-invoice-1.5", "error", message, rule)
                {
                    Line = location.HasLineInfo() ? location.LineNumber : null,
                    Column = location.HasLineInfo() ? location.LinePosition : null
                });
            }
            // The published 1.4 rule applies to EN 16931 and EXTENDED-CTC-FR lines.
            if (profiles[0].Value is En or Ctc)
            {
                foreach (var line in invoiceLines)
                {
                    var containers = line.Elements(isCii ? ram + "SpecifiedLineTradeSettlement" : cac + "Item").Take(2).ToArray();
                    if (containers.Length > 1) { complete = false; continue; }
                    var taxes = containers.Elements(isCii ? ram + "ApplicableTradeTax" : cac + "ClassifiedTaxCategory").Take(10001).ToArray();
                    if (taxes.Length > 10000) { complete = false; continue; }
                    var vat = new List<XElement>();
                    var unknown = false;
                    foreach (var tax in taxes)
                    {
                        if (!FrenchInvoice15VatAssignment.TryIsVatTax(tax, isCii, out var isVat)) unknown = true;
                        else if (isVat) vat.Add(tax);
                    }
                    if (unknown || vat.Count > 1) { complete = false; continue; }
                    var codes = vat.Elements(isCii ? ram + "CategoryCode" : cbc + "ID").Take(2).ToArray();
                    if (codes.Length > 1 || codes.Any(code => code.HasElements)) { complete = false; continue; }
                    if (codes.Length == 0 || string.IsNullOrWhiteSpace(codes[0].Value))
                    {
                        if (issues.Count >= 1000) { complete = false; break; }
                        Add(line, "BR-CO-04", "An invoice line requires an item VAT category code.");
                    }
                }
            }
            // BR-54 applies to the core and Factur-X BASIC profiles, not the extended profiles.
            if (profiles[0].Value is En or Basic)
            {
                foreach (var attribute in attributes)
                {
                    var names = attribute.Elements(isCii ? ram + "Description" : cbc + "Name").Take(2).ToArray();
                    var values = attribute.Elements(isCii ? ram + "Value" : cbc + "Value").Take(2).ToArray();
                    if (names.Length > 1 || values.Length > 1 || names.Any(x => x.HasElements) || values.Any(x => x.HasElements))
                    {
                        complete = false;
                        continue;
                    }
                    if (names.Length == 0 || values.Length == 0 || string.IsNullOrWhiteSpace(names[0].Value) || string.IsNullOrWhiteSpace(values[0].Value))
                    {
                        if (issues.Count >= 1000) { complete = false; break; }
                        Add(attribute, "BR-54", "An item attribute requires both a name and a text value.");
                    }
                }
            }
            // The core profiles prohibit a negative item net price (BT-146).
            if (profiles[0].Value is En or Basic)
            {
                foreach (var line in invoiceLines)
                {
                    var agreements = isCii ? line.Elements(ram + "SpecifiedLineTradeAgreement").Take(2).ToArray() : [line];
                    var prices = agreements.Elements(isCii ? ram + "NetPriceProductTradePrice" : cac + "Price").Take(2).ToArray();
                    var amounts = prices.Elements(isCii ? ram + "ChargeAmount" : cbc + "PriceAmount").Take(2).ToArray();
                    if (agreements.Length > 1 || prices.Length > 1 || amounts.Length > 1 || amounts.Any(a => a.HasElements)) { complete = false; continue; }
                    if (amounts.Length == 0) continue; // Presence is checked separately.
                    if (!decimal.TryParse(amounts[0].Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)) { complete = false; continue; }
                    if (amount < 0)
                    {
                        if (issues.Count >= 1000) { complete = false; break; }
                        Add(amounts[0], "BR-27", "The item net price must not be negative.");
                    }
                }
            }
            // BT-148 is the CII gross price or the base amount of the UBL price allowance.
            if (profiles[0].Value is En or Basic)
            {
                foreach (var line in invoiceLines)
                {
                    var agreements = isCii ? line.Elements(ram + "SpecifiedLineTradeAgreement").Take(2).ToArray() : [line];
                    var prices = agreements.Elements(isCii ? ram + "GrossPriceProductTradePrice" : cac + "Price").Take(2).ToArray();
                    var parents = isCii ? prices : prices.Elements(cac + "AllowanceCharge").Take(2).ToArray();
                    var amounts = parents.Elements(isCii ? ram + "ChargeAmount" : cbc + "BaseAmount").Take(2).ToArray();
                    if (agreements.Length > 1 || prices.Length > 1 || parents.Length > 1 || amounts.Length > 1 || amounts.Any(a => a.HasElements)) { complete = false; continue; }
                    if (amounts.Length == 0) continue;
                    if (!decimal.TryParse(amounts[0].Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)) { complete = false; continue; }
                    if (amount < 0)
                    {
                        if (issues.Count >= 1000) { complete = false; break; }
                        Add(amounts[0], "BR-28", "The item gross price must not be negative.");
                    }
                }
            }
            foreach (var period in periods)
            {
                var starts = period.Elements(isCii ? ram + "StartDateTime" : cbc + "StartDate").Take(2).ToArray();
                var ends = period.Elements(isCii ? ram + "EndDateTime" : cbc + "EndDate").Take(2).ToArray();
                if (starts.Length == 0 && ends.Length == 0)
                {
                    Add(period, "BR-CO-20", "A line period requires a start or end date.");
                    continue;
                }
                bool Read(XElement[] elements, out DateOnly? value)
                {
                    value = null;
                    if (elements.Length == 0) return true;
                    if (elements.Length != 1) return false;
                    var dates = isCii ? elements[0].Elements().Where(e => e.Name == udt + "DateTimeString" || e.Name == udt + "DateTime").Take(2).ToArray() : elements;
                    if (dates.Length != 1 || !(isCii ? FrenchInvoice15DateSupplement.TryReadCiiDateTime(dates[0], out var date)
                        : FrenchInvoice15DateSupplement.TryReadUblDate(dates[0], out date))) return false;
                    value = date;
                    return true;
                }
                var startOk = Read(starts, out var start);
                var endOk = Read(ends, out var end);
                if (!startOk || !endOk) { complete = false; continue; }
                if (start is not null && end is not null && end.Value < start.Value)
                    Add(period, "BR-30", "A line period end date cannot precede its start date.");
            }
            void CheckSchemes(IEnumerable<XElement> values, string attribute, string rule)
            {
                foreach (var value in values)
                {
                    if (value.HasElements) { complete = false; continue; }
                    if (string.IsNullOrWhiteSpace((string?)value.Attribute(attribute)))
                        Add(value, rule, "An item identifier requires a scheme identifier.");
                }
            }
            CheckSchemes(standardIds, "schemeID", "BR-64");
            CheckSchemes(classificationIds, "listID", "BR-65");
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "Some line details could not be checked unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "Line details could not be checked for this invoice.")]);
}
