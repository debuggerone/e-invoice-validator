using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Published 1.4 line VAT category-specific rate rules.</summary>
public static class FrenchInvoice14LineVatRates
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
            const string basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
            const string fxExtended = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
            // The pinned 1.4 package does not register a Factur-X BASIC profile.
            if (isCii && profile == basic) return Incomplete();
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile is (fxExtended or basicWl))) return Incomplete();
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
                var taxes = isCii ? line.Elements(ram + "SpecifiedLineTradeSettlement").Elements(ram + "ApplicableTradeTax").Take(10001).ToArray()
                    : line.Elements(cac + "Item").Elements(cac + "ClassifiedTaxCategory").Take(10001).ToArray();
                if (taxes.Length > 10000) { complete = false; continue; }
                foreach (var tax in taxes.Take(10000))
                {
                    var rates = tax.Elements(isCii ? ram + "RateApplicablePercent" : cbc + "Percent").Take(10001).ToArray();
                    if (rates.Length > 10000) { complete = false; continue; }
                    foreach (var rate in rates.Take(10000))
                    {
                        if (rate.HasElements) complete = false;
                        else if (!ValidFrenchRateFormat(rate.Value))
                            Add("BR-FR-DEC-04_BT-152", "The invoice-line VAT rate has an invalid French 1.4 format.");
                    }
                    // BASIC-WL carries the French format assertion but not the
                    // nine EN16931 category-specific line-rate assertions.
                    if (profile == basicWl) continue;
                    // The pinned Factur-X EXTENDED stylesheet applies these
                    // category rules without the EN16931 VAT-type predicate.
                    if (profile != fxExtended)
                    {
                        if (!FrenchInvoice14VatScheme.TryClassify(tax, isCii, out var vat)) { complete = false; continue; }
                        if (!vat) continue;
                    }
                    var categories = tax.Elements(isCii ? ram + "CategoryCode" : cbc + "ID").Take(2).ToArray();
                    if (categories.Length != 1 || categories[0].HasElements) { complete = false; continue; }
                    var category = isCii ? categories[0].Value : categories[0].Value.Trim(' ', '\t', '\r', '\n');
                    var rule = category switch { "S" => "BR-S-05", "Z" => "BR-Z-05", "E" => "BR-E-05", "AE" => "BR-AE-05", "K" => "BR-IC-05", "G" => "BR-G-05", "O" => "BR-O-05", "L" => "BR-AF-05", "M" => "BR-AG-05", _ => null };
                    if (rule is null) continue;
                    if (category == "O")
                    {
                        if (rates.Length != 0) Add(rule, "A line outside VAT scope must not contain a VAT rate.");
                        continue;
                    }
                    if (rates.Length == 0) { Add(rule, "The VAT category requires an invoice-line VAT rate."); continue; }
                    if (rates.Length > 1 || rates[0].HasElements || !TrySign(rates[0].Value, out var sign)) { complete = false; continue; }
                    var valid = category switch
                    {
                        "S" => sign > 0,
                        "L" => isCii ? sign > 0 : sign >= 0,
                        "M" => sign >= 0,
                        _ => sign == 0
                    };
                    if (!valid) Add(rule, "The invoice-line VAT rate is incompatible with its category.");
                }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some line VAT categories or rates are ambiguous."));
            return new(complete, issues.AsReadOnly());
            void Add(string rule, string message)
            {
                if (issues.Count >= 999) { complete = false; return; }
                issues.Add(new Issue("france-invoice-1.4", "error", message, rule));
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    // Only the sign is needed. Avoid decimal rounding or overflow for valid
    // xs:decimal lexical values with more precision than System.Decimal.
    private static bool TrySign(string text, out int sign)
    {
        sign = 0;
        text = text.Trim(' ', '\t', '\r', '\n');
        if (text.Length is 0 or > 10000) return false;
        var negative = text[0] == '-';
        var start = text[0] is '+' or '-' ? 1 : 0;
        var digits = 0; var dots = 0; var nonzero = false;
        for (var index = start; index < text.Length; index++)
        {
            var c = text[index];
            if (c == '.') { if (++dots > 1) return false; }
            else if (c is >= '0' and <= '9') { digits++; nonzero |= c != '0'; }
            else return false;
        }
        if (digits == 0) return false;
        sign = nonzero ? negative ? -1 : 1 : 0;
        return true;
    }

    // Mirrors the published 1.4 XPath regex \d{1,4}(\.\d{1,2})?
    // and its four-digit total limit; zero is accepted by that executable rule.
    private static bool ValidFrenchRateFormat(string text)
    {
        text = text.Trim(' ', '\t', '\r', '\n');
        var whole = 0; var fractional = 0; var afterPoint = false;
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value == '.') { if (afterPoint) return false; afterPoint = true; continue; }
            if (Rune.GetUnicodeCategory(rune) != UnicodeCategory.DecimalDigitNumber) return false;
            if (afterPoint) fractional++; else whole++;
            if (whole + fractional > 4 || fractional > 2) return false;
        }
        return whole is >= 1 and <= 4 && (!afterPoint || fractional is >= 1 and <= 2);
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.4", "information", "Line VAT rates could not be assessed unambiguously.")]);
}
