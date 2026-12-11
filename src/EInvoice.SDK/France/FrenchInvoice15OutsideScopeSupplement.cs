using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks core-profile exclusions associated with an out-of-scope VAT breakdown.</summary>
public static class FrenchInvoice15OutsideScopeSupplement
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string BasicWl = "urn:factur-x.eu:1p0:basicwl";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) return Incomplete();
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
            if (profile == Ctc || (isCii && profile == Fx)) return new(true, []);
            if (profile != En && !(isCii && profile is (BasicWl or Basic))) return Incomplete();
            XElement[] lines, adjustments, breakdowns;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Length == 1 ? tx[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray() : [];
                if (tx.Length != 1 || settlements.Length != 1) return Incomplete();
                lines = tx[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
                adjustments = settlements[0].Elements(ram + "SpecifiedTradeAllowanceCharge").Take(10001).ToArray();
                breakdowns = settlements[0].Elements(ram + "ApplicableTradeTax").Take(10001).ToArray();
            }
            else
            {
                lines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
                adjustments = root.Elements(cac + "AllowanceCharge").Take(10001).ToArray();
                var totals = root.Elements(cac + "TaxTotal").Where(t => t.Elements(cac + "TaxSubtotal").Any()).Take(2).ToArray();
                if (totals.Length > 1) return Incomplete();
                var subtotals = totals.Length == 1 ? totals[0].Elements(cac + "TaxSubtotal").Take(10001).ToArray() : [];
                if (subtotals.Length > 10000 || subtotals.Any(t => t.Elements(cac + "TaxCategory").Take(2).Count() != 1)) return Incomplete();
                breakdowns = subtotals.Elements(cac + "TaxCategory").ToArray();
            }
            if (lines.Length > 10000 || adjustments.Length > 10000 || breakdowns.Length > 10000) return Incomplete();
            var complete = true;
            bool? Category(XElement tax, out string? category)
            {
                category = null;
                if (!FrenchInvoice15VatAssignment.TryIsVatTax(tax, isCii, out var isVat)) return null;
                if (!isVat) return false;
                var codes = tax.Elements(isCii ? ram + "CategoryCode" : cbc + "ID").Take(2).ToArray();
                if (codes.Length != 1 || codes[0].HasElements || string.IsNullOrWhiteSpace(codes[0].Value)) return null;
                category = codes[0].Value;
                return true;
            }
            var hasO = false;
            var vatCount = 0;
            foreach (var tax in breakdowns)
            {
                var type = Category(tax, out var category);
                if (type is null) { complete = false; continue; }
                if (type == false) continue;
                vatCount++;
                if (category == "O") hasO = true;
            }
            var issues = new List<Issue>();
            if (hasO)
            {
                if (vatCount > 1) issues.Add(new Issue("france-invoice-1.5", "error", "An out-of-scope VAT breakdown cannot coexist with another VAT breakdown.", "BR-O-11"));
                var badLine = false;
                if (profile != BasicWl)
                foreach (var line in lines)
                {
                    var parents = line.Elements(isCii ? ram + "SpecifiedLineTradeSettlement" : cac + "Item").Take(2).ToArray();
                    if (parents.Length > 1) { complete = false; continue; }
                    if (parents.Length == 0) continue;
                    foreach (var tax in parents[0].Elements(isCii ? ram + "ApplicableTradeTax" : cac + "ClassifiedTaxCategory"))
                    {
                        var type = Category(tax, out var category);
                        if (type is null) complete = false;
                        else if (type == true && category != "O") badLine = true;
                    }
                }
                if (badLine) issues.Add(new Issue("france-invoice-1.5", "error", "An out-of-scope VAT breakdown cannot coexist with a line in another VAT category.", "BR-O-12"));
                var badAllowance = false;
                var badCharge = false;
                foreach (var adjustment in adjustments)
                {
                    var containers = isCii ? adjustment.Elements(ram + "ChargeIndicator").Take(2).ToArray() : [];
                    var flags = isCii ? containers.Length == 1 ? containers[0].Elements(udt + "Indicator").Take(2).ToArray() : [] : adjustment.Elements(cbc + "ChargeIndicator").Take(2).ToArray();
                    if (flags.Length != 1 || flags[0].HasElements || flags[0].Value.Trim() is not ("true" or "false" or "1" or "0")) { complete = false; continue; }
                    foreach (var tax in adjustment.Elements(isCii ? ram + "CategoryTradeTax" : cac + "TaxCategory"))
                    {
                        var type = Category(tax, out var category);
                        if (type is null) complete = false;
                        else if (type == true && category != "O")
                        {
                            if (flags[0].Value.Trim() is "true" or "1") badCharge = true;
                            else badAllowance = true;
                        }
                    }
                }
                if (badAllowance) issues.Add(new Issue("france-invoice-1.5", "error", "An out-of-scope VAT breakdown cannot coexist with an allowance in another VAT category.", "BR-O-13"));
                if (badCharge) issues.Add(new Issue("france-invoice-1.5", "error", "An out-of-scope VAT breakdown cannot coexist with a charge in another VAT category.", "BR-O-14"));
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "Some VAT categories or adjustment indicators could not be established unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.5", "information", "Out-of-scope VAT category exclusions could not be assessed.")]);
}
