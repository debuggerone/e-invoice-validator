// Converts one price charge into the equivalent negative allowance without dropping its metadata.
using System.Xml.Linq;

namespace EInvoice.SDK.France;

internal static class FrenchSinglePriceCharge15
{
    internal static bool TryMap(XElement adjustment, XName flagName, XName? indicatorName, XName amountName,
        XName basisName, XName percentageName, XName reasonCodeName, XName reasonName)
    {
        var allowed = new HashSet<XName> { flagName, amountName, basisName, percentageName, reasonCodeName, reasonName };
        if (adjustment.Attributes().Any(a => !a.IsNamespaceDeclaration) || adjustment.Elements().Any(e => !allowed.Contains(e.Name))) return false;
        var flags = adjustment.Elements(flagName).Take(2).ToArray();
        if (flags.Length != 1) return false;
        var indicators = indicatorName is null ? [flags[0]] : flags[0].Elements(indicatorName).Take(2).ToArray();
        if (indicators.Length != 1) return false;
        var indicator = indicators[0];
        if (indicator is null || indicator.HasElements || indicator.Value.Trim() is not ("true" or "1")) return false;
        if (indicatorName is not null && (flags[0].Elements().Count() != 1 || flags[0].Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value)))) return false;
        var amounts = adjustment.Elements(amountName).Take(2).ToArray();
        var percentages = adjustment.Elements(percentageName).Take(2).ToArray();
        var bases = adjustment.Elements(basisName).Take(2).ToArray();
        var codes = adjustment.Elements(reasonCodeName).Take(2).ToArray();
        var reasons = adjustment.Elements(reasonName).Take(2).ToArray();
        if (amounts.Length != 1 || percentages.Length > 1 || bases.Length > 1 || codes.Length > 1 || reasons.Length > 1 ||
            amounts.Concat(percentages).Concat(bases).Concat(codes).Concat(reasons).Any(e => e.HasElements)) return false;
        static bool Number(string value)
        {
            if (value.Length is 0 or > 128) return false;
            var text = value[0] is '+' or '-' ? value[1..] : value;
            return text.Any(char.IsAsciiDigit) && text.Count(c => c == '.') <= 1 && text.All(c => char.IsAsciiDigit(c) || c == '.');
        }
        if (!Number(amounts[0].Value) || percentages.Any(e => !Number(e.Value)) || bases.Any(e => !Number(e.Value))) return false;
        static string Negate(string value) => value[0] == '-' ? value[1..] : "-" + (value[0] == '+' ? value[1..] : value);
        indicator.Value = "false";
        amounts[0].Value = Negate(amounts[0].Value);
        if (percentages.Length == 1) percentages[0].Value = Negate(percentages[0].Value);
        return true;
    }
}
