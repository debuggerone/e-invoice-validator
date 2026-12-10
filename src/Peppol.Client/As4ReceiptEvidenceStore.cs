// Persists evidence associated with AS4 receipts.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Peppol.Client;

/// <summary>
/// Persists expected signed-part digests before outbound transmission so they
/// survive restarts for receipt verification and reconciliation. The directory
/// must be private and use atomic same-directory rename; it is not a database.
/// </summary>
public sealed class As4ReceiptEvidenceStore
{
    private sealed record Evidence(string MessageId, Dictionary<string, string> Digests);
    private readonly string _directory;

    public As4ReceiptEvidenceStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(_directory);
    }

    public void Store(string messageId, IReadOnlyDictionary<string, byte[]> digests)
    {
        var path = PathFor(messageId);
        using var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (File.Exists(path + ".pruned"))
            throw new InvalidOperationException("Receipt evidence for this message was retained and pruned.");
        ArgumentNullException.ThrowIfNull(digests);
        _ = new As4ReceiptEvidenceValidator(digests);
        if (digests.Count > 1000)
            throw new ArgumentException("Too many receipt references.", nameof(digests));
        var data = new Evidence(messageId, digests.ToDictionary(x => x.Key, x => Convert.ToBase64String(x.Value), StringComparer.Ordinal));
        var temp = Path.Combine(_directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                JsonSerializer.Serialize(stream, data);
                stream.Flush(flushToDisk: true);
            }
            // Never replace prior evidence for a message ID. A retry or collision
            // must be reconciled rather than silently changing its evidence.
            try
            {
                File.Move(temp, path);
            }
            catch (IOException) when (File.Exists(path))
            {
                var existing = Read(messageId);
                if (existing.Count != digests.Count || digests.Any(pair => !existing.TryGetValue(pair.Key, out var value) ||
                    !CryptographicOperations.FixedTimeEquals(value, pair.Value)))
                    throw new InvalidDataException("Conflicting receipt evidence for the same message identifier.");
            }
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    /// <summary>Removes evidence only for an old terminal delivery after its evidence-retention period.</summary>
    public bool PruneTerminal(string messageId, As4DurableDeliveryState states, DateTimeOffset cutoff)
    {
        ArgumentNullException.ThrowIfNull(states);
        if (cutoff == default || cutoff > DateTimeOffset.UtcNow)
            throw new ArgumentOutOfRangeException(nameof(cutoff));
        using var lease = states.AcquireLease(messageId);
        var state = states.Read(messageId);
        if (state is null || state.State is not (As4DurableDeliveryState.Status.Delivered or As4DurableDeliveryState.Status.Failed) || state.UpdatedAt > cutoff)
            return false;
        var path = PathFor(messageId);
        using var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (!File.Exists(path) || File.GetLastWriteTimeUtc(path) > cutoff.UtcDateTime)
            return false;
        _ = Read(messageId);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                var digest = SHA256.HashData(File.ReadAllBytes(path));
                stream.Write(digest);
                stream.Flush(flushToDisk: true);
            }
            try
            {
                File.Move(temp, path + ".pruned");
            }
            catch (IOException) when (File.Exists(path + ".pruned"))
            {
                var old = File.ReadAllBytes(path + ".pruned");
                var digest = SHA256.HashData(File.ReadAllBytes(path));
                if (!CryptographicOperations.FixedTimeEquals(old, digest))
                    throw new InvalidDataException("Receipt evidence tombstone mismatch.");
            }
            File.Delete(path);
            return true;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public IReadOnlyDictionary<string, byte[]> Read(string messageId)
    {
        var path = PathFor(messageId);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > 2 * 1024 * 1024)
            throw new InvalidDataException("Receipt evidence record too large.");
        var stored = JsonSerializer.Deserialize<Evidence>(stream) ?? throw new InvalidDataException("Invalid receipt evidence.");
        if (!string.Equals(stored.MessageId, messageId, StringComparison.Ordinal) || stored.Digests is null || stored.Digests.Count > 1000)
            throw new InvalidDataException("Receipt evidence record mismatch.");
        var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        try
        {
            foreach (var (uri, digest) in stored.Digests)
                result.Add(uri, Convert.FromBase64String(digest));
            _ = new As4ReceiptEvidenceValidator(result);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            throw new InvalidDataException("Invalid receipt evidence record.", ex);
        }
        return result;
    }

    private string PathFor(string messageId)
    {
        if (string.IsNullOrWhiteSpace(messageId) || messageId.Length > 1024 || messageId.Any(char.IsControl))
            throw new ArgumentException("Invalid AS4 message ID.", nameof(messageId));
        return Path.Combine(_directory, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(messageId))) + ".json");
    }
}
