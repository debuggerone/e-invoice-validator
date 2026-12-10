// Stores inbound messages with replay-safe inbox behavior.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Peppol.Core;

namespace Peppol.Client;

/// <summary>
/// File-backed idempotent inbox for messages already authenticated and validated by the caller.
/// Requires atomic rename on one filesystem. The directory must be private and backed up by the operator.
/// This is not a transactional queue and does not provide AS4 receipt generation or message authentication.
/// </summary>
public sealed class FileInbox : IReplaySafeInbox
{
    private readonly string _directory;
    private readonly int _maxPayloadBytes;

    public FileInbox(string directory, int maxPayloadBytes = 16 * 1024 * 1024)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        if (maxPayloadBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxPayloadBytes));
        _directory = Path.GetFullPath(directory);
        _maxPayloadBytes = maxPayloadBytes;
        Directory.CreateDirectory(_directory);
    }

    public async Task StoreAsync(Message message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (string.IsNullOrWhiteSpace(message.Id) || message.Id.Length > 1024 || message.Id.Any(char.IsControl))
            throw new ArgumentException("Invalid message identifier.", nameof(message));
        _ = PeppolIdentifiers.ParticipantId(message.Sender);
        _ = PeppolIdentifiers.ParticipantId(message.Receiver);
        _ = PeppolIdentifiers.DocumentTypeId(message.Capability);
        _ = PeppolIdentifiers.ProcessId(message.Capability);
        if (message.Payload is null || message.Payload.Length == 0 || message.Payload.Length > _maxPayloadBytes)
            throw new ArgumentException("Invalid message payload.", nameof(message));
        ct.ThrowIfCancellationRequested();
        var idHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(message.Id)));
        var destination = Path.Combine(_directory, idHash + ".json");
        var tombstone = Path.Combine(_directory, idHash + ".tombstone");
        var temporary = Path.Combine(_directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message);
        if (bytes.LongLength > ((long)_maxPayloadBytes + 2) / 3 * 4 + 128 * 1024)
            throw new ArgumentException("Inbox metadata exceeds the configured limit.", nameof(message));
        using var guard = await LockAsync(idHash, ct).ConfigureAwait(false);
        if (File.Exists(tombstone))
        {
            var expected = Convert.ToHexString(SHA256.HashData(bytes));
            if (!string.Equals(File.ReadAllText(tombstone), expected, StringComparison.Ordinal))
                throw new InvalidDataException("Message ID collision with a retained inbox tombstone.");
            return;
        }
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }
            ct.ThrowIfCancellationRequested();
            try
            {
                File.Move(temporary, destination);
            }
            catch (IOException) when (File.Exists(destination))
            {
                // A concurrent sender may only reuse a message ID for byte-identical content.
                var info = new FileInfo(destination);
                if (info.Length != bytes.Length)
                    throw new InvalidDataException("Message ID collision in inbox.");
                var previous = await File.ReadAllBytesAsync(destination, ct).ConfigureAwait(false);
                if (!CryptographicOperations.FixedTimeEquals(previous, bytes))
                    throw new InvalidDataException("Message ID collision in inbox.");
            }
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    /// <summary>
    /// Removes completed content older than the cutoff, retaining a permanent digest
    /// tombstone for duplicate detection. The caller must establish that business
    /// processing and required receipt/evidence retention have completed.
    /// </summary>
    public Task<bool> PruneCompletedAsync(string messageId, DateTimeOffset cutoff, CancellationToken ct = default) =>
        PruneCoreAsync(messageId, cutoff, requireProcessed: true, ct);

    internal Task<bool> PruneWithTerminalProofAsync(string messageId, DateTimeOffset cutoff, CancellationToken ct) =>
        PruneCoreAsync(messageId, cutoff, requireProcessed: false, ct);

    private async Task<bool> PruneCoreAsync(string messageId, DateTimeOffset cutoff, bool requireProcessed, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(messageId) || messageId.Length > 1024 || messageId.Any(char.IsControl))
            throw new ArgumentException("Invalid message identifier.", nameof(messageId));
        if (cutoff == default || cutoff > DateTimeOffset.UtcNow)
            throw new ArgumentOutOfRangeException(nameof(cutoff));
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(messageId)));
        var path = Path.Combine(_directory, hash + ".json");
        var tombstone = Path.Combine(_directory, hash + ".tombstone");
        using var guard = await LockAsync(hash, ct).ConfigureAwait(false);
        if (!File.Exists(path))
            return false;
        if (File.GetLastWriteTimeUtc(path) > cutoff.UtcDateTime)
            return false;
        var message = await ReadAsync(messageId, ct).ConfigureAwait(false) ?? throw new InvalidDataException("Inbox record disappeared.");
        var bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
        var expected = Convert.ToHexString(SHA256.HashData(bytes));
        var processed = Path.Combine(_directory, hash + ".processed");
        if (requireProcessed && (!File.Exists(processed) || !string.Equals(File.ReadAllText(processed), expected, StringComparison.Ordinal)))
            throw new InvalidOperationException("Inbox processing acknowledgement is missing or does not match the stored message.");
        if (requireProcessed && File.GetLastWriteTimeUtc(processed) > cutoff.UtcDateTime)
            return false;
        var temp = Path.Combine(_directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false), 1024, leaveOpen: true))
            {
                writer.Write(expected);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }
            try
            {
                File.Move(temp, tombstone);
            }
            catch (IOException) when (File.Exists(tombstone))
            {
                if (!string.Equals(File.ReadAllText(tombstone), expected, StringComparison.Ordinal))
                    throw new InvalidDataException("Inbox tombstone does not match the stored message.");
            }
            ct.ThrowIfCancellationRequested();
            _ = message;
            File.Delete(path);
            return true;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    /// <summary>Records the consumer's durable acknowledgement of completed business processing.</summary>
    public async Task MarkProcessedAsync(string messageId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(messageId) || messageId.Length > 1024 || messageId.Any(char.IsControl))
            throw new ArgumentException("Invalid message identifier.", nameof(messageId));
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(messageId)));
        using var guard = await LockAsync(hash, ct).ConfigureAwait(false);
        var path = Path.Combine(_directory, hash + ".json");
        var processed = Path.Combine(_directory, hash + ".processed");
        var tombstone = Path.Combine(_directory, hash + ".tombstone");
        if (!File.Exists(path) && File.Exists(processed) && File.Exists(tombstone) &&
            string.Equals(File.ReadAllText(processed), File.ReadAllText(tombstone), StringComparison.Ordinal))
            return;
        _ = await ReadAsync(messageId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException("Inbox message is missing.");
        var digest = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false)));
        var temp = Path.Combine(_directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false), 1024, leaveOpen: true))
            {
                writer.Write(digest);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }
            try
            {
                File.Move(temp, processed);
            }
            catch (IOException) when (File.Exists(processed))
            {
                if (!string.Equals(File.ReadAllText(processed), digest, StringComparison.Ordinal))
                    throw new InvalidDataException("Inbox processing acknowledgement mismatch.");
            }
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    /// <summary>Removes bounded old temporary files only when no writer owns them.</summary>
    public int PruneAbandonedTemporaryFiles(DateTimeOffset cutoff, int maxFiles)
    {
        if (cutoff == default || cutoff > DateTimeOffset.UtcNow)
            throw new ArgumentOutOfRangeException(nameof(cutoff));
        if (maxFiles is < 1 or > 10000)
            throw new ArgumentOutOfRangeException(nameof(maxFiles));
        var removed = 0;
        foreach (var path in Directory.EnumerateFiles(_directory, ".*.tmp"))
        {
            if (removed == maxFiles)
                break;
            var name = Path.GetFileName(path);
            if (name.Length != 37 || name[0] != '.' || !Guid.TryParseExact(name[1..33], "N", out _))
                continue;
            try
            {
                using var guard = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                if (File.GetLastWriteTimeUtc(path) > cutoff.UtcDateTime)
                    continue;
                File.Delete(path);
                removed++;
            }
            catch (FileNotFoundException) { }
            catch (IOException) { /* Busy temporary files remain for a later pass. */ }
        }
        return removed;
    }

    private async Task<FileStream> LockAsync(string hash, CancellationToken ct)
    {
        var path = Path.Combine(_directory, hash + ".lock");
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (System.Diagnostics.Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(30))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(25), ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Reads a previously stored message by its authenticated identifier.</summary>
    public async Task<Message?> ReadAsync(string messageId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(messageId) || messageId.Length > 1024 || messageId.Any(char.IsControl))
            throw new ArgumentException("Invalid message identifier.", nameof(messageId));
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(messageId)));
        var path = Path.Combine(_directory, digest + ".json");
        FileStream stream;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (FileNotFoundException) { return null; }
        await using (stream)
        {
            // JSON encodes the binary payload as Base64; allow room for identifiers and structure.
            var maxRecordBytes = ((long)_maxPayloadBytes + 2) / 3 * 4 + 128 * 1024;
            if (stream.Length > maxRecordBytes)
                throw new InvalidDataException("Inbox record exceeds the configured limit.");
            var message = await JsonSerializer.DeserializeAsync<Message>(stream, cancellationToken: ct).ConfigureAwait(false)
                ?? throw new InvalidDataException("Invalid inbox record.");
            if (!string.Equals(message.Id, messageId, StringComparison.Ordinal) || message.Payload is null ||
                message.Payload.Length == 0 || message.Payload.Length > _maxPayloadBytes)
                throw new InvalidDataException("Inbox record does not match the requested message.");
            _ = PeppolIdentifiers.ParticipantId(message.Sender);
            _ = PeppolIdentifiers.ParticipantId(message.Receiver);
            _ = PeppolIdentifiers.DocumentTypeId(message.Capability);
            _ = PeppolIdentifiers.ProcessId(message.Capability);
            return message;
        }
    }

    /// <summary>Enumerates durable records for recovery; malformed records stop the scan.</summary>
    public async IAsyncEnumerable<Message> EnumerateAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        foreach (var path in Directory.EnumerateFiles(_directory, "*.json"))
        {
            ct.ThrowIfCancellationRequested();
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var maxRecordBytes = ((long)_maxPayloadBytes + 2) / 3 * 4 + 128 * 1024;
            if (stream.Length > maxRecordBytes)
                throw new InvalidDataException("Inbox record exceeds the configured limit.");
            var candidate = await JsonSerializer.DeserializeAsync<Message>(stream, cancellationToken: ct).ConfigureAwait(false)
                ?? throw new InvalidDataException("Invalid inbox record.");
            if (string.IsNullOrWhiteSpace(candidate.Id) || candidate.Id.Length > 1024 || candidate.Id.Any(char.IsControl))
                throw new InvalidDataException("Invalid inbox message identifier.");
            var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(candidate.Id)));
            if (!string.Equals(Path.GetFileNameWithoutExtension(path), digest, StringComparison.Ordinal))
                throw new InvalidDataException("Inbox filename and message identifier do not match.");
            var verified = await ReadAsync(candidate.Id, ct).ConfigureAwait(false);
            if (verified is null)
                throw new InvalidDataException("Inbox record disappeared during recovery.");
            yield return verified;
        }
    }
}
