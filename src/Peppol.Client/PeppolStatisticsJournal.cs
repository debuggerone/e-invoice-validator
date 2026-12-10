// Records and classifies transactions for Peppol statistics.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Peppol.Core;

namespace Peppol.Client;

/// <summary>Trusted metadata needed to classify a positively acknowledged exchange.</summary>
public sealed record StatisticsClassification(AcknowledgedPeppolTransaction Transaction, IReadOnlyList<PeppolEndUserActivity> EndUsers);

/// <summary>Resolves provider, country and local end-user identities from trusted deployment data.</summary>
public interface IPeppolStatisticsClassifier
{
    Task<StatisticsClassification> ClassifyAsync(Message message, PeppolTransactionDirection direction, CancellationToken cancellationToken);
}

/// <summary>
/// Durable append-only record of acknowledged exchanges. Receipt authentication
/// and classification are caller responsibilities. A receipt hash is provenance,
/// not a substitute for retaining the receipt or validating its signature.
/// </summary>
public sealed class PeppolStatisticsJournal
{
    private sealed record JournalEntry(AcknowledgedPeppolTransaction Transaction, PeppolEndUserActivity[] EndUsers, string ReceiptSha256);
    private sealed record Reconciliation(string MessageId, PeppolTransactionDirection Direction, string Reason, DateTimeOffset At);
    private readonly string _directory;
    private readonly string _intents;
    private readonly string _voids;

    public PeppolStatisticsJournal(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(_directory);
        _intents = Path.Combine(_directory, "intents");
        _voids = Path.Combine(_directory, "reconciled-unacknowledged");
        Directory.CreateDirectory(_intents);
        Directory.CreateDirectory(_voids);
    }

