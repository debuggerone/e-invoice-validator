// Checks the reported creation timestamp against authenticated platform facts.
using System.Globalization;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated creation facts bound to the report, timestamp and exact sender identifier.</summary>
public sealed record FrenchReportingCreationEvidence(string InputSha256, string LocalTimestamp, string SenderScheme, string SenderId,
    bool? GeneratedByIssuingPlatform, bool? GeneratedAtCreation, bool? GeneratedByPublicPlatform = null, bool? MatchesProcessingTimestamp = null);

/// <summary>Checks G7.40 without inferring creation events or platform identity from XML alone.</summary>
public static class FrenchReporting15Creation
{
    /// <remarks>The caller authenticates the creation event, platform relationships and time basis. The hash provides binding only.</remarks>
    public static FrenchReporting15Result Check(byte[] xml, FrenchReportingCreationEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException();
            var snapshot = (byte[])xml.Clone();
            var root = FrenchBoundedXml.Load(snapshot);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var documents = root.Elements("ReportDocument").Take(2).ToArray();
            var times = documents.Elements("IssueDateTime").Take(2).ToArray();
            var timestamps = times.Elements("DateTimeString").Take(2).ToArray();
            var senders = documents.Elements("Sender").Take(2).ToArray();
            var ids = senders.Elements("Id").Take(2).ToArray();
            var roles = senders.Elements("RoleCode").Take(2).ToArray();
            if (documents.Length != 1 || times.Length != 1 || timestamps.Length != 1 || timestamps[0].HasElements ||
                timestamps[0].Value.Length != 14 || !timestamps[0].Value.All(char.IsAsciiDigit) ||
                !DateTime.TryParseExact(timestamps[0].Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ||
                senders.Length != 1 || ids.Length != 1 || ids[0].HasElements || roles.Length != 1 || roles[0].HasElements ||
                ids[0].Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != "schemeId") ||
                roles[0].Attributes().Any(a => !a.IsNamespaceDeclaration) || timestamps[0].Attributes().Any(a => !a.IsNamespaceDeclaration) ||
                string.IsNullOrWhiteSpace(ids[0].Value) || string.IsNullOrWhiteSpace((string?)ids[0].Attribute("schemeId")))
                return Incomplete("The report timestamp or sender cannot be identified unambiguously.");
            if (evidence is null || !string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(snapshot)), StringComparison.OrdinalIgnoreCase) ||
                evidence.LocalTimestamp != timestamps[0].Value || evidence.SenderId != ids[0].Value ||
                evidence.SenderScheme != (string?)ids[0].Attribute("schemeId"))
                return Incomplete("Creation evidence is missing or not bound to this report, timestamp and sender.");
            static bool? Both(bool? left, bool? right) => left == false || right == false ? false : left == true && right == true ? true : null;
            var current = Both(evidence.GeneratedByIssuingPlatform, evidence.GeneratedAtCreation);
            if (roles[0].Value == "WK") return current switch
            {
                true => new(true, []),
                false => Violation(),
                _ => Incomplete("The issuing platform or creation-time fact is unknown.")
            };
            if (roles[0].Value != "DFH") return Incomplete("The source does not resolve creation checks for this sender role.");
            // The correction column distinguishes the public platform and its
            // processing time; assess only when both descriptions agree.
            var historical = Both(evidence.GeneratedByPublicPlatform, evidence.MatchesProcessingTimestamp);
            if (current == true && historical == true) return new(true, []);
            if (current == false && historical == false) return Violation();
            return current is not null && historical is not null
                ? Incomplete("The source interpretations of the public-platform timestamp disagree for the supplied facts.")
                : Incomplete("Public-platform creation or processing facts are incomplete.");
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete("The report timestamp and sender could not be read."); }
    }

    private static FrenchReporting15Result Incomplete(string message) => new(false,
        [new Issue("france-reporting-1.5", "information", message, "FR-PPF-G7-40")]);

    private static FrenchReporting15Result Violation() => new(true,
        [new Issue("france-reporting-1.5", "error", "The authenticated creation facts do not satisfy the applicable timestamp requirement.", "FR-PPF-G7-40")]);
}
