using System.Numerics;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks the extended standard-rate VAT calculation using contributor-count tolerance.</summary>
public static class FrenchInvoice15StandardVatCalculation
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string BasicWl = "urn:factur-x.eu:1p0:basicwl";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
    private static readonly BigInteger Scale = new(1_000_000);

    public static FrenchInvoice15BusinessResult Check(byte[] xml, FrenchInvoice15CurrencyPrecision? precision = null,
        FrenchInvoice15CurrencyPrecisionTable? table = null, DateOnly? validationDate = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) return Incomplete();
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            var isUbl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!isCii && !isUbl) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            var profile = profiles[0].Value;
            if (profile == En || (isCii && profile is (Basic or BasicWl))) return new(true, []);
            if (profile != Ctc && !(isCii && profile == Fx)) return Incomplete();
            XElement[] currencies, lines, adjustments, logistics, breakdowns;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Length == 1 ? tx[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray() : [];
                if (tx.Length != 1 || settlements.Length != 1) return Incomplete();
                currencies = settlements[0].Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
                lines = tx[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
                adjustments = settlements[0].Elements(ram + "SpecifiedTradeAllowanceCharge").Take(10001).ToArray();
                logistics = settlements[0].Elements(ram + "SpecifiedLogisticsServiceCharge").Take(10001).ToArray();
                breakdowns = settlements[0].Elements(ram + "ApplicableTradeTax").Take(10001).ToArray();
            }
            else
            {
                currencies = root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray();
                lines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
                adjustments = root.Elements(cac + "AllowanceCharge").Take(10001).ToArray();
                logistics = [];
                if (currencies.Length != 1 || !FrenchInvoice15UblVatTotal.TrySelect(root.Elements(cac + "TaxTotal").Take(10001).ToArray(), currencies[0].Value, out var selected) || selected?.Parent is null) return Incomplete();
                breakdowns = selected.Parent.Elements(cac + "TaxSubtotal").Take(10001).ToArray();
            }
            if (currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value) || lines.Length > 10000 || adjustments.Length > 10000 || logistics.Length > 10000 || breakdowns.Length > 10000) return Incomplete();
            var currency = currencies[0].Value;
            if (table is not null && !table.AppliesOn(validationDate)) return Incomplete();
            int? tableDigits = table is not null && table.TryGetMinorUnitDigits(currency, out var lookedUp) ? lookedUp : null;
            if (table is not null && tableDigits is null) return Incomplete();
            if (precision is not null && (precision.CurrencyCode != currency || precision.MinorUnitDigits is < 0 or > 6 || (currency == "EUR" && precision.MinorUnitDigits != 2) || (tableDigits is not null && tableDigits != precision.MinorUnitDigits))) return Incomplete();
            if (currency == "EUR" && tableDigits is not null && tableDigits != 2) return Incomplete();
            var digits = precision?.MinorUnitDigits ?? tableDigits ?? (currency == "EUR" ? 2 : (int?)null);
            if (digits is null) return Incomplete();
            var quantum = BigInteger.Pow(10, 6 - digits.Value);
            var rates = new Dictionary<BigInteger, int>();
            var complete = true;
            void Count(IEnumerable<XElement> candidates, IEnumerable<XElement> amountFields)
            {
                var taxes = candidates.Take(10001).ToArray();
                if (taxes.Length > 10000 || taxes.Any(tax => !FrenchInvoice15VatAssignment.TryIsVatTax(tax, isCii, out _))) { complete = false; return; }
                var vat = taxes.Where(tax => FrenchInvoice15VatAssignment.TryIsVatTax(tax, isCii, out var isVat) && isVat).Take(2).ToArray();
                if (vat.Length == 0) return;
                if (vat.Length > 1) { complete = false; return; }
                var cats = vat[0].Elements(isCii ? ram + "CategoryCode" : cbc + "ID").Take(2).ToArray();
                if (cats.Length != 1 || cats[0].HasElements || string.IsNullOrWhiteSpace(cats[0].Value)) { complete = false; return; }
                if (cats[0].Value != "S") return;
                var percentages = vat[0].Elements(isCii ? ram + "RateApplicablePercent" : cbc + "Percent").Take(2).ToArray();
                var amounts = amountFields.Take(2).ToArray();
                if (percentages.Length != 1 || !FrenchInvoice15VatInclusiveSupplement.Number(percentages[0], 6, null, out var rate) || rate < 0 || amounts.Length > 1 ||
                    (amounts.Length == 1 && !FrenchInvoice15VatInclusiveSupplement.Number(amounts[0], 2, currency, out _))) { complete = false; return; }
                if (amounts.Length == 1) rates[rate] = rates.GetValueOrDefault(rate) + 1;
            }
            var mappedLines = isUbl ? French15ExtendedReader.Read(xml).Lines : [];
            if (isUbl && mappedLines.Count != lines.Length) return Incomplete();
            for (var i = 0; i < lines.Length; i++)
            {
                var docs = isCii ? lines[i].Elements(ram + "AssociatedDocumentLineDocument").Take(2).ToArray() : [];
                var statuses = isCii ? docs.Elements(ram + "LineStatusReasonCode").Take(2).ToArray() : [];
                if (docs.Length > 1 || statuses.Length > 1 || statuses.Any(x => x.HasElements)) { complete = false; continue; }
                var subtype = isCii ? statuses.SingleOrDefault()?.Value : mappedLines[i].LineSubtype;
                if (subtype is not (null or "DETAIL" or "GROUP" or "INFORMATION")) { complete = false; continue; }
                if (subtype is "GROUP" or "INFORMATION") continue;
                var parents = lines[i].Elements(isCii ? ram + "SpecifiedLineTradeSettlement" : cac + "Item").Take(2).ToArray();
                if (parents.Length != 1) { complete = false; continue; }
                if (isCii)
                {
                    var sums = parents[0].Elements(ram + "SpecifiedTradeSettlementLineMonetarySummation").Take(2).ToArray();
                    if (sums.Length > 1) { complete = false; continue; }
                    Count(parents[0].Elements(ram + "ApplicableTradeTax"), sums.Elements(ram + "LineTotalAmount"));
                }
                else Count(parents[0].Elements(cac + "ClassifiedTaxCategory"), lines[i].Elements(cbc + "LineExtensionAmount"));
            }
            foreach (var adjustment in adjustments)
            {
                var containers = isCii ? adjustment.Elements(ram + "ChargeIndicator").Take(2).ToArray() : [];
                var flags = isCii ? containers.Length == 1 ? containers[0].Elements(udt + "Indicator").Take(2).ToArray() : [] : adjustment.Elements(cbc + "ChargeIndicator").Take(2).ToArray();
                if (flags.Length != 1 || flags[0].HasElements || flags[0].Value.Trim() is not ("true" or "false" or "1" or "0")) { complete = false; continue; }
                Count(adjustment.Elements(isCii ? ram + "CategoryTradeTax" : cac + "TaxCategory"), adjustment.Elements(isCii ? ram + "ActualAmount" : cbc + "Amount"));
            }
            foreach (var charge in logistics) Count(charge.Elements(ram + "AppliedTradeTax"), charge.Elements(ram + "AppliedAmount"));
            var countsComplete = complete;
            var issues = new List<Issue>();
            foreach (var breakdown in breakdowns)
            {
                var tax = isCii ? [breakdown] : breakdown.Elements(cac + "TaxCategory").Take(2).ToArray();
                if (tax.Length != 1 || !FrenchInvoice15VatAssignment.TryIsVatTax(tax[0], isCii, out var isVat)) { complete = false; continue; }
                if (!isVat) continue;
                var cats = tax[0].Elements(isCii ? ram + "CategoryCode" : cbc + "ID").Take(2).ToArray();
                if (cats.Length != 1 || cats[0].HasElements || string.IsNullOrWhiteSpace(cats[0].Value)) { complete = false; continue; }
                if (cats[0].Value != "S") continue;
                var percentages = tax[0].Elements(isCii ? ram + "RateApplicablePercent" : cbc + "Percent").Take(2).ToArray();
                var basis = breakdown.Elements(isCii ? ram + "BasisAmount" : cbc + "TaxableAmount").Take(2).ToArray();
                var amount = breakdown.Elements(isCii ? ram + "CalculatedAmount" : cbc + "TaxAmount").Take(2).ToArray();
                if (percentages.Length != 1 || basis.Length != 1 || amount.Length != 1 ||
                    !FrenchInvoice15VatInclusiveSupplement.Number(percentages[0], 6, null, out var rate) || rate < 0 ||
                    !FrenchInvoice15VatInclusiveSupplement.Number(basis[0], 2, currency, out var taxable) ||
                    !FrenchInvoice15VatInclusiveSupplement.Number(amount[0], 2, currency, out var vatAmount)) { complete = false; continue; }
                // Workbook permits either broad category/rate counting or the narrower reason-aware variant.
                // The broad count is at least as large, so it suffices to decide the stated disjunction.
                var denominator = 100 * Scale * quantum;
                var difference = BigInteger.Abs(vatAmount * 100 * Scale - taxable * rate);
                var roundedUnits = BigInteger.DivRem(difference, denominator, out var remainder);
                if (remainder * 2 >= denominator) roundedUnits++;
                if (roundedUnits <= Math.Max(1, rates.GetValueOrDefault(rate))) continue;
                if (!countsComplete) continue;
                var position = (IXmlLineInfo)breakdown;
                issues.Add(new Issue("france-invoice-1.5", "error", "The standard-rate VAT amount differs from its taxable basis and rate beyond the contributor-count tolerance.", profile == Fx ? "BR-FXEXT-S-09" : "BR-FREXT-S-09")
                {
                    Line = position.HasLineInfo() ? position.LineNumber : null,
                    Column = position.HasLineInfo() ? position.LinePosition : null
                });
                if (issues.Count >= 1000) { complete = false; break; }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "Some standard VAT breakdowns or contributor counts could not be established unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException or InvalidOperationException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.5", "information", "The standard-rate VAT calculation needs a recognized profile, currency precision and unambiguous amounts.")]);
}
