// Publishes and validates SMP service metadata.

using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography.X509Certificates;
using Peppol.Core;

namespace Peppol.Discovery;

/// <summary>Validates ownership, signature and content of metadata before publication.</summary>
public interface ISmpPublicationValidator
{
    void Validate(ReadOnlyMemory<byte> signedMetadata, Participant participant, Capability capability);
}

public interface ISmpServiceGroupValidator
{
    void Validate(ReadOnlyMemory<byte> serviceGroup, Participant participant);
}

/// <summary>
/// Optional HTTPS PUT/DELETE adapter for SMP deployments exposing management on
/// the standard resource paths. SMP management methods are deployment-specific;
/// support, authorisation and registration lifecycle must be configured by the operator.
/// </summary>
public sealed class SmpPublishingClient : IDisposable
{
    private readonly Uri _baseUri;
    private readonly HttpClient _client;
    private readonly ISmpPublicationValidator _validator;
    private readonly ISmpServiceGroupValidator? _groups;
    private readonly TimeSpan _timeout;
    private readonly int _maxBytes;

    public SmpPublishingClient(Uri baseUri, X509Certificate2 clientCertificate, ISmpPublicationValidator validator,
        TimeSpan? timeout = null, int maxMetadataBytes = 1024 * 1024, ISmpServiceGroupValidator? serviceGroups = null)
    {
        ArgumentNullException.ThrowIfNull(baseUri);
        ArgumentNullException.ThrowIfNull(clientCertificate);
        _validator = validator ?? throw new ArgumentNullException(nameof(validator));
        _groups = serviceGroups;
        if (!baseUri.IsAbsoluteUri || baseUri.Scheme != Uri.UriSchemeHttps || baseUri.Port != 443 ||
            !string.IsNullOrEmpty(baseUri.UserInfo) || !string.IsNullOrEmpty(baseUri.Query) || !string.IsNullOrEmpty(baseUri.Fragment))
            throw new ArgumentException("SMP management URL must be HTTPS on port 443 without credentials, query or fragment.", nameof(baseUri));
        if (!clientCertificate.HasPrivateKey)
            throw new ArgumentException("Client certificate requires a private key.", nameof(clientCertificate));
        _timeout = timeout ?? TimeSpan.FromSeconds(15);
        if (_timeout <= TimeSpan.Zero || _timeout > TimeSpan.FromMinutes(2))
            throw new ArgumentOutOfRangeException(nameof(timeout));
        if (maxMetadataBytes <= 0 || maxMetadataBytes > 16 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(maxMetadataBytes));
        _maxBytes = maxMetadataBytes;
        _baseUri = baseUri;
        var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, CheckCertificateRevocationList = true };
        handler.ClientCertificates.Add(clientCertificate);
        _client = new HttpClient(handler) { Timeout = _timeout };
    }

    public async Task PublishAsync(Participant participant, Capability capability, ReadOnlyMemory<byte> signedMetadata,
        CancellationToken cancellationToken = default)
    {
        if (signedMetadata.IsEmpty || signedMetadata.Length > _maxBytes)
            throw new ArgumentException("Invalid signed metadata size.", nameof(signedMetadata));
        _validator.Validate(signedMetadata, participant, capability);
        using var request = new HttpRequestMessage(HttpMethod.Put, Resource(participant, capability));
        request.Content = new ByteArrayContent(signedMetadata.ToArray());
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/xml");
        await SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Publishes validated metadata for the exact self-billing invoice capability.</summary>
    public Task PublishSelfBillingInvoiceAsync(Participant participant, ReadOnlyMemory<byte> signedMetadata,
        CancellationToken cancellationToken = default) =>
        PublishAsync(participant, PeppolSelfBillingProfile.InvoiceCapability, signedMetadata, cancellationToken);

    /// <summary>Publishes validated metadata for the exact self-billing credit-note capability.</summary>
    public Task PublishSelfBillingCreditNoteAsync(Participant participant, ReadOnlyMemory<byte> signedMetadata,
        CancellationToken cancellationToken = default) =>
        PublishAsync(participant, PeppolSelfBillingProfile.CreditNoteCapability, signedMetadata, cancellationToken);

    public async Task<bool> DeleteAsync(Participant participant, Capability capability, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, Resource(participant, capability));
        return await SendAsync(request, cancellationToken, allowNotFound: true).ConfigureAwait(false);
    }

    public async Task PublishServiceGroupAsync(Participant participant, ReadOnlyMemory<byte> serviceGroup, CancellationToken cancellationToken = default)
    {
        if (serviceGroup.IsEmpty || serviceGroup.Length > _maxBytes)
            throw new ArgumentException("Invalid service group size.", nameof(serviceGroup));
        var validator = _groups ?? throw new InvalidOperationException("Service group publication validation is not configured.");
        validator.Validate(serviceGroup, participant);
        using var request = new HttpRequestMessage(HttpMethod.Put, GroupResource(participant));
        request.Content = new ByteArrayContent(serviceGroup.ToArray());
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/xml");
        await SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> DeleteServiceGroupAsync(Participant participant, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, GroupResource(participant));
        return await SendAsync(request, cancellationToken, allowNotFound: true).ConfigureAwait(false);
    }

    private Uri GroupResource(Participant participant)
    {
        _ = PeppolIdentifiers.ParticipantId(participant);
        return new Uri(_baseUri.AbsoluteUri.TrimEnd('/') + "/" + SmpPath.BuildServiceGroup(participant), UriKind.Absolute);
    }

    private Uri Resource(Participant participant, Capability capability)
    {
        _ = PeppolIdentifiers.ParticipantId(participant);
        _ = PeppolIdentifiers.DocumentTypeId(capability);
        _ = PeppolIdentifiers.ProcessId(capability);
        return new Uri(_baseUri.AbsoluteUri.TrimEnd('/') + "/" + SmpPath.Build(participant, capability), UriKind.Absolute);
    }

    private async Task<bool> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken, bool allowNotFound = false)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_timeout);
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
        if (allowNotFound && response.StatusCode == HttpStatusCode.NotFound)
            return false;
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException("SMP management request failed.", null, response.StatusCode);
        return true;
    }

    public void Dispose() => _client.Dispose();
}
