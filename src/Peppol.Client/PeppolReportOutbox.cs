// Queues Peppol reporting documents for delivery.

using Peppol.Core;

namespace Peppol.Client;

/// <summary>
/// Queues a report produced from a reconciled journal snapshot. The operator
/// supplies the current Peppol reporting recipient and authorisation; this class
/// does not submit or claim acceptance of a report.
/// </summary>
public sealed class PeppolReportOutbox
{
    private const string Process = "urn:fdc:peppol.eu:edec:bis:reporting:1.0";
    private const string Tsr = "urn:fdc:peppol:transaction-statistics-report:1.0::TransactionStatisticsReport##urn:fdc:peppol.eu:edec:trns:transaction-statistics-reporting:1.0::1.0";
    private const string Eusr = "urn:fdc:peppol:end-user-statistics-report:1.1::EndUserStatisticsReport##urn:fdc:peppol.eu:edec:trns:end-user-statistics-report:1.1::1.1";
    private readonly PeppolStatisticsJournal _journal;
    private readonly PersistentOutbox _outbox;
    private readonly PeppolReportingRules? _rules;
    private readonly Participant? _authority;

    public PeppolReportOutbox(PeppolStatisticsJournal journal, PersistentOutbox outbox, PeppolReportingRules? rules = null,
        Participant? reportingAuthority = null)
    {
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
        _rules = rules;
        if (reportingAuthority is not null)
            _ = PeppolIdentifiers.ParticipantId(reportingAuthority);
        _authority = reportingAuthority;
    }

    public Task<As4DurableDeliveryState.Snapshot> EnqueueTransactionReportAsync(string reporterId, DateOnly month,
        string messageId, Participant sender, Participant recipient, CancellationToken ct = default) =>
        EnqueueAsync(reporterId, month, messageId, sender, recipient, true, ct);

    public Task<As4DurableDeliveryState.Snapshot> EnqueueEndUserReportAsync(string reporterId, DateOnly month,
        string messageId, Participant sender, Participant recipient, CancellationToken ct = default) =>
        EnqueueAsync(reporterId, month, messageId, sender, recipient, false, ct);

    /// <summary>Queues and sends a report through the client's own durable AS4 outbox.</summary>
    public async Task<Receipt> SubmitAsync(PeppolAs4Client client, string reporterId, DateOnly month,
        string messageId, Participant sender, Participant recipient, bool transaction, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        if (!string.Equals(client.SenderAccessPointId, reporterId, StringComparison.Ordinal))
            throw new InvalidOperationException("Reporting provider must match the configured AS4 sending access point identity.");
        var message = CreateMessage(reporterId, month, messageId, sender, recipient, transaction);
        var state = await client.EnqueueAsync(message, ct).ConfigureAwait(false);
        if (state.State != As4DurableDeliveryState.Status.Reserved)
            throw new InvalidOperationException("Report is already in a non-reserved delivery state; inspect or reconcile it before another submission.");
        return await client.SendAsync(messageId, ct).ConfigureAwait(false);
    }

    private async Task<As4DurableDeliveryState.Snapshot> EnqueueAsync(string reporterId, DateOnly month, string messageId,
        Participant sender, Participant recipient, bool transaction, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return await _outbox.EnqueueAsync(CreateMessage(reporterId, month, messageId, sender, recipient, transaction), ct).ConfigureAwait(false);
    }

    private Message CreateMessage(string reporterId, DateOnly month, string messageId,
        Participant sender, Participant recipient, bool transaction)
    {
        _ = PeppolIdentifiers.ParticipantId(sender);
        _ = PeppolIdentifiers.ParticipantId(recipient);
        if (_authority is null || !string.Equals(PeppolIdentifiers.ParticipantId(_authority), PeppolIdentifiers.ParticipantId(recipient), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Report recipient does not match the configured reporting authority.");
        if (month == default || month.Day != 1 || month.AddMonths(1) > DateOnly.FromDateTime(DateTime.UtcNow))
            throw new ArgumentException("The reporting month must be complete before submission.", nameof(month));
        var reports = _journal.CreateMonthlyReports(reporterId, month);
        if (_rules is null)
            throw new InvalidOperationException("Pinned reporting rules are required before queuing a report.");
        var payload = transaction ? reports.TransactionReport : reports.EndUserReport;
        var validation = transaction ? _rules.ValidateTransaction(payload) : _rules.ValidateEndUser(payload);
        if (!validation.IsValid)
            throw new InvalidDataException("Report failed the configured reporting rules.");
        return new Message(messageId, sender, recipient, new Capability(transaction ? Tsr : Eusr, Process), payload);
    }
}
