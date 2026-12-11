// Checks the payable amount against the French invoice's mapped monetary totals.

using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks the invoice payable amount against gross, prepaid and rounding amounts.</summary>
public static class FrenchInvoice15PayableSupplement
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
            XElement[] totals;
            XElement[] currencies;
            XElement[] profiles, financialAdjustments;
            XName gross, prepaid, rounding, payable;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                if (transactions.Length != 1) return Incomplete();
                var settlements = transactions[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (settlements.Length != 1) return Incomplete();
                var contexts = root.Elements(cii + "ExchangedDocumentContext").Take(2).ToArray();
                if (contexts.Length > 1) return Incomplete();
                var guidelines = contexts.Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Take(2).ToArray();
                if (guidelines.Length > 1) return Incomplete();
                var settlement = settlements[0];
                totals = settlement.Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Take(2).ToArray();
                currencies = settlement.Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
                profiles = guidelines.Elements(ram + "ID").Take(2).ToArray();
                financialAdjustments = settlement.Elements(ram + "SpecifiedFinancialAdjustment").Take(10001).ToArray();
                gross = ram + "GrandTotalAmount"; prepaid = ram + "TotalPrepaidAmount";
                rounding = ram + "RoundingAmount"; payable = ram + "DuePayableAmount";
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                totals = root.Elements(cac + "LegalMonetaryTotal").Take(2).ToArray();
                currencies = root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray();
                profiles = root.Elements(cbc + "CustomizationID").Take(2).ToArray();
                financialAdjustments = [];
                gross = cbc + "TaxInclusiveAmount"; prepaid = cbc + "PrepaidAmount";
                rounding = cbc + "PayableRoundingAmount"; payable = cbc + "PayableAmount";
            }
            else return Incomplete();
            if (totals.Length != 1 || profiles.Length > 1 || profiles.Any(p => p.HasElements) || financialAdjustments.Length > 10000 ||
                currencies.Length > 1 || currencies.Any(c => c.HasElements || string.IsNullOrWhiteSpace(c.Value))) return Incomplete();
            const string facturXExtended = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
            var isFacturXExtended = profiles.Length == 1 && profiles[0].Value == facturXExtended;
            if (isFacturXExtended && root.Name != cii + "CrossIndustryInvoice") return Incomplete();
            if (!isFacturXExtended && financialAdjustments.Length != 0) return Incomplete();
            var explicitCurrencies = totals[0].Elements().Where(field => field.Name == gross || field.Name == prepaid || field.Name == rounding || field.Name == payable)
                .Select(field => (string?)field.Attribute("currencyID")).Where(currency => currency is not null).ToArray();
            if (explicitCurrencies.Length > 0 && (currencies.Length != 1 || currencies[0].HasElements ||
                string.IsNullOrWhiteSpace(currencies[0].Value) || explicitCurrencies.Any(currency => currency != currencies[0].Value)))
                return Incomplete();
            decimal? Read(XName name, bool optional)
            {
                var fields = totals[0].Elements(name).Take(2).ToArray();
                if (fields.Length == 0 && optional) return 0m;
                if (fields.Length != 1 || fields[0].HasElements || !FrenchCdar15Supplement.ValidAmount(fields[0].Value) ||
                    !decimal.TryParse(fields[0].Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture, out var value)) return null;
                return value;
            }
            var grossValue = Read(gross, false);
            var prepaidValue = Read(prepaid, true);
            var roundingValue = Read(rounding, true);
            var payableValue = Read(payable, false);
            if (grossValue is null || prepaidValue is null || roundingValue is null || payableValue is null) return Incomplete();
            decimal thirdPartyTotal = 0;
            if (isFacturXExtended)
            {
                foreach (var item in financialAdjustments)
                {
                    var amounts = item.Elements(ram + "ActualAmount").Take(2).ToArray();
                    if (amounts.Length != 1 || amounts[0].HasElements || !FrenchCdar15Supplement.ValidAmount(amounts[0].Value) ||
                        !decimal.TryParse(amounts[0].Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)) return Incomplete();
                    var declaredCurrency = (string?)amounts[0].Attribute("currencyID");
                    if (declaredCurrency is not null && (currencies.Length != 1 || currencies[0].HasElements || currencies[0].Value != declaredCurrency)) return Incomplete();
                    thirdPartyTotal = checked(thirdPartyTotal + value);
                }
            }
            var expected = checked(grossValue.Value - prepaidValue.Value + roundingValue.Value + thirdPartyTotal);
            return payableValue.Value == expected ? new(true, []) : new(true,
                [new Issue("france-invoice-1.5", "error", "The payable amount does not equal the applicable gross, prepaid, rounding and third-party components.", isFacturXExtended ? "BR-FXEXT-CO-16" : "BR-CO-16")]);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "The payable amount could not be calculated unambiguously.")]);
}
