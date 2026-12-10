// Stores and retrieves message-level response documents on disk.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Peppol.Core;

namespace Peppol.Client;

/// <summary>Archives authenticated T71 responses correlated to an outgoing envelope and its parties.</summary>
public sealed class FileMessageLevelResponseStore
{
    public sealed record StoredResponse(string SenderId, string ResponseId, string OriginalMessageId, string StatusCode, byte[] Xml);
    private readonly string _directory;
    private readonly PersistentOutbox _outbox;

    public FileMessageLevelResponseStore(string directory, PersistentOutbox outbox)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = Path.GetFullPath(directory);
        _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
        Directory.CreateDirectory(_directory);
    }

    public async Task StoreAuthenticatedAsync(Message message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        var parsed = PeppolMessageLevelResponse.Parse(message.Payload);
        var original = await _outbox.ReadAsync(parsed.OriginalEnvelopeId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("Message response refers to an unknown outgoing envelope.");
        var state = _outbox.States.Read(original.Id);
        if (state?.State is not (As4DurableDeliveryState.Status.Sending or As4DurableDeliveryState.Status.AwaitingReceipt or
            As4DurableDeliveryState.Status.Uncertain or As4DurableDeliveryState.Status.Delivered))
            throw new InvalidDataException("Message response refers to an envelope without an active or completed delivery attempt.");
        static bool Equal(Participant a, Participant b) => string.Equals(PeppolIdentifiers.ParticipantId(a), PeppolIdentifiers.ParticipantId(b), StringComparison.OrdinalIgnoreCase);
        static bool Endpoint(MessageLevelParty p, Participant participant) =>
            string.Equals(participant.Scheme, "iso6523-actorid-upis", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(participant.Value, p.Scheme + ":" + p.EndpointId, StringComparison.OrdinalIgnoreCase);
        if (!Equal(message.Sender, original.Receiver) || !Equal(message.Receiver, original.Sender) ||
            !Endpoint(parsed.Sender, message.Sender) || !Endpoint(parsed.Receiver, message.Receiver))
            throw new InvalidDataException("Message response parties do not match the authenticated original exchange.");
        var sender = PeppolIdentifiers.ParticipantId(message.Sender);
        var data = new StoredResponse(sender, parsed.ResponseId, parsed.OriginalEnvelopeId, parsed.StatusCode, (byte[])message.Payload.Clone());
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data);
        var key = JsonSerializer.SerializeToUtf8Bytes(new[] { sender.ToLowerInvariant(), parsed.ResponseId });
        var path = Path.Combine(_directory, Convert.ToHexString(SHA256.HashData(key)) + ".json");
        var temp = Path.Combine(_directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }
            try
            {
                File.Move(temp, path);
            }
            catch (IOException) when (File.Exists(path))
            {
                if (new FileInfo(path).Length != bytes.Length || !CryptographicOperations.FixedTimeEquals(File.ReadAllBytes(path), bytes))
                    throw new InvalidDataException("Conflicting message response identifier.");
            }
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    /// <summary>Returns archived responses for an original envelope after checking each stored record.</summary>
    public async Task<IReadOnlyList<StoredResponse>> FindByOriginalAsync(string originalMessageId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(originalMessageId) || originalMessageId.Length > 1024 || originalMessageId.Any(char.IsControl))
            throw new ArgumentException("Invalid original message identifier.", nameof(originalMessageId));
        var result = new List<StoredResponse>();
        foreach (var path in Directory.EnumerateFiles(_directory, "*.json"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > 6 * 1024 * 1024)
                throw new InvalidDataException("Message response record too large.");
            var stored = await JsonSerializer.DeserializeAsync<StoredResponse>(stream, cancellationToken: cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("Invalid message response record.");
            if (string.IsNullOrWhiteSpace(stored.SenderId) || string.IsNullOrWhiteSpace(stored.ResponseId) || stored.Xml is null)
                throw new InvalidDataException("Invalid message response record.");
            var key = JsonSerializer.SerializeToUtf8Bytes(new[] { stored.SenderId.ToLowerInvariant(), stored.ResponseId });
            if (!string.Equals(Path.GetFileName(path), Convert.ToHexString(SHA256.HashData(key)) + ".json", StringComparison.Ordinal))
                throw new InvalidDataException("Message response record filename mismatch.");
            var parsed = PeppolMessageLevelResponse.Parse(stored.Xml);
            if (parsed.ResponseId != stored.ResponseId || parsed.OriginalEnvelopeId != stored.OriginalMessageId || parsed.StatusCode != stored.StatusCode)
                throw new InvalidDataException("Message response content mismatch.");
            if (stored.OriginalMessageId == originalMessageId)
                result.Add(stored);
        }
        return result.AsReadOnly();
    }
}
