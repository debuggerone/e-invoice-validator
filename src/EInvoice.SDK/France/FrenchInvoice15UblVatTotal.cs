// Selects the UBL invoice-currency VAT total without confusing it with other taxes.

using System.Globalization;
using System.Xml.Linq;

namespace EInvoice.SDK.France;

internal static class FrenchInvoice15UblVatTotal
{
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    // False means the VAT total cannot be selected; true with null means it is absent.
    internal static bool TrySelect(IReadOnlyList<XElement> groups, string currency, out XElement? result) =>
        TrySelect(groups, currency, true, out result);

    internal static bool TrySelect(IReadOnlyList<XElement> groups, string currency, bool allowUnidentified, out XElement? result)
    {
        result = null;
        if (groups.Count > 10000) return false;
        var unidentified = new List<XElement>();
        var matchingGroups = 0;
        foreach (var group in groups)
        {
            var totals = group.Elements(Cbc + "TaxAmount").Take(2).ToArray();
            if (totals.Length != 1 || totals[0].HasElements) return false;
            var declared = (string?)totals[0].Attribute("currencyID");
            if (string.IsNullOrWhiteSpace(declared)) return false;
            if (declared != currency) continue;
            matchingGroups++;
            var subtotals = group.Elements(Cac + "TaxSubtotal").Take(10001).ToArray();
            if (subtotals.Length > 10000) return false;
            if (subtotals.Length == 0) { unidentified.Add(totals[0]); continue; }
            var vat = false;
            var other = false;
            var nonVatZero = true;
            foreach (var subtotal in subtotals)
            {
                var categories = subtotal.Elements(Cac + "TaxCategory").Take(2).ToArray();
                if (categories.Length != 1) return false;
                var schemes = categories[0].Elements(Cac + "TaxScheme").Take(2).ToArray();
                if (schemes.Length != 1) return false;
                var identifiers = schemes[0].Elements(Cbc + "ID").Take(2).ToArray();
                if (identifiers.Length != 1 || identifiers[0].HasElements || string.IsNullOrWhiteSpace(identifiers[0].Value)) return false;
                if (identifiers[0].Value == "VAT") { vat = true; continue; }
                other = true;
                var amounts = subtotal.Elements(Cbc + "TaxAmount").Take(2).ToArray();
                if (amounts.Length != 1 || amounts[0].HasElements ||
                    ((string?)amounts[0].Attribute("currencyID") is string amountCurrency && amountCurrency != currency) ||
                    !FrenchCdar15Supplement.ValidAmount(amounts[0].Value) ||
                    !decimal.TryParse(amounts[0].Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)) return false;
                if (amount != 0) nonVatZero = false;
            }
            if (!vat) continue;
            if ((other && !nonVatZero) || result is not null) return false;
            result = totals[0];
        }
        if (unidentified.Count > 0)
        {
            if (!allowUnidentified || matchingGroups != 1 || unidentified.Count != 1 || result is not null) return false;
            result = unidentified[0];
        }
        return true;
    }
}
