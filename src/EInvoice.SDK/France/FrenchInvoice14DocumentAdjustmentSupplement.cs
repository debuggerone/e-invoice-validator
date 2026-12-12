using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks published 1.4 document allowance and charge amount, VAT category and reason presence.</summary>
public static class FrenchInvoice14DocumentAdjustmentSupplement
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
            const string en = "urn:cen.eu:en16931:2017";
            const string ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
            const string fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
            const string basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
            const string basicWl = "urn:factur-x.eu:1p0:basicwl";
            // The published 1.4 BASIC-WL column excludes these adjustment rules.
            if (isCii && profile == basicWl) return new(true, []);
            if (profile is not (en or ctc) && !(isCii && profile is (basic or fx))) return Incomplete();
            XElement[] adjustments;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Length == 1 ? tx[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray() : [];
                if (settlements.Length != 1) return Incomplete();
                adjustments = settlements[0].Elements(ram + "SpecifiedTradeAllowanceCharge").Take(10001).ToArray();
            }
            else adjustments = root.Elements(cac + "AllowanceCharge").Take(10001).ToArray();
            if (adjustments.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            foreach (var adjustment in adjustments)
            {
                var flags = isCii ? adjustment.Elements(ram + "ChargeIndicator").Take(2).ToArray() : [adjustment];
                var values = flags.Elements(isCii ? udt + "Indicator" : cbc + "ChargeIndicator").Take(2).ToArray();
                if (flags.Length != 1 || values.Length != 1 || values[0].HasElements || values[0].Value.Trim() is not ("true" or "false" or "1" or "0")) { complete = false; continue; }
                var charge = values[0].Value.Trim() is "true" or "1";
                var amounts = adjustment.Elements(isCii ? ram + "ActualAmount" : cbc + "Amount").Take(2).ToArray();
                if (amounts.Length > 1 || amounts.Any(x => x.HasElements)) complete = false;
                else if (amounts.Length == 0 || string.IsNullOrWhiteSpace(amounts[0].Value))
                {
                    if (issues.Count >= 1000) { complete = false; break; }
                    var amountLocation = (IXmlLineInfo)adjustment;
                    issues.Add(new Issue("france-invoice-1.4", "error", charge ? "A document charge requires an amount." : "A document allowance requires an amount.", charge ? "BR-36" : "BR-31")
                    {
                        Line = amountLocation.HasLineInfo() ? amountLocation.LineNumber : null,
                        Column = amountLocation.HasLineInfo() ? amountLocation.LinePosition : null
                    });
                }
                var taxes = adjustment.Elements(isCii ? ram + "CategoryTradeTax" : cac + "TaxCategory").Take(10001).ToArray();
                if (taxes.Length > 10000) { complete = false; continue; }
                var vat = new List<XElement>();
                var unknownTax = false;
                foreach (var tax in taxes)
                {
                    if (!FrenchInvoice15VatAssignment.TryIsVatTax(tax, isCii, out var isVat)) unknownTax = true;
                    else if (isVat) vat.Add(tax);
                }
                if (unknownTax || vat.Count > 1) complete = false;
                else
                {
                    var categories = vat.Elements(isCii ? ram + "CategoryCode" : cbc + "ID").Take(2).ToArray();
                    if (categories.Length > 1 || categories.Any(x => x.HasElements)) complete = false;
                    else if (categories.Length == 0 || string.IsNullOrWhiteSpace(categories[0].Value))
                    {
                        if (issues.Count >= 1000) { complete = false; break; }
                        var categoryLocation = (IXmlLineInfo)adjustment;
                        issues.Add(new Issue("france-invoice-1.4", "error", charge ? "A document charge requires a VAT category code." : "A document allowance requires a VAT category code.", charge ? "BR-37" : "BR-32")
                        {
                            Line = categoryLocation.HasLineInfo() ? categoryLocation.LineNumber : null,
                            Column = categoryLocation.HasLineInfo() ? categoryLocation.LinePosition : null
                        });
                    }
                }
                var texts = adjustment.Elements(isCii ? ram + "Reason" : cbc + "AllowanceChargeReason").Take(2).ToArray();
                var codes = adjustment.Elements(isCii ? ram + "ReasonCode" : cbc + "AllowanceChargeReasonCode").Take(2).ToArray();
                if (texts.Length > 1 || codes.Length > 1 || texts.Any(x => x.HasElements) || codes.Any(x => x.HasElements)) { complete = false; continue; }
                if (texts.Any(x => !string.IsNullOrWhiteSpace(x.Value)) || codes.Any(x => !string.IsNullOrWhiteSpace(x.Value))) continue;
                if (issues.Count >= 1000) { complete = false; break; }
                var location = (IXmlLineInfo)adjustment;
                issues.Add(new Issue("france-invoice-1.4", "error", charge ? "A document charge requires a reason or reason code." : "A document allowance requires a reason or reason code.", charge ? (isCii && profile == ctc ? "BR-FREXT-BR-38" : isCii && profile == fx ? "BR-FXEXT-BR-38" : "BR-38") : "BR-33")
                {
                    Line = location.HasLineInfo() ? location.LineNumber : null,
                    Column = location.HasLineInfo() ? location.LinePosition : null
                });
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some document adjustment reasons could not be assessed unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Document adjustment reasons could not be assessed unambiguously.")]);
}
