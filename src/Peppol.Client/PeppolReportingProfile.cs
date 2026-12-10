// Defines profile information for Peppol reporting documents.

using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Peppol.Core;

namespace Peppol.Client;

internal static class PeppolReportingProfile
{
    public static bool ValidateRouting(Message message, Participant? authority, string? senderAccessPointId)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (authority is null || !string.Equals(PeppolIdentifiers.ParticipantId(authority), PeppolIdentifiers.ParticipantId(message.Receiver), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Report recipient is not the configured reporting authority.");
        if (message.Payload is null || message.Payload.Length is 0 or > 20_000_000)
            throw new InvalidDataException("Invalid report size.");
        using var source = new MemoryStream(message.Payload, writable: false);
        using var reader = XmlReader.Create(source, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 20_000_000
        });
        var root = XDocument.Load(reader).Root ?? throw new InvalidDataException("Missing report root.");
        XNamespace tsr = "urn:fdc:peppol:transaction-statistics-report:1.0";
        XNamespace eusr = "urn:fdc:peppol:end-user-statistics-report:1.1";
        var transaction = root.Name == tsr + "TransactionStatisticsReport";
        if (!transaction && root.Name != eusr + "EndUserStatisticsReport")
            throw new InvalidDataException("Unsupported report root.");
        var ns = transaction ? tsr : eusr;
        static XElement Single(IEnumerable<XElement> nodes)
        {
            var items = nodes.Take(2).ToArray();
            return items.Length == 1 ? items[0] : throw new InvalidDataException("Missing or ambiguous report field.");
        }
        var customization = Single(root.Elements(ns + "CustomizationID")).Value;
        var process = Single(root.Elements(ns + "ProfileID")).Value;
        var header = Single(root.Elements(ns + "Header"));
        var reporter = Single(header.Elements(ns + "ReporterID"));
        var period = Single(header.Elements(ns + "ReportPeriod"));
        var endText = Single(period.Elements(ns + "EndDate")).Value;
        if (string.IsNullOrWhiteSpace(senderAccessPointId) || reporter.Value != senderAccessPointId ||
            (string?)reporter.Attribute("schemeID") != "CertSubjectCN" || process != message.Capability.Process ||
            message.Capability.DocumentType != ns.NamespaceName + "::" + root.Name.LocalName + "##" + customization + "::" + (transaction ? "1.0" : "1.1") ||
            !DateOnly.TryParseExact(endText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) ||
            end >= DateOnly.FromDateTime(DateTime.UtcNow))
            throw new InvalidDataException("Report identity, routing or reporting period does not match the AS4 submission.");
        return transaction;
    }
}
