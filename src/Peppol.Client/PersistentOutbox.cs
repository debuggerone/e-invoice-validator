// Persists outbound messages for later processing and delivery.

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
        : this(directory, maxPayloadBytes, TimeSpan.FromSeconds(30), CancellationToken.None) { }

    /// <summary>Opens an outbox, waiting at most the specified time for concurrent initialization.</summary>
    public PersistentOutbox(string directory, int maxPayloadBytes, TimeSpan initializationTimeout, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        if (initializationTimeout <= TimeSpan.Zero || initializationTimeout > TimeSpan.FromMinutes(10))
            throw new ArgumentOutOfRangeException(nameof(initializationTimeout));
        cancellationToken.ThrowIfCancellationRequested();
        var root = Path.GetFullPath(directory);
        Directory.CreateDirectory(root);
        // Never reconstruct one half of an existing outbox: missing delivery
        // states could otherwise turn a previously sent payload into an orphan.
        // Keep the lock file in place, because deleting it permits split locks.
        using var initialization = AcquireInitializationLock(Path.Combine(root, ".initialization.lock"),
            initializationTimeout, cancellationToken);
        var payloadDirectory = Path.Combine(root, "payloads");
        var stateDirectory = Path.Combine(root, "states");
        var marker = Path.Combine(root, ".outbox-v1");
        var hasPayloads = Directory.Exists(payloadDirectory);
        var hasStates = Directory.Exists(stateDirectory);
        if (hasPayloads != hasStates || File.Exists(marker) && !hasPayloads)
            throw new IOException("Outbox storage is incomplete; restore it before starting recovery.");
        _payloads = new FileInbox(payloadDirectory, maxPayloadBytes);
        _states = new As4DurableDeliveryState(stateDirectory);
        if (!File.Exists(marker))
        {
            var temporary = marker + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    4096, FileOptions.WriteThrough))
                {
                    stream.WriteByte(1);
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temporary, marker);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }

    private static FileStream AcquireInitializationLock(string path, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException error)
            {
                var remaining = timeout - System.Diagnostics.Stopwatch.GetElapsedTime(start);
                if (remaining <= TimeSpan.Zero)
                    throw new TimeoutException("Outbox initialization lock was unavailable.", error);
                if (cancellationToken.WaitHandle.WaitOne(remaining < TimeSpan.FromMilliseconds(25) ? remaining : TimeSpan.FromMilliseconds(25)))
                    cancellationToken.ThrowIfCancellationRequested();
            }
        }
    }

    // The same lease covers publication/reservation, sending, pruning and
    // reconciliation, so another process cannot mistake an in-progress enqueue
    // for an orphan. Keep lease files in place after releasing the handle.
    private async Task<IDisposable> AcquireMessageLeaseAsync(string messageId, CancellationToken ct)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return _states.AcquireLease(messageId);
            }
            catch (DirectoryNotFoundException) { throw; }
            catch (IOException error)
            {
                var remaining = TimeSpan.FromSeconds(30) - System.Diagnostics.Stopwatch.GetElapsedTime(start);
                if (remaining <= TimeSpan.Zero)
                    throw new IOException("Outbox message lease timed out.", error);
                await Task.Delay(remaining < TimeSpan.FromMilliseconds(25) ? remaining : TimeSpan.FromMilliseconds(25), ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Exposes the state store for the durable sending coordinator.</summary>
    public As4DurableDeliveryState States => _states;

    public async Task<As4DurableDeliveryState.Snapshot> EnqueueAsync(Message message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        using var lease = await AcquireMessageLeaseAsync(message.Id, ct).ConfigureAwait(false);
        // An existing payload without a state may be a publication interrupted
        // before reservation, but it may also have lost its delivery record.
        // Never silently turn it into a new send.
        var previousPayload = await _payloads.ReadAsync(message.Id, ct).ConfigureAwait(false);
        await _payloads.StoreAsync(message, ct).ConfigureAwait(false);
        var existing = _states.Read(message.Id);
        if (existing is not null)
            return existing;
        if (previousPayload is not null)
            throw new InvalidOperationException("Outbox payload has no delivery state; reconcile before reserving it.");
        try
        {
            return _states.Transition(message.Id, As4DurableDeliveryState.Status.Reserved, DateTimeOffset.UtcNow);
        }
        catch (InvalidOperationException)
        {
            // Another writer may have reserved the identical payload concurrently.
            var concurrent = _states.Read(message.Id);
            if (concurrent is null)
                throw;
            return concurrent;
        }
    }

    /// <summary>
    /// Reserves an existing payload with no state after the operator has verified
    /// that no prior delivery occurred and restored any missing storage. A missing
    /// record alone is not evidence that the payload was never sent.
    /// </summary>
    public async Task<As4DurableDeliveryState.Snapshot> ReserveReconciledOrphanAsync(string messageId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        using var lease = await AcquireMessageLeaseAsync(messageId, ct).ConfigureAwait(false);
        _ = await _payloads.ReadAsync(messageId, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Outbox payload is missing.");
        ct.ThrowIfCancellationRequested();
        return _states.Transition(messageId, As4DurableDeliveryState.Status.Reserved, DateTimeOffset.UtcNow);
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
                As4DurableDeliveryState.Status.Uncertain or As4DurableDeliveryState.Status.Delivered))
                continue;
            if (!string.Equals(PeppolIdentifiers.ParticipantId(message.Receiver), senderKey, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(PeppolIdentifiers.ParticipantId(message.Sender), recipientKey, StringComparison.OrdinalIgnoreCase))
                continue;
            using var source = new MemoryStream(message.Payload, writable: false);
            using var reader = System.Xml.XmlReader.Create(source, new System.Xml.XmlReaderSettings
            {
                DtdProcessing = System.Xml.DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 20_000_000
            });
            var root = System.Xml.Linq.XDocument.Load(reader).Root;
            if (root is null)
                continue;
            var isCii = root.Name == rsm + "CrossIndustryInvoice";
            if (!isCii && root.Name != invoice + "Invoice" && root.Name != credit + "CreditNote")
                continue;
            var document = isCii ? root.Elements(rsm + "ExchangedDocument").Take(2).ToArray() : new[] { root };
            if (document.Length != 1)
                continue;
            var ids = document[0].Elements(isCii ? ram + "ID" : cbc + "ID").Take(2).ToArray();
            if (ids.Length != 1 || ids[0].Value != response.InvoiceId)
                continue;
            var typeName = isCii ? ram + "TypeCode" : root.Name == invoice + "Invoice" ? cbc + "InvoiceTypeCode" : cbc + "CreditNoteTypeCode";
            var types = document[0].Elements(typeName).Take(2).ToArray();
            if (response.DocumentTypeCode is not null && (types.Length != 1 || types[0].Value != response.DocumentTypeCode))
                continue;
            if (response.InvoiceIssueDate is not null)
            {
                var dates = isCii
                    ? document[0].Elements(ram + "IssueDateTime").SelectMany(x => x.Elements(udt + "DateTimeString")).Take(2).ToArray()
                    : document[0].Elements(cbc + "IssueDate").Take(2).ToArray();
                var expected = response.InvoiceIssueDate.Value.ToString(isCii ? "yyyyMMdd" : "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                if (dates.Length != 1 || dates[0].Value != expected || isCii && (string?)dates[0].Attribute("format") != "102")
                    continue;
            }
            if (match is not null)
                throw new InvalidDataException("Invoice response matches multiple outgoing invoices.");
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
        if (cutoff == default || cutoff > DateTimeOffset.UtcNow)
            throw new ArgumentOutOfRangeException(nameof(cutoff));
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
    /// Only Reserved entries are eligible for automatic initial sending. An unreserved
    /// payload or an in-flight or uncertain state requires reconciliation first.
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