    /// <summary>Persists report classification before a receipt can be sent or a message transmitted.</summary>
    public void Prepare(StatisticsClassification classification)
    {
        using var snapshotGuard = SnapshotLock();
        ArgumentNullException.ThrowIfNull(classification);
        ArgumentNullException.ThrowIfNull(classification.Transaction);
        ArgumentNullException.ThrowIfNull(classification.EndUsers);
        var tx = classification.Transaction;
        if (string.IsNullOrWhiteSpace(tx.MessageId) || tx.MessageId.Length > 1024 || tx.MessageId.Any(char.IsControl) ||
            !Enum.IsDefined(tx.Direction) || tx.ReportingDate == default || classification.EndUsers.Count > 10000 ||
            classification.EndUsers.Any(x => x is null || x.Direction != tx.Direction || x.ReportingDate != tx.ReportingDate ||
                x.DocumentScheme != tx.DocumentTypeScheme || x.DocumentType != tx.DocumentType || x.ProcessScheme != tx.ProcessScheme || x.Process != tx.Process))
            throw new ArgumentException("Invalid statistics intent.", nameof(classification));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(classification);
        if (bytes.Length > 4 * 1024 * 1024)
            throw new ArgumentException("Statistics intent too large.", nameof(classification));
        var path = IntentPath(tx.Direction, tx.MessageId);
        var temp = Path.Combine(_intents, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            try
            {
                File.Move(temp, path);
            }
            catch (IOException) when (File.Exists(path))
            {
                if (new FileInfo(path).Length != bytes.Length || !CryptographicOperations.FixedTimeEquals(File.ReadAllBytes(path), bytes))
                    throw new InvalidDataException("Conflicting statistics intent.");
            }
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public void Record(StatisticsClassification classification, ReadOnlySpan<byte> verifiedReceipt)
    {
        ArgumentNullException.ThrowIfNull(classification);
        ArgumentNullException.ThrowIfNull(classification.Transaction);
        ArgumentNullException.ThrowIfNull(classification.EndUsers);
        if (verifiedReceipt.IsEmpty || verifiedReceipt.Length > 4 * 1024 * 1024)
            throw new ArgumentException("Invalid receipt evidence.", nameof(verifiedReceipt));
        var transaction = classification.Transaction;
        Prepare(classification);
        using var guard = Lock(transaction.Direction, transaction.MessageId);
        if (File.Exists(VoidPath(transaction.Direction, transaction.MessageId)))
            throw new InvalidOperationException("Statistics intent has already been reconciled as unacknowledged.");
        if (string.IsNullOrWhiteSpace(transaction.MessageId) || transaction.MessageId.Length > 1024 || transaction.MessageId.Any(char.IsControl) ||
            !Enum.IsDefined(transaction.Direction) || transaction.ReportingDate == default || classification.EndUsers.Count > 10000)
            throw new ArgumentException("Invalid acknowledged transaction.", nameof(classification));
        if (classification.EndUsers.Any(x => x is null || x.Direction != transaction.Direction || x.ReportingDate != transaction.ReportingDate ||
            x.DocumentScheme != transaction.DocumentTypeScheme || x.DocumentType != transaction.DocumentType ||
            x.ProcessScheme != transaction.ProcessScheme || x.Process != transaction.Process))
            throw new ArgumentException("End-user classifications must match the acknowledged transaction.", nameof(classification));
        var entry = new JournalEntry(transaction, classification.EndUsers.ToArray(), Convert.ToHexString(SHA256.HashData(verifiedReceipt)));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(entry);
        if (bytes.Length > 4 * 1024 * 1024)
            throw new ArgumentException("Statistics record too large.", nameof(classification));
        var path = PathFor(transaction.Direction, transaction.MessageId);
        var temp = Path.Combine(_directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            try
            {
                File.Move(temp, path);
            }
            catch (IOException) when (File.Exists(path))
            {
                using var existingStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (existingStream.Length > 4 * 1024 * 1024)
                    throw new InvalidDataException("Statistics record too large.");
                var existing = JsonSerializer.Deserialize<JournalEntry>(existingStream);
                if (existing is null || existing.Transaction != entry.Transaction || existing.EndUsers is null ||
                    !existing.EndUsers.SequenceEqual(entry.EndUsers))
                    throw new InvalidDataException("Conflicting statistics event for the same message and direction.");
            }
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public (IReadOnlyList<AcknowledgedPeppolTransaction> Transactions, IReadOnlyList<PeppolEndUserActivity> EndUsers)
        ReadMonth(DateOnly month)
    {
        using var snapshotGuard = SnapshotLock();
        return ReadMonthCore(month);
    }

    private (IReadOnlyList<AcknowledgedPeppolTransaction> Transactions, IReadOnlyList<PeppolEndUserActivity> EndUsers)
        ReadMonthCore(DateOnly month)
    {
        if (month == default || month.Day != 1)
            throw new ArgumentException("Month must be its first calendar day.", nameof(month));
        var end = new DateOnly(month.Year, month.Month, DateTime.DaysInMonth(month.Year, month.Month));
        if (FindUnresolved(month).Count != 0)
            throw new InvalidOperationException("Reporting period contains unresolved acknowledgement intents; reconcile before generating reports.");
        var transactions = new List<AcknowledgedPeppolTransaction>();
        var users = new List<PeppolEndUserActivity>();
        foreach (var path in Directory.EnumerateFiles(_directory, "*.json"))
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > 4 * 1024 * 1024)
                throw new InvalidDataException("Statistics record too large.");
            var entry = JsonSerializer.Deserialize<JournalEntry>(stream) ?? throw new InvalidDataException("Invalid statistics record.");
            if (entry.Transaction is null || entry.EndUsers is null || string.IsNullOrWhiteSpace(entry.Transaction.MessageId) ||
                !Enum.IsDefined(entry.Transaction.Direction) || entry.ReceiptSha256 is not { Length: 64 } ||
                !string.Equals(Path.GetFileName(path), Path.GetFileName(PathFor(entry.Transaction.Direction, entry.Transaction.MessageId)), StringComparison.Ordinal))
                throw new InvalidDataException("Statistics record mismatch.");
            if (entry.EndUsers.Any(x => x is null || x.Direction != entry.Transaction.Direction || x.ReportingDate != entry.Transaction.ReportingDate ||
                x.DocumentScheme != entry.Transaction.DocumentTypeScheme || x.DocumentType != entry.Transaction.DocumentType ||
                x.ProcessScheme != entry.Transaction.ProcessScheme || x.Process != entry.Transaction.Process))
                throw new InvalidDataException("Statistics activity mismatch.");
            if (entry.Transaction.ReportingDate < month || entry.Transaction.ReportingDate > end)
                continue;
            transactions.Add(entry.Transaction);
            users.AddRange(entry.EndUsers);
        }
        return (transactions.AsReadOnly(), users.AsReadOnly());
    }

    /// <summary>Lists attempts that require external acknowledgement reconciliation.</summary>
    public IReadOnlyList<AcknowledgedPeppolTransaction> FindUnresolved(DateOnly month)
    {
        if (month == default || month.Day != 1)
            throw new ArgumentException("Month must be its first calendar day.", nameof(month));
        var end = new DateOnly(month.Year, month.Month, DateTime.DaysInMonth(month.Year, month.Month));
        var result = new List<AcknowledgedPeppolTransaction>();
        foreach (var path in Directory.EnumerateFiles(_intents, "*.json"))
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > 4 * 1024 * 1024)
                throw new InvalidDataException("Statistics intent too large.");
            var intent = JsonSerializer.Deserialize<StatisticsClassification>(stream) ?? throw new InvalidDataException("Invalid statistics intent.");
            var tx = intent.Transaction ?? throw new InvalidDataException("Missing statistics transaction.");
            if (!Enum.IsDefined(tx.Direction) || string.IsNullOrWhiteSpace(tx.MessageId) || tx.ReportingDate == default ||
                !string.Equals(Path.GetFileName(path), Path.GetFileName(IntentPath(tx.Direction, tx.MessageId)), StringComparison.Ordinal))
                throw new InvalidDataException("Statistics intent mismatch.");
            if (tx.ReportingDate < month || tx.ReportingDate > end || File.Exists(PathFor(tx.Direction, tx.MessageId)))
                continue;
            var reconciliationPath = VoidPath(tx.Direction, tx.MessageId);
            if (!File.Exists(reconciliationPath))
            {
                result.Add(tx);
                continue;
            }
            using var reconciliationStream = new FileStream(reconciliationPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (reconciliationStream.Length > 16384)
                throw new InvalidDataException("Invalid statistics reconciliation.");
            var decision = JsonSerializer.Deserialize<Reconciliation>(reconciliationStream);
            if (decision is null || decision.MessageId != tx.MessageId || decision.Direction != tx.Direction ||
                string.IsNullOrWhiteSpace(decision.Reason) || decision.At == default)
                throw new InvalidDataException("Invalid statistics reconciliation.");
        }
        return result.AsReadOnly();
    }

    /// <summary>Loads the original classification for evidence-backed acknowledgement reconciliation.</summary>
    public StatisticsClassification ReadIntent(PeppolTransactionDirection direction, string messageId)
    {
        if (!Enum.IsDefined(direction) || string.IsNullOrWhiteSpace(messageId) || messageId.Length > 1024 || messageId.Any(char.IsControl))
            throw new ArgumentException("Invalid statistics intent identifier.");
        using var stream = new FileStream(IntentPath(direction, messageId), FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > 4 * 1024 * 1024)
            throw new InvalidDataException("Statistics intent too large.");
        var result = JsonSerializer.Deserialize<StatisticsClassification>(stream) ?? throw new InvalidDataException("Invalid statistics intent.");
        if (result.Transaction is null || result.EndUsers is null || result.Transaction.MessageId != messageId || result.Transaction.Direction != direction)
            throw new InvalidDataException("Statistics intent mismatch.");
        return result;
    }

    /// <summary>Records an operator's evidence-backed decision that an attempt was not acknowledged.</summary>
    public void ReconcileUnacknowledged(PeppolTransactionDirection direction, string messageId, string reason)
    {
        if (!Enum.IsDefined(direction) || string.IsNullOrWhiteSpace(messageId) || string.IsNullOrWhiteSpace(reason) || reason.Length > 4096)
            throw new ArgumentException("A valid attempt and reconciliation reason are required.");
        using var guard = Lock(direction, messageId);
        if (!File.Exists(IntentPath(direction, messageId)))
            throw new InvalidOperationException("Statistics intent does not exist.");
        if (File.Exists(PathFor(direction, messageId)))
            throw new InvalidOperationException("Acknowledged statistics cannot be voided.");
        var path = VoidPath(direction, messageId);
        if (File.Exists(path))
        {
            using var priorStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (priorStream.Length > 16384)
                throw new InvalidDataException("Invalid statistics reconciliation.");
            var prior = JsonSerializer.Deserialize<Reconciliation>(priorStream);
            if (prior is null || prior.MessageId != messageId || prior.Direction != direction || prior.Reason != reason || prior.At == default)
                throw new InvalidDataException("Conflicting statistics reconciliation.");
            return;
        }
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new Reconciliation(messageId, direction, reason, DateTimeOffset.UtcNow));
        var temp = Path.Combine(_voids, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                file.Write(bytes);
                file.Flush(flushToDisk: true);
            }
            File.Move(temp, path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    /// <summary>Constructs TSR and EUSR from the same journal snapshot; validate against official rules before submission.</summary>
    public (byte[] TransactionReport, byte[] EndUserReport) CreateMonthlyReports(string reporterId, DateOnly month)
    {
        using var snapshotGuard = SnapshotLock();
        var records = ReadMonthCore(month);
        var end = new DateOnly(month.Year, month.Month, DateTime.DaysInMonth(month.Year, month.Month));
        return (TransactionStatisticsReport.Create(reporterId, month, end, records.Transactions),
            EndUserStatisticsReport.Create(reporterId, month, end, records.EndUsers));
    }

    private string PathFor(PeppolTransactionDirection direction, string messageId)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(direction + "\n" + messageId));
        return Path.Combine(_directory, Convert.ToHexString(digest) + ".json");
    }
    private string IntentPath(PeppolTransactionDirection direction, string messageId) => Path.Combine(_intents, Path.GetFileName(PathFor(direction, messageId)));
    private string VoidPath(PeppolTransactionDirection direction, string messageId) => Path.Combine(_voids, Path.GetFileName(PathFor(direction, messageId)));
    private FileStream Lock(PeppolTransactionDirection direction, string messageId) =>
        new(PathFor(direction, messageId) + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    private FileStream SnapshotLock() =>
        new(Path.Combine(_directory, ".snapshot.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
}
