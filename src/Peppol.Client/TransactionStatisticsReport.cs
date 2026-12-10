// Defines transaction data and reports for Peppol statistics.

using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Peppol.Client;

public enum PeppolTransactionDirection
{
    Incoming, Outgoing
}

/// <summary>One deduplicated and positively acknowledged Peppol dataset.</summary>
public sealed record AcknowledgedPeppolTransaction(string MessageId, DateOnly ReportingDate,
    PeppolTransactionDirection Direction, string CounterpartyProviderId, string TransportProfile,
    string DocumentTypeScheme, string DocumentType, string ProcessScheme, string Process,
    string? SenderCountry = null, string? ReceiverCountry = null);

/// <summary>
/// Constructs transaction-statistics XML from caller-supplied, authenticated
/// positive acknowledgements. The caller owns evidence, completeness, reporting
/// date policy, code-list validation and official XSD/Schematron validation.
/// </summary>
public static class TransactionStatisticsReport
{
    private static readonly XNamespace Ns = "urn:fdc:peppol:transaction-statistics-report:1.0";
    private const string Customization = "urn:fdc:peppol.eu:edec:trns:transaction-statistics-reporting:1.0";
    private const string Profile = "urn:fdc:peppol.eu:edec:bis:reporting:1.0";
    private sealed record ProviderKey(string Provider, string DocumentScheme, string DocumentType, string ProcessScheme, string Process);
    private sealed record CountryKey(ProviderKey Provider, string Sender, string Receiver);

