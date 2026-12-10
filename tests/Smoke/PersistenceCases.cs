// Checks document storage, tenant isolation, expiry and audit behavior.

using EInvoice.SDK.Persistence;
using System.Text;

internal static class PersistenceCases
{
    public static async Task RunAsync()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "var", "tests", "persistence-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(root);
        try
        {
            var store = new FileDocumentStore(root);
            var now = DateTimeOffset.UtcNow;
            var payload = Encoding.UTF8.GetBytes("private invoice");
            await store.StoreAsync("tenant-a", "../../document", payload, now.AddMinutes(1));
            if (!(await store.ReadAsync("tenant-a", "../../document", now))!.SequenceEqual(payload))
                throw new Exception("Stored document mismatch");
            if (await store.ReadAsync("tenant-b", "../../document", now) is not null)
                throw new Exception("Tenant isolation failed");
            if (await store.ReadAsync("tenant-a", "../../document", now.AddMinutes(1)) is not null)
                throw new Exception("Expired document returned");
            if (await store.PurgeExpiredAsync("tenant-a", now.AddMinutes(1)) != 1)
                throw new Exception("Expired document was not purged");
            if (await store.DeleteAsync("tenant-a", "../../document"))
                throw new Exception("Purged document still exists");
            await store.StoreAsync("tenant-a", "replacement", payload, now.AddMinutes(2));
            await store.StoreAsync("tenant-a", "replacement", [42], now.AddMinutes(2));
            if (!(await store.ReadAsync("tenant-a", "replacement", now))!.SequenceEqual(new byte[] { 42 }))
                throw new Exception("Replacement failed");
            if (!await store.DeleteAsync("tenant-a", "replacement"))
                throw new Exception("Delete failed");
            var logPath = Path.Combine(root, "audit.jsonl");
            var audit = new FileAuditLog(logPath);
            await audit.AppendAsync("tenant-a", "actor-a", AuditAction.Read, AuditOutcome.Denied);
            var line = await File.ReadAllTextAsync(logPath);
            using var json = System.Text.Json.JsonDocument.Parse(line);
            if (json.RootElement.GetProperty("Outcome").GetString() != "Denied")
                throw new Exception("Audit outcome missing");
            if (line.Contains("actor-a", StringComparison.Ordinal) || line.Contains("tenant-a", StringComparison.Ordinal))
                throw new Exception("Audit contains raw identifiers");
            var guarded = new AuthorizedDocumentStore(store, audit, new StaticDocumentAccessPolicy([
                new DocumentGrant("tenant-a", "tenant-a", AuditAction.Store),
                new DocumentGrant("tenant-a", "tenant-a", AuditAction.Read)
            ]));
            await guarded.StoreAsync("tenant-a", "tenant-a", "guarded", payload, now.AddMinutes(2));
            try
            {
                await guarded.ReadAsync("tenant-b", "tenant-a", "guarded", now);
                throw new Exception("Cross-tenant access was allowed");
            }
            catch (UnauthorizedAccessException) { }
        }
        finally { Directory.Delete(root, recursive: true); }
    }

}
