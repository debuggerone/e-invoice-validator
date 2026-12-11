// Checks the extended-profile line calculation recommendation.

using System.Globalization;
using System.Numerics;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks the extended line-net calculation where currency and inputs are unambiguous.</summary>
public static class FrenchInvoice15LineCalculationSupplement
{
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
    private const decimal Scale = 1_000_000m;

    public static FrenchInvoice15BusinessResult Check(byte[] xml) => Check(xml, null, null);

    /// <summary>Checks the recommendation using caller-verified precision for non-EUR currencies.</summary>
    public static FrenchInvoice15BusinessResult Check(byte[] xml, FrenchInvoice15CurrencyPrecision? currencyPrecision) => Check(xml, currencyPrecision, null);

    /// <summary>Checks the recommendation using caller-authenticated currency data or explicit evidence.</summary>
    public static FrenchInvoice15BusinessResult Check(byte[] xml, FrenchInvoice15CurrencyPrecision? currencyPrecision, FrenchInvoice15CurrencyPrecisionTable? precisionTable) =>
        Check(xml, currencyPrecision, precisionTable, null);

    /// <summary>Checks precision-table applicability against the caller's validation date.</summary>
    public static FrenchInvoice15BusinessResult Check(byte[] xml, FrenchInvoice15CurrencyPrecision? currencyPrecision, FrenchInvoice15CurrencyPrecisionTable? precisionTable, DateOnly? validationDate)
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
            XElement[] profiles, currencies, lines, documentIds;
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            if (isCii)
            {
                profiles = root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray();
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                if (transactions.Length != 1) return Incomplete();
                currencies = transactions[0].Elements(ram + "ApplicableHeaderTradeSettlement").Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
                lines = transactions[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
                documentIds = [];
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                profiles = root.Elements(cbc + "CustomizationID").Take(2).ToArray();
                currencies = root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray();
                documentIds = root.Elements(cbc + "ID").Take(2).ToArray();
                lines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
            }
            else return Incomplete();
            if (profiles.Length != 1 || profiles[0].HasElements || string.IsNullOrWhiteSpace(profiles[0].Value)) return Incomplete();
            var profile = profiles[0].Value;
            if (profile is not (Ctc or Fx)) return profile == "urn:cen.eu:en16931:2017" ||
                (isCii && profile == "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic") ? new(true, []) : Incomplete();
            if ((!isCii && profile == Fx) || currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value) || lines.Length > 10000 ||
                (!isCii && (documentIds.Length != 1 || documentIds[0].HasElements || string.IsNullOrWhiteSpace(documentIds[0].Value)))) return Incomplete();
            var currency = currencies[0].Value;
            if (precisionTable is not null && !precisionTable.AppliesOn(validationDate)) return Incomplete();
            int? tableDigits = precisionTable is not null && precisionTable.TryGetMinorUnitDigits(currency, out var lookedUp) ? lookedUp : null;
            if (precisionTable is not null && tableDigits is null) return Incomplete();
            if (currencyPrecision is not null && (currencyPrecision.CurrencyCode != currency || currencyPrecision.MinorUnitDigits is < 0 or > 6 ||
                (currency == "EUR" && currencyPrecision.MinorUnitDigits != 2) ||
                (tableDigits is not null && tableDigits != currencyPrecision.MinorUnitDigits))) return Incomplete();
            if (currency == "EUR" && tableDigits is not null && tableDigits != 2) return Incomplete();
            var digits = currencyPrecision?.MinorUnitDigits ?? tableDigits ?? (currency == "EUR" ? 2 : (int?)null);
            if (digits is null) return Incomplete();
            var tolerance = digits == 0 ? 2_000_000 : 20_000;

