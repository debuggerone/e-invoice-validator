// Retains receipt evidence for accepted inbound messages.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Peppol.Client;

public sealed class ReceiptRetentionExpiredException : Exception
{
    public ReceiptRetentionExpiredException() : base("Inbound receipt retention has expired for this message.") { }
}

/// <summary>Persists one generated inbound receipt against the exact authenticated package.</summary>
public sealed class InboundReceiptEvidenceStore
{
    private sealed record Entry(string MessageId, string PackageSha256, byte[] Receipt);
    private readonly string _directory;
    public InboundReceiptEvidenceStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(_directory);
    }

    public async Task<byte[]> GetOrCreateAsync(string messageId, ReadOnlyMemory<byte> package,
        Func<CancellationToken, Task<byte[]>> create, CancellationToken cancellationToken, byte[]? authenticatedBinding = null)
    {
        if (string.IsNullOrWhiteSpace(messageId) || messageId.Length > 1024 || messageId.Any(char.IsControl) || package.IsEmpty)
            throw new ArgumentException("Invalid inbound receipt identifier or package.");
        ArgumentNullException.ThrowIfNull(create);
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(messageId)));
        var path = Path.Combine(_directory, id + ".json");
        if (authenticatedBinding is not null && authenticatedBinding.Length != 32)
            throw new ArgumentException("Invalid authenticated receipt binding.", nameof(authenticatedBinding));
        var digest = Convert.ToHexString(authenticatedBinding ?? SHA256.HashData(package.Span));
        using var guard = new FileStream(Path.Combine(_directory, id + ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (File.Exists(Path.Combine(_directory, id + ".pruned")))
            throw new ReceiptRetentionExpiredException();
        if (File.Exists(path))
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > 6 * 1024 * 1024)
                throw new InvalidDataException("Inbound receipt record too large.");
            var old = JsonSerializer.Deserialize<Entry>(stream) ?? throw new InvalidDataException("Invalid inbound receipt record.");
            if (old.MessageId != messageId || old.PackageSha256 != digest || old.Receipt is null || old.Receipt.Length is 0 or > 4 * 1024 * 1024)
                throw new InvalidDataException("Inbound message ID was reused with different authenticated receipt references.");
            return old.Receipt;
        }
        cancellationToken.ThrowIfCancellationRequested();
        var receipt = await create(cancellationToken).ConfigureAwait(false);
        if (receipt is null || receipt.Length is 0 or > 4 * 1024 * 1024)
            throw new InvalidDataException("Invalid generated AS4 receipt.");
        var temp = Path.Combine(_directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                JsonSerializer.Serialize(stream, new Entry(messageId, digest, receipt));
                stream.Flush(flushToDisk: true);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temp, path);
            return receipt;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    /// <summary>Prunes old receipt evidence after the caller's replay and audit retention period.</summary>
    public bool Prune(string messageId, DateTimeOffset cutoff)
    {
        if (string.IsNullOrWhiteSpace(messageId) || messageId.Length > 1024 || messageId.Any(char.IsControl))
            throw new ArgumentException("Invalid message identifier.", nameof(messageId));
        if (cutoff == default || cutoff > DateTimeOffset.UtcNow)
            throw new ArgumentOutOfRangeException(nameof(cutoff));
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(messageId)));
        var path = Path.Combine(_directory, id + ".json");
        var tombstone = Path.Combine(_directory, id + ".pruned");
        using var guard = new FileStream(Path.Combine(_directory, id + ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (!File.Exists(path) || File.GetLastWriteTimeUtc(path) > cutoff.UtcDateTime)
            return false;
        byte[] bytes;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (stream.Length > 6 * 1024 * 1024)
                throw new InvalidDataException("Inbound receipt record too large.");
            var entry = JsonSerializer.Deserialize<Entry>(stream) ?? throw new InvalidDataException("Invalid inbound receipt record.");
            if (entry.MessageId != messageId || entry.Receipt is null || entry.Receipt.Length is 0 or > 4 * 1024 * 1024 || entry.PackageSha256 is not { Length: 64 })
                throw new InvalidDataException("Invalid inbound receipt record.");
            stream.Position = 0;
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            bytes = SHA256.HashData(buffer.ToArray());
        }
        var temp = Path.Combine(_directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                output.Write(bytes);
                output.Flush(flushToDisk: true);
            }
            try
            {
                File.Move(temp, tombstone);
            }
            catch (IOException) when (File.Exists(tombstone))
            {
                if (!CryptographicOperations.FixedTimeEquals(File.ReadAllBytes(tombstone), bytes))
                    throw new InvalidDataException("Receipt tombstone mismatch.");
            }
            File.Delete(path);
            return true;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
