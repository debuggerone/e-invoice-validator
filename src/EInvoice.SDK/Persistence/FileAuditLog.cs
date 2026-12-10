// Persists append-only audit events to files.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EInvoice.SDK.Persistence;

public enum AuditAction
{
    Read, Store, Delete, Purge
}
public enum AuditOutcome
{
    Succeeded, Denied, Failed
}

/// <summary>Append-only audit records for a single process. Callers must record access decisions.</summary>
public sealed class FileAuditLog
{
    private readonly string path;
    private readonly SemaphoreSlim gate = new(1, 1);

    public FileAuditLog(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        this.path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(this.path)!);
    }

    public async Task AppendAsync(string tenantId, string actorId, AuditAction action, AuditOutcome outcome,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(action))
            throw new ArgumentOutOfRangeException(nameof(action));
        if (!Enum.IsDefined(outcome))
            throw new ArgumentOutOfRangeException(nameof(outcome));
        var entry = new AuditEntry(1, Guid.NewGuid(), DateTimeOffset.UtcNow, Hash(tenantId), Hash(actorId), action.ToString(), outcome.ToString());
        var line = JsonSerializer.SerializeToUtf8Bytes(entry);
        await gate.WaitAsync(cancellationToken);
        try
        {
            await using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough);
            await stream.WriteAsync(line, cancellationToken);
            await stream.WriteAsync("\n"u8.ToArray(), cancellationToken);
            await stream.FlushAsync(cancellationToken);
            stream.Flush(flushToDisk: true);
        }
        finally { gate.Release(); }
    }

    private static string Hash(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }
    private sealed record AuditEntry(int Version, Guid Id, DateTimeOffset Time, string TenantHash, string ActorHash, string Action, string Outcome);
}
