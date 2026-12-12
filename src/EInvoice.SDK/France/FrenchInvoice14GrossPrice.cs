using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Published 1.4 checks for optional invoice-line gross unit prices.</summary>
public static class FrenchInvoice14GrossPrice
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
            var profile = profiles[0].Value;
            const string fxExtended = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
            const string fxBasicWl = "urn:factur-x.eu:1p0:basicwl";
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") && !(isCii && profile is (fxExtended or fxBasicWl))) return Incomplete();
            var processes = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "BusinessProcessSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "ProfileID").Take(2).ToArray();
            bool? bidirectional = processes.Length > 1 || processes.Any(p => p.HasElements) ? null : processes.Length == 0 ? false : processes[0].Value.Trim(' ', '\t', '\r', '\n') is "S9" or "B9" or "M9";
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
                var amounts = isCii ? line.Elements(ram + "SpecifiedLineTradeAgreement").Elements(ram + "GrossPriceProductTradePrice").Elements(ram + "ChargeAmount").Take(10001).ToArray()
                    : line.Elements(cac + "Price").Elements(cac + "AllowanceCharge").Elements(cbc + "BaseAmount").Take(10001).ToArray();
                if (amounts.Length > 10000) { complete = false; continue; }
                var unknownNumber = false; var anyNonnegative = false;
                foreach (var amount in amounts.Take(10000))
                {
                    if (amount.HasElements) { complete = false; unknownNumber = true; continue; }
                    var value = amount.Value.Trim(' ', '\t', '\r', '\n');
                    var unsigned = ValidFrenchFormat(value, false);
                    var signed = ValidFrenchFormat(value, true);
                    // UBL's French assertion explicitly ignores an empty base amount.
                    if (!isCii && value.Length == 0) { complete = false; unknownNumber = true; continue; }
                    if (!signed || (!unsigned && bidirectional == false)) Add("BR-FR-DEC-03_BT-148", "The gross price has an invalid French 1.4 format.");
                    else if (!unsigned && bidirectional is null) complete = false;
                    if (!TrySign(value, out var sign)) { complete = false; unknownNumber = true; }
                    else if (sign >= 0) anyNonnegative = true;
                }
                // The published BR-28 general comparison is true when any
                // gross amount is nonnegative; malformed numbers remain unknown.
                if (profile != fxExtended && profile != fxBasicWl && amounts.Length > 0 && !anyNonnegative)
                {
                    if (unknownNumber) complete = false;
                    else Add("BR-28", "The invoice-line gross unit price must not be negative.");
                }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some gross prices or their billing context are ambiguous."));
            return new(complete, issues.AsReadOnly());
            void Add(string rule, string message)
            {
                if (issues.Count >= 999) { complete = false; return; }
                issues.Add(new Issue("france-invoice-1.4", "error", message, rule));
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    internal static bool ValidFrenchFormat(string value, bool allowNegative)
    {
        var whole = 0; var fraction = 0; var dot = false; var first = true; var sign = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            if (first && rune.Value == '-' && allowNegative) { sign = 1; first = false; continue; }
            first = false;
            if (rune.Value == '.') { if (dot) return false; dot = true; continue; }
            if (Rune.GetUnicodeCategory(rune) != UnicodeCategory.DecimalDigitNumber) return false;
            if (dot) fraction++; else whole++;
            if (whole + fraction + sign > 19 || fraction > 6) return false;
        }
        return whole > 0 && (!dot || fraction > 0);
    }

    internal static bool TrySign(string value, out int sign)
    {
        sign = 0;
        if (value.Length is 0 or > 10000) return false;
        var negative = value[0] == '-';
        var start = value[0] is '+' or '-' ? 1 : 0;
        var digits = 0; var dots = 0; var nonzero = false;
        for (var index = start; index < value.Length; index++)
        {
            var c = value[index];
            if (c == '.') { if (++dots > 1) return false; }
            else if (c is >= '0' and <= '9') { digits++; nonzero |= c != '0'; }
            else return false;
        }
        if (digits == 0) return false;
        sign = nonzero ? negative ? -1 : 1 : 0;
        return true;
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.4", "information", "Gross unit prices could not be assessed unambiguously.")]);
}
