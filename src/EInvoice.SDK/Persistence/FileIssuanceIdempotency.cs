// Persists successful issuance results for replay by cooperating local processes.

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Runtime.InteropServices;

namespace EInvoice.SDK.Persistence;

public sealed class IdempotencyConflictException : Exception
{
    public IdempotencyConflictException() : base("The idempotency key was used for a different request.") { }
}

public sealed record IdempotentIssuance(byte[]? Content, bool Replayed);

/// <summary>
/// Stores exact successful output under a caller key. The protected local directory and filesystem
/// must support exclusive file sharing and atomic same-directory rename across participating processes.
/// Failed operations are not recorded; the callback must have no external side effects.
/// </summary>
public sealed class FileIssuanceIdempotency
{
    public const int DefaultMaximumContentBytes = 55_000_000;
    public const int HardMaximumContentBytes = 150_000_000;
    private const int HeaderLength = 72;
    private const int MaximumRecords = 10_000;
    private readonly string root;
    private readonly int maximumRequestBytes;
    /// <summary>Maximum serialized result bytes for this store.</summary>
    public int MaximumContentBytes { get; }

    public FileIssuanceIdempotency(string rootDirectory) : this(rootDirectory, 40_000_000, DefaultMaximumContentBytes) { }

    /// <summary>Uses explicit bounded request and result limits; cooperating instances must share the same limits.</summary>
    public FileIssuanceIdempotency(string rootDirectory, int maximumRequestBytes, int maximumContentBytes)
    {
        if (maximumRequestBytes is < 1 or > 100_000_000 || maximumContentBytes is < 1 or > HardMaximumContentBytes)
            throw new ArgumentOutOfRangeException(nameof(maximumContentBytes));
        this.maximumRequestBytes = maximumRequestBytes;
        MaximumContentBytes = maximumContentBytes;
        if (string.IsNullOrWhiteSpace(rootDirectory) || !Path.IsPathFullyQualified(rootDirectory) || !Directory.Exists(rootDirectory))
            throw new ArgumentException("An existing absolute idempotency directory is required.", nameof(rootDirectory));
        root = Path.GetFullPath(rootDirectory);
        if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            throw new ArgumentException("The idempotency directory must not be a link.", nameof(rootDirectory));
        if (!OperatingSystem.IsWindows())
        {
            var forbidden = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
            if ((File.GetUnixFileMode(root) & forbidden) != 0)
                throw new ArgumentException("The idempotency directory must be private.", nameof(rootDirectory));
        }
    }

    public async Task<IdempotentIssuance> ExecuteAsync(string key, string operation, byte[] request,
        Func<CancellationToken, Task<byte[]?>> issue, CancellationToken cancellationToken = default)
        => await ExecuteCheckedAsync(key, operation, request, issue, null, cancellationToken).ConfigureAwait(false);

