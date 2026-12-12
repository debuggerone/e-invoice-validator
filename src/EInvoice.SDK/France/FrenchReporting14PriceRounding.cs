// Reconciles binary stylesheet arithmetic with the 1.4 annex's decimal price tolerance.
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace EInvoice.SDK.France;

internal static class FrenchReporting14PriceRounding
{
    internal static bool AnnexAllows(XElement root, XElement assertion)
    {
        var text = assertion.Element(XName.Get("text", "http://purl.oclc.org/dsdl/svrl"))?.Value;
        var test = (string?)assertion.Attribute("test");
        var location = (string?)assertion.Attribute("location");
        const string expectedTest = "not($prixValides) or abs(number(PriceAmount) - (number(AllowanceChargeBaseAmount) - number(AllowanceChargeAmount))) <= 0.01";
        if (text?.StartsWith("[G1.55]", StringComparison.Ordinal) != true || test != expectedTest || location is null || location.Length > 240) return false;
        var match = Regex.Match(location, @"^/Report\[1\]/TransactionsReport\[1\]/Invoice\[([1-9][0-9]{0,4})\]/Line\[([1-9][0-9]{0,4})\]/Price\[1\]$", RegexOptions.CultureInvariant);
        if (!match.Success || root.Name != XName.Get("Report") ||
            !int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var invoiceIndex) || invoiceIndex > 10000 ||
            !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var lineIndex) || lineIndex > 10000) return false;
        var reports = root.Elements("TransactionsReport").Take(2).ToArray();
        if (reports.Length != 1) return false;
        var invoice = reports[0].Elements("Invoice").Skip(invoiceIndex - 1).FirstOrDefault();
        var line = invoice?.Elements("Line").Skip(lineIndex - 1).FirstOrDefault();
        var prices = line?.Elements("Price").Take(2).ToArray() ?? [];
        if (prices.Length != 1) return false;
        if (!Amount(prices[0], "PriceAmount", out var net) || !Amount(prices[0], "AllowanceChargeBaseAmount", out var gross) ||
            !Amount(prices[0], "AllowanceChargeAmount", out var adjustment)) return false;
        try { return Math.Abs(net - (gross - adjustment)) <= 0.01m; }
        catch (OverflowException) { return false; }
    }

    private static bool Amount(XElement parent, string name, out decimal amount)
    {
        amount = 0;
        var values = parent.Elements(name).Take(2).ToArray();
        if (values.Length != 1 || values[0].HasElements || values[0].Attributes().Any(a => !a.IsNamespaceDeclaration)) return false;
        var value = values[0].Value;
        if (value.Length > 20 || value.Length - (value.Contains('.') ? 1 : 0) > 19 ||
            !Regex.IsMatch(value, @"^[0-9]+(?:\.[0-9]{1,6})?$", RegexOptions.CultureInvariant)) return false;
        return decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount);
    }
}
