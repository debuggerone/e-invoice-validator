// Reconciles standard-profile document totals and document-currency VAT totals.

using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks selected French invoice total calculations in CII and UBL.</summary>
public static class FrenchInvoice15TotalsSupplement
{
    private const string Standard = "urn:cen.eu:en16931:2017";
    private const string Basic = "urn:factur-x.eu:1p0:basicwl";
    private const string Extended = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string FacturXExtended = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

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
            XElement[] profiles, currencies, parents, lines, adjustments, logistics, taxGroups, taxTotals;
            XName lineTotal, allowanceTotal, chargeTotal, netTotal, grossTotal;
            Func<XElement, XElement[]> lineAmount, adjustmentAmount, indicators, taxAmounts, taxTypes;
            bool isCii;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                isCii = true;
                var contexts = root.Elements(cii + "ExchangedDocumentContext").Take(2).ToArray();
                if (contexts.Length != 1) return Incomplete();
                var guidelines = contexts[0].Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Take(2).ToArray();
                if (guidelines.Length != 1) return Incomplete();
                profiles = guidelines[0].Elements(ram + "ID").Take(2).ToArray();
                var txs = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                if (txs.Length != 1) return Incomplete();
                var settlements = txs[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (settlements.Length != 1) return Incomplete();
                var settlement = settlements[0];
                currencies = settlement.Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
                parents = settlement.Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Take(2).ToArray();
                lines = txs[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
                adjustments = settlement.Elements(ram + "SpecifiedTradeAllowanceCharge").Take(10001).ToArray();
                logistics = settlement.Elements(ram + "SpecifiedLogisticsServiceCharge").Take(10001).ToArray();
                taxGroups = settlement.Elements(ram + "ApplicableTradeTax").Take(10001).ToArray();
                taxTotals = parents.Elements(ram + "TaxTotalAmount").Take(10001).ToArray();
                lineTotal = ram + "LineTotalAmount"; allowanceTotal = ram + "AllowanceTotalAmount"; chargeTotal = ram + "ChargeTotalAmount";
                netTotal = ram + "TaxBasisTotalAmount"; grossTotal = ram + "GrandTotalAmount";
                lineAmount = l =>
                {
                    var lineSettlements = l.Elements(ram + "SpecifiedLineTradeSettlement").Take(2).ToArray();
                    if (lineSettlements.Length != 1) return [];
                    var sums = lineSettlements[0].Elements(ram + "SpecifiedTradeSettlementLineMonetarySummation").Take(2).ToArray();
                    return sums.Length == 1 ? sums[0].Elements(ram + "LineTotalAmount").Take(2).ToArray() : [];
                };
                adjustmentAmount = a => a.Elements(ram + "ActualAmount").Take(2).ToArray();
                indicators = a =>
                {
                    var wrappers = a.Elements(ram + "ChargeIndicator").Take(2).ToArray();
                    return wrappers.Length == 1 ? wrappers[0].Elements(udt + "Indicator").Take(2).ToArray() : [];
                };
                taxAmounts = t => t.Elements(ram + "CalculatedAmount").Take(2).ToArray();
                taxTypes = t => t.Elements(ram + "TypeCode").Take(2).ToArray();
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                isCii = false;
                profiles = root.Elements(cbc + "CustomizationID").Take(2).ToArray();
                currencies = root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray();
                parents = root.Elements(cac + "LegalMonetaryTotal").Take(2).ToArray();
                lines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
                adjustments = root.Elements(cac + "AllowanceCharge").Take(10001).ToArray();
                logistics = [];
                taxGroups = root.Elements(cac + "TaxTotal").Take(10001).ToArray();
                taxTotals = taxGroups.Elements(cbc + "TaxAmount").Take(10001).ToArray();
                lineTotal = cbc + "LineExtensionAmount"; allowanceTotal = cbc + "AllowanceTotalAmount"; chargeTotal = cbc + "ChargeTotalAmount";
                netTotal = cbc + "TaxExclusiveAmount"; grossTotal = cbc + "TaxInclusiveAmount";
                lineAmount = l => l.Elements(cbc + "LineExtensionAmount").Take(2).ToArray();
                adjustmentAmount = a => a.Elements(cbc + "Amount").Take(2).ToArray();
                indicators = a => a.Elements(cbc + "ChargeIndicator").Take(2).ToArray();
                taxAmounts = t => t.Elements(cbc + "TaxAmount").Take(2).ToArray();
                taxTypes = t =>
                {
                    var categories = t.Elements(cac + "TaxCategory").Take(2).ToArray();
                    if (categories.Length != 1) return [];
                    var schemes = categories[0].Elements(cac + "TaxScheme").Take(2).ToArray();
                    return schemes.Length == 1 ? schemes[0].Elements(cbc + "ID").Take(2).ToArray() : [];
                };
            }
            else return Incomplete();
            if (profiles.Length != 1 || profiles[0].HasElements || string.IsNullOrWhiteSpace(profiles[0].Value)) return Incomplete();
            var profile = profiles[0].Value;
            if (profile is not (Standard or Basic or Extended or FacturXExtended)) return Incomplete();
            if (profile == FacturXExtended && !isCii) return Incomplete();
            if (currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value) ||
                lines.Length > 10000 || adjustments.Length > 10000 || logistics.Length > 10000 || taxGroups.Length > 10000 || taxTotals.Length > 10000) return Incomplete();
            var currency = currencies[0].Value;
            var parent = parents.Length == 1 ? parents[0] : null;
            var findings = new List<Issue>();
            var complete = true;
            decimal? Read(IEnumerable<XElement> fields, bool optional = false)
            {
                var values = fields.Take(2).ToArray();
                if (values.Length == 0 && optional) return 0m;
                if (values.Length != 1 || values[0].HasElements ||
                    ((string?)values[0].Attribute("currencyID") is string c && c != currency) ||
                    !FrenchCdar15Supplement.ValidAmount(values[0].Value) ||
                    !decimal.TryParse(values[0].Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)) return null;
                return amount;
            }
            void Compare(decimal? actual, decimal? expected, string rule)
            {
                if (actual is null || expected is null) { complete = false; return; }
                if (actual != expected) findings.Add(new Issue("france-invoice-1.5", "error", "The invoice total does not equal its required components.", rule));
            }
            decimal? Sum(IEnumerable<XElement> items, Func<XElement, XElement[]> selector)
            {
                decimal sum = 0;
                foreach (var item in items) { var value = Read(selector(item)); if (value is null) return null; sum = checked(sum + value.Value); }
                return sum;
            }
            decimal? line = parent is null ? null : Read(parent.Elements(lineTotal));
            decimal? allowance = parent is null ? null : Read(parent.Elements(allowanceTotal), true);
            decimal? charge = parent is null ? null : Read(parent.Elements(chargeTotal), true);
            decimal? net = parent is null ? null : Read(parent.Elements(netTotal));
            decimal? gross = parent is null ? null : Read(parent.Elements(grossTotal));
            if (profile == Standard)
                Compare(line, lines.Length == 0 ? null : Sum(lines, lineAmount), "BR-CO-10");
            // BASIC-WL omits lines and document adjustment detail; the supplied
            // specification excludes reconciliation against those missing details.
            if (profile == Standard)
            {
                decimal? allowances = 0, charges = 0;
                var allowanceCount = 0; var chargeCount = 0;
                var knownAllowances = 0; var knownOrdinaryCharges = 0;
                foreach (var item in adjustments)
                {
                    var indicator = indicators(item); var value = Read(adjustmentAmount(item));
                    if (indicator.Length != 1 || indicator[0].HasElements || indicator[0].Value is not ("true" or "1" or "false" or "0"))
                    { allowances = charges = null; continue; }
                    if (indicator[0].Value is "true" or "1") { charges = checked(charges + value); chargeCount++; if (value is not null) knownOrdinaryCharges++; }
                    else { allowances = checked(allowances + value); allowanceCount++; if (value is not null) knownAllowances++; }
                }
                foreach (var item in logistics)
                {
                    var value = Read(item.Elements(ram + "AppliedAmount"));
                    if (value is null) { charges = null; break; }
                    charges = checked(charges + value); chargeCount++;
                }
                if (parent is not null && allowanceCount > 0 && !parent.Elements(allowanceTotal).Any())
                {
                    if (knownAllowances > 0) findings.Add(new Issue("france-invoice-1.5", "error", "Document allowances require their corresponding total.", "BR-CO-11"));
                    if (allowances is null) complete = false;
                }
                else Compare(allowance, allowances, "BR-CO-11");
                if (parent is not null && chargeCount > 0 && !parent.Elements(chargeTotal).Any())
                {
                    if (isCii && knownOrdinaryCharges == 0) complete = false;
                    else if (knownOrdinaryCharges > 0) findings.Add(new Issue("france-invoice-1.5", "error", "Document charges require their corresponding total.", "BR-CO-12"));
                    if (charges is null) complete = false;
                }
                else Compare(charge, charges, "BR-CO-12");
                Compare(net, line - allowance + charge, "BR-CO-13");
            }
            XElement? selectedTax;
            bool selectionKnown;
            if (isCii)
            {
                var matches = taxTotals.Where(t => (string?)t.Attribute("currencyID") == currency).Take(2).ToArray();
                selectionKnown = parent is not null && matches.Length <= 1 && !taxTotals.Any(t => string.IsNullOrWhiteSpace((string?)t.Attribute("currencyID")));
                selectedTax = matches.Length == 1 ? matches[0] : null;
            }
            else selectionKnown = FrenchInvoice15UblVatTotal.TrySelect(taxGroups, currency, out selectedTax);
            decimal? vat = selectionKnown && selectedTax is not null ? Read([selectedTax]) : null;
            if (profile is Standard or Basic) Compare(gross, net + vat, "BR-CO-15");
            IEnumerable<XElement> breakdowns = isCii ? taxGroups : selectedTax is not null ? selectedTax.Parent!.Elements(cac + "TaxSubtotal") : [];
            var groups = breakdowns.Take(10001).ToArray();
            decimal? sumTax = groups.Length is 0 or > 10000 ? null : 0m;
            var vatCount = 0;
            foreach (var group in groups)
            {
                var types = taxTypes(group);
                if (types.Length != 1 || types[0].HasElements || string.IsNullOrWhiteSpace(types[0].Value)) { sumTax = null; break; }
                if (types[0].Value != "VAT")
                {
                    // The UBL selector permits mixed totals only when all other
                    // tax subtotals are known to be zero.
                    continue;
                }
                vatCount++;
                var value = Read(taxAmounts(group));
                if (value is null) { sumTax = null; break; }
                sumTax = checked(sumTax + value);
            }
            if (vatCount == 0) sumTax = null;
            if (!selectionKnown) complete = false;
            else if (selectedTax is not null) Compare(vat, sumTax, "BR-CO-14");
            if (!complete) findings.Add(new Issue("france-invoice-1.5", "information", "Some invoice total calculations could not be assessed unambiguously."));
            return new(complete, findings.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "Invoice totals could not be assessed unambiguously.")]);
}
