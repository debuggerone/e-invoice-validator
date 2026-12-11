// Calculates a missing grouped gross amount from source-bound unit totals.
using System.Globalization;
using System.Xml.Linq;

namespace EInvoice.SDK.France;

internal static class FrenchGroupedGross15
{
    internal static decimal Derive(decimal net, decimal vat, bool principal, string groupSeller, string sourceSeller,
        string invoiceCurrency, IEnumerable<XElement> adjustments, bool cii)
    {
        if (!principal) return checked(net + vat);
        if (groupSeller != sourceSeller) throw new InvalidDataException("The principal group seller does not match the source seller.");
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        decimal allowance = 0, charge = 0;
        var count = 0;
        foreach (var adjustment in adjustments)
        {
            if (++count > 10000) throw new InvalidDataException("Too many principal invoice adjustments.");
            var flags = cii ? adjustment.Elements(ram + "ChargeIndicator").Elements(udt + "Indicator").Take(2).ToArray() : adjustment.Elements(cbc + "ChargeIndicator").Take(2).ToArray();
            var amounts = adjustment.Elements(cii ? ram + "ActualAmount" : cbc + "Amount").Take(2).ToArray();
            if (flags.Length != 1 || flags[0].HasElements || flags[0].Value.Trim() is not ("true" or "false" or "1" or "0") ||
                amounts.Length != 1 || amounts[0].HasElements ||
                ((string?)amounts[0].Attribute("currencyID") is string currency && currency != invoiceCurrency) ||
                !decimal.TryParse(amounts[0].Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
                throw new InvalidDataException("A principal adjustment cannot be applied to the gross fallback.");
            if (flags[0].Value.Trim() is "true" or "1") charge = checked(charge + value); else allowance = checked(allowance + value);
        }
        return checked(net - allowance + charge + vat);
    }
}
