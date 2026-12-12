// Selected reporting checks from the supplied FNFE 1.4 Flux 10 Schematron.
using System.Text;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Selected checks from the FNFE 1.4 Flux 10 package, not complete 1.4 validation.</summary>
public static class FrenchReporting14Validator
{
    /// <summary>Checks the transmission identifier length and timestamp year for either report type.</summary>
    public static FrenchReporting15Result CheckTransmissionFields(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var documents = root.Elements("ReportDocument").Take(2).ToArray();
            if (documents.Length != 1) throw new InvalidDataException();
            var ids = documents[0].Elements("Id").Take(2).ToArray();
            if (ids.Length != 1 || ids[0].HasElements || ids[0].Attributes().Any(a => !a.IsNamespaceDeclaration)) complete = false;
            else if (ids[0].Value.EnumerateRunes().Count() > 50)
                issues.Add(new Issue("france-reporting-1.4", "error", "The transmission identifier exceeds 50 characters.", "FR-PPF-G1-104"));
            var timestamps = documents[0].Elements("IssueDateTime").Take(2).ToArray();
            var dates = timestamps.Length == 1 ? timestamps[0].Elements("DateTimeString").Take(2).ToArray() : [];
            if (timestamps.Length != 1 || dates.Length != 1 || dates[0].HasElements) complete = false;
            else
            {
                var value = dates[0].Value;
                if (value.Length != 14 || value.Any(c => c is < '0' or > '9'))
                    issues.Add(new Issue("france-reporting-1.4", "error", "The transmission timestamp must contain 14 digits.", "FR-PPF-G7-53"));
                else
                {
                    var year = (value[0] - '0') * 1000 + (value[1] - '0') * 100 + (value[2] - '0') * 10 + value[3] - '0';
                    if (year is < 2000 or > 2099)
                        issues.Add(new Issue("france-reporting-1.4", "error", "The transmission timestamp year must be between 2000 and 2099.", "FR-PPF-G1-36"));
                }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.4", "information", "Some selected transmission fields could not be assessed unambiguously."));
        return new(complete, issues.AsReadOnly());
    }
}