    /// <summary>Checks trusted context under the store lock immediately before replay or issuance.</summary>
    public async Task<IdempotentIssuance> ExecuteCheckedAsync(string key, string operation, byte[] request,
        Func<CancellationToken, Task<byte[]?>> issue, Func<CancellationToken, Task>? checkContext, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(key) || key.Length > 128 || key.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '~' or '-')))
            throw new ArgumentException("Invalid idempotency key.", nameof(key));
        if (string.IsNullOrEmpty(operation) || operation.Length > 256 || operation.Contains('\0'))
            throw new ArgumentException("Invalid operation.", nameof(operation));
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(issue);
        if (request.Length > maximumRequestBytes) throw new ArgumentException("Request exceeds the byte limit.", nameof(request));
        var keyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        digest.AppendData(Encoding.UTF8.GetBytes(operation + "\0"));
        digest.AppendData(request);
        var fingerprint = digest.GetHashAndReset();
        var recordPath = Path.Combine(root, keyHash + ".issued");
        await using var locked = await LockAsync(cancellationToken).ConfigureAwait(false);
        if (checkContext is not null) await checkContext(cancellationToken).ConfigureAwait(false);
        if (File.Exists(recordPath))
        {
            var existing = await ReadAsync(recordPath, fingerprint, MaximumContentBytes, cancellationToken).ConfigureAwait(false);
            return new(existing, true);
        }
        if (Directory.EnumerateFiles(root, "*.issued").Take(MaximumRecords).Count() >= MaximumRecords)
            throw new IOException("Idempotency store capacity reached.");
        var content = await issue(cancellationToken).ConfigureAwait(false);
        if (content is null) return new(null, false);
        if (checkContext is not null) await checkContext(cancellationToken).ConfigureAwait(false);
        if (content.Length > MaximumContentBytes) throw new InvalidDataException("Issuance output exceeds the byte limit.");
        var temp = Path.Combine(root, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            var header = new byte[HeaderLength];
            "EII1"u8.CopyTo(header);
            fingerprint.CopyTo(header, 4);
            SHA256.HashData(content).CopyTo(header, 36);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(68), content.Length);
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
                Options = FileOptions.Asynchronous | FileOptions.WriteThrough };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            await using (var file = new FileStream(temp, options))
            {
                // Once issuance succeeds, persist before returning even if the client disconnects.
                await file.WriteAsync(header, CancellationToken.None).ConfigureAwait(false);
                await file.WriteAsync(content, CancellationToken.None).ConfigureAwait(false);
                await file.FlushAsync(CancellationToken.None).ConfigureAwait(false);
                file.Flush(flushToDisk: true);
            }
            if (OperatingSystem.IsWindows())
            {
                if (!MoveFileEx(temp, recordPath, 0x8)) throw new IOException("Could not commit idempotency output.", new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()));
            }
            else
            {
                File.Move(temp, recordPath);
                FlushDirectory(root);
            }
            return new(content, false);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private async Task<FileStream> LockAsync(CancellationToken cancellationToken)
    {
        var deadline = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try { return new FileStream(Path.Combine(root, ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (deadline.Elapsed < TimeSpan.FromSeconds(30))
            { await Task.Delay(50, cancellationToken).ConfigureAwait(false); }
        }
    }

    private static async Task<byte[]> ReadAsync(string path, byte[] fingerprint, int maximumContentBytes, CancellationToken cancellationToken)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
        if (file.Length < HeaderLength || file.Length > HeaderLength + maximumContentBytes) throw new InvalidDataException("Invalid idempotency record length.");
        var header = new byte[HeaderLength];
        await file.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
        if (!header.AsSpan(0, 4).SequenceEqual("EII1"u8)) throw new InvalidDataException("Invalid idempotency record version.");
        if (!CryptographicOperations.FixedTimeEquals(header.AsSpan(4, 32), fingerprint)) throw new IdempotencyConflictException();
        var length = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(68));
        if (length < 0 || length > maximumContentBytes || file.Length != HeaderLength + length) throw new InvalidDataException("Invalid idempotency record length.");
        var content = new byte[length];
        await file.ReadExactlyAsync(content, cancellationToken).ConfigureAwait(false);
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(content), header.AsSpan(36, 32))) throw new InvalidDataException("Invalid idempotency record checksum.");
        return content;
    }

    private static void FlushDirectory(string path)
    {
        var fd = OpenDirectory(path, 0);
        if (fd < 0) throw new IOException("Could not open the idempotency directory for synchronization.");
        try { if (SyncFile(fd) != 0) throw new IOException("Could not synchronize the idempotency directory."); }
        finally { _ = CloseFile(fd); }
    }

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int OpenDirectory(string path, int flags);
    [DllImport("libc", EntryPoint = "fsync", SetLastError = true)]
    private static extern int SyncFile(int fd);
    [DllImport("libc", EntryPoint = "close", SetLastError = true)]
    private static extern int CloseFile(int fd);
    [DllImport("kernel32.dll", EntryPoint = "MoveFileExW", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileEx(string existing, string destination, int flags);
}
