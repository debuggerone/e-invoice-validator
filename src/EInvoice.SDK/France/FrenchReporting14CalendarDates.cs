// Complements the FNFE 1.4 date-shape assertions with calendar validity.
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

internal static class FrenchReporting14CalendarDates
{
    internal static FrenchReporting15Result Check(byte[] xml, XmlInputLimits limits)
    {
        var issues = new List<Issue>();
        var complete = true;
        var examined = 0;
        try
        {
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var documents = root.Elements("ReportDocument").Take(2).ToArray();
            var timestamps = documents.Elements("IssueDateTime").Elements("DateTimeString").Take(2).ToArray();
            if (documents.Length != 1 || timestamps.Length != 1) complete = false;
            else if (timestamps[0].HasElements || timestamps[0].Attributes().Any(a => !a.IsNamespaceDeclaration)) complete = false;
            else if (!DateTime.TryParseExact(timestamps[0].Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                issues.Add(new Issue("france-reporting-1.4", "error", "The transmission timestamp is not a valid calendar date and time.", "FR-PPF-G7-53"));
            var reports = root.Elements().Where(e => e.Name == XName.Get("TransactionsReport") || e.Name == XName.Get("PaymentsReport")).Take(2).ToArray();
            if (reports.Length != 1) throw new InvalidDataException();
            var report = reports[0];
            var groups = report.Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
            if (groups.Length is 0 or > 10000) throw new InvalidDataException();
            CheckDates(report.Elements("ReportPeriod").Elements().Where(e => e.Name == XName.Get("StartDate") || e.Name == XName.Get("EndDate")));
            foreach (var group in groups)
            {
                if (report.Name == XName.Get("PaymentsReport"))
                {
                    if (group.Name == XName.Get("Invoice")) CheckDates(group.Elements("IssueDate"));
                    CheckDates(group.Elements("Payment").Elements("Date"));
                }
                else if (group.Name == XName.Get("Transactions")) CheckDates(group.Elements("Date"));
                else
                {
                    CheckDates(group.Elements().Where(e => e.Name == XName.Get("IssueDate") || e.Name == XName.Get("DueDate")));
                    CheckDates(group.Elements("Delivery").Elements("Date"));
                    var lines = group.Elements("Line");
                    CheckDates(group.Elements("ReferencedDocument").Concat(lines.Elements("ReferencedDocument")).Elements("IssueDate"));
                    CheckDates(group.Elements("InvoicePeriod").Concat(lines.Elements("InvoicePeriod")).Elements()
                        .Where(e => e.Name == XName.Get("StartDate") || e.Name == XName.Get("EndDate")));
                }
                if (examined > 10000 || issues.Count >= 998) { complete = false; break; }
            }
            void CheckDates(IEnumerable<XElement> dates)
            {
                foreach (var date in dates)
                {
                    if (++examined > 10000 || issues.Count >= 998) { complete = false; break; }
                    if (date.HasElements || date.Attributes().Any(a => !a.IsNamespaceDeclaration)) { complete = false; continue; }
                    if (!DateOnly.TryParseExact(date.Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                        issues.Add(new Issue("france-reporting-1.4", "error", "A reporting date is not a valid calendar date in yyyyMMdd format.", "FR-PPF-G1-09"));
                }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.4", "information", "Some reporting calendar dates could not be assessed unambiguously."));
        return new(complete, issues.AsReadOnly());
    }
}
