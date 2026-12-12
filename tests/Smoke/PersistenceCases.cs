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
            var idempotencyPath = Path.Combine(root, "idempotency");
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(idempotencyPath);
            else Directory.CreateDirectory(idempotencyPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var first = new FileIssuanceIdempotency(idempotencyPath);
            var restarted = new FileIssuanceIdempotency(idempotencyPath);
            var smallStorePath = Path.Combine(root, "small-idempotency");
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(smallStorePath);
            else Directory.CreateDirectory(smallStorePath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var smallStore = new FileIssuanceIdempotency(smallStorePath, 4, 3);
            var exactStored = await smallStore.ExecuteAsync("bounded", "xml", [1, 2, 3, 4], _ => Task.FromResult<byte[]?>([1, 2, 3]));
            var exactReplay = await smallStore.ExecuteAsync("bounded", "xml", [1, 2, 3, 4], _ => throw new Exception("Replay reran issuance."));
            if (exactStored.Content?.Length != 3 || !exactReplay.Replayed) throw new Exception("Configured idempotency boundary was not replayed.");
            try
            {
                await smallStore.ExecuteAsync("too-large-input", "xml", [1, 2, 3, 4, 5], _ => Task.FromResult<byte[]?>([1]));
                throw new Exception("Idempotency input exceeded its configured limit.");
            }
            catch (ArgumentException) { }
            try
            {
                await smallStore.ExecuteAsync("too-large-output", "xml", [1], _ => Task.FromResult<byte[]?>([1, 2, 3, 4]));
                throw new Exception("Idempotency output exceeded its configured limit.");
            }
            catch (InvalidDataException) { }
            var calls = 0;
            async Task<byte[]?> Issue(CancellationToken token)
            {
                Interlocked.Increment(ref calls);
                await Task.Delay(30, token);
                return [7, 8, 9];
            }
            var requests = await Task.WhenAll(first.ExecuteAsync("request-1", "xml", [1], Issue), restarted.ExecuteAsync("request-1", "xml", [1], Issue));
            if (calls != 1 || requests.Count(x => x.Replayed) != 1 || requests.Any(x => !x.Content!.SequenceEqual(new byte[] { 7, 8, 9 })))
                throw new Exception("Idempotency did not serialize and replay the exact output.");
            try
            {
                await restarted.ExecuteAsync("request-1", "xml", [2], Issue);
                throw new Exception("Idempotency accepted different request bytes.");
            }
            catch (IdempotencyConflictException) { }
            try
            {
                await restarted.ExecuteAsync("request-1", "pdf", [1], Issue);
                throw new Exception("Idempotency accepted a different operation.");
            }
            catch (IdempotencyConflictException) { }
            await first.ExecuteAsync("failed", "xml", [1], _ => Task.FromResult<byte[]?>(null));
            if ((await restarted.ExecuteAsync("failed", "xml", [1], Issue)).Replayed)
                throw new Exception("Failed issuance was retained as success.");
            var record = Directory.EnumerateFiles(idempotencyPath, "*.issued").First();
            var corrupt = await File.ReadAllBytesAsync(record);
            corrupt[^1] ^= 1;
            await File.WriteAllBytesAsync(record, corrupt);
            var replayKey = record.EndsWith(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("request-1"))) + ".issued", StringComparison.Ordinal) ? "request-1" : "failed";
            try
            {
                await restarted.ExecuteAsync(replayKey, "xml", [1], Issue);
                throw new Exception("Corrupt idempotency output was replayed.");
            }
            catch (InvalidDataException) { }

            var sharedPath = Path.Combine(root, "shared-idempotency");
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(sharedPath);
            else Directory.CreateDirectory(sharedPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var sharedStore = new FileIssuanceIdempotency(sharedPath);
            var context = new SharedIssuanceContext("v1", new string('a', 64), "unsigned", "engine-1", "sdk-1");
            var requestHash = SharedIssuanceIdempotency.Fingerprint(context, "issue-pdf", ["profile", "de-DE", "Modern"], [1, 2], [3]);
            var boundedShared = new FileIssuanceIdempotency(sharedPath, 64, 20);
            var boundedArtifact = await SharedIssuanceIdempotency.ExecuteAsync(boundedShared, "bounded-shared", requestHash,
                _ => Task.FromResult<SharedIssuanceArtifact?>(new([1, 2, 3, 4, 5, 6], "{}", 0)), _ => Task.CompletedTask);
            if (boundedArtifact.Artifact?.Content.Length != 6) throw new Exception("Shared idempotency rejected its exact configured boundary.");
            try
            {
                await SharedIssuanceIdempotency.ExecuteAsync(boundedShared, "bounded-shared-over", requestHash,
                    _ => Task.FromResult<SharedIssuanceArtifact?>(new([1, 2, 3, 4, 5, 6, 7], "{}", 0)), _ => Task.CompletedTask);
                throw new Exception("Shared idempotency exceeded its configured limit.");
            }
            catch (InvalidDataException) { }
            var issuedCount = 0;
            Task<SharedIssuanceArtifact?> Produce(CancellationToken _) { issuedCount++; return Task.FromResult<SharedIssuanceArtifact?>(new([4, 5], "diagnostic", 0)); }
            Task CheckContext(CancellationToken _) => Task.CompletedTask;
            var initialShared = await SharedIssuanceIdempotency.ExecuteAsync(sharedStore, "shared", requestHash, Produce, CheckContext);
            var replayShared = await SharedIssuanceIdempotency.ExecuteAsync(new FileIssuanceIdempotency(sharedPath), "shared", requestHash, Produce, CheckContext);
            if (issuedCount != 1 || initialShared.Replayed || !replayShared.Replayed || replayShared.Artifact is not { Diagnostic: "diagnostic", ExitCode: 0 } ||
                !replayShared.Artifact!.Content.SequenceEqual(new byte[] { 4, 5 }))
                throw new Exception("Shared issuance did not replay the canonical response.");
            foreach (var changed in new[]
            {
                SharedIssuanceIdempotency.Fingerprint(context with { ManifestSha256 = new string('b', 64) }, "issue-pdf", ["profile", "de-DE", "Modern"], [1, 2], [3]),
                SharedIssuanceIdempotency.Fingerprint(context with { TrustKeySha256 = "different" }, "issue-pdf", ["profile", "de-DE", "Modern"], [1, 2], [3]),
                SharedIssuanceIdempotency.Fingerprint(context with { ActivationAuthorizationSha256 = new string('c', 64), ActivationAuthoritySha256 = new string('d', 64) }, "issue-pdf", ["profile", "de-DE", "Modern"], [1, 2], [3]),
                SharedIssuanceIdempotency.Fingerprint(context with { EngineIdentity = "engine-2" }, "issue-pdf", ["profile", "de-DE", "Modern"], [1, 2], [3]),
                SharedIssuanceIdempotency.Fingerprint(context, "issue-pdf", ["profile", "de-DE", "Classic"], [1, 2], [3]),
                SharedIssuanceIdempotency.Fingerprint(context, "issue-pdf", ["profile", "de-DE", "Modern"], [1, 2], [4])
            })
            {
                try { await SharedIssuanceIdempotency.ExecuteAsync(sharedStore, "shared", changed, Produce, CheckContext); throw new Exception("Shared identity change was accepted."); }
                catch (IdempotencyConflictException) { }
            }
            try
            {
                await SharedIssuanceIdempotency.ExecuteAsync(sharedStore, "shared", requestHash, Produce,
                    checkContext: _ => throw new InvalidOperationException("revoked"));
                throw new Exception("Shared replay bypassed a revoked context.");
            }
            catch (InvalidOperationException ex) when (ex.Message == "revoked") { }
            var checks = 0;
            try
            {
                await SharedIssuanceIdempotency.ExecuteAsync(sharedStore, "changed-during-work", requestHash, Produce,
                    checkContext: _ => ++checks == 2 ? Task.FromException(new InvalidOperationException("superseded")) : Task.CompletedTask);
                throw new Exception("A context superseded during issuance was committed.");
            }
            catch (InvalidOperationException ex) when (ex.Message == "superseded") { }
            var afterChange = await SharedIssuanceIdempotency.ExecuteAsync(sharedStore, "changed-during-work", requestHash, Produce, CheckContext);
            if (afterChange.Replayed) throw new Exception("The superseded result was retained.");
            var concurrentCalls = 0;
            async Task<SharedIssuanceArtifact?> ConcurrentProduce(CancellationToken token)
            {
                Interlocked.Increment(ref concurrentCalls);
                await Task.Delay(30, token);
                return new([8, 9], "shared", 0);
            }
            var concurrent = await Task.WhenAll(
                SharedIssuanceIdempotency.ExecuteAsync(sharedStore, "concurrent", requestHash, ConcurrentProduce, CheckContext),
                SharedIssuanceIdempotency.ExecuteAsync(new FileIssuanceIdempotency(sharedPath), "concurrent", requestHash, ConcurrentProduce, CheckContext));
            if (concurrentCalls != 1 || concurrent.Count(x => x.Replayed) != 1 || concurrent.Any(x => x.Artifact is null || !x.Artifact.Content.SequenceEqual(new byte[] { 8, 9 })))
                throw new Exception("Concurrent shared issuance failed to replay one durable artifact.");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

}
