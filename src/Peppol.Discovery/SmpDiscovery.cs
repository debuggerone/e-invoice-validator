// Discovers recipient service metadata through SML and SMP.

using System.Net;
using System.Text;
using System.Xml;
using Peppol.Core;

namespace Peppol.Discovery;

/// <summary>Resolves the SML DNS name to an SMP base URL using the configured SML/NAPTR policy.</summary>
public interface ISmlResolver
{
    Task<Uri> ResolveSmpAsync(string participantDnsName, CancellationToken cancellationToken);
}

/// <summary>
/// Verifies the complete signed SMP document against configured Peppol trust anchors, checks
/// participant and document identifiers, selects the requested process and transport, and
/// checks endpoint validity and certificate policy. Implementations must reject invalid input.
/// </summary>
public interface ISignedSmpMetadataVerifier
{
    Endpoint VerifyAndSelect(ReadOnlyMemory<byte> signedMetadata, Participant participant, Capability capability, DateTimeOffset now);
}

public sealed record SignedSmpRedirect(Uri Address, string CertificateUid);

/// <summary>Authenticates a redirect and binds the destination signer to its signed certificate UID.</summary>
public interface ISignedSmpRedirectVerifier
{
    SignedSmpRedirect? Inspect(ReadOnlyMemory<byte> signedMetadata);
    Endpoint VerifyDestination(ReadOnlyMemory<byte> signedMetadata, string certificateUid, Participant participant, Capability capability, DateTimeOffset now);
}

/// <summary>
/// Discovery orchestration. DNS/NAPTR resolution and XML signature/trust validation must be
/// supplied explicitly; this class does not provide either security-sensitive implementation.
/// </summary>
public sealed class SmpDiscovery : IDiscovery, IDisposable
{
    private readonly ISmlResolver _resolver;
    private readonly ISignedSmpMetadataVerifier _verifier;
    private readonly ISignedSmpRedirectVerifier? _redirects;
    private readonly HttpClient _http;
    private readonly string _domain;
    private readonly int _maxBytes;
    private readonly TimeSpan _timeout;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (byte[] Bytes, long Expires)> _cache =
        new(StringComparer.Ordinal);

