using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Published 1.4 invoice-line net amount lexical and decimal-place rules.</summary>
public static class FrenchInvoice14LineNetFormat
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
            if (!isCii && root.Name != XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") && root.Name != XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2")) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            const string en = "urn:cen.eu:en16931:2017";
            const string ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
            const string extended = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
            const string basicWl = "urn:factur-x.eu:1p0:basicwl";
            if (profiles[0].Value is not (en or ctc) && !(isCii && profiles[0].Value is (extended or basicWl))) return Incomplete();
            XElement[] lines;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                if (tx.Length != 1) return Incomplete();
                lines = tx[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
            }
            else lines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
            if (lines.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            foreach (var line in lines)
            {
                var values = (isCii ? line.Elements(ram + "SpecifiedLineTradeSettlement").Elements(ram + "SpecifiedTradeSettlementLineMonetarySummation").Elements(ram + "LineTotalAmount") : line.Elements(cbc + "LineExtensionAmount")).Take(10001).ToArray();
                if (values.Length > 10000) { complete = false; continue; }
                if (values.Length > 1) complete = false;
                foreach (var value in values.Take(10000))
                {
                    if (value.HasElements) { complete = false; continue; }
                    if (!ValidFrenchAmount(value.Value)) Add("BR-FR-DEC-01_BT-131", "The invoice-line net amount has an invalid French 1.4 format.");
                    if (values.Length == 1 && profiles[0].Value != basicWl)
                    {
                        // BR-DEC-23 uses the untrimmed source string after the
                        // decimal point, unlike the French normalized rule.
                        var dot = value.Value.IndexOf('.');
                        if (dot >= 0 && value.Value[(dot + 1)..].EnumerateRunes().Skip(2).Any())
                            Add("BR-DEC-23", "An invoice-line net amount may have at most two decimal places.");
                    }
                }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some line-net amount values are ambiguous."));
            return new(complete, issues.AsReadOnly());
            void Add(string rule, string message)
            {
                if (issues.Count >= 999) { complete = false; return; }
                issues.Add(new Issue("france-invoice-1.4", "error", message, rule));
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static bool ValidFrenchAmount(string value)
    {
        value = value.Trim(' ', '\t', '\r', '\n');
        var whole = 0; var fraction = 0; var dot = false; var first = true; var sign = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            if (first && rune.Value == '-') { sign = 1; first = false; continue; }
            first = false;
            if (rune.Value == '.') { if (dot) return false; dot = true; continue; }
            if (Rune.GetUnicodeCategory(rune) != UnicodeCategory.DecimalDigitNumber) return false;
            if (dot) fraction++; else whole++;
            if (whole + fraction + sign > 19 || fraction > 2) return false;
        }
        return whole > 0 && (!dot || fraction > 0);
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.4", "information", "Line-net amount formats could not be assessed unambiguously.")]);
}
