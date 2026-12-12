// Reuses the SDK durable store for exact CLI artifact and diagnostic replay.

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.Persistence;

internal sealed record CliIssueArtifact(byte[]? Output, string Diagnostic, int ExitCode);

internal static class CliIdempotency
{
    internal static bool SharedEnabled()
    {
        var mode = Environment.GetEnvironmentVariable("EINVOICE_IDEMPOTENCY_MODE");
        if (mode is null) return false;
        if (mode != "shared-v1" || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("EINVOICE_IDEMPOTENCY_KEY")))
            throw new ArgumentException("Shared idempotency requires mode shared-v1 and an idempotency key.");
        return true;
    }

    internal static byte[] Fingerprint(string[] args, int outputIndex, byte[] input, params byte[][] assets)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(byte[] bytes)
        {
            Span<byte> length = stackalloc byte[8];
            BinaryPrimitives.WriteInt64BigEndian(length, bytes.LongLength);
            hash.AppendData(length);
            hash.AppendData(bytes);
        }
        for (var i = 0; i < args.Length; i++)
        {
            if (i == 3 || i == outputIndex) continue;
            Add(Encoding.UTF8.GetBytes(i == 1 ? Path.GetFullPath(args[i]) : args[i]));
        }
        Add(input);
        foreach (var asset in assets) Add(asset);
        return hash.GetHashAndReset();
    }

    internal static async Task<CliIssueArtifact> ExecuteAsync(byte[] fingerprint, Func<Task<CliIssueArtifact>> produce, bool cachePartialBatch = false, bool shared = false,
        Action? checkContext = null, int maximumContentBytes = FileIssuanceIdempotency.DefaultMaximumContentBytes)
    {
        var path = Environment.GetEnvironmentVariable("EINVOICE_IDEMPOTENCY_PATH");
        var key = Environment.GetEnvironmentVariable("EINVOICE_IDEMPOTENCY_KEY");
        if (key is null) return await produce().ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("Both idempotency path and key are required.");
        var store = new FileIssuanceIdempotency(path, 40_000_000, maximumContentBytes);
        CliIssueArtifact? failed = null;
        if (shared)
        {
            var common = await SharedIssuanceIdempotency.ExecuteAsync(store, key, fingerprint, async _ =>
            {
                var result = await produce().ConfigureAwait(false);
                if (result.Output is null || result.ExitCode != 0 && !cachePartialBatch) { failed = result; return null; }
                return new SharedIssuanceArtifact(result.Output, result.Diagnostic, result.ExitCode);
            }, checkContext: _ => { checkContext?.Invoke(); return Task.CompletedTask; }).ConfigureAwait(false);
            if (common.Artifact is null) return failed ?? throw new InvalidDataException("Shared issuance did not produce a result.");
            return new(common.Artifact.Content, common.Artifact.Diagnostic, common.Artifact.ExitCode);
        }
        var stored = await store.ExecuteAsync(key, "cli-issuance-v1", fingerprint, async _ =>
        {
            var result = await produce().ConfigureAwait(false);
            if (result.Output is null || result.ExitCode != 0 && !cachePartialBatch)
            {
                failed = result;
                return null;
            }
            var diagnostic = Encoding.UTF8.GetBytes(result.Diagnostic);
            if (diagnostic.Length > 4_000_000 || (long)result.Output.Length + diagnostic.Length + 8 > store.MaximumContentBytes)
                throw new InvalidDataException("Idempotent response exceeds the storage limit.");
            var envelope = new byte[8 + diagnostic.Length + result.Output.Length];
            BinaryPrimitives.WriteInt32BigEndian(envelope.AsSpan(0, 4), result.ExitCode);
            BinaryPrimitives.WriteInt32BigEndian(envelope.AsSpan(4, 4), diagnostic.Length);
            diagnostic.CopyTo(envelope, 8);
            result.Output.CopyTo(envelope, 8 + diagnostic.Length);
            return envelope;
        }).ConfigureAwait(false);
        if (stored.Content is null) return failed ?? throw new InvalidDataException("Idempotent issuance did not produce a result.");
        var payload = stored.Content;
        if (payload.Length < 8) throw new InvalidDataException("Invalid idempotent response.");
        var exit = BinaryPrimitives.ReadInt32BigEndian(payload.AsSpan(0, 4));
        var length = BinaryPrimitives.ReadInt32BigEndian(payload.AsSpan(4, 4));
        if (exit is not (0 or 2 or 3) || length < 0 || length > 4_000_000 || length > payload.Length - 8)
            throw new InvalidDataException("Invalid idempotent response.");
        var diagnosticText = new UTF8Encoding(false, true).GetString(payload, 8, length);
        return new(payload[(8 + length)..], diagnosticText, exit);
    }
}