    public SmpDiscovery(ISmlResolver resolver, ISignedSmpMetadataVerifier verifier, string smlDomain,
        TimeSpan timeout, int maxMetadataBytes = 1024 * 1024, ISignedSmpRedirectVerifier? redirects = null)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(verifier);
        ArgumentException.ThrowIfNullOrWhiteSpace(smlDomain);
        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromMinutes(10))
            throw new ArgumentOutOfRangeException(nameof(timeout));
        if (maxMetadataBytes <= 0 || maxMetadataBytes > 16 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(maxMetadataBytes));
        _resolver = resolver;
        _verifier = verifier;
        _redirects = redirects;
        _domain = smlDomain;
        _maxBytes = maxMetadataBytes;
        _timeout = timeout;
        _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = timeout };
    }

    /// <summary>Discovers a recipient for the exact self-billing invoice capability.</summary>
    public Task<Endpoint> ResolveSelfBillingInvoiceAsync(Participant participant, CancellationToken ct = default) =>
        ResolveAsync(participant, PeppolSelfBillingProfile.InvoiceCapability, ct);

    /// <summary>Discovers a recipient for the exact self-billing credit-note capability.</summary>
    public Task<Endpoint> ResolveSelfBillingCreditNoteAsync(Participant participant, CancellationToken ct = default) =>
        ResolveAsync(participant, PeppolSelfBillingProfile.CreditNoteCapability, ct);

    public async Task<Endpoint> ResolveAsync(Participant participant, Capability capability, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(participant);
        ArgumentNullException.ThrowIfNull(capability);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(_timeout);
        ct = deadline.Token;
        _ = PeppolIdentifiers.ParticipantId(participant);
        _ = PeppolIdentifiers.DocumentTypeId(capability);
        _ = PeppolIdentifiers.ProcessId(capability);
        var dnsName = SmpPath.BuildSmlDnsName(participant, _domain);
        var baseUri = await _resolver.ResolveSmpAsync(dnsName, ct).ConfigureAwait(false);
        ValidateBaseUri(baseUri);
        var baseText = baseUri.AbsoluteUri.TrimEnd('/') + "/";
        var metadataUri = new Uri(baseText + SmpPath.Build(participant, capability), UriKind.Absolute);
        var metadata = await FetchAsync(metadataUri, ct).ConfigureAwait(false);
        var redirect = _redirects?.Inspect(metadata);
        Endpoint endpoint;
        if (redirect is null)
            endpoint = _verifier.VerifyAndSelect(metadata, participant, capability, DateTimeOffset.UtcNow);
        else
        {
            ValidateBaseUri(redirect.Address);
            if (string.IsNullOrWhiteSpace(redirect.CertificateUid) || redirect.CertificateUid.Length > 1024 || redirect.CertificateUid.Any(char.IsControl))
                throw new InvalidDataException("Invalid signed SMP redirect certificate identity.");
            var destination = await FetchAsync(redirect.Address, ct).ConfigureAwait(false);
            endpoint = _redirects!.VerifyDestination(destination, redirect.CertificateUid, participant, capability, DateTimeOffset.UtcNow);
        }
        if (endpoint is null || endpoint.Address is null || !endpoint.Address.IsAbsoluteUri ||
            endpoint.Address.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(endpoint.Address.UserInfo) ||
            !string.IsNullOrEmpty(endpoint.Address.Fragment) || string.IsNullOrWhiteSpace(endpoint.TransportProfile) ||
            endpoint.Certificate is null || endpoint.Certificate.Length == 0)
            throw new InvalidDataException("Verified SMP metadata did not contain a usable endpoint.");
        return endpoint;
    }

    private async Task<byte[]> FetchAsync(Uri metadataUri, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var key = metadataUri.AbsoluteUri;
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_cache.TryGetValue(key, out var cached))
        {
            if (now < cached.Expires)
                return (byte[])cached.Bytes.Clone();
            _cache.TryRemove(key, out _);
        }
        using var request = new HttpRequestMessage(HttpMethod.Get, metadataUri);
        request.Headers.Accept.ParseAdd("application/xml, text/xml");
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            var failure = ((int)response.StatusCode) switch
            {
                404 => SmpDiscoveryFailure.NotFound,
                401 => SmpDiscoveryFailure.Unauthorized,
                403 => SmpDiscoveryFailure.Forbidden,
                429 => SmpDiscoveryFailure.RateLimited,
                >= 300 and < 400 => SmpDiscoveryFailure.RedirectForbidden,
                >= 500 => SmpDiscoveryFailure.ServerFailure,
                _ => SmpDiscoveryFailure.UnexpectedStatus
            };
            var delay = response.Headers.RetryAfter?.Delta;
            if (delay is null && response.Headers.RetryAfter?.Date is DateTimeOffset retryDate)
                delay = retryDate - DateTimeOffset.UtcNow;
            if (delay < TimeSpan.Zero)
                delay = TimeSpan.Zero;
            if (delay > TimeSpan.FromDays(1))
                delay = TimeSpan.FromDays(1);
            throw new SmpDiscoveryException(failure, response.StatusCode, delay);
        }
        var contentType = response.Content.Headers.ContentType;
        if (!(string.Equals(contentType?.MediaType, "application/xml", StringComparison.OrdinalIgnoreCase) ||
              string.Equals(contentType?.MediaType, "text/xml", StringComparison.OrdinalIgnoreCase)) ||
            (contentType?.CharSet is string charset && !string.Equals(charset.Trim('"'), "utf-8", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("SMP metadata must be served as UTF-8 XML.");
        if (response.Content.Headers.ContentLength is long length && (length < 0 || length > _maxBytes))
            throw new InvalidDataException("SMP metadata exceeds the configured limit.");
        await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) != 0)
        {
            if (output.Length + read > _maxBytes)
                throw new InvalidDataException("SMP metadata exceeds the configured limit.");
            output.Write(buffer, 0, read);
        }
        var bytes = output.ToArray();
        RequireXmlDeclaration(bytes);
        // Only explicitly cacheable metadata is stored locally, and signature,
        // certificate and endpoint validity are rechecked on every lookup.
        var policy = response.Headers.CacheControl;
        var maxAge = policy?.MaxAge;
        var age = response.Headers.Age ?? TimeSpan.Zero;
        if (policy is not null && !policy.NoStore && !policy.NoCache && maxAge is not null &&
            response.Headers.Vary.Count == 0 && bytes.Length <= 1024 * 1024)
        {
            var ttl = maxAge.Value - age;
            if (ttl > TimeSpan.FromMinutes(5))
                ttl = TimeSpan.FromMinutes(5);
            if (ttl > TimeSpan.Zero)
            {
                if (_cache.Count >= 64)
                    _cache.Clear();
                var expires = System.Diagnostics.Stopwatch.GetTimestamp() + (long)(ttl.TotalSeconds * System.Diagnostics.Stopwatch.Frequency);
                _cache[key] = ((byte[])bytes.Clone(), expires);
            }
        }
        return bytes;
    }

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private static void RequireXmlDeclaration(byte[] bytes)
    {
        try
        {
            _ = StrictUtf8.GetCharCount(bytes);
            // Reading characters avoids allowing a conflicting byte-order marker to override UTF-8.
            var start = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
            using var input = new MemoryStream(bytes, start, bytes.Length - start, false);
            using var text = new StreamReader(input, StrictUtf8, detectEncodingFromByteOrderMarks: false);
            using var reader = XmlReader.Create(text, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = bytes.Length
            });
            if (!reader.Read() || reader.NodeType != XmlNodeType.XmlDeclaration ||
                reader.GetAttribute("version") != "1.0" ||
                !string.Equals(reader.GetAttribute("encoding"), "utf-8", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("SMP metadata requires an XML 1.0 UTF-8 declaration.");
        }
        catch (Exception ex) when (ex is DecoderFallbackException or XmlException)
        {
            throw new InvalidDataException("Invalid UTF-8 SMP XML prolog.", ex);
        }
    }

    /// <summary>Forces a fresh metadata lookup after the endpoint reports that cached routing data is stale.</summary>
    public void InvalidateMetadata() => _cache.Clear();

    private static void ValidateBaseUri(Uri uri)
    {
        if (uri is null || !uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps || uri.Port != 443 ||
            string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            throw new InvalidDataException("SML returned an invalid SMP base URL.");
    }

    public void Dispose() => _http.Dispose();
}
