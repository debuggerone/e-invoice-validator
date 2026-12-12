// Resolves independently authenticated classifications of UBL accounting totals.
using System.Globalization;
using System.Security.Cryptography;
using System.Xml.Linq;

namespace EInvoice.SDK.France;

internal static class FrenchInvoice15UblAccountingVat
{
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    internal static bool TrySelect(byte[] xml, XElement[] allGroups, XElement[] matchingGroups, string currency,
        bool coreOnly, FrenchAccountingVat15Evidence? evidence, out XElement? vat, out bool evidenceComplete)
    {
        var baselineSelected = FrenchInvoice15UblVatTotal.TrySelect(matchingGroups, currency, coreOnly, out var baselineVat);
        vat = baselineVat;
        evidenceComplete = true;
        if (evidence is null) return baselineSelected;
        if (!string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase))
        {
            evidenceComplete = false;
            return baselineSelected;
        }
        var facts = new Dictionary<int, bool> { [evidence.TaxTotalIndex] = evidence.IsAccountingVatTotal };
        var conflicts = new HashSet<int>();
        if (evidence.AdditionalTaxTotals is { } additional)
        {
            if (additional.Count > 10000) evidenceComplete = false;
            else foreach (var (index, isVat) in additional)
            {
                if (facts.TryGetValue(index, out var previous) && previous != isVat)
                {
                    facts.Remove(index);
                    conflicts.Add(index);
                    evidenceComplete = false;
                }
                else if (!conflicts.Contains(index)) facts[index] = isVat;
            }
        }
        var excluded = new HashSet<XElement>();
        var matching = matchingGroups.ToHashSet();
        var positives = new List<XElement>();
        foreach (var (index, isVat) in facts)
        {
            if (index < 0 || index >= allGroups.Length || !matching.Contains(allGroups[index]) ||
                !CanClassify(allGroups[index], currency, isVat, out var amount) ||
                (!isVat && baselineSelected && baselineVat == amount))
            {
                evidenceComplete = false;
                continue;
            }
            excluded.Add(allGroups[index]);
            if (isVat) positives.Add(amount!);
        }
        if (positives.Count > 1) { vat = null; return false; }
        var remaining = matchingGroups.Where(group => !excluded.Contains(group)).ToArray();
        if (!FrenchInvoice15UblVatTotal.TrySelect(remaining, currency, positives.Count == 0 && coreOnly, out var other))
        { vat = null; return false; }
        if (positives.Count == 1 && other is not null) { vat = null; return false; }
        vat = positives.Count == 1 ? positives[0] : other;
        return true;
    }

    private static bool CanClassify(XElement group, string currency, bool isVat, out XElement? amount)
    {
        amount = null;
        var totals = group.Elements(Cbc + "TaxAmount").Take(2).ToArray();
        if (totals.Length != 1 || totals[0].HasElements || (string?)totals[0].Attribute("currencyID") != currency) return false;
        if (!MatchesSchemes(group, currency, isVat, out var unknown) || !unknown) return false;
        amount = totals[0];
        return true;
    }

    internal static bool IsExplicitlyNonVat(XElement group) =>
        MatchesSchemes(group, null, false, out var unknown) && !unknown;

    private static bool MatchesSchemes(XElement group, string? currency, bool isVat, out bool unknown)
    {
        var subtotals = group.Elements(Cac + "TaxSubtotal").Take(10001).ToArray();
        unknown = subtotals.Length == 0;
        if (subtotals.Length > 10000) return false;
        foreach (var subtotal in subtotals)
        {
            var categories = subtotal.Elements(Cac + "TaxCategory").Take(2).ToArray();
            if (categories.Length > 1) return false;
            if (categories.Length == 0) { unknown = true; continue; }
            var schemes = categories[0].Elements(Cac + "TaxScheme").Take(2).ToArray();
            if (schemes.Length > 1) return false;
            if (schemes.Length == 0) { unknown = true; continue; }
            var codes = schemes[0].Elements(Cbc + "ID").Take(2).ToArray();
            if (codes.Length > 1 || codes.Any(code => code.HasElements)) return false;
            if (codes.Length == 0 || string.IsNullOrWhiteSpace(codes[0].Value)) { unknown = true; continue; }
            if (codes[0].Value == "VAT")
            {
                if (!isVat) return false;
                continue;
            }
            if (isVat)
            {
                var values = subtotal.Elements(Cbc + "TaxAmount").Take(2).ToArray();
                if (values.Length != 1 || values[0].HasElements ||
                    ((string?)values[0].Attribute("currencyID") is string code && code != currency) ||
                    !FrenchCdar15Supplement.ValidAmount(values[0].Value) ||
                    !decimal.TryParse(values[0].Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var other) || other != 0)
                    return false;
            }
        }
        return true;
    }
}
