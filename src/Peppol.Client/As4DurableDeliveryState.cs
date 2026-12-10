// Persists AS4 delivery state across retries and restarts.

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Peppol.Client;

/// <summary>
/// Durable delivery transitions for an authenticated ebMS MessageId.
/// A process-level lock serializes updates across instances sharing a filesystem.
/// Unknown states and illegal transitions fail closed; this is not a distributed
/// transactional database and does not prove a remote receipt was authentic.
/// </summary>
public sealed class As4DurableDeliveryState
{
    public enum Status
    {
        Reserved, Sending, AwaitingReceipt, Delivered, Failed, Uncertain
    }
    public sealed record Snapshot(string MessageId, Status State, DateTimeOffset UpdatedAt);
    private readonly string _directory;

    public As4DurableDeliveryState(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(_directory);
    }

    private string PathFor(string messageId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        if (messageId.Length > 1024 || messageId.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
            throw new ArgumentException("Invalid ebMS MessageId", nameof(messageId));
        return Path.Combine(_directory,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(messageId))) + ".json");
    }

    /// <summary>Holds the shared-filesystem per-message lease until disposed or process exit.</summary>
    public IDisposable AcquireLease(string messageId)
    {
        var path = PathFor(messageId);
        return new FileStream(path + ".lease", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    public Snapshot? Read(string messageId)
    {
        var path = PathFor(messageId);
        // A missing state directory is a storage failure, not proof that this
        // message was never sent. Treating it as an orphan could duplicate it.
        if (!Directory.Exists(_directory))
            throw new IOException("AS4 delivery state directory is unavailable.");
        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (FileNotFoundException) when (Directory.Exists(_directory)) { return null; }
        var snapshot = JsonSerializer.Deserialize<Snapshot>(json)
            ?? throw new InvalidDataException("Invalid AS4 delivery record");
        if (snapshot.MessageId != messageId || !Enum.IsDefined(snapshot.State) ||
            snapshot.UpdatedAt == default)
            throw new InvalidDataException("AS4 delivery record mismatch");
        return snapshot;
    }

    /// <summary>Returns records that may require manual recovery after a crash.</summary>
    public System.Collections.Generic.IReadOnlyList<Snapshot> FindUncertain()
    {
        var result = new System.Collections.Generic.List<Snapshot>();
        foreach (var file in Directory.EnumerateFiles(_directory, "*.json"))
        {
            var record = JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(file))
                ?? throw new InvalidDataException("Invalid AS4 delivery record");
            if (!Enum.IsDefined(record.State) || record.UpdatedAt == default ||
                Path.GetFileNameWithoutExtension(file) != Convert.ToHexString(
                    SHA256.HashData(Encoding.UTF8.GetBytes(record.MessageId))))
                throw new InvalidDataException("AS4 delivery record integrity mismatch");
            if (record.State is Status.Sending or Status.AwaitingReceipt or Status.Uncertain)
                result.Add(record);
        }
        return result;
    }

    public Snapshot Transition(string messageId, Status next, DateTimeOffset now)
    {
        if (!Enum.IsDefined(next))
            throw new ArgumentOutOfRangeException(nameof(next));
        if (now == default)
            throw new ArgumentOutOfRangeException(nameof(now));
        var path = PathFor(messageId);
        // Exclusive creation/open serializes writers; contention must be retried
        // by the caller, never treated as an absent delivery record.
        using var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        return TransitionLocked(messageId, next, now, path);
    }

    /// <summary>Atomically claims a reserved delivery; false means another worker already moved it.</summary>
    public bool TryClaim(string messageId, DateTimeOffset now, out Snapshot? claimed) =>
        TryClaim(messageId, now, false, out claimed);

    internal bool TryClaim(string messageId, DateTimeOffset now, bool retransmission, out Snapshot? claimed)
    {
        if (now == default)
            throw new ArgumentOutOfRangeException(nameof(now));
        var path = PathFor(messageId);
        using var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        var previous = Read(messageId);
        if (previous?.State != (retransmission ? Status.Uncertain : Status.Reserved))
        {
            claimed = null;
            return false;
        }
        claimed = TransitionLocked(messageId, Status.Sending, now, path, retransmission);
        return true;
    }

    /// <summary>
    /// Marks an interrupted in-flight attempt uncertain after the caller has stopped
    /// all workers that could own it. The cutoff prevents recovery of newer attempts;
    /// it is not a lease and does not prove that a sender has stopped.
    /// </summary>
    public Snapshot MarkInterruptedUncertain(string messageId, DateTimeOffset notUpdatedAfter, DateTimeOffset now)
    {
        if (notUpdatedAfter == default || now == default || notUpdatedAfter > now)
            throw new ArgumentOutOfRangeException(nameof(notUpdatedAfter));
        using var lease = AcquireLease(messageId);
        var path = PathFor(messageId);
        using var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var previous = Read(messageId) ?? throw new InvalidOperationException("Unknown delivery.");
        if (previous.State is not (Status.Sending or Status.AwaitingReceipt) || previous.UpdatedAt > notUpdatedAfter)
            throw new InvalidOperationException("Delivery is not an interrupted in-flight attempt before the cutoff.");
        return TransitionLocked(messageId, Status.Uncertain, now, path);
    }

    private Snapshot TransitionLocked(string messageId, Status next, DateTimeOffset now, string path, bool retransmission = false)
    {
        var previous = Read(messageId);
        var valid = previous is null
            ? next == Status.Reserved
            : previous.State switch
            {
                Status.Reserved => next is Status.Sending or Status.Failed,
                Status.Sending => next is Status.AwaitingReceipt or Status.Uncertain,
                Status.AwaitingReceipt => next is Status.Delivered or Status.Failed or Status.Uncertain,
                Status.Uncertain => next is Status.Delivered or Status.Failed || retransmission && next == Status.Sending,
                _ => false
            };
        if (!valid || previous is not null && now < previous.UpdatedAt)
            throw new InvalidOperationException("Illegal AS4 delivery state transition");
        var snapshot = new Snapshot(messageId, next, now);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew,
                FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                JsonSerializer.Serialize(stream, snapshot);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        return snapshot;
    }
}
