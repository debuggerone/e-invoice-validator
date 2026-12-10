// Stores and retrieves invoice documents on the filesystem.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EInvoice.SDK.Persistence;

/// <summary>A single-process, local document store. Callers must authorize every tenant operation.</summary>
public sealed class FileDocumentStore
{
    private readonly string root;
    private readonly SemaphoreSlim gate = new(1, 1);
    private const int SchemaVersion = 1;
    private const int MaxDocumentBytes = 40_000_000;
    private const long MaxRecordBytes = 55_000_000;

    public FileDocumentStore(string rootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        root = Path.GetFullPath(rootDirectory);
        Directory.CreateDirectory(root);
    }

    public async Task StoreAsync(string tenantId, string documentId, byte[] content, DateTimeOffset expiresAt,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length > MaxDocumentBytes)
            throw new ArgumentOutOfRangeException(nameof(content), "Document exceeds the 40 MB limit.");
        var directory = TenantDirectory(tenantId);
        var name = Key(documentId);
        await gate.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(directory);
            var record = new StoredDocument(SchemaVersion, expiresAt.ToUniversalTime(), content);
            var path = Path.Combine(directory, name + ".json");
            var temporary = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
                {
                    await JsonSerializer.SerializeAsync(stream, record, cancellationToken: cancellationToken);
                    await stream.FlushAsync(cancellationToken);
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temporary, path, overwrite: true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        finally { gate.Release(); }
    }

    public async Task<byte[]?> ReadAsync(string tenantId, string documentId, DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(TenantDirectory(tenantId), Key(documentId) + ".json");
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(path))
                return null;
            if (new FileInfo(path).Length > MaxRecordBytes)
                throw new InvalidDataException("Stored document record exceeds the size limit.");
            await using var stream = File.OpenRead(path);
            var record = await JsonSerializer.DeserializeAsync<StoredDocument>(stream, cancellationToken: cancellationToken)
                ?? throw new InvalidDataException("Empty document record.");
            ValidateRecord(record);
            return record.ExpiresAt <= now ? null : record.Content;
        }
        finally { gate.Release(); }
    }

    public async Task<bool> DeleteAsync(string tenantId, string documentId, CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(TenantDirectory(tenantId), Key(documentId) + ".json");
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(path))
                return false;
            File.Delete(path);
            return true;
        }
        finally { gate.Release(); }
    }

    /// <summary>Deletes expired records for one tenant; backup retention is managed separately.</summary>
    public async Task<int> PurgeExpiredAsync(string tenantId, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        var directory = TenantDirectory(tenantId);
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (!Directory.Exists(directory))
                return 0;
            var deleted = 0;
            foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (new FileInfo(path).Length > MaxRecordBytes)
                    throw new InvalidDataException("Stored document record exceeds the size limit.");
                StoredDocument record;
                await using (var stream = File.OpenRead(path))
                    record = await JsonSerializer.DeserializeAsync<StoredDocument>(stream, cancellationToken: cancellationToken)
                        ?? throw new InvalidDataException("Empty document record.");
                ValidateRecord(record);
                if (record.ExpiresAt > now)
                    continue;
                File.Delete(path);
                deleted++;
            }
            return deleted;
        }
        finally { gate.Release(); }
    }

    private string TenantDirectory(string tenantId) => Path.Combine(root, Key(tenantId));
    private static void ValidateRecord(StoredDocument record)
    {
        if (record.Version != SchemaVersion)
            throw new InvalidDataException("Unsupported document record version.");
        if (record.Content is null || record.Content.Length > MaxDocumentBytes)
            throw new InvalidDataException("Invalid document record content.");
    }
    private static string Key(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }
    private sealed class StoredDocument
    {
        [System.Text.Json.Serialization.JsonConstructor]
        public StoredDocument(int version, DateTimeOffset expiresAt, byte[] content)
        {
            Version = version;
            ExpiresAt = expiresAt;
            Content = content;
        }

        public int Version
        {
            get;
        }
        public DateTimeOffset ExpiresAt
        {
            get;
        }
        public byte[] Content
        {
            get;
        }
    }
}
