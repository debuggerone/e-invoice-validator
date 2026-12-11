using System.Numerics;
using System.Xml.Linq;

namespace EInvoice.SDK.France;

// Derives only assignments that are unique from the invoice's mapped VAT category and rate.
internal static class FrenchInvoice15VatAssignment
{
    internal static bool TryIsVatTax(XElement tax, bool isCii, out bool isVat)
    {
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var schemes = isCii ? [] : tax.Elements(cac + "TaxScheme").Take(2).ToArray();
        var types = isCii ? tax.Elements(ram + "TypeCode").Take(2).ToArray() : schemes.Length == 1 ? schemes[0].Elements(cbc + "ID").Take(2).ToArray() : [];
        isVat = false;
        if (types.Length != 1 || types[0].HasElements || string.IsNullOrWhiteSpace(types[0].Value)) return false;
        isVat = types[0].Value == "VAT";
        return true;
    }

    internal static bool IsUnambiguous(XElement root, bool isCii, string currency, IReadOnlyList<XElement> lines,
        IReadOnlyList<XElement> adjustments, IReadOnlyList<XElement> logistics)
    {
        return TryAssign(root, isCii, currency, lines, adjustments, logistics, out _);
    }

    internal static bool TryAssign(XElement root, bool isCii, string currency, IReadOnlyList<XElement> lines,
        IReadOnlyList<XElement> adjustments, IReadOnlyList<XElement> logistics, out Dictionary<XElement, XElement> assignments)
    {
        assignments = new Dictionary<XElement, XElement>();
        var result = assignments;
        XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        XElement[] breakdowns;
        if (isCii)
        {
            var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
            var settlements = transactions.Length == 1 ? transactions[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray() : [];
            if (settlements.Length != 1) return false;
            breakdowns = settlements[0].Elements(ram + "ApplicableTradeTax").Take(10001).ToArray();
        }
        else
        {
            var groups = root.Elements(cac + "TaxTotal").Take(10001).ToArray();
            if (!FrenchInvoice15UblVatTotal.TrySelect(groups, currency, out var selected) || selected?.Parent is null) return false;
            var subtotals = selected.Parent.Elements(cac + "TaxSubtotal").Take(10001).ToArray();
            if (subtotals.Length > 10000 || subtotals.Any(t => t.Elements(cac + "TaxCategory").Take(2).Count() != 1)) return false;
            breakdowns = subtotals.Elements(cac + "TaxCategory").ToArray();
        }
        if (breakdowns.Length is 0 or > 10000 || breakdowns.Any(tax => !TryIsVatTax(tax, isCii, out _))) return false;
        breakdowns = breakdowns.Where(tax => TryIsVatTax(tax, isCii, out var vat) && vat).ToArray();
        if (breakdowns.Length == 0) return false;
        bool Key(XElement tax, out (string Category, BigInteger? Rate, string? ReasonCode, string? Reason) key)
        {
            key = default;
            var types = isCii ? tax.Elements(ram + "TypeCode").Take(2).ToArray() : tax.Elements(cac + "TaxScheme").Elements(cbc + "ID").Take(2).ToArray();
            var categories = tax.Elements(isCii ? ram + "CategoryCode" : cbc + "ID").Take(2).ToArray();
            var rates = tax.Elements(isCii ? ram + "RateApplicablePercent" : cbc + "Percent").Take(2).ToArray();
            if (types.Length != 1 || types[0].HasElements || types[0].Value != "VAT" || categories.Length != 1 || categories[0].HasElements ||
                categories[0].Value is not ("S" or "Z" or "E" or "AE" or "G" or "K" or "O" or "L" or "M") || rates.Length > 1) return false;
            BigInteger? rate = null;
            if (rates.Length == 1)
            {
                if (!FrenchInvoice15VatInclusiveSupplement.Number(rates[0], 6, null, out var parsed) || parsed < 0) return false;
                rate = parsed;
            }
            var category = categories[0].Value;
            if ((category is "S" or "Z" or "L" or "M") && rate is null) return false;
            if ((category is "Z" or "E" or "AE" or "G" or "K") && rate is not null && rate != 0) return false;
            if (category == "O" && rate is not null) return false;
            string? reason = null, reasonCode = null;
            if (category is not ("S" or "Z"))
            {
                var reasons = tax.Elements(isCii ? ram + "ExemptionReason" : cbc + "TaxExemptionReason").Take(2).ToArray();
                var codes = tax.Elements(isCii ? ram + "ExemptionReasonCode" : cbc + "TaxExemptionReasonCode").Take(2).ToArray();
                if (reasons.Length > 1 || codes.Length > 1 || reasons.Any(e => e.HasElements || string.IsNullOrWhiteSpace(e.Value)) ||
                    codes.Any(e => e.HasElements || string.IsNullOrWhiteSpace(e.Value))) return false;
                reason = reasons.SingleOrDefault()?.Value;
                reasonCode = codes.SingleOrDefault()?.Value;
            }
            key = (category, rate, reasonCode, reason);
            return true;
        }
        var exact = new HashSet<(string Category, BigInteger? Rate, string? ReasonCode, string? Reason)>();
        var candidatesByKey = new Dictionary<(string Category, BigInteger? Rate, string? ReasonCode, string? Reason), XElement?>();
        void Index((string Category, BigInteger? Rate, string? ReasonCode, string? Reason) key, XElement tax)
        {
            if (!candidatesByKey.TryAdd(key, tax)) candidatesByKey[key] = null;
        }
        foreach (var tax in breakdowns)
        {
            if (!Key(tax, out var key) || !exact.Add(key)) return false;
            Index((key.Category, key.Rate, null, null), tax);
            if (key.ReasonCode is not null) Index((key.Category, key.Rate, key.ReasonCode, null), tax);
            if (key.Reason is not null) Index((key.Category, key.Rate, null, key.Reason), tax);
            if (key.ReasonCode is not null && key.Reason is not null) Index(key, tax);
        }
        bool Matches(XElement contributor, IEnumerable<XElement> candidates)
        {
            var taxes = candidates.Take(10001).ToArray();
            if (taxes.Length > 10000 || taxes.Any(tax => !TryIsVatTax(tax, isCii, out _))) return false;
            // A non-VAT group with its own inclusive amount makes attribution ambiguous.
            if (isCii && taxes.Any(tax => TryIsVatTax(tax, true, out var isVat) && !isVat && tax.Elements(ram + "GrandTotalAmount").Any())) return false;
            var vatTaxes = taxes.Where(tax => TryIsVatTax(tax, isCii, out var isVat) && isVat).Take(2).ToArray();
            if (vatTaxes.Length != 1 || !Key(vatTaxes[0], out var key) || !candidatesByKey.TryGetValue(key, out var breakdown) || breakdown is null) return false;
            result.Add(contributor, breakdown);
            return true;
        }
        foreach (var line in lines)
        {
            IEnumerable<XElement> groups;
            if (isCii)
            {
                var settlements = line.Elements(ram + "SpecifiedLineTradeSettlement").Take(2).ToArray();
                if (settlements.Length != 1) return false;
                groups = settlements[0].Elements(ram + "ApplicableTradeTax");
            }
            else
            {
                var items = line.Elements(cac + "Item").Take(2).ToArray();
                if (items.Length != 1) return false;
                groups = items[0].Elements(cac + "ClassifiedTaxCategory");
            }
            if (!Matches(line, groups)) return false;
        }
        foreach (var adjustment in adjustments)
            if (!Matches(adjustment, adjustment.Elements(isCii ? ram + "CategoryTradeTax" : cac + "TaxCategory"))) return false;
        foreach (var charge in logistics)
            if (!Matches(charge, charge.Elements(ram + "AppliedTradeTax"))) return false;
        return true;
    }
}
