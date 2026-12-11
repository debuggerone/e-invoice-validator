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
            XName gross, prepaid, rounding, payable;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                totals = root.Elements(cii + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement")
                    .Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Take(2).ToArray();
                currencies = root.Elements(cii + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement")
                    .Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
                gross = ram + "GrandTotalAmount"; prepaid = ram + "TotalPrepaidAmount";
                rounding = ram + "RoundingAmount"; payable = ram + "DuePayableAmount";
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                totals = root.Elements(cac + "LegalMonetaryTotal").Take(2).ToArray();
                currencies = root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray();
                gross = cbc + "TaxInclusiveAmount"; prepaid = cbc + "PrepaidAmount";
                rounding = cbc + "PayableRoundingAmount"; payable = cbc + "PayableAmount";
            }
            else return Incomplete();
            if (totals.Length != 1) return Incomplete();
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
            var expected = checked(grossValue.Value - prepaidValue.Value + roundingValue.Value);
            return payableValue.Value == expected ? new(true, []) : new(true,
                [new Issue("france-invoice-1.5", "error", "The payable amount must equal the gross total minus prepayments plus rounding.", "BR-CO-16")]);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "The payable amount could not be calculated unambiguously.")]);
}
