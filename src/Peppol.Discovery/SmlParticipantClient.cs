// Manages participant registrations through the SML service.

using System.Net.Http.Headers;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Peppol.Core;

namespace Peppol.Discovery;

public sealed record SmlParticipantPage(IReadOnlyList<Participant> Participants, string? NextPageIdentifier);

/// <summary>
/// Mutual-TLS SOAP 1.1 client for the OpenPeppol SML manage-business-identifier
/// WSDL v1.2.0. Provisioning, certificate authorisation, endpoints and migration
/// keys are operator-managed. No operation is retried automatically.
/// </summary>
public sealed class SmlParticipantClient : IDisposable
{
    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Locator = "http://busdox.org/serviceMetadata/locator/1.0/";
    private static readonly XNamespace Ids = "http://busdox.org/transport/identifiers/1.0/";
    private const string ActionPrefix = "http://busdox.org/serviceMetadata/ManageBusinessIdentifierService/1.0/         :";
    private readonly Uri _endpoint;
    private readonly string _publisherId;
    private readonly HttpClient _client;
    private readonly TimeSpan _timeout;

    public SmlParticipantClient(Uri endpoint, string publisherId, X509Certificate2 certificate, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(certificate);
        Required(publisherId, nameof(publisherId));
        if (!endpoint.IsAbsoluteUri || endpoint.Scheme != Uri.UriSchemeHttps || endpoint.Port != 443 ||
            !string.IsNullOrEmpty(endpoint.UserInfo) || !string.IsNullOrEmpty(endpoint.Fragment))
            throw new ArgumentException("SML endpoint must be HTTPS on port 443 without credentials or fragment.", nameof(endpoint));
        if (!certificate.HasPrivateKey)
            throw new ArgumentException("Client certificate requires a private key.", nameof(certificate));
        _timeout = timeout ?? TimeSpan.FromSeconds(15);
        if (_timeout <= TimeSpan.Zero || _timeout > TimeSpan.FromMinutes(2))
            throw new ArgumentOutOfRangeException(nameof(timeout));
        _endpoint = endpoint;
        _publisherId = publisherId;
        var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, CheckCertificateRevocationList = true };
        handler.ClientCertificates.Add(certificate);
        _client = new HttpClient(handler) { Timeout = _timeout };
    }

    public Task CreateAsync(Participant participant, CancellationToken ct = default) => ChangeAsync("CreateParticipantIdentifier", "createIn", participant, null, ct);
    public Task DeleteAsync(Participant participant, CancellationToken ct = default) => ChangeAsync("DeleteParticipantIdentifier", "deleteIn", participant, null, ct);
    public Task PrepareMigrationAsync(Participant participant, string migrationKey, CancellationToken ct = default) => ChangeAsync("PrepareMigrationRecord", "prepareMigrateIn", participant, migrationKey, ct);
    public Task MigrateAsync(Participant participant, string migrationKey, CancellationToken ct = default) => ChangeAsync("CompleteMigrationRecord", "migrateIn", participant, migrationKey, ct);
    public Task CreateListAsync(IReadOnlyCollection<Participant> participants, CancellationToken ct = default) => ChangeListAsync("CreateList", "createListIn", participants, ct);
    public Task DeleteListAsync(IReadOnlyCollection<Participant> participants, CancellationToken ct = default) => ChangeListAsync("DeleteList", "deleteListIn", participants, ct);

    public async Task<SmlParticipantPage> ListAsync(string? nextPageIdentifier = null, CancellationToken ct = default)
    {
        if (nextPageIdentifier is not null)
            Required(nextPageIdentifier, nameof(nextPageIdentifier));
        var request = new XElement(Locator + "PageRequest", new XElement(Locator + "ServiceMetadataPublisherID", _publisherId),
            nextPageIdentifier is null ? null : new XElement(Locator + "NextPageIdentifier", nextPageIdentifier));
        var body = await InvokeAsync(request, "listIn", ct).ConfigureAwait(false);
        var page = One(body.Elements(Locator + "ParticipantIdentifierPage"));
        var publishers = page.Elements(Locator + "ServiceMetadataPublisherID").ToArray();
        if (publishers.Length > 1 || publishers.Length == 1 && publishers[0].Value != _publisherId)
            throw new InvalidDataException("SML response publisher mismatch.");
        var participants = new List<Participant>();
        foreach (var element in page.Elements(Ids + "ParticipantIdentifier"))
        {
            var participant = new Participant((string?)element.Attribute("scheme") ?? "", element.Value);
            _ = PeppolIdentifiers.ParticipantId(participant);
            participants.Add(participant);
        }
        var next = page.Elements(Locator + "NextPageIdentifier").ToArray();
        if (next.Length > 1 || next.Length == 1 && string.IsNullOrWhiteSpace(next[0].Value))
            throw new InvalidDataException("Invalid SML pagination response.");
        return new SmlParticipantPage(participants.AsReadOnly(), next.Length == 0 ? null : next[0].Value);
    }

    /// <summary>Reads all pages within explicit bounds and rejects repeated pagination tokens.</summary>
    public async Task<IReadOnlyList<Participant>> ListAllAsync(int maxPages = 1000, int maxParticipants = 100000,
        CancellationToken ct = default)
    {
        if (maxPages is < 1 or > 10000)
            throw new ArgumentOutOfRangeException(nameof(maxPages));
        if (maxParticipants is < 1 or > 1000000)
            throw new ArgumentOutOfRangeException(nameof(maxParticipants));
        var seenTokens = new HashSet<string>(StringComparer.Ordinal);
        var seenParticipants = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<Participant>();
        string? token = null;
        for (var pageNumber = 0; pageNumber < maxPages; pageNumber++)
        {
            var page = await ListAsync(token, ct).ConfigureAwait(false);
            foreach (var participant in page.Participants)
            {
                if (!seenParticipants.Add(PeppolIdentifiers.ParticipantId(participant)))
                    throw new InvalidDataException("SML returned a duplicate participant across pages.");
                if (result.Count == maxParticipants)
                    throw new InvalidDataException("SML participant limit exceeded.");
                result.Add(participant);
            }
            token = page.NextPageIdentifier;
            if (token is null)
                return result.AsReadOnly();
            if (!seenTokens.Add(token))
                throw new InvalidDataException("SML returned a repeated pagination token.");
        }
        throw new InvalidDataException("SML page limit exceeded.");
    }

    private async Task ChangeAsync(string elementName, string action, Participant participant, string? migrationKey, CancellationToken ct)
    {
        _ = PeppolIdentifiers.ParticipantId(participant);
        if (migrationKey is not null)
            SmlMigrationKey.Validate(migrationKey);
        if ((elementName is "PrepareMigrationRecord" or "CompleteMigrationRecord") && migrationKey is null)
            throw new ArgumentException("Migration key required.", nameof(migrationKey));
        var request = new XElement(Locator + elementName, new XElement(Locator + "ServiceMetadataPublisherID", _publisherId),
            new XElement(Ids + "ParticipantIdentifier", new XAttribute("scheme", participant.Scheme), participant.Value),
            migrationKey is null ? null : new XElement(Locator + "MigrationKey", migrationKey));
        var body = await InvokeAsync(request, action, ct).ConfigureAwait(false);
        if (body.Elements().Any())
            throw new InvalidDataException("Unexpected SML operation response.");
    }

    private async Task ChangeListAsync(string elementName, string action, IReadOnlyCollection<Participant> participants, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(participants);
        if (participants.Count is < 1 or > 10000)
            throw new ArgumentOutOfRangeException(nameof(participants));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var request = new XElement(Locator + elementName);
        foreach (var participant in participants)
        {
            var identifier = PeppolIdentifiers.ParticipantId(participant);
            if (!seen.Add(identifier))
                throw new ArgumentException("Duplicate participant identifier.", nameof(participants));
            request.Add(new XElement(Ids + "ParticipantIdentifier", new XAttribute("scheme", participant.Scheme), participant.Value));
        }
        request.Add(new XElement(Locator + "ServiceMetadataPublisherID", _publisherId));
        var body = await InvokeAsync(request, action, ct).ConfigureAwait(false);
        if (body.Elements().Any())
            throw new InvalidDataException("Unexpected SML list operation response.");
    }

    private async Task<XElement> InvokeAsync(XElement payload, string action, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(_timeout);
        var document = new XDocument(new XElement(Soap + "Envelope", new XElement(Soap + "Body", payload)));
        using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint);
        request.Headers.TryAddWithoutValidation("SOAPAction", "\"" + ActionPrefix + action + "\"");
        request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(document.ToString(SaveOptions.DisableFormatting)));
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("text/xml") { CharSet = "utf-8" };
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength is long length && (length < 0 || length > 1024 * 1024))
            throw new InvalidDataException("SML response too large.");
        await using var source = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await source.ReadAsync(chunk, deadline.Token).ConfigureAwait(false)) != 0)
        {
            if (buffer.Length + read > 1024 * 1024)
                throw new InvalidDataException("SML response too large.");
            buffer.Write(chunk, 0, read);
        }
        buffer.Position = 0;
        using var reader = XmlReader.Create(buffer, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1024 * 1024 });
        var root = XDocument.Load(reader).Root;
        if (root?.Name != Soap + "Envelope")
            throw new InvalidDataException("Invalid SML SOAP response.");
        var body = One(root.Elements(Soap + "Body"));
        SmlOperationException.RequireSuccess(body, response);
        return body;
    }

    private static XElement One(IEnumerable<XElement> elements)
    {
        var values = elements.Take(2).ToArray();
        return values.Length == 1 ? values[0] : throw new InvalidDataException("Missing or ambiguous SML response element.");
    }
    private static void Required(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 1024 || value.Any(char.IsControl))
            throw new ArgumentException("Invalid SML value.", name);
    }
    public void Dispose() => _client.Dispose();
}
