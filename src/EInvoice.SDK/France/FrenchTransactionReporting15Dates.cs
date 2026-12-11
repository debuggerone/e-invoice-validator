// Checks the dates of invoices and aggregated transactions in French flow 10 reports.
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

public static partial class FrenchTransactionReporting15Validator
{
    /// <summary>Checks selected transaction dates against an explicitly supplied control date.</summary>
    public static FrenchReporting15Result CheckDates(byte[] xml, DateOnly controlDate)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length != 1) throw new InvalidDataException();
            var groups = reports[0].Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
            if (groups.Length is 0 or > 10000) throw new InvalidDataException();
            var examined = 0;
            void CheckDate(XElement parent, string name, bool required, bool mustNotBeFuture = true)
            {
                if (++examined > 10000 || issues.Count >= 998) { complete = false; return; }
                var values = parent.Elements(name).Take(2).ToArray();
                if (values.Length > 1 || values.Any(value => value.HasElements)) { complete = false; return; }
                if (values.Length == 0)
                {
                    if (required) issues.Add(new Issue("france-reporting-1.5", "error", "A required transaction date is missing.", "FR-PPF-G1-09"));
                    return;
                }
                if (!DateOnly.TryParseExact(values[0].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    issues.Add(new Issue("france-reporting-1.5", "error", "A transaction date has an invalid format or calendar value.", "FR-PPF-G1-09"));
                    return;
                }
                if (date.Year is < 2000 or > 2099)
                    issues.Add(new Issue("france-reporting-1.5", "error", "A transaction date is outside the permitted years.", "FR-PPF-G1-36"));
                if (mustNotBeFuture && date > controlDate)
                    issues.Add(new Issue("france-reporting-1.5", "error", "A transaction date is after the control date.", "FR-PPF-G1-07"));
            }
            foreach (var group in groups)
            {
                if (group.Name == XName.Get("Transactions")) CheckDate(group, "Date", true);
                else
                {
                    CheckDate(group, "IssueDate", true);
                    CheckDate(group, "DueDate", false, mustNotBeFuture: false);
                    var deliveries = group.Elements("Delivery").Take(2).ToArray();
                    if (deliveries.Length > 1) complete = false;
                    else if (deliveries.Length == 1) CheckDate(deliveries[0], "Date", false, mustNotBeFuture: false);
                    foreach (var period in group.Elements("InvoicePeriod").Concat(group.Elements("Line").Elements("InvoicePeriod")))
                    {
                        if (examined > 10000 || issues.Count >= 998) { complete = false; break; }
                        CheckDate(period, "StartDate", false, mustNotBeFuture: false);
                        CheckDate(period, "EndDate", false, mustNotBeFuture: false);
                        var starts = period.Elements("StartDate").Take(2).ToArray();
                        var ends = period.Elements("EndDate").Take(2).ToArray();
                        if (starts.Length == 1 && ends.Length == 1 && !starts[0].HasElements && !ends[0].HasElements &&
                            DateOnly.TryParseExact(starts[0].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) &&
                            DateOnly.TryParseExact(ends[0].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) && end < start)
                            issues.Add(new Issue("france-reporting-1.5", "error", "An invoice period end cannot precede its start.", "FR-PPF-G6-20"));
                    }
                    foreach (var reference in group.Elements("ReferencedDocument").Concat(group.Elements("Line").Elements("ReferencedDocument")))
                    {
                        if (examined > 10000 || issues.Count >= 998) { complete = false; break; }
                        CheckDate(reference, "IssueDate", false);
                    }
                }
                if (examined > 10000 || issues.Count >= 998) { complete = false; break; }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Some reporting dates could not be assessed."));
        return new(complete, issues.AsReadOnly());
    }
}
