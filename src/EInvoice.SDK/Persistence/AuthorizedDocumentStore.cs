// Applies authorization policies to document storage operations.

namespace EInvoice.SDK.Persistence;

/// <summary>Provides an application-specific authorization decision for a trusted caller identity.</summary>
public interface IDocumentAccessPolicy
{
    ValueTask<bool> IsAllowedAsync(string actorId, string tenantId, AuditAction action, CancellationToken cancellationToken);
}

/// <summary>Enforces a supplied policy and records the outcome of each operation.</summary>
public sealed class AuthorizedDocumentStore(FileDocumentStore store, FileAuditLog audit, IDocumentAccessPolicy policy)
{
    public Task StoreAsync(string actorId, string tenantId, string documentId, byte[] content, DateTimeOffset expiresAt,
        CancellationToken cancellationToken = default) =>
        RunAsync(actorId, tenantId, AuditAction.Store, async () =>
        {
            await store.StoreAsync(tenantId, documentId, content, expiresAt, cancellationToken);
            return true;
        }, cancellationToken);

    public Task<byte[]?> ReadAsync(string actorId, string tenantId, string documentId, DateTimeOffset now,
        CancellationToken cancellationToken = default) =>
        RunAsync(actorId, tenantId, AuditAction.Read,
            () => store.ReadAsync(tenantId, documentId, now, cancellationToken), cancellationToken);

    public Task<bool> DeleteAsync(string actorId, string tenantId, string documentId, CancellationToken cancellationToken = default) =>
        RunAsync(actorId, tenantId, AuditAction.Delete,
            () => store.DeleteAsync(tenantId, documentId, cancellationToken), cancellationToken);

    public Task<int> PurgeExpiredAsync(string actorId, string tenantId, DateTimeOffset now, CancellationToken cancellationToken = default) =>
        RunAsync(actorId, tenantId, AuditAction.Purge,
            () => store.PurgeExpiredAsync(tenantId, now, cancellationToken), cancellationToken);

    private async Task<T> RunAsync<T>(string actorId, string tenantId, AuditAction action,
        Func<Task<T>> operation, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        bool allowed;
        try
        {
            allowed = await policy.IsAllowedAsync(actorId, tenantId, action, cancellationToken);
        }
        catch
        {
            await audit.AppendAsync(tenantId, actorId, action, AuditOutcome.Failed, CancellationToken.None);
            throw;
        }
        if (!allowed)
        {
            await audit.AppendAsync(tenantId, actorId, action, AuditOutcome.Denied, cancellationToken);
            throw new UnauthorizedAccessException("Document access denied.");
        }
        T result;
        try
        {
            result = await operation();
        }
        catch
        {
            await audit.AppendAsync(tenantId, actorId, action, AuditOutcome.Failed, CancellationToken.None);
            throw;
        }
        // If the audit write fails, the operation might already have succeeded. Callers must reconcile before retrying.
        await audit.AppendAsync(tenantId, actorId, action, AuditOutcome.Succeeded, CancellationToken.None);
        return result;
    }
}
