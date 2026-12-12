// Checks correction and credit-note references in French flow 10.1 reporting.
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

public static partial class FrenchTransactionReporting15Validator
{
    private static readonly HashSet<string> ReportingCorrections = ["384", "471", "472", "473"];
    private static readonly HashSet<string> ReportingCredits = ["261", "381", "396", "502", "503"];

    /// <summary>Checks selected correction and credit-note reference requirements.</summary>
    public static FrenchReporting15Result CheckReferences(byte[] xml)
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
            var invoices = reports[0].Elements("Invoice").Take(10001).ToArray();
            if (invoices.Length > 10000) throw new InvalidDataException();
            var inspected = 0;
            foreach (var invoice in invoices)
            {
                var types = invoice.Elements("TypeCode").Take(2).ToArray();
                if (types.Length != 1 || types[0].HasElements || string.IsNullOrWhiteSpace(types[0].Value)) { complete = false; continue; }
                var correction = ReportingCorrections.Contains(types[0].Value);
                var credit = ReportingCredits.Contains(types[0].Value);
                if (!correction && !credit) continue;
                var header = invoice.Elements("ReferencedDocument").Take(10001).ToArray();
                inspected += header.Length;
                if (inspected > 10000) { complete = false; break; }
                var headerStates = header.Select(ReferenceState).ToArray();
                if (headerStates.Any(state => state is null)) complete = false;
                if (correction)
                {
                    if (header.Length != 1 || headerStates[0] == false)
                        issues.Add(new Issue("france-reporting-1.5", "error", "A corrective invoice needs exactly one dated invoice reference.", "FR-PPF-G1-32"));
                }
                else if (!headerStates.Any(state => state == true))
                {
                    var lines = invoice.Elements("Line").Take(10001).ToArray();
                    inspected += lines.Length;
                    if (inspected > 10000) { complete = false; continue; }
                    if (lines.Length == 0)
                    {
                        if (!headerStates.Any(state => state is null))
                            issues.Add(new Issue("france-reporting-1.5", "error", "A credit note needs a dated invoice reference.", "FR-PPF-G1-32"));
                        continue;
                    }
                    foreach (var line in lines)
                    {
                        var refs = line.Elements("ReferencedDocument").Take(10001).ToArray();
                        inspected += refs.Length;
                        if (inspected > 10000) { complete = false; break; }
                        var states = refs.Select(ReferenceState).ToArray();
                        if (states.Any(state => state is null)) complete = false;
                        if (!states.Any(state => state == true) && !states.Any(state => state is null) && !headerStates.Any(state => state is null))
                            issues.Add(new Issue("france-reporting-1.5", "error", "Each credit-note line needs a dated invoice reference when none is provided at header level.", "FR-PPF-G1-32"));
                        if (issues.Count >= 998) { complete = false; break; }
                    }
                }
                if (inspected > 10000 || issues.Count >= 998) { complete = false; break; }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Some reporting references could not be assessed."));
        return new(complete, issues.AsReadOnly());
    }

    private static bool? ReferenceState(XElement reference)
    {
        var ids = reference.Elements("ID").Take(2).ToArray();
        var dates = reference.Elements("IssueDate").Take(2).ToArray();
        if (ids.Length > 1 || dates.Length > 1 || ids.Concat(dates).Any(e => e.HasElements ||
            e.Attributes().Any(a => !a.IsNamespaceDeclaration))) return null;
        return ids.Length == 1 && dates.Length == 1 && !string.IsNullOrWhiteSpace(ids[0].Value) && !string.IsNullOrWhiteSpace(dates[0].Value);
    }
}