            var complete = true;
            var issues = new List<Issue>();
            foreach (var line in lines)
            {
                XElement[] statuses, prices, quantities, amounts, adjustments;
                if (isCii)
                {
                    var documents = line.Elements(ram + "AssociatedDocumentLineDocument").Take(2).ToArray();
                    if (documents.Length > 1) { complete = false; continue; }
                    statuses = documents.Elements(ram + "LineStatusReasonCode").Take(2).ToArray();
                    if (statuses.Length == 1 && !statuses[0].HasElements && statuses[0].Value is ("GROUP" or "INFORMATION")) continue;
                    prices = line.Elements(ram + "SpecifiedLineTradeAgreement").Elements(ram + "NetPriceProductTradePrice").Take(10001).ToArray();
                    quantities = line.Elements(ram + "SpecifiedLineTradeDelivery").Elements(ram + "BilledQuantity").Take(2).ToArray();
                    var settlements = line.Elements(ram + "SpecifiedLineTradeSettlement").Take(2).ToArray();
                    if (settlements.Length != 1) { complete = false; continue; }
                    amounts = settlements.Elements(ram + "SpecifiedTradeSettlementLineMonetarySummation").Elements(ram + "LineTotalAmount").Take(2).ToArray();
                    adjustments = settlements.Elements(ram + "SpecifiedTradeAllowanceCharge").Take(10001).ToArray();
                }
                else
                {
                    var refs = line.Elements(cac + "BillingReference").Elements(cac + "InvoiceDocumentReference")
                        .Where(reference => reference.Elements(cbc + "ID").Any(id => id.Value == documentIds[0].Value)).ToArray();
                    if (refs.Any(reference => reference.Elements(cbc + "ID").Take(2).Count() != 1)) { complete = false; continue; }
                    statuses = refs.Elements(cbc + "DocumentStatusCode").Take(2).ToArray();
                    prices = line.Elements(cac + "Price").Take(2).ToArray();
                    quantities = line.Elements(cbc + (root.Name.LocalName == "Invoice" ? "InvoicedQuantity" : "CreditedQuantity")).Take(2).ToArray();
                    amounts = line.Elements(cbc + "LineExtensionAmount").Take(2).ToArray();
                    adjustments = line.Elements(cac + "AllowanceCharge").Take(10001).ToArray();
                }
                if (statuses.Length > 1 || statuses.Any(s => s.HasElements || s.Value is not ("DETAIL" or "GROUP" or "INFORMATION"))) { complete = false; continue; }
                if (statuses.Length == 1 && statuses[0].Value is ("GROUP" or "INFORMATION")) continue;
                if (prices.Length > 10000 || adjustments.Length > 10000) { complete = false; continue; }
                if (isCii)
                {
                    if (prices.Any(p => p.Elements(ram + "TypeCode").Take(2).Count() > 1 ||
                        p.Elements(ram + "TypeCode").Any(c => c.HasElements || string.IsNullOrWhiteSpace(c.Value)))) { complete = false; continue; }
                    prices = prices.Where(p => !p.Elements(ram + "TypeCode").Any()).Take(2).ToArray();
                }
                if (prices.Length != 1 || quantities.Length != 1 || amounts.Length != 1) { complete = false; continue; }
                var priceAmounts = prices[0].Elements(isCii ? ram + "ChargeAmount" : cbc + "PriceAmount").Take(2).ToArray();
                var bases = prices[0].Elements(isCii ? ram + "BasisQuantity" : cbc + "BaseQuantity").Take(2).ToArray();
                if (priceAmounts.Length != 1 || bases.Length > 1 || !Number(priceAmounts[0], 6, currency, out var price) ||
                    !Number(quantities[0], 4, null, out var quantity) || !Number(amounts[0], 2, currency, out var net)) { complete = false; continue; }
                var basis = new BigInteger(Scale);
                if (bases.Length == 1 && (!Number(bases[0], 4, null, out basis) || basis <= 0)) { complete = false; continue; }
                var baseUnit = bases.SingleOrDefault()?.Attribute("unitCode")?.Value;
                var quantityUnit = quantities[0].Attribute("unitCode")?.Value;
                if (baseUnit is not null && (string.IsNullOrWhiteSpace(baseUnit) || string.IsNullOrWhiteSpace(quantityUnit) || baseUnit != quantityUnit)) { complete = false; continue; }
                BigInteger signedAdjustments = 0;
                var usable = true;
                foreach (var adjustment in adjustments)
                {
                    XElement[] indicatorGroups = isCii ? adjustment.Elements(ram + "ChargeIndicator").Take(2).ToArray() : [];
                    XElement[] flags = isCii ? (indicatorGroups.Length == 1 ? indicatorGroups[0].Elements(udt + "Indicator").Take(2).ToArray() : []) : adjustment.Elements(cbc + "ChargeIndicator").Take(2).ToArray();
                    var values = adjustment.Elements(isCii ? ram + "ActualAmount" : cbc + "Amount").Take(2).ToArray();
                    if (flags.Length != 1 || flags[0].HasElements || flags[0].Value.Trim() is not ("true" or "1" or "false" or "0") ||
                        values.Length != 1 || !Number(values[0], 2, currency, out var value)) { usable = false; break; }
                    signedAdjustments += flags[0].Value.Trim() is "true" or "1" ? value : -value;
                }
                if (!usable) { complete = false; continue; }
                // All inputs are scaled by 10^6. Multiplication avoids rounding the division.
                var difference = BigInteger.Abs((net - signedAdjustments) * basis - price * quantity);
                if (difference > new BigInteger(tolerance) * basis)
                {
                    var location = (IXmlLineInfo)line;
                    issues.Add(new Issue("france-invoice-1.5", "warning", "The line net amount differs from its price, quantity and adjustments beyond the recommended tolerance.", profile == Ctc ? "BR-FREXT-CO-32" : "BR-FXEXT-CO-32")
                    {
                        Line = location.HasLineInfo() ? location.LineNumber : null,
                        Column = location.HasLineInfo() ? location.LinePosition : null
                    });
                }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "At least one line calculation could not be checked unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException) { return Incomplete(); }
    }

    private static bool Number(XElement element, int fractionDigits, string? expectedCurrency, out BigInteger value)
    {
        value = BigInteger.Zero;
        var currency = (string?)element.Attribute("currencyID");
        if (element.HasElements || (expectedCurrency is not null && currency is not null && currency != expectedCurrency) ||
            !FrenchCdar15Supplement.ValidAmount(element.Value, fractionDigits) ||
            !decimal.TryParse(element.Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)) return false;
        value = new BigInteger(number * Scale);
        return true;
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "The extended line calculation could not be checked, including the currency-dependent tolerance.")]);
}
