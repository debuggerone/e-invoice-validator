// Checks the reporting creation timestamp's independently supplied time basis.
using System.Globalization;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated time-basis evidence for the exact report timestamp.</summary>
public sealed record FrenchReportingTimestampEvidence(string InputSha256, string LocalTimestamp, bool UsesParisTime);

/// <summary>Checks the time basis of the flow 10 creation timestamp.</summary>
public static class FrenchReporting15Timestamp
{
    public static FrenchReporting15Result Check(byte[] xml, FrenchReportingTimestampEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException();
            var snapshot = (byte[])xml.Clone();
            var root = FrenchBoundedXml.Load(snapshot);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var documents = root.Elements("ReportDocument").Take(2).ToArray();
            var containers = documents.Elements("IssueDateTime").Take(2).ToArray();
            var values = containers.Elements("DateTimeString").Take(2).ToArray();
            if (documents.Length != 1 || containers.Length != 1 || values.Length != 1 || values[0].HasElements ||
                !DateTime.TryParseExact(values[0].Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                throw new InvalidDataException();
            var hash = Convert.ToHexString(SHA256.HashData(snapshot));
            if (evidence is null || !string.Equals(evidence.InputSha256, hash, StringComparison.OrdinalIgnoreCase) || evidence.LocalTimestamp != values[0].Value)
                return new(false, [new Issue("france-reporting-1.5", "information", "Authenticated Paris time-basis evidence for the report timestamp is unavailable.", "FR-PPF-G7-53")]);
            return evidence.UsesParisTime ? new(true, []) :
                new(true, [new Issue("france-reporting-1.5", "error", "The supplied evidence states that the report timestamp does not use Paris time.", "FR-PPF-G7-53")]);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-reporting-1.5", "information", "The report timestamp time basis could not be checked unambiguously.", "FR-PPF-G7-53")]);
        }
    }
}