    public static byte[] Create(string reporterId, DateOnly periodStart, DateOnly periodEnd,
        IEnumerable<AcknowledgedPeppolTransaction> acknowledgedTransactions)
    {
        Validate(reporterId, nameof(reporterId));
        ArgumentNullException.ThrowIfNull(acknowledgedTransactions);
        if (periodStart == default || periodEnd < periodStart || periodStart.Day != 1 ||
            periodEnd != new DateOnly(periodStart.Year, periodStart.Month, DateTime.DaysInMonth(periodStart.Year, periodStart.Month)))
            throw new ArgumentException("Report period must be a complete calendar month.");
        var entries = new List<AcknowledgedPeppolTransaction>();
        var seen = new HashSet<(PeppolTransactionDirection, string)>();
        foreach (var tx in acknowledgedTransactions)
        {
            if (tx is null || !Enum.IsDefined(tx.Direction))
                throw new ArgumentException("Invalid transaction record.");
            Validate(tx.MessageId, "MessageId");
            if (tx.ReportingDate < periodStart || tx.ReportingDate > periodEnd)
                continue;
            if (!seen.Add((tx.Direction, tx.MessageId)))
                throw new ArgumentException("Duplicate transaction message ID and direction.");
            Validate(tx.CounterpartyProviderId, "CounterpartyProviderId");
            Validate(tx.TransportProfile, "TransportProfile");
            if (!string.Equals(tx.TransportProfile, VerifiedSmpMetadata.As4Profile, StringComparison.Ordinal))
                throw new ArgumentException("The reporting path supports only the configured AS4 v2 transport profile.");
            Validate(tx.DocumentTypeScheme, "DocumentTypeScheme");
            Validate(tx.DocumentType, "DocumentType");
            Validate(tx.ProcessScheme, "ProcessScheme");
            Validate(tx.Process, "Process");
            // Reports themselves must not be included in transaction statistics.
            if (tx.DocumentType.StartsWith("urn:fdc:peppol:transaction-statistics-report:", StringComparison.Ordinal) ||
                tx.DocumentType.StartsWith("urn:fdc:peppol:end-user-statistics-report:", StringComparison.Ordinal))
                continue;
            if (tx.Direction == PeppolTransactionDirection.Incoming && (!Country(tx.SenderCountry) || !Country(tx.ReceiverCountry)))
                throw new ArgumentException("Incoming transactions require sender and receiver country codes.");
            entries.Add(tx);
        }
        XElement Key(string meta, string scheme, string value) => new(Ns + "Key", new XAttribute("metaSchemeID", meta), new XAttribute("schemeID", scheme), value);
        XElement Counts(IEnumerable<AcknowledgedPeppolTransaction> items) => new(Ns + "Total",
            new XElement(Ns + "Incoming", items.Count(x => x.Direction == PeppolTransactionDirection.Incoming)),
            new XElement(Ns + "Outgoing", items.Count(x => x.Direction == PeppolTransactionDirection.Outgoing)));
        XElement Subtotal(string type, IEnumerable<XElement> keys, IEnumerable<AcknowledgedPeppolTransaction> items) => new(Ns + "Subtotal",
            new XAttribute("type", type), keys,
            new XElement(Ns + "Incoming", items.Count(x => x.Direction == PeppolTransactionDirection.Incoming)),
            new XElement(Ns + "Outgoing", items.Count(x => x.Direction == PeppolTransactionDirection.Outgoing)));
        IEnumerable<XElement> ProviderKeys(ProviderKey key) => new[] { Key("SP", "CertSubjectCN", key.Provider),
            Key("DT", key.DocumentScheme, key.DocumentType), Key("PR", key.ProcessScheme, key.Process) };
        ProviderKey Provider(AcknowledgedPeppolTransaction tx) => new(tx.CounterpartyProviderId, tx.DocumentTypeScheme, tx.DocumentType, tx.ProcessScheme, tx.Process);
        var root = new XElement(Ns + "TransactionStatisticsReport", new XElement(Ns + "CustomizationID", Customization),
            new XElement(Ns + "ProfileID", Profile), new XElement(Ns + "Header",
                new XElement(Ns + "ReportPeriod", new XElement(Ns + "StartDate", Date(periodStart)), new XElement(Ns + "EndDate", Date(periodEnd))),
                new XElement(Ns + "ReporterID", new XAttribute("schemeID", "CertSubjectCN"), reporterId)), Counts(entries));
        foreach (var group in entries.GroupBy(x => x.TransportProfile).OrderBy(x => x.Key, StringComparer.Ordinal))
            root.Add(Subtotal("PerTP", new[] { Key("TP", "Peppol", group.Key) }, group));
        foreach (var group in entries.GroupBy(Provider).OrderBy(x => x.Key.Provider, StringComparer.Ordinal).ThenBy(x => x.Key.DocumentType, StringComparer.Ordinal).ThenBy(x => x.Key.Process, StringComparer.Ordinal))
            root.Add(Subtotal("PerSP-DT-PR", ProviderKeys(group.Key), group));
        foreach (var group in entries.Where(x => x.Direction == PeppolTransactionDirection.Incoming)
            .GroupBy(x => new CountryKey(Provider(x), x.SenderCountry!, x.ReceiverCountry!))
            .OrderBy(x => x.Key.Provider.Provider, StringComparer.Ordinal).ThenBy(x => x.Key.Provider.DocumentType, StringComparer.Ordinal)
            .ThenBy(x => x.Key.Provider.Process, StringComparer.Ordinal).ThenBy(x => x.Key.Sender, StringComparer.Ordinal).ThenBy(x => x.Key.Receiver, StringComparer.Ordinal))
            root.Add(Subtotal("PerSP-DT-PR-CC", ProviderKeys(group.Key.Provider).Concat(new[] {
                Key("CC", "SenderCountry", group.Key.Sender), Key("CC", "ReceiverCountry", group.Key.Receiver) }), group));
        return Encoding.UTF8.GetBytes(new XDocument(root).ToString(SaveOptions.DisableFormatting));
    }

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static bool Country(string? value) => PeppolReportingCountries.Transaction(value);
    private static void Validate(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 4096 || value.Any(char.IsControl))
            throw new ArgumentException("Invalid reporting value.", name);
    }
}
