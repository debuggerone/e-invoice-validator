// Checks document-level allowance and charge totals in the French extended profile.

using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Reconciles extended-profile document allowance and charge totals.</summary>
public static class FrenchExtendedAdjustmentTotals15Supplement
{
    private const string Profile = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string FacturXProfile = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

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
            XElement[] profiles, parents, currencies, adjustments, logistics;
            XName allowanceTotal, chargeTotal, amountName;
            Func<XElement, XElement[]> indicators;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                var contexts = root.Elements(cii + "ExchangedDocumentContext").Take(2).ToArray();
                if (contexts.Length != 1) return Incomplete();
                var guidelines = contexts[0].Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Take(2).ToArray();
                if (guidelines.Length != 1) return Incomplete();
                profiles = guidelines[0].Elements(ram + "ID").Take(2).ToArray();
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                if (transactions.Length != 1) return Incomplete();
                var settlements = transactions[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (settlements.Length != 1) return Incomplete();
                var settlement = settlements[0];
                parents = settlement.Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Take(2).ToArray();
                currencies = settlement.Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
                adjustments = settlement.Elements(ram + "SpecifiedTradeAllowanceCharge").Take(10001).ToArray();
                logistics = settlement.Elements(ram + "SpecifiedLogisticsServiceCharge").Take(10001).ToArray();
                allowanceTotal = ram + "AllowanceTotalAmount"; chargeTotal = ram + "ChargeTotalAmount"; amountName = ram + "ActualAmount";
                indicators = item =>
                {
                    var wrappers = item.Elements(ram + "ChargeIndicator").Take(2).ToArray();
                    return wrappers.Length == 1 ? wrappers[0].Elements(udt + "Indicator").Take(2).ToArray() : [];
                };
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                profiles = root.Elements(cbc + "CustomizationID").Take(2).ToArray();
                parents = root.Elements(cac + "LegalMonetaryTotal").Take(2).ToArray();
                currencies = root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray();
                adjustments = root.Elements(cac + "AllowanceCharge").Take(10001).ToArray();
                logistics = [];
                allowanceTotal = cbc + "AllowanceTotalAmount"; chargeTotal = cbc + "ChargeTotalAmount"; amountName = cbc + "Amount";
                indicators = item => item.Elements(cbc + "ChargeIndicator").Take(2).ToArray();
            }
            else return Incomplete();
            if (profiles.Length != 1 || profiles[0].HasElements || string.IsNullOrWhiteSpace(profiles[0].Value)) return Incomplete();
            if (profiles[0].Value is not (Profile or FacturXProfile)) return new(true, []);
            if (profiles[0].Value == FacturXProfile && root.Name != cii + "CrossIndustryInvoice") return Incomplete();
            var rulePrefix = profiles[0].Value == FacturXProfile ? "BR-FXEXT-CO-" : "BR-FREXT-CO-";
            if (parents.Length != 1 || currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value) ||
                adjustments.Length > 10000 || logistics.Length > 10000) return Incomplete();
            var currency = currencies[0].Value;
            decimal? allowances = 0, charges = 0;
            var allowanceCount = 0; var chargeCount = 0;
            var knownAllowances = 0; var knownCharges = 0; var knownOrdinaryCharges = 0;
            foreach (var adjustment in adjustments)
            {
                var indicator = indicators(adjustment);
                var amounts = adjustment.Elements(amountName).Take(2).ToArray();
                if (indicator.Length != 1 || indicator[0].HasElements || indicator[0].Value is not ("true" or "1" or "false" or "0"))
                { allowances = charges = null; continue; }
                decimal value = 0;
                var valid = amounts.Length == 1 && Read(amounts[0], currency, out value);
                if (indicator[0].Value is "true" or "1") { charges = valid ? checked(charges + value) : null; chargeCount++; if (valid) { knownCharges++; knownOrdinaryCharges++; } }
                else { allowances = valid ? checked(allowances + value) : null; allowanceCount++; if (valid) knownAllowances++; }
            }
            foreach (var item in profiles[0].Value == FacturXProfile ? logistics : Array.Empty<XElement>())
            {
                var amounts = item.Elements(ram + "AppliedAmount").Take(2).ToArray();
                if (amounts.Length != 1 || !Read(amounts[0], currency, out var value)) charges = null;
                else { charges = checked(charges + value); knownCharges++; }
                chargeCount++;
            }
            var issues = new List<Issue>();
            var complete = true;
            void Compare(XName name, decimal? expected, int count, int knownCount, string rule)
            {
                var totals = parents[0].Elements(name).Take(2).ToArray();
                if (totals.Length == 0 && count > 0)
                {
                    if (knownCount == 0) { complete = false; return; }
                    // The CII package exempts the logistics-only missing-total case.
                    if (name == chargeTotal && logistics.Length > 0 && knownOrdinaryCharges == 0) { complete = false; return; }
                    issues.Add(new Issue("france-invoice-1.5", "error", "Document adjustments require their corresponding total.", rule));
                    if (expected is null) complete = false;
                    return;
                }
                if (expected is null) { complete = false; return; }
                if (totals.Length == 0 && count == 0) return;
                if (totals.Length != 1 || !Read(totals[0], currency, out var total)) { complete = false; return; }
                if (Math.Abs(checked(total - expected.Value)) > count * 0.01m)
                    issues.Add(new Issue("france-invoice-1.5", "error", "The document adjustment total differs from its components beyond the allowed tolerance.", rule));
            }
            Compare(allowanceTotal, allowances, allowanceCount, knownAllowances, rulePrefix + "11");
            Compare(chargeTotal, charges, chargeCount, knownCharges, rulePrefix + "12");
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "Document adjustment totals could not be reconciled unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException) { return Incomplete(); }
    }

    private static bool Read(XElement element, string currency, out decimal amount)
    {
        amount = 0;
        var declared = (string?)element.Attribute("currencyID");
        var text = element.Value;
        var point = text.IndexOf('.');
        return !element.HasElements && (declared is null || declared == currency) &&
            (point < 0 || text.Length - point - 1 <= 2) && FrenchCdar15Supplement.ValidAmount(text) &&
            decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount);
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "Extended document adjustment totals could not be reconciled unambiguously.")]);
}
