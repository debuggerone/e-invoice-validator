// Checks 1.4 reporting dates against the caller's independent control date.
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Authenticated evidence that the XML timestamp and supplied control date use the same local date basis.</summary>
public sealed record FrenchReporting14TimeBasisEvidence(string InputSha256, string LocalTimestamp, bool SameDateBasisAsControl);

internal static class FrenchReporting14ControlDates
{
    internal static FrenchReporting15Result Check(byte[] xml, string hash, XmlInputLimits limits, DateOnly? controlDate, FrenchReporting14TimeBasisEvidence? timeBasisEvidence)
    {
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            if (controlDate is null) throw new InvalidDataException();
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            var reports = root.Elements().Where(e => e.Name == XName.Get("TransactionsReport") || e.Name == XName.Get("PaymentsReport")).Take(2).ToArray();
            if (root.Name != XName.Get("Report") || reports.Length != 1) throw new InvalidDataException();
            var periods = reports[0].Elements("ReportPeriod").Take(2).ToArray();
            DateOnly? periodEnd = null;
            if (periods.Length != 1) complete = false;
            else
            {
                CheckDate(periods[0], "StartDate", "FR-PPF-G6-24");
                var ends = periods[0].Elements("EndDate").Take(2).ToArray();
                if (ends.Length != 1 || ends[0].HasElements || ends[0].Attributes().Any(a => !a.IsNamespaceDeclaration) ||
                    !DateOnly.TryParseExact(ends[0].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end)) complete = false;
                else
                {
                    periodEnd = end;
                    if (end >= controlDate.Value)
                        issues.Add(new Issue("france-reporting-1.4", "error", "The reporting period must end before the control date.", "FR-PPF-G7-43"));
                }
            }
            var documents = root.Elements("ReportDocument").Take(2).ToArray();
            var timestamps = documents.Elements("IssueDateTime").Elements("DateTimeString").Take(2).ToArray();
            if (documents.Length != 1 || timestamps.Length != 1 || timestamps[0].HasElements ||
                !DateTime.TryParseExact(timestamps[0].Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var created)) complete = false;
            else if (timeBasisEvidence is null || !string.Equals(timeBasisEvidence.InputSha256, hash, StringComparison.OrdinalIgnoreCase) ||
                timeBasisEvidence.LocalTimestamp != timestamps[0].Value || !timeBasisEvidence.SameDateBasisAsControl) complete = false;
            else
            {
                var creationDate = DateOnly.FromDateTime(created);
                if (creationDate >= controlDate.Value || periodEnd is DateOnly last && creationDate <= last)
                    issues.Add(new Issue("france-reporting-1.4", "error", "The creation date must precede the control date and follow the period end.", "FR-PPF-G7-43"));
            }
            var groups = reports[0].Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
            if (groups.Length is 0 or > 10000) throw new InvalidDataException();
            foreach (var group in groups)
            {
                if (reports[0].Name == XName.Get("TransactionsReport"))
                    CheckDate(group, group.Name == XName.Get("Invoice") ? "IssueDate" : "Date", "FR-PPF-G1-07");
                else
                {
                    if (group.Name == XName.Get("Invoice")) CheckDate(group, "IssueDate", "FR-PPF-G1-07");
                    var payments = group.Elements("Payment").Take(2).ToArray();
                    if (payments.Length != 1) complete = false;
                    else CheckDate(payments[0], "Date", "FR-PPF-G1-07");
                }
                if (issues.Count >= 998) { complete = false; break; }
            }
            void CheckDate(XElement parent, string name, string rule)
            {
                var values = parent.Elements(name).Take(2).ToArray();
                if (values.Length != 1 || values[0].HasElements || values[0].Attributes().Any(a => !a.IsNamespaceDeclaration) ||
                    !DateOnly.TryParseExact(values[0].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                { complete = false; return; }
                if (date > controlDate.Value)
                    issues.Add(new Issue("france-reporting-1.4", "error", "The reporting date is after the supplied control date.", rule));
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.4", "information", "A control date, unambiguous reporting dates and authenticated comparable timestamp basis are required for these checks."));
        return new(complete, issues.AsReadOnly());
    }
}
