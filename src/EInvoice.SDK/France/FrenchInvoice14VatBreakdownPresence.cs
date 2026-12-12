using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks mandatory published 1.4 VAT breakdown fields.</summary>
public static class FrenchInvoice14VatBreakdownPresence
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
            // The published 1.4 BASIC-WL column excludes BR-45 to BR-48 and BR-CO-18.
            if (isCii && profile == "urn:factur-x.eu:1p0:basicwl") return new(true, []);
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile is ("urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic" or "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"))) return Incomplete();
            XElement[] breakdowns;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (tx.Length > 1 || settlements.Length > 1) return Incomplete();
                breakdowns = settlements.Elements(ram + "ApplicableTradeTax").Take(10001).ToArray();
            }
            else breakdowns = root.Elements(cac + "TaxTotal").Elements(cac + "TaxSubtotal").Take(10001).ToArray();
            if (breakdowns.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            var unknownTax = false;
            var vatCount = 0;
            foreach (var breakdown in breakdowns)
            {
                var categories = isCii ? [breakdown] : breakdown.Elements(cac + "TaxCategory").Take(2).ToArray();
                if (categories.Length != 1 || !FrenchInvoice14VatScheme.TryClassify(categories[0], isCii, out var isVat)) { complete = false; unknownTax = true; continue; }
                if (!isVat) continue;
                vatCount++;
                void Require(XElement parent, XName field, string rule, string message)
                {
                    var values = parent.Elements(field).Take(2).ToArray();
                    if (values.Length > 1 || values.Any(value => value.HasElements)) { complete = false; return; }
                    if (values.Length == 1 && !string.IsNullOrWhiteSpace(values[0].Value)) return;
                    if (issues.Count >= 1000) { complete = false; return; }
                    var location = (IXmlLineInfo)breakdown;
                    issues.Add(new Issue("france-invoice-1.4", "error", message, rule)
                    {
                        Line = location.HasLineInfo() ? location.LineNumber : null,
                        Column = location.HasLineInfo() ? location.LinePosition : null
                    });
                }
                Require(breakdown, isCii ? ram + "BasisAmount" : cbc + "TaxableAmount", "BR-45", "A VAT breakdown requires a taxable amount.");
                Require(breakdown, isCii ? ram + "CalculatedAmount" : cbc + "TaxAmount", "BR-46", "A VAT breakdown requires a tax amount.");
                Require(categories[0], isCii ? ram + "CategoryCode" : cbc + "ID", "BR-47", "A VAT breakdown requires a category code.");
                var codes = categories[0].Elements(isCii ? ram + "CategoryCode" : cbc + "ID").Take(2).ToArray();
                if (codes.Length != 1 || codes[0].HasElements || string.IsNullOrWhiteSpace(codes[0].Value)) complete = false;
                else
                {
                    // BR-48 normalizes UBL category whitespace; the CII
                    // assertion compares the category text literally.
                    var category = isCii ? codes[0].Value : codes[0].Value.Trim(' ', '\t', '\r', '\n');
                    if (category != "O") Require(categories[0], isCii ? ram + "RateApplicablePercent" : cbc + "Percent", "BR-48", "A VAT breakdown requires a category rate unless it is outside the scope of VAT.");
                    var reasonRule = category switch
                    {
                        "E" => "BR-E-10", "AE" => "BR-AE-10", "O" => "BR-O-10",
                        "G" => "BR-G-10", "K" => "BR-IC-10", _ => null
                    };
                    // The published CII EXTENDED-CTC-FR stylesheet disables
                    // BR-O-10; the corresponding UBL and other profiles retain it.
                    if (isCii && profile == "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr" && category == "O") reasonRule = null;
                    if (reasonRule is not null)
                    {
                        var reasons = categories[0].Elements(isCii ? ram + "ExemptionReason" : cbc + "TaxExemptionReason").Take(2).ToArray();
                        var reasonCodes = categories[0].Elements(isCii ? ram + "ExemptionReasonCode" : cbc + "TaxExemptionReasonCode").Take(2).ToArray();
                        if (reasons.Length > 1 || reasonCodes.Length > 1 || reasons.Concat(reasonCodes).Any(value => value.HasElements)) complete = false;
                        else if (reasons.Length == 0 && reasonCodes.Length == 0)
                        {
                            if (issues.Count >= 1000) complete = false;
                            else issues.Add(new Issue("france-invoice-1.4", "error", "This VAT category requires an exemption reason or reason code.", reasonRule));
                        }
                        else if (!reasons.Concat(reasonCodes).Any(value => !string.IsNullOrWhiteSpace(value.Value)))
                        {
                            // Official XSLT checks node existence. An empty node
                            // does not establish a meaningful reason for callers.
                            complete = false;
                        }
                    }
                }
            }
            if (vatCount == 0 && !unknownTax) issues.Add(new Issue("france-invoice-1.4", "error", "At least one VAT breakdown is required.", "BR-CO-18"));
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some VAT breakdowns could not be assessed unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "VAT breakdowns could not be assessed unambiguously.")]);
}
