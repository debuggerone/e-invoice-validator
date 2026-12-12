// Reconciles the 1.4 annex and stylesheet invoice-period comparison.
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace EInvoice.SDK.France;

internal static class FrenchReporting14PeriodConflict
{
    internal static bool AnnexAllows(XElement root, XElement assertion)
    {
        var text = assertion.Element(XName.Get("text", "http://purl.oclc.org/dsdl/svrl"))?.Value;
        var test = (string?)assertion.Attribute("test");
        var location = (string?)assertion.Attribute("location");
        if (text?.StartsWith("[G6.25]", StringComparison.Ordinal) != true || test != "EndDate > StartDate" || location is null || location.Length > 240) return false;
        var match = Regex.Match(location, @"^/Report\[1\]/TransactionsReport\[1\]/Invoice\[([1-9][0-9]{0,4})\](?:/Line\[([1-9][0-9]{0,4})\])?/InvoicePeriod\[1\]$", RegexOptions.CultureInvariant);
        if (!match.Success || root.Name != XName.Get("Report") ||
            !int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var invoiceIndex) || invoiceIndex > 10000) return false;
        var reports = root.Elements("TransactionsReport").Take(2).ToArray();
        if (reports.Length != 1) return false;
        var owner = reports[0].Elements("Invoice").Skip(invoiceIndex - 1).FirstOrDefault();
        if (owner is null) return false;
        if (match.Groups[2].Success)
        {
            if (!int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var lineIndex) || lineIndex > 10000) return false;
            owner = owner.Elements("Line").Skip(lineIndex - 1).FirstOrDefault();
            if (owner is null) return false;
        }
        var periods = owner.Elements("InvoicePeriod").Take(2).ToArray();
        if (periods.Length != 1) return false;
        var starts = periods[0].Elements("StartDate").Take(2).ToArray();
        var ends = periods[0].Elements("EndDate").Take(2).ToArray();
        return starts.Length == 1 && ends.Length == 1 && !starts[0].HasElements && !ends[0].HasElements &&
            !starts[0].Attributes().Any(a => !a.IsNamespaceDeclaration) && !ends[0].Attributes().Any(a => !a.IsNamespaceDeclaration) &&
            DateOnly.TryParseExact(starts[0].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) &&
            DateOnly.TryParseExact(ends[0].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) && start == end;
    }
}
