// Checks the French extended-profile sum of detail-line net amounts.

using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks the extended-profile line total without counting group or informational lines twice.</summary>
public static class FrenchExtendedLineTotals15Supplement
{
    private const string ExtendedProfile = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string FacturXExtendedProfile = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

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
            XElement[] lines, totals, currencies, taxableTotals, grossTotals, vatTotals, adjustments, logistics;
            XElement[] ublTaxGroups = [];
            Func<XElement, string?> subtype;
            Func<XElement, XElement[]> lineAmounts;
            Func<XElement, XElement[]> adjustmentAmounts;
            Func<XElement, XElement[]> adjustmentIndicators;
            string? profile;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                var profileValues = root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray();
                if (profileValues.Length != 1 || profileValues[0].HasElements) return Incomplete();
                profile = profileValues[0].Value;
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                if (transactions.Length != 1 || transactions[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).Count() != 1) return Incomplete();
                var transaction = transactions[0];
                lines = (transaction?.Elements(ram + "IncludedSupplyChainTradeLineItem") ?? []).Take(10001).ToArray();
                totals = (transaction?.Elements(ram + "ApplicableHeaderTradeSettlement") ?? [])
                    .Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Elements(ram + "LineTotalAmount").Take(2).ToArray();
                currencies = (transaction?.Elements(ram + "ApplicableHeaderTradeSettlement") ?? []).Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
                taxableTotals = (transaction?.Elements(ram + "ApplicableHeaderTradeSettlement") ?? [])
                    .Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Elements(ram + "TaxBasisTotalAmount").Take(2).ToArray();
                grossTotals = (transaction?.Elements(ram + "ApplicableHeaderTradeSettlement") ?? [])
                    .Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Elements(ram + "GrandTotalAmount").Take(2).ToArray();
                vatTotals = (transaction?.Elements(ram + "ApplicableHeaderTradeSettlement") ?? [])
                    .Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Elements(ram + "TaxTotalAmount").Take(10001).ToArray();
                adjustments = (transaction?.Elements(ram + "ApplicableHeaderTradeSettlement") ?? []).Elements(ram + "SpecifiedTradeAllowanceCharge").Take(10001).ToArray();
                logistics = (transaction?.Elements(ram + "ApplicableHeaderTradeSettlement") ?? []).Elements(ram + "SpecifiedLogisticsServiceCharge").Take(10001).ToArray();
                XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
                adjustmentIndicators = item => item.Elements(ram + "ChargeIndicator").Elements(udt + "Indicator").Take(2).ToArray();
                adjustmentAmounts = item => item.Elements(ram + "ActualAmount").Take(2).ToArray();
                subtype = line =>
                {
                    var documents = line.Elements(ram + "AssociatedDocumentLineDocument").Take(2).ToArray();
                    if (documents.Length > 1) throw new InvalidDataException("Ambiguous line document.");
                    var statuses = documents.Elements(ram + "LineStatusReasonCode").Take(2).ToArray();
                    if (statuses.Length > 1 || statuses.Any(status => status.HasElements)) throw new InvalidDataException("Ambiguous line subtype.");
                    return statuses.SingleOrDefault()?.Value;
                };
                lineAmounts = line => line.Elements(ram + "SpecifiedLineTradeSettlement")
                    .Elements(ram + "SpecifiedTradeSettlementLineMonetarySummation").Elements(ram + "LineTotalAmount").Take(2).ToArray();
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                var profileValues = root.Elements(cbc + "CustomizationID").Take(2).ToArray();
                var documentIds = root.Elements(cbc + "ID").Take(2).ToArray();
                if (profileValues.Length != 1 || profileValues[0].HasElements || documentIds.Length > 1 || documentIds.Any(id => id.HasElements)) return Incomplete();
                profile = profileValues[0].Value;
                var documentId = documentIds.SingleOrDefault()?.Value;
                lines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
                totals = root.Elements(cac + "LegalMonetaryTotal").Elements(cbc + "LineExtensionAmount").Take(2).ToArray();
                currencies = root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray();
                taxableTotals = root.Elements(cac + "LegalMonetaryTotal").Elements(cbc + "TaxExclusiveAmount").Take(2).ToArray();
                grossTotals = root.Elements(cac + "LegalMonetaryTotal").Elements(cbc + "TaxInclusiveAmount").Take(2).ToArray();
                ublTaxGroups = root.Elements(cac + "TaxTotal").Take(10001).ToArray();
                vatTotals = ublTaxGroups.Elements(cbc + "TaxAmount").Take(10001).ToArray();
                adjustments = root.Elements(cac + "AllowanceCharge").Take(10001).ToArray();
                logistics = [];
                adjustmentIndicators = item => item.Elements(cbc + "ChargeIndicator").Take(2).ToArray();
                adjustmentAmounts = item => item.Elements(cbc + "Amount").Take(2).ToArray();
                subtype = line =>
                {
                    if (string.IsNullOrWhiteSpace(documentId) && line.Elements(cac + "BillingReference").Elements(cac + "InvoiceDocumentReference").Elements(cbc + "DocumentStatusCode").Any())
                        throw new InvalidDataException("Line subtype cannot be bound without the invoice identifier.");
                    var statuses = line.Elements(cac + "BillingReference").Elements(cac + "InvoiceDocumentReference")
                        .Where(reference => documentId is not null && (string?)reference.Element(cbc + "ID") == documentId)
                        .Elements(cbc + "DocumentStatusCode").Take(2).ToArray();
                    if (statuses.Length > 1 || statuses.Any(status => status.HasElements)) throw new InvalidDataException("Ambiguous line subtype.");
                    return statuses.SingleOrDefault()?.Value;
                };
                lineAmounts = line => line.Elements(cbc + "LineExtensionAmount").Take(2).ToArray();
            }
            else return Incomplete();
            if (string.IsNullOrWhiteSpace(profile)) return Incomplete();
            if (profile is not (ExtendedProfile or FacturXExtendedProfile)) return new(true, []);
            if (profile == FacturXExtendedProfile && root.Name != cii + "CrossIndustryInvoice") return Incomplete();
            var rulePrefix = profile == FacturXExtendedProfile ? "BR-FXEXT-CO-" : "BR-FREXT-CO-";
            if (currencies.Length > 1 || currencies.Any(currency => currency.HasElements || string.IsNullOrWhiteSpace(currency.Value))) return Incomplete();
            var currency = currencies.SingleOrDefault()?.Value;
            if (lines.Length is 0 or > 10000) return Incomplete();
            decimal total = 0;
            var lineTotalComplete = totals.Length == 1 && ReadAmount(totals[0], currency, out total);
            decimal sum = 0;
            var detailCount = 0;
            foreach (var line in lines)
            {
                var type = subtype(line);
                if (type is "GROUP" or "INFORMATION") continue;
                if (type is not (null or "DETAIL")) return Incomplete();
                var amounts = lineAmounts(line);
                if (amounts.Length != 1 || !ReadAmount(amounts[0], currency, out var amount)) return Incomplete();
                sum = checked(sum + amount);
                detailCount++;
            }
            // AFNOR 1.5 counts only DETAIL and untyped line amounts.
            var tolerance = detailCount * 0.01m;
            var issues = new List<Issue>();
            if (lineTotalComplete && Math.Abs(total - sum) > tolerance)
                issues.Add(new Issue("france-invoice-1.5", "error", "The line net total differs from the sum of detail lines beyond the allowed tolerance.", rulePrefix + "10"));
            var complete = taxableTotals.Length == 1 && adjustments.Length <= 10000 && logistics.Length <= 10000 &&
                ReadAmount(taxableTotals[0], currency, out _);
            decimal expectedNet = sum;
            if (complete)
            {
                foreach (var adjustment in adjustments)
                {
                    var indicators = adjustmentIndicators(adjustment);
                    var amounts = adjustmentAmounts(adjustment);
                    if (indicators.Length != 1 || indicators[0].HasElements || amounts.Length != 1 ||
                        !ReadAmount(amounts[0], currency, out var adjustmentValue) || indicators[0].Value is not ("true" or "1" or "false" or "0"))
                    { complete = false; break; }
                    expectedNet = checked(expectedNet + (indicators[0].Value is "true" or "1" ? adjustmentValue : -adjustmentValue));
                }
            }
            if (complete && ReadAmount(taxableTotals[0], currency, out var taxable))
            {
                var netDifference = Math.Abs(taxable - expectedNet);
                if (netDifference > (detailCount + adjustments.Length) * 0.01m)
                    issues.Add(new Issue("france-invoice-1.5", "error", "The invoice net total differs from detail lines and document adjustments beyond the allowed tolerance.", rulePrefix + "13"));
            }
            var grossComplete = false;
            if (currency is not null && grossTotals.Length == 1 && vatTotals.Length <= 10000 && ublTaxGroups.Length <= 10000 && taxableTotals.Length == 1)
            {
                XElement? selectedVat;
                bool selectionKnown;
                if (root.Name == cii + "CrossIndustryInvoice")
                {
                    var matches = vatTotals.Where(amount => (string?)amount.Attribute("currencyID") == currency).Take(2).ToArray();
                    selectionKnown = matches.Length <= 1 && !vatTotals.Any(amount => string.IsNullOrWhiteSpace((string?)amount.Attribute("currencyID")));
                    selectedVat = matches.Length == 1 ? matches[0] : null;
                }
                else selectionKnown = FrenchInvoice15UblVatTotal.TrySelect(ublTaxGroups, currency, out selectedVat);
                if (selectionKnown && ReadAmount(grossTotals[0], currency, out var gross) && ReadAmount(taxableTotals[0], currency, out var taxableForGross))
                {
                    if (selectedVat is null)
                    {
                        grossComplete = true;
                        if (gross != taxableForGross)
                            issues.Add(new Issue("france-invoice-1.5", "error", "Without an invoice-currency VAT total, the gross and net totals must be equal.", rulePrefix + "15"));
                    }
                    else if (ReadAmount(selectedVat, currency, out var vat))
                    {
                        grossComplete = true;
                        var grossDifference = Math.Abs(gross - taxableForGross - vat);
                        var logisticsCount = profile == FacturXExtendedProfile ? logistics.Length : 0;
                        if (grossDifference > (detailCount + adjustments.Length + logisticsCount) * 0.01m)
                            issues.Add(new Issue("france-invoice-1.5", "error", "The gross total differs from the net total and VAT beyond the allowed tolerance.", rulePrefix + "15"));
                    }
                }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "Extended-profile invoice net total could not be calculated unambiguously."));
            if (!grossComplete) issues.Add(new Issue("france-invoice-1.5", "information", "Extended-profile gross total could not be calculated unambiguously."));
            if (!lineTotalComplete) issues.Add(new Issue("france-invoice-1.5", "information", "Extended-profile line net total could not be calculated unambiguously."));
            return new(complete && grossComplete && lineTotalComplete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException) { return Incomplete(); }
    }

    private static bool ReadAmount(XElement element, string? currency, out decimal amount)
    {
        amount = 0;
        var amountCurrency = (string?)element.Attribute("currencyID");
        return (amountCurrency is null || (currency is not null && amountCurrency == currency)) &&
            !element.HasElements && FrenchCdar15Supplement.ValidAmount(element.Value) &&
            decimal.TryParse(element.Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount);
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "Extended-profile line totals could not be calculated unambiguously.")]);
}
