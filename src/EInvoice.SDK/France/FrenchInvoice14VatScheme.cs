using System.Xml.Linq;

namespace EInvoice.SDK.France;

// The published 1.4 CII assertions uppercase the tax type; UBL also
// normalizes surrounding whitespace before comparing the VAT scheme.
internal static class FrenchInvoice14VatScheme
{
    internal static bool TryClassify(XElement tax, bool isCii, out bool isVat)
    {
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var schemes = isCii ? [] : tax.Elements(cac + "TaxScheme").Take(2).ToArray();
        var types = isCii ? tax.Elements(ram + "TypeCode").Take(2).ToArray() : schemes.Length == 1 ? schemes[0].Elements(cbc + "ID").Take(2).ToArray() : [];
        isVat = false;
        if (schemes.Length > 1 || types.Length != 1 || types[0].HasElements || string.IsNullOrWhiteSpace(types[0].Value)) return false;
        var value = types[0].Value;
        if (isCii && value != value.Trim()) return false;
        isVat = string.Equals(isCii ? value : value.Trim(), "VAT", StringComparison.OrdinalIgnoreCase);
        return true;
    }
}
