// Persists evidence for received AS4 signals.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Peppol.Core;

namespace Peppol.Client;

/// <summary>Durably stores authenticated AS4 receipts and error signals for reconciliation.</summary>
public sealed class As4SignalEvidenceStore
{
    public enum SignalKind
    {
        Receipt, Error
    }
    private sealed record Entry(string MessageId, SignalKind Kind, byte[] Signal);
    private sealed record EndpointEntry(string MessageId, string Address, string TransportProfile, byte[] Certificate);
    private readonly string _directory;
    public As4SignalEvidenceStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(_directory);
    }
    private sealed record WireImage(string MessageId, string BusinessDigest, string ContentType, byte[] Body, DateTimeOffset Created);

    internal async Task<HttpContent> OpenSubmissionAsync(Message message, Func<Task<HttpContent>> create,
        bool existingOnly, CancellationToken ct)
    {
        var path = EndpointPath(message.Id) + ".mime";
        await using var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (File.Exists(path + ".pruned"))
            throw new InvalidOperationException("Protected submission has expired.");
        var metadata = message.SenderCountry is null
            ? JsonSerializer.SerializeToUtf8Bytes(new
            {
                message.Id,
                message.Sender,
                message.Receiver,
                message.Capability
            })
            : JsonSerializer.SerializeToUtf8Bytes(new
            {
                message.Id,
                message.Sender,
                message.Receiver,
                message.Capability,
                message.SenderCountry
            });
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        digest.AppendData(SHA256.HashData(metadata));
        digest.AppendData(message.Payload);
        var businessDigest = Convert.ToHexString(digest.GetHashAndReset());
        WireImage image;
        if (File.Exists(path))
        {
            await using var file = File.OpenRead(path);
            if (file.Length > 46 * 1024 * 1024)
                throw new InvalidDataException("Protected submission exceeds size limit.");
            image = await JsonSerializer.DeserializeAsync<WireImage>(file, cancellationToken: ct).ConfigureAwait(false)
                ?? throw new InvalidDataException("Empty protected submission.");
        }
        else
        {
            if (existingOnly)
                throw new InvalidOperationException("No retained protected message is available for retransmission.");
            using var content = await create().ConfigureAwait(false);
            if (content.Headers.ContentType is not { } type || !string.Equals(type.MediaType, "multipart/related", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Expected a complete AS4 multipart.");
            await content.LoadIntoBufferAsync(32 * 1024 * 1024).ConfigureAwait(false);
            var bytes = await content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            image = new WireImage(message.Id, businessDigest, type.ToString(), bytes, DateTimeOffset.UtcNow);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                {
                    await JsonSerializer.SerializeAsync(file, image, cancellationToken: ct).ConfigureAwait(false);
                    file.Flush(true);
                }
                File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        if (image.MessageId != message.Id || image.BusinessDigest != businessDigest || image.Body is not { Length: > 0 and <= 33554432 } ||
            image.Created > DateTimeOffset.UtcNow || DateTimeOffset.UtcNow - image.Created >= TimeSpan.FromDays(1))
            throw new InvalidDataException("Protected submission mismatches this message or is too old for retransmission.");
        var replay = new ByteArrayContent(image.Body);
        replay.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(image.ContentType);
        return replay;
    }

    /// <summary>Removes retained encrypted wire bytes after final delivery and the configured retention period.</summary>
    public bool PruneSubmission(string messageId, As4DurableDeliveryState states, DateTimeOffset cutoff)
    {
        ArgumentNullException.ThrowIfNull(states);
        if (cutoff == default || cutoff > DateTimeOffset.UtcNow)
            throw new ArgumentOutOfRangeException(nameof(cutoff));
        using var lease = states.AcquireLease(messageId);
        var state = states.Read(messageId);
        if (state is null || state.State is not (As4DurableDeliveryState.Status.Delivered or As4DurableDeliveryState.Status.Failed) ||
            state.UpdatedAt > cutoff)
            return false;
        var path = EndpointPath(messageId) + ".mime";
        using var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (!File.Exists(path))
            return false;
        using (var tombstone = new FileStream(path + ".pruned", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 1, FileOptions.WriteThrough))
            tombstone.Flush(true);
        File.Delete(path);
        return true;
    }

    /// <summary>Persists the selected endpoint and certificate before transmission for later verification.</summary>
    public void StoreEndpoint(string messageId, Endpoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        var path = EndpointPath(messageId);
        using var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (File.Exists(path + ".pruned"))
            throw new InvalidOperationException("AS4 endpoint evidence retention has expired.");
        if (endpoint.Address is null || !endpoint.Address.IsAbsoluteUri || endpoint.Certificate is null || endpoint.Certificate.Length is 0 or > 1024 * 1024 || string.IsNullOrWhiteSpace(endpoint.TransportProfile))
            throw new ArgumentException("Invalid AS4 endpoint evidence.", nameof(endpoint));
        var entry = new EndpointEntry(messageId, endpoint.Address.AbsoluteUri, endpoint.TransportProfile, endpoint.Certificate);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(entry);
        var temp = Path.Combine(_directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            try
            {
                File.Move(temp, path);
            }
            catch (IOException) when (File.Exists(path))
            {
                var existing = ReadEndpoint(messageId);
                if (existing.Address != endpoint.Address || existing.TransportProfile != endpoint.TransportProfile ||
                    !CryptographicOperations.FixedTimeEquals(existing.Certificate, endpoint.Certificate))
                    throw new InvalidDataException("Conflicting endpoint evidence for the same message identifier.");
            }
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public Endpoint ReadEndpoint(string messageId)
    {
        using var stream = new FileStream(EndpointPath(messageId), FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > 2 * 1024 * 1024)
            throw new InvalidDataException("AS4 endpoint evidence too large.");
        var entry = JsonSerializer.Deserialize<EndpointEntry>(stream) ?? throw new InvalidDataException("Invalid AS4 endpoint evidence.");
        if (entry.MessageId != messageId || !Uri.TryCreate(entry.Address, UriKind.Absolute, out var address) ||
            address.Scheme != Uri.UriSchemeHttps || string.IsNullOrWhiteSpace(entry.TransportProfile) || entry.Certificate is null || entry.Certificate.Length is 0 or > 1024 * 1024)
            throw new InvalidDataException("AS4 endpoint evidence mismatch.");
        return new Endpoint(address, entry.TransportProfile, entry.Certificate);
    }
    public bool PruneTerminalEndpoint(string messageId, As4DurableDeliveryState states, DateTimeOffset cutoff)
    {
        ArgumentNullException.ThrowIfNull(states);
        if (cutoff == default || cutoff > DateTimeOffset.UtcNow)
            throw new ArgumentOutOfRangeException(nameof(cutoff));
        using var lease = states.AcquireLease(messageId);
        var state = states.Read(messageId);
        if (state is null || state.State is not (As4DurableDeliveryState.Status.Delivered or As4DurableDeliveryState.Status.Failed) || state.UpdatedAt > cutoff)
            return false;
        var path = EndpointPath(messageId);
        using var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (!File.Exists(path) || File.GetLastWriteTimeUtc(path) > cutoff.UtcDateTime)
            return false;
        _ = ReadEndpoint(messageId);
        var digest = SHA256.HashData(File.ReadAllBytes(path));
        var temp = Path.Combine(_directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                stream.Write(digest);
                stream.Flush(flushToDisk: true);
            }
            try
            {
                File.Move(temp, path + ".pruned");
            }
            catch (IOException) when (File.Exists(path + ".pruned"))
            {
                if (!CryptographicOperations.FixedTimeEquals(File.ReadAllBytes(path + ".pruned"), digest))
                    throw new InvalidDataException("Endpoint evidence tombstone mismatch.");
            }
            File.Delete(path);
            return true;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public void Store(string messageId, SignalKind kind, ReadOnlySpan<byte> signal)
    {
        var path = PathFor(messageId, kind);
        using var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (File.Exists(path + ".pruned"))
            throw new InvalidOperationException("AS4 signal evidence retention has expired.");
        if (signal.IsEmpty || signal.Length > 16 * 1024 * 1024)
            throw new ArgumentException("Invalid AS4 signal evidence.", nameof(signal));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new Entry(messageId, kind, signal.ToArray()));
        var temp = Path.Combine(_directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            try
            {
                File.Move(temp, path);
            }
            catch (IOException) when (File.Exists(path))
            {
                var existing = Read(messageId, kind);
                if (!CryptographicOperations.FixedTimeEquals(existing, signal))
                    throw new InvalidDataException("Conflicting AS4 signal evidence.");
            }
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public bool PruneTerminal(string messageId, SignalKind kind, As4DurableDeliveryState states, DateTimeOffset cutoff)
    {
        ArgumentNullException.ThrowIfNull(states);
        if (cutoff == default || cutoff > DateTimeOffset.UtcNow)
            throw new ArgumentOutOfRangeException(nameof(cutoff));
        using var lease = states.AcquireLease(messageId);
        var state = states.Read(messageId);
        if (state is null || state.State is not (As4DurableDeliveryState.Status.Delivered or As4DurableDeliveryState.Status.Failed) || state.UpdatedAt > cutoff)
            return false;
        var path = PathFor(messageId, kind);
        using var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (!File.Exists(path) || File.GetLastWriteTimeUtc(path) > cutoff.UtcDateTime)
            return false;
        _ = Read(messageId, kind);
        var digest = SHA256.HashData(File.ReadAllBytes(path));
        var temp = Path.Combine(_directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                stream.Write(digest);
                stream.Flush(flushToDisk: true);
            }
            try
            {
                File.Move(temp, path + ".pruned");
            }
            catch (IOException) when (File.Exists(path + ".pruned"))
            {
                if (!CryptographicOperations.FixedTimeEquals(File.ReadAllBytes(path + ".pruned"), digest))
                    throw new InvalidDataException("AS4 signal tombstone mismatch.");
            }
            File.Delete(path);
            return true;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public byte[] Read(string messageId, SignalKind kind)
    {
        using var stream = new FileStream(PathFor(messageId, kind), FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > 23 * 1024 * 1024)
            throw new InvalidDataException("AS4 signal evidence is too large.");
        var entry = JsonSerializer.Deserialize<Entry>(stream) ?? throw new InvalidDataException("Invalid AS4 signal evidence.");
        if (entry.MessageId != messageId || entry.Kind != kind || entry.Signal is null || entry.Signal.Length is 0 or > 16 * 1024 * 1024)
            throw new InvalidDataException("AS4 signal evidence mismatch.");
        return entry.Signal;
    }
    private string PathFor(string messageId, SignalKind kind)
    {
        if (string.IsNullOrWhiteSpace(messageId) || messageId.Length > 1024 || messageId.Any(char.IsControl) || !Enum.IsDefined(kind))
            throw new ArgumentException("Invalid AS4 signal identifier.");
        var key = Encoding.UTF8.GetBytes(messageId + "\0" + kind);
        return Path.Combine(_directory, Convert.ToHexString(SHA256.HashData(key)) + ".json");
    }
    private string EndpointPath(string messageId)
    {
        if (string.IsNullOrWhiteSpace(messageId) || messageId.Length > 1024 || messageId.Any(char.IsControl))
            throw new ArgumentException("Invalid AS4 message ID.", nameof(messageId));
        return Path.Combine(_directory, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(messageId + "\0endpoint"))) + ".json");
    }
}
