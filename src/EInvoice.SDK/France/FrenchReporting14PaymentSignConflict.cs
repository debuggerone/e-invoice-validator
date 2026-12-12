// Reconciles the 1.4 payment amount rule and the stylesheet's unsigned price assertion.
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace EInvoice.SDK.France;

internal static class FrenchReporting14PaymentSignConflict
{
    internal static bool AnnexAllows(XElement root, XElement assertion)
    {
        var text = assertion.Element(XName.Get("text", "http://purl.oclc.org/dsdl/svrl"))?.Value;
        var test = (string?)assertion.Attribute("test");
        var location = (string?)assertion.Attribute("location");
        if (text?.StartsWith("[G1.16]", StringComparison.Ordinal) != true || test != @"matches(., '^\d+(\.\d{1,6})?$')" ||
            location is null || location.Length > 240) return false;
        var match = Regex.Match(location, @"^/Report\[1\]/PaymentsReport\[1\]/(Invoice|Transactions)\[([1-9][0-9]{0,4})\]/Payment\[1\]/SubTotals\[([1-9][0-9]{0,4})\]/Amount\[1\]$", RegexOptions.CultureInvariant);
        if (!match.Success || root.Name != XName.Get("Report") ||
            !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var groupIndex) || groupIndex > 10000 ||
            !int.TryParse(match.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var subtotalIndex) || subtotalIndex > 10000) return false;
        var reports = root.Elements("PaymentsReport").Take(2).ToArray();
        if (reports.Length != 1) return false;
        var group = reports[0].Elements(match.Groups[1].Value).Skip(groupIndex - 1).FirstOrDefault();
        if (group is null) return false;
        var payments = group.Elements("Payment").Take(2).ToArray();
        if (payments.Length != 1) return false;
        var subtotal = payments[0].Elements("SubTotals").Skip(subtotalIndex - 1).FirstOrDefault();
        if (subtotal is null) return false;
        var amounts = subtotal.Elements("Amount").Take(2).ToArray();
        if (amounts.Length != 1 || amounts[0].HasElements || amounts[0].Attributes().Any(a => !a.IsNamespaceDeclaration)) return false;
        var value = amounts[0].Value;
        return value.StartsWith('-') && value.Length - (value.Contains('.') ? 1 : 0) <= 19 &&
            Regex.IsMatch(value, @"^-[0-9]+(?:\.[0-9]{1,6})?$", RegexOptions.CultureInvariant);
    }
}
