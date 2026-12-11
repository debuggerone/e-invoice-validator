using System.Xml.Linq;

namespace EInvoice.SDK.France;

// Shared decisions for fields whose XML content cannot always establish a value.
internal static class FrenchCdar15Ambiguity
{
    internal static string? SingleValue(IEnumerable<XElement> values, out bool ambiguous)
    {
        var selected = values.Take(2).ToArray();
        ambiguous = selected.Length > 1 || selected.Any(value => value.HasElements);
        return ambiguous ? null : selected.SingleOrDefault()?.Value;
    }

    internal static bool? HasPlatformIdentifier(IEnumerable<XElement> identifiers)
    {
        var relevant = identifiers.Where(id => (string?)id.Attribute("schemeID") == "0238").ToArray();
        if (relevant.Any(id => !id.HasElements && id.Value == "0000")) return true;
        return relevant.Any(id => id.HasElements) ? null : false;
    }
}
