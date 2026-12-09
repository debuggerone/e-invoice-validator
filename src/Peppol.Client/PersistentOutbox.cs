using Peppol.Core;

namespace Peppol.Client;

/// <summary>
/// Durable outbound payloads and delivery states on one shared filesystem.
/// Payload publication precedes state reservation; a crash between these writes
/// leaves an unreserved payload that recovery can enumerate. This is not a
/// distributed transactional queue: a worker must atomically transition Reserved
/// to Sending, and never retry Sending or later states without reconciliation.
/// </summary>
public sealed class PersistentOutbox
{
    public sealed record RecoveryItem(Message Message, As4DurableDeliveryState.Snapshot? State);
    private readonly FileInbox _payloads;
    private readonly As4DurableDeliveryState _states;

    public PersistentOutbox(string directory, int maxPayloadBytes = 16 * 1024 * 1024)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var root = Path.GetFullPath(directory);
        _payloads = new FileInbox(Path.Combine(root, "payloads"), maxPayloadBytes);
        _states = new As4DurableDeliveryState(Path.Combine(root, "states"));
    }

    /// <summary>Exposes the state store for the durable sending coordinator.</summary>
    public As4DurableDeliveryState States => _states;

    public async Task<As4DurableDeliveryState.Snapshot> EnqueueAsync(Message message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        await _payloads.StoreAsync(message, ct).ConfigureAwait(false);
        var existing = _states.Read(message.Id);
        if (existing is not null) return existing;
        try { return _states.Transition(message.Id, As4DurableDeliveryState.Status.Reserved, DateTimeOffset.UtcNow); }
        catch (InvalidOperationException)
        {
            // Another writer may have reserved the identical payload concurrently.
            var concurrent = _states.Read(message.Id);
            if (concurrent is null) throw;
            return concurrent;
        }
    }

    public Task<Message?> ReadAsync(string messageId, CancellationToken ct = default) => _payloads.ReadAsync(messageId, ct);

    /// <summary>Finds a unique retained UBL or CII invoice matching an authenticated response and its parties.</summary>
    public async Task<Message?> FindInvoiceAsync(PeppolInvoiceResponse response, Participant responder, Participant recipient,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(responder);
        ArgumentNullException.ThrowIfNull(recipient);
        Message? match = null;
        var senderKey = PeppolIdentifiers.ParticipantId(responder);
        var recipientKey = PeppolIdentifiers.ParticipantId(recipient);
        System.Xml.Linq.XNamespace invoice = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
        System.Xml.Linq.XNamespace credit = "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2";
        System.Xml.Linq.XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        System.Xml.Linq.XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        System.Xml.Linq.XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        System.Xml.Linq.XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
        await foreach (var message in _payloads.EnumerateAsync(ct).ConfigureAwait(false))
        {
            var state = _states.Read(message.Id);
            if (state?.State is not (As4DurableDeliveryState.Status.Sending or As4DurableDeliveryState.Status.AwaitingReceipt or
                As4DurableDeliveryState.Status.Uncertain or As4DurableDeliveryState.Status.Delivered)) continue;
            if (!string.Equals(PeppolIdentifiers.ParticipantId(message.Receiver), senderKey, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(PeppolIdentifiers.ParticipantId(message.Sender), recipientKey, StringComparison.OrdinalIgnoreCase)) continue;
            using var source = new MemoryStream(message.Payload, writable: false);
            using var reader = System.Xml.XmlReader.Create(source, new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit,
                XmlResolver = null, MaxCharactersInDocument = 20_000_000 });
            var root = System.Xml.Linq.XDocument.Load(reader).Root;
            if (root is null) continue;
            var isCii = root.Name == rsm + "CrossIndustryInvoice";
            if (!isCii && root.Name != invoice + "Invoice" && root.Name != credit + "CreditNote") continue;
            var document = isCii ? root.Elements(rsm + "ExchangedDocument").Take(2).ToArray() : new[] { root };
            if (document.Length != 1) continue;
            var ids = document[0].Elements(isCii ? ram + "ID" : cbc + "ID").Take(2).ToArray();
            if (ids.Length != 1 || ids[0].Value != response.InvoiceId) continue;
            var typeName = isCii ? ram + "TypeCode" : root.Name == invoice + "Invoice" ? cbc + "InvoiceTypeCode" : cbc + "CreditNoteTypeCode";
            var types = document[0].Elements(typeName).Take(2).ToArray();
            if (response.DocumentTypeCode is not null && (types.Length != 1 || types[0].Value != response.DocumentTypeCode)) continue;
            if (response.InvoiceIssueDate is not null)
            {
                var dates = isCii
                    ? document[0].Elements(ram + "IssueDateTime").SelectMany(x => x.Elements(udt + "DateTimeString")).Take(2).ToArray()
                    : document[0].Elements(cbc + "IssueDate").Take(2).ToArray();
                var expected = response.InvoiceIssueDate.Value.ToString(isCii ? "yyyyMMdd" : "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                if (dates.Length != 1 || dates[0].Value != expected || isCii && (string?)dates[0].Attribute("format") != "102") continue;
            }
            if (match is not null) throw new InvalidDataException("Invoice response matches multiple outgoing invoices.");
            match = message;
        }
        return match;
    }

    /// <summary>
    /// Removes an old terminal payload while preserving delivery state and the
    /// payload digest tombstone. Receipt evidence and business responses have
    /// separate retention requirements and are not deleted by this operation.
    /// </summary>
    public async Task<bool> PruneTerminalPayloadAsync(string messageId, DateTimeOffset cutoff, CancellationToken ct = default)
    {
        if (cutoff == default || cutoff > DateTimeOffset.UtcNow) throw new ArgumentOutOfRangeException(nameof(cutoff));
        ct.ThrowIfCancellationRequested();
        using var lease = _states.AcquireLease(messageId);
        var state = _states.Read(messageId);
        if (state is null || state.State is not (As4DurableDeliveryState.Status.Delivered or As4DurableDeliveryState.Status.Failed) || state.UpdatedAt > cutoff)
            return false;
        return await _payloads.PruneWithTerminalProofAsync(messageId, cutoff, ct).ConfigureAwait(false);
    }

    /// <summary>Send the persisted payload using this outbox's own state store.</summary>
    public async Task<Receipt> SendReservedAsync(string messageId, Client client, IReceiptTrustPolicy receiptTrust,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(receiptTrust);
        var message = await _payloads.ReadAsync(messageId, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Outbox payload is missing.");
        return await new DurablePeppolSender(client, _states, receiptTrust).SendReservedAsync(message, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Enumerates non-final attempts and payloads orphaned before reservation.
    /// Only unreserved/Reserved entries are eligible for initial sending; Sending,
    /// AwaitingReceipt and Uncertain entries require reconciliation first.
    /// </summary>
    public async IAsyncEnumerable<RecoveryItem> FindRecoveryAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        await foreach (var message in _payloads.EnumerateAsync(ct).ConfigureAwait(false))
        {
            var state = _states.Read(message.Id);
            if (state is null || state.State is As4DurableDeliveryState.Status.Reserved or
                As4DurableDeliveryState.Status.Sending or As4DurableDeliveryState.Status.AwaitingReceipt or
                As4DurableDeliveryState.Status.Uncertain)
                yield return new RecoveryItem(message, state);
        }
    }
}
