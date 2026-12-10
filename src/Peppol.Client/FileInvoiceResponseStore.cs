// Stores and retrieves invoice response documents on disk.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Peppol.Core;

namespace Peppol.Client;

/// <summary>
/// Durable store for invoice responses received over an already authenticated
/// and authorised transport. Duplicate response IDs from the same sender are
/// idempotent only for byte-identical content. This does not validate all BIS rules.
/// </summary>
public sealed class FileInvoiceResponseStore
{
    public sealed record StoredResponse(string SenderId, string ReceiverId, string ResponseId, string InvoiceId,
        string StatusCode, byte[] Xml)
    {
        public string? OriginalMessageId
        {
            get; init;
        }
    }
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private readonly string _directory;
    private readonly PersistentOutbox? _outbox;

    public FileInvoiceResponseStore(string directory, PersistentOutbox? outbox = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(_directory);
        _outbox = outbox;
    }

    /// <summary>Requires a unique matching retained outgoing invoice before archiving the response.</summary>
    public async Task StoreAuthenticatedAsync(Message message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (_outbox is null)
            throw new InvalidOperationException("Outbox is required to correlate invoice responses.");
        var response = PeppolInvoiceResponse.Parse(message.Payload);
        var original = await _outbox.FindInvoiceAsync(response, message.Sender, message.Receiver, cancellationToken).ConfigureAwait(false);
        if (original is null)
            throw new InvalidDataException("Invoice response does not match a retained outgoing invoice.");
        StoreAuthenticatedCore(message, original.Id);
    }

    public void StoreAuthenticated(Message message) => StoreAuthenticatedCore(message, null);

    private void StoreAuthenticatedCore(Message message, string? originalMessageId)
    {
        ArgumentNullException.ThrowIfNull(message);
        var sender = PeppolIdentifiers.ParticipantId(message.Sender);
        var receiver = PeppolIdentifiers.ParticipantId(message.Receiver);
        _ = PeppolIdentifiers.DocumentTypeId(message.Capability);
        _ = PeppolIdentifiers.ProcessId(message.Capability);
        var response = PeppolInvoiceResponse.Parse(message.Payload);
        using var source = new MemoryStream(message.Payload, writable: false);
        using var reader = XmlReader.Create(source, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 4 * 1024 * 1024
        });
        var root = XDocument.Load(reader).Root ?? throw new InvalidDataException("Invalid invoice response.");
        EnsureEndpoint(root, "SenderParty", message.Sender);
        EnsureEndpoint(root, "ReceiverParty", message.Receiver);
        var data = new StoredResponse(sender, receiver, response.ResponseId, response.InvoiceId, response.StatusCode, (byte[])message.Payload.Clone())
        {
            OriginalMessageId = originalMessageId
        };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data);
        var path = PathFor(sender, response.ResponseId);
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
                if (new FileInfo(path).Length != bytes.Length || !CryptographicOperations.FixedTimeEquals(File.ReadAllBytes(path), bytes))
                    throw new InvalidDataException("Conflicting invoice response identifier.");
            }
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public IReadOnlyList<StoredResponse> FindByInvoice(string invoiceId)
    {
        if (string.IsNullOrWhiteSpace(invoiceId) || invoiceId.Length > 4096 || invoiceId.Any(char.IsControl))
            throw new ArgumentException("Invalid invoice ID.", nameof(invoiceId));
        var results = new List<StoredResponse>();
        foreach (var path in Directory.EnumerateFiles(_directory, "*.json"))
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > 6 * 1024 * 1024)
                throw new InvalidDataException("Invoice response record too large.");
            var record = JsonSerializer.Deserialize<StoredResponse>(stream) ?? throw new InvalidDataException("Invalid invoice response record.");
            if (record.Xml is null || string.IsNullOrWhiteSpace(record.SenderId) || string.IsNullOrWhiteSpace(record.ResponseId) ||
                !string.Equals(Path.GetFileName(path), Path.GetFileName(PathFor(record.SenderId, record.ResponseId)), StringComparison.Ordinal))
                throw new InvalidDataException("Invoice response record mismatch.");
            var parsed = PeppolInvoiceResponse.Parse(record.Xml);
            if (parsed.ResponseId != record.ResponseId || parsed.InvoiceId != record.InvoiceId || parsed.StatusCode != record.StatusCode)
                throw new InvalidDataException("Invoice response content mismatch.");
            if (record.InvoiceId == invoiceId)
                results.Add(record);
        }
        return results.AsReadOnly();
    }

    private static void EnsureEndpoint(XElement root, string partyName, Participant participant)
    {
        var parties = root.Elements(Cac + partyName).Take(2).ToArray();
        if (parties.Length != 1)
            throw new InvalidDataException("Missing or ambiguous invoice response party.");
        var endpoints = parties[0].Elements(Cbc + "EndpointID").Take(2).ToArray();
        if (endpoints.Length != 1 || string.IsNullOrWhiteSpace((string?)endpoints[0].Attribute("schemeID")))
            throw new InvalidDataException("Missing or ambiguous invoice response endpoint.");
        var endpoint = (string)endpoints[0].Attribute("schemeID")! + ":" + endpoints[0].Value;
        if (!string.Equals(participant.Scheme, "iso6523-actorid-upis", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(participant.Value, endpoint, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Invoice response endpoint does not match authenticated routing.");
    }
    private string PathFor(string sender, string responseId)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(new[] { sender.ToLowerInvariant(), responseId });
        return Path.Combine(_directory, Convert.ToHexString(SHA256.HashData(data)) + ".json");
    }
}
