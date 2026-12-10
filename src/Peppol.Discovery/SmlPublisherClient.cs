// Manages publisher registrations through the SML service.

using System.Net.Http.Headers;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Peppol.Discovery;

public sealed record SmlPublisherRegistration(string PublisherId, Uri LogicalAddress, string PhysicalAddress);

/// <summary>
/// Mutual-TLS SOAP client for SML publisher registration and updates. Only use
/// endpoints and publisher identities provisioned for the operator. Calls are
/// not retried automatically after ambiguous network failures.
/// </summary>
public sealed class SmlPublisherClient : IDisposable
{
    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Locator = "http://busdox.org/serviceMetadata/locator/1.0/";
    private const string ActionPrefix = "http://busdox.org/serviceMetadata/ManageServiceMetadataService/1.0/:";
    private readonly Uri _endpoint;
    private readonly HttpClient _client;
    private readonly TimeSpan _timeout;

    public SmlPublisherClient(Uri endpoint, X509Certificate2 certificate, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(certificate);
        if (!endpoint.IsAbsoluteUri || endpoint.Scheme != Uri.UriSchemeHttps || endpoint.Port != 443 ||
            !string.IsNullOrEmpty(endpoint.UserInfo) || !string.IsNullOrEmpty(endpoint.Fragment))
            throw new ArgumentException("SML endpoint must be HTTPS on port 443 without credentials or fragment.", nameof(endpoint));
        if (!certificate.HasPrivateKey)
            throw new ArgumentException("Client certificate requires a private key.", nameof(certificate));
        _timeout = timeout ?? TimeSpan.FromSeconds(15);
        if (_timeout <= TimeSpan.Zero || _timeout > TimeSpan.FromMinutes(2))
            throw new ArgumentOutOfRangeException(nameof(timeout));
        _endpoint = endpoint;
        var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, CheckCertificateRevocationList = true };
        handler.ClientCertificates.Add(certificate);
        _client = new HttpClient(handler) { Timeout = _timeout };
    }

    public Task CreateAsync(SmlPublisherRegistration registration, CancellationToken ct = default) => ChangeAsync("CreateServiceMetadataPublisherService", "createIn", registration, ct);
    public Task UpdateAsync(SmlPublisherRegistration registration, CancellationToken ct = default) => ChangeAsync("UpdateServiceMetadataPublisherService", "updateIn", registration, ct);
    public async Task DeleteAsync(string publisherId, CancellationToken ct = default)
    {
        Required(publisherId, nameof(publisherId));
        var body = await InvokeAsync(new XElement(Locator + "ServiceMetadataPublisherID", publisherId), "deleteIn", ct).ConfigureAwait(false);
        if (body.Elements().Any())
            throw new InvalidDataException("Unexpected SML delete response.");
    }
    public async Task<SmlPublisherRegistration> ReadAsync(SmlPublisherRegistration query, CancellationToken ct = default)
    {
        var body = await InvokeAsync(RegistrationElement("ReadServiceMetadataPublisherService", query), "readIn", ct).ConfigureAwait(false);
        var registration = One(body.Elements(Locator + "ServiceMetadataPublisherService"));
        var endpoint = One(registration.Elements(Locator + "PublisherEndpoint"));
        var logicalText = One(endpoint.Elements(Locator + "LogicalAddress")).Value;
        if (!Uri.TryCreate(logicalText, UriKind.Absolute, out var logical))
            throw new InvalidDataException("Invalid SML logical address.");
        var result = new SmlPublisherRegistration(One(registration.Elements(Locator + "ServiceMetadataPublisherID")).Value,
            logical, One(endpoint.Elements(Locator + "PhysicalAddress")).Value);
        Validate(result);
        if (result.PublisherId != query.PublisherId)
            throw new InvalidDataException("SML publisher identity mismatch.");
        return result;
    }
    private async Task ChangeAsync(string name, string action, SmlPublisherRegistration registration, CancellationToken ct)
    {
        var body = await InvokeAsync(RegistrationElement(name, registration), action, ct).ConfigureAwait(false);
        if (body.Elements().Any())
            throw new InvalidDataException("Unexpected SML management response.");
    }
    private static XElement RegistrationElement(string name, SmlPublisherRegistration registration)
    {
        Validate(registration);
        return new XElement(Locator + name, new XElement(Locator + "PublisherEndpoint",
            new XElement(Locator + "LogicalAddress", registration.LogicalAddress.AbsoluteUri),
            new XElement(Locator + "PhysicalAddress", registration.PhysicalAddress)),
            new XElement(Locator + "ServiceMetadataPublisherID", registration.PublisherId));
    }
    private async Task<XElement> InvokeAsync(XElement payload, string action, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(_timeout);
        var doc = new XDocument(new XElement(Soap + "Envelope", new XElement(Soap + "Body", payload)));
        using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint);
        request.Headers.TryAddWithoutValidation("SOAPAction", "\"" + ActionPrefix + action + "\"");
        request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(doc.ToString(SaveOptions.DisableFormatting)));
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
    private static void Validate(SmlPublisherRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        Required(registration.PublisherId, nameof(registration.PublisherId));
        Required(registration.PhysicalAddress, nameof(registration.PhysicalAddress));
        if (registration.LogicalAddress is null || !registration.LogicalAddress.IsAbsoluteUri || registration.LogicalAddress.Scheme != Uri.UriSchemeHttps ||
            registration.LogicalAddress.Port != 443 || !string.IsNullOrEmpty(registration.LogicalAddress.UserInfo) ||
            !string.IsNullOrEmpty(registration.LogicalAddress.Query) || !string.IsNullOrEmpty(registration.LogicalAddress.Fragment))
            throw new ArgumentException("Invalid SML publisher logical address.", nameof(registration));
    }
    private static XElement One(IEnumerable<XElement> values)
    {
        var array = values.Take(2).ToArray();
        return array.Length == 1 ? array[0] : throw new InvalidDataException("Missing or ambiguous SML element.");
    }
    private static void Required(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 1024 || value.Any(char.IsControl))
            throw new ArgumentException("Invalid SML value.", name);
    }
    public void Dispose() => _client.Dispose();
}
