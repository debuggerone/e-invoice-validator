// Persists identifiers used to detect duplicate AS4 messages.

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Peppol.Client;

/// <summary>
/// Durable, cross-process duplicate reservation on a shared filesystem.
/// The caller must use a stable authenticated ebMS MessageId. A reservation is
/// intentionally retained after failure until an operator reconciles delivery;
/// never silently release it and resend a potentially delivered message.
/// </summary>
public sealed class As4DurableDuplicateStore
{
    private readonly string _directory;

    public As4DurableDuplicateStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(_directory);
    }

    /// <summary>
    /// Atomically reserves a message ID. Returns false if already reserved.
    /// Requires a filesystem supporting atomic exclusive file creation.
    /// </summary>
    public bool TryReserve(string messageId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        if (messageId.Length > 1024 || messageId.AsSpan().IndexOfAny('\r', '\n', '\0') >= 0)
            throw new ArgumentException("Invalid ebMS MessageId", nameof(messageId));

        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(messageId));
        var path = Path.Combine(_directory, Convert.ToHexString(digest) + ".reservation");
        try
        {
            using var stream = new FileStream(path, FileMode.CreateNew,
                FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough);
            var record = Encoding.UTF8.GetBytes(messageId);
            stream.Write(record);
            stream.Flush(flushToDisk: true);
            return true;
        }
        catch (IOException) when (File.Exists(path))
        {
            return false;
        }
    }
}
