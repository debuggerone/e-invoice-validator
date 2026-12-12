using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks VAT breakdown rate presence, zero VAT amounts and selected exemption-reason requirements.</summary>
public static class FrenchInvoice15VatCategoryBreakdownSupplement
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
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            var isUbl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!isCii && !isUbl) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            var profile = profiles[0].Value;
            if (profile != En && profile != Ctc && !(isCii && profile is (BasicWl or Basic or Fx))) return Incomplete();
            XElement[] breakdowns;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Length == 1 ? tx[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray() : [];
                if (settlements.Length != 1) return Incomplete();
                breakdowns = settlements[0].Elements(ram + "ApplicableTradeTax").Take(10001).ToArray();
            }
            else breakdowns = root.Elements(cac + "TaxTotal").Elements(cac + "TaxSubtotal").Take(10001).ToArray();
            if (breakdowns.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            void Add(XElement location, string rule, string message)
            {
                if (issues.Count >= 1000) { complete = false; return; }
                var position = (IXmlLineInfo)location;
                issues.Add(new Issue("france-invoice-1.5", "error", message, rule)
                {
                    Line = position.HasLineInfo() ? position.LineNumber : null,
                    Column = position.HasLineInfo() ? position.LinePosition : null
                });
            }
            foreach (var breakdown in breakdowns)
            {
                var categories = isCii ? [breakdown] : breakdown.Elements(cac + "TaxCategory").Take(2).ToArray();
                if (categories.Length != 1 || !FrenchInvoice15VatAssignment.TryIsVatTax(categories[0], isCii, out var isVat)) { complete = false; continue; }
                if (!isVat) continue;
                var codes = categories[0].Elements(isCii ? ram + "CategoryCode" : cbc + "ID").Take(2).ToArray();
                if (codes.Length != 1 || codes[0].HasElements || string.IsNullOrWhiteSpace(codes[0].Value)) { complete = false; continue; }
                var category = codes[0].Value;
                if (category != "O")
                {
                    var rates = categories[0].Elements(isCii ? ram + "RateApplicablePercent" : cbc + "Percent").Take(2).ToArray();
                    if (rates.Length > 1 || rates.Any(rate => rate.HasElements)) complete = false;
                    else if (rates.Length == 0 || string.IsNullOrWhiteSpace(rates[0].Value))
                        Add(breakdown, "BR-48", "A VAT breakdown requires a category rate unless it is outside the scope of VAT.");
                }
                var prefix = category switch { "Z" => "BR-Z-", "E" => "BR-E-", "AE" => "BR-AE-", "K" => "BR-IC-", "G" => "BR-G-", "O" => "BR-O-", _ => null };
                if (prefix is not null)
                {
                    var amounts = breakdown.Elements(isCii ? ram + "CalculatedAmount" : cbc + "TaxAmount").Take(2).ToArray();
                    if (amounts.Length > 1 || amounts.Any(amount => amount.HasElements)) complete = false;
                    else if (amounts.Length == 0) Add(breakdown, prefix + "09", "A zero-tax VAT breakdown must supply a zero VAT amount.");
                    else if (!FrenchInvoice15VatInclusiveSupplement.Number(amounts[0], 2, null, out var amount)) complete = false;
                    else if (amount != 0) Add(breakdown, prefix + "09", "The VAT breakdown amount must be zero for this VAT category.");
                }
                var reasonCodes = categories[0].Elements(isCii ? ram + "ExemptionReasonCode" : cbc + "TaxExemptionReasonCode").Take(2).ToArray();
                var reasons = categories[0].Elements(isCii ? ram + "ExemptionReason" : cbc + "TaxExemptionReason").Take(2).ToArray();
                var coreReasonRule = profile is En or Basic or BasicWl;
                var prohibitedReasonRule = category switch
                {
                    "S" when coreReasonRule => "BR-S-10",
                    "Z" when coreReasonRule => "BR-Z-10",
                    "L" when profile is En or Basic => "BR-IG-10",
                    "M" when profile is En or Basic or Ctc or Fx => "BR-IP-10",
                    _ => null
                };
                if (prohibitedReasonRule is not null)
                {
                    if (reasonCodes.Length > 0 || reasons.Length > 0) Add(breakdown, prohibitedReasonRule, "This VAT category must not supply an exemption reason.");
                }
                else if (category is "E" or "AE" or "K" or "G" or "O")
                {
                    var (text, code) = FrenchInvoice15VatExemptionMapping.ReasonPresence(reasons, reasonCodes, requireBoth: false);
                    if (category != "E" && profile == Ctc) complete = false;
                    else if (text is null || code is null) complete = false;
                    else if (!text.Value && !code.Value) Add(breakdown, prefix + "10", "This VAT breakdown requires an exemption reason or code.");
                    else if (category != "E") complete = false;
                }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "Some VAT breakdowns, exemption rule applicability or category-specific reason meanings could not be assessed unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.5", "information", "VAT category breakdowns could not be assessed.")]);
}
