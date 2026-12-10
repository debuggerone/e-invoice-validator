// Builds end-user activity data for Peppol statistics reporting.

using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Peppol.Client;

/// <summary>One effective end-user participation supported by a positive transport acknowledgement.</summary>
public sealed record PeppolEndUserActivity(string EndUserKey, DateOnly ReportingDate, PeppolTransactionDirection Direction,
    string Country, string DocumentScheme, string DocumentType, string ProcessScheme, string Process);

/// <summary>
/// Constructs EUSR XML from caller-supplied effective end-user activity. The caller
/// must reliably resolve multiple identifiers to the same end user, supply complete
/// authenticated activity and validate official code lists and report schematrons.
/// </summary>
public static class EndUserStatisticsReport
{
    private static readonly XNamespace Ns = "urn:fdc:peppol:end-user-statistics-report:1.1";
    private sealed record DocumentKey(string Scheme, string Value);
    private sealed record ProcessKey(DocumentKey Document, string Scheme, string Value);
    private sealed record DocumentCountryKey(DocumentKey Document, string Country);
    private sealed record ProcessCountryKey(ProcessKey Process, string Country);

    public static byte[] Create(string reporterId, DateOnly start, DateOnly end, IEnumerable<PeppolEndUserActivity> activity)
    {
        Validate(reporterId, nameof(reporterId));
        ArgumentNullException.ThrowIfNull(activity);
        if (start == default || start.Day != 1 || end != new DateOnly(start.Year, start.Month, DateTime.DaysInMonth(start.Year, start.Month)))
            throw new ArgumentException("Report period must be a complete calendar month.");
        var rows = new List<PeppolEndUserActivity>();
        foreach (var item in activity)
        {
            if (item is null || !Enum.IsDefined(item.Direction))
                throw new ArgumentException("Invalid end-user activity.");
            if (item.ReportingDate < start || item.ReportingDate > end)
                continue;
            Validate(item.EndUserKey, "EndUserKey");
            Validate(item.DocumentScheme, "DocumentScheme");
            Validate(item.DocumentType, "DocumentType");
            Validate(item.ProcessScheme, "ProcessScheme");
            Validate(item.Process, "Process");
            if (!PeppolReportingCountries.EndUser(item.Country))
                throw new ArgumentException("End-user country is not in the pinned EUSR code list.");
            if (item.DocumentType.StartsWith("urn:fdc:peppol:transaction-statistics-report:", StringComparison.Ordinal) ||
                item.DocumentType.StartsWith("urn:fdc:peppol:end-user-statistics-report:", StringComparison.Ordinal))
                continue;
            rows.Add(item);
        }
        XElement Key(string meta, string scheme, string value) => new(Ns + "Key", new XAttribute("metaSchemeID", meta), new XAttribute("schemeID", scheme), value);
        XElement Counts(string element, IEnumerable<PeppolEndUserActivity> values, params object[] prefix)
        {
            var items = values.ToArray();
            var sent = items.Where(x => x.Direction == PeppolTransactionDirection.Outgoing).Select(x => x.EndUserKey).ToHashSet(StringComparer.Ordinal);
            var received = items.Where(x => x.Direction == PeppolTransactionDirection.Incoming).Select(x => x.EndUserKey).ToHashSet(StringComparer.Ordinal);
            var union = new HashSet<string>(sent, StringComparer.Ordinal);
            union.UnionWith(received);
            return new XElement(Ns + element, prefix, new XElement(Ns + "SendingEndUsers", sent.Count),
                new XElement(Ns + "ReceivingEndUsers", received.Count), new XElement(Ns + "SendingOrReceivingEndUsers", union.Count));
        }
        DocumentKey Document(PeppolEndUserActivity row) => new(row.DocumentScheme, row.DocumentType);
        ProcessKey Process(PeppolEndUserActivity row) => new(Document(row), row.ProcessScheme, row.Process);
        XElement DocKey(DocumentKey key) => Key("DT", key.Scheme, key.Value);
        XElement ProcKey(ProcessKey key) => Key("PR", key.Scheme, key.Value);
        XElement CountryKey(string country) => Key("CC", "EndUserCountry", country);
        var root = new XElement(Ns + "EndUserStatisticsReport",
            new XElement(Ns + "CustomizationID", "urn:fdc:peppol.eu:edec:trns:end-user-statistics-report:1.1"),
            new XElement(Ns + "ProfileID", "urn:fdc:peppol.eu:edec:bis:reporting:1.0"),
            new XElement(Ns + "Header", new XElement(Ns + "ReportPeriod", new XElement(Ns + "StartDate", Date(start)),
                new XElement(Ns + "EndDate", Date(end))), new XElement(Ns + "ReporterID", new XAttribute("schemeID", "CertSubjectCN"), reporterId)),
            Counts("FullSet", rows));
        foreach (var group in rows.GroupBy(Process))
            root.Add(Counts("Subset", group, new XAttribute("type", "PerDT-PR"), DocKey(group.Key.Document), ProcKey(group.Key)));
        foreach (var group in rows.GroupBy(x => x.Country))
            root.Add(Counts("Subset", group, new XAttribute("type", "PerEUC"), CountryKey(group.Key)));
        foreach (var group in rows.GroupBy(x => new DocumentCountryKey(Document(x), x.Country)))
            root.Add(Counts("Subset", group, new XAttribute("type", "PerDT-EUC"), DocKey(group.Key.Document), CountryKey(group.Key.Country)));
        foreach (var group in rows.GroupBy(x => new ProcessCountryKey(Process(x), x.Country)))
            root.Add(Counts("Subset", group, new XAttribute("type", "PerDT-PR-EUC"), DocKey(group.Key.Process.Document), ProcKey(group.Key.Process), CountryKey(group.Key.Country)));
        return Encoding.UTF8.GetBytes(new XDocument(root).ToString(SaveOptions.DisableFormatting));
    }

    private static string Date(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static void Validate(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 4096 || value.Any(char.IsControl))
            throw new ArgumentException("Invalid reporting value.", name);
    }
}
