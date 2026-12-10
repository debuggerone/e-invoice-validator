// Persists monotonic rule activation state in an append-only, exclusively locked journal.

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace EInvoice.SDK.RuleUpdates;

/// <summary>
/// Durable local monotonic journal for one scope. The operator must protect the file and parent directory
/// against writes, deletion, replacement and rollback, and must use a filesystem that honors exclusive
/// sharing and durable flush. Restore of an older backup invalidates anti-rollback guarantees.
/// Missing, corrupted or partially written records fail closed.
/// </summary>
public sealed class FileRuleActivationState : IRuleActivationState
{
    private static readonly byte[] Magic = "EIVACT01"u8.ToArray();
    private const int HeaderSize = 40;
    private const int RecordSize = 72;
    private const int MaxRecords = 1_000_000;
    private readonly string path;
    private readonly string scope;
    private readonly byte[] scopeHash;

    public FileRuleActivationState(string path, string scope)
    {
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("An absolute journal path is required.", nameof(path));
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        this.path = path;
        this.scope = scope;
        scopeHash = SHA256.HashData(Encoding.UTF8.GetBytes(scope));
    }

    /// <summary>Explicitly provisions a new journal. Never recreate a lost journal to recover an existing deployment.</summary>
    public static void Initialize(string path, string scope)
    {
        var state = new FileRuleActivationState(path, scope);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.None, Options = FileOptions.WriteThrough };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var file = new FileStream(state.path, options);
        file.Write(Magic);
        file.Write(state.scopeHash);
        file.Flush(flushToDisk: true);
    }

    public RuleActivationStateRecord Read(string scope)
    {
        CheckScope(scope);
        using var file = Open();
        var state = ReadJournal(file);
        return new(state.Sequence, state.AuthorizationHash);
    }

    public bool TryAdvance(string scope, long expectedSequence, long nextSequence, string authorizationSha256)
    {
        CheckScope(scope);
        if (nextSequence <= expectedSequence || authorizationSha256 is null || authorizationSha256.Length != 64 ||
            authorizationSha256.Any(c => !char.IsAsciiHexDigit(c)))
            throw new ArgumentException("Invalid activation state transition.");
        using var file = Open();
        var (sequence, previousHash, count, _) = ReadJournal(file);
        if (sequence != expectedSequence) return false;
        if (count >= MaxRecords) throw new InvalidOperationException("Activation journal record limit reached.");
        Span<byte> record = stackalloc byte[RecordSize];
        BinaryPrimitives.WriteInt64BigEndian(record, nextSequence);
        Convert.FromHexString(authorizationSha256).AsSpan().CopyTo(record[8..40]);
        Span<byte> hashInput = stackalloc byte[72];
        previousHash.AsSpan().CopyTo(hashInput[..32]);
        record[..40].CopyTo(hashInput[32..]);
        SHA256.HashData(hashInput, record[40..]);
        file.Position = file.Length;
        file.Write(record);
        file.Flush(flushToDisk: true);
        return true;
    }

    private FileStream Open()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try { return new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.WriteThrough); }
            catch (FileNotFoundException) { throw; }
            catch (DirectoryNotFoundException) { throw; }
            catch (IOException) when (clock.Elapsed < TimeSpan.FromSeconds(5)) { Thread.Sleep(10); }
        }
    }

    private (long Sequence, byte[] Hash, int Count, string? AuthorizationHash) ReadJournal(FileStream file)
    {
        if (file.Length < HeaderSize || (file.Length - HeaderSize) % RecordSize != 0 ||
            (file.Length - HeaderSize) / RecordSize > MaxRecords)
            throw new InvalidDataException("Invalid or interrupted activation journal.");
        Span<byte> header = stackalloc byte[HeaderSize];
        file.ReadExactly(header);
        if (!header[..8].SequenceEqual(Magic) || !CryptographicOperations.FixedTimeEquals(header[8..], scopeHash))
            throw new InvalidDataException("Activation journal belongs to another scope or is invalid.");
        var previousHash = SHA256.HashData(header);
        long sequence = 0;
        string? authorizationHash = null;
        var count = checked((int)((file.Length - HeaderSize) / RecordSize));
        Span<byte> record = stackalloc byte[RecordSize];
        Span<byte> input = stackalloc byte[72];
        for (var i = 0; i < count; i++)
        {
            file.ReadExactly(record);
            var next = BinaryPrimitives.ReadInt64BigEndian(record);
            previousHash.AsSpan().CopyTo(input[..32]);
            record[..40].CopyTo(input[32..]);
            var hash = SHA256.HashData(input);
            if (next <= sequence || !CryptographicOperations.FixedTimeEquals(record[40..], hash))
                throw new InvalidDataException("Activation journal is corrupted or non-monotonic.");
            sequence = next;
            authorizationHash = Convert.ToHexString(record[8..40]).ToLowerInvariant();
            previousHash = hash;
        }
        return (sequence, previousHash, count, authorizationHash);
    }

    private void CheckScope(string requested)
    {
        if (!string.Equals(scope, requested, StringComparison.Ordinal))
            throw new InvalidOperationException("Activation state scope mismatch.");
    }
}
