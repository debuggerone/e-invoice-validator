// Coordinates protected AS4 delivery and receipt verification.

using System.Net.Http.Headers;
using Peppol.Core;

namespace Peppol.Client;

/// <summary>
/// Constructs a complete outbound MIME package with the required Peppol AS4
/// signing, encryption and message metadata. Implementations must verify that
/// the supplied endpoint certificate is appropriate for the receiver.
/// </summary>
public interface IAs4ProtectedPackageFactory
{
    Task<HttpContent> CreateAsync(Message message, Endpoint endpoint, CancellationToken cancellationToken);
}

/// <summary>
/// Connects secure package construction, HTTPS transport and authenticated
/// receipt validation. No package is sent without the configured protector and
/// no 2xx response is treated as a receipt. The supplied protector and receipt
/// verifier remain responsible for complete Peppol AS4 security and compliance.
/// </summary>
public sealed class As4Transport : ITransport, IReceiptTrustPolicy, IDisposable
{
    private readonly IAs4ProtectedPackageFactory _packages;
    private readonly Func<Message, Endpoint, IAs4ReceiptVerifier> _receiptVerifier;
    private readonly HttpClient _http;
    private readonly TimeSpan _timeout;
    private readonly int _maxReceiptBytes;
    private readonly PeppolStatisticsJournal? _statistics;
    private readonly IPeppolStatisticsClassifier? _classifier;
    private readonly As4SignalEvidenceStore? _signals;
    public bool RetainsSignals => _signals is not null;
    public string? SenderAccessPointId => (_packages as PeppolProtectedPackageFactory)?.SenderAccessPointId;
    internal As4SignalEvidenceStore? Signals => _signals;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _verifiedReceipts = new(StringComparer.Ordinal);

    public As4Transport(IAs4ProtectedPackageFactory packages, Func<Message, Endpoint, IAs4ReceiptVerifier> receiptVerifier,
        TimeSpan? timeout = null, int maxReceiptBytes = As4HttpResponseReader.DefaultMaxBytes,
        PeppolStatisticsJournal? statistics = null, IPeppolStatisticsClassifier? classifier = null,
        As4SignalEvidenceStore? signals = null)
        : this(packages, receiptVerifier, timeout, maxReceiptBytes, statistics, classifier, signals, null) { }

    public As4Transport(IAs4ProtectedPackageFactory packages, Func<Message, Endpoint, IAs4ReceiptVerifier> receiptVerifier,
        TimeSpan? timeout, int maxReceiptBytes, PeppolStatisticsJournal? statistics, IPeppolStatisticsClassifier? classifier,
        As4SignalEvidenceStore? signals, PeppolHybridTlsHandler? hybridTls)
    {
        _packages = packages ?? throw new ArgumentNullException(nameof(packages));
        _receiptVerifier = receiptVerifier ?? throw new ArgumentNullException(nameof(receiptVerifier));
        if ((statistics is null) != (classifier is null))
            throw new ArgumentException("Statistics journal and classifier must be supplied together.");
        _statistics = statistics;
        _classifier = classifier;
        _signals = signals;
        _timeout = timeout ?? TimeSpan.FromSeconds(60);
        if (_timeout <= TimeSpan.Zero || _timeout > TimeSpan.FromMinutes(10))
            throw new ArgumentOutOfRangeException(nameof(timeout));
        if (maxReceiptBytes <= 0 || maxReceiptBytes > 16 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(maxReceiptBytes));
        _maxReceiptBytes = maxReceiptBytes;
        _http = As4HttpSender.CreateClient(hybridTls);
    }

    public async Task<Receipt> SendAsync(Message message, Endpoint endpoint, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(endpoint);
        if (string.IsNullOrWhiteSpace(message.Id) || message.Id.Any(char.IsControl))
            throw new ArgumentException("Invalid AS4 message ID.", nameof(message));
        if (_verifiedReceipts.Count >= 10000)
            throw new InvalidOperationException("Too many unconsumed receipt attestations.");
        if (!string.Equals(endpoint.TransportProfile, VerifiedSmpMetadata.As4Profile, StringComparison.Ordinal) ||
            endpoint.Certificate is null || endpoint.Certificate.Length == 0)
            throw new InvalidDataException("Invalid AS4 endpoint profile or certificate.");
        _signals?.StoreEndpoint(message.Id, endpoint);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(_timeout);
        ct = deadline.Token;
        using var content = _signals is null
            ? await _packages.CreateAsync(message, endpoint, ct).ConfigureAwait(false)
            : await _signals.OpenSubmissionAsync(message, () => _packages.CreateAsync(message, endpoint, ct), false, ct).ConfigureAwait(false);
        if (content is null || !string.Equals(content.Headers.ContentType?.MediaType, "multipart/related", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("AS4 protector must return a multipart/related message.");
        var verifier = _receiptVerifier(message, endpoint) ?? throw new InvalidOperationException("Missing receipt verifier.");
        StatisticsClassification? classification = null;
        if (_statistics is not null && _classifier is not null && !PeppolReportingDocument.IsStatistics(message))
        {
            classification = await _classifier.ClassifyAsync(message, PeppolTransactionDirection.Outgoing, ct).ConfigureAwait(false);
            var record = classification.Transaction;
            using var peerCertificate = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadCertificate(endpoint.Certificate);
            var peerId = PeppolCertificateIdentity.AccessPointSubjectCommonName(peerCertificate);
            if (record.MessageId != message.Id || record.Direction != PeppolTransactionDirection.Outgoing ||
                record.DocumentTypeScheme != message.Capability.DocumentTypeScheme || record.DocumentType != message.Capability.DocumentType ||
                record.ProcessScheme != message.Capability.ProcessScheme || record.Process != message.Capability.Process ||
                record.TransportProfile != endpoint.TransportProfile || record.CounterpartyProviderId != peerId)
                throw new InvalidDataException("Outgoing statistics classification does not match the message.");
            _statistics.Prepare(classification);
        }
        using var response = await SendProtectedAsync(endpoint.Address, content, ct).ConfigureAwait(false);
        var responseBytes = await As4HttpResponseReader.ReadAsync(response, _maxReceiptBytes, ct).ConfigureAwait(false);
        var media = response.Content.Headers.ContentType!;
        if (string.Equals(media.MediaType, "multipart/related", StringComparison.OrdinalIgnoreCase))
            responseBytes = As4MimeReader.ReadSignal(responseBytes, media.ToString(), _maxReceiptBytes);
        var envelope = As4SoapResponseParser.Parse(responseBytes, _maxReceiptBytes);
        var hasErrorSignal = envelope.GetElementsByTagName("Error", "http://docs.oasis-open.org/ebxml-msg/ebms/v3.0/ns/core/200704/").Count != 0;
        if (!hasErrorSignal && As4SoapResponseParser.FaultCode(envelope) is string faultCode)
            throw new As4SoapFaultException(faultCode, response.StatusCode);
        if (!response.IsSuccessStatusCode || hasErrorSignal)
        {
            if (hasErrorSignal && verifier is IAs4ErrorVerifier errorVerifier)
            {
                var error = await errorVerifier.VerifyErrorAsync(responseBytes, ct).ConfigureAwait(false);
                if (!string.Equals(error.RefToMessageId, message.Id, StringComparison.Ordinal))
                    throw new InvalidDataException("AS4 error signal does not match the message.");
                _signals?.Store(message.Id, As4SignalEvidenceStore.SignalKind.Error, responseBytes);
                if (classification is not null)
                    _statistics!.ReconcileUnacknowledged(PeppolTransactionDirection.Outgoing, message.Id,
                        "Authenticated remote failure " + error.ErrorCode);
                throw new As4RemoteErrorException(error);
            }
            throw new HttpRequestException("AS4 endpoint returned an HTTP error; delivery must be reconciled.", null, response.StatusCode);
        }
        var result = await As4ReceiptValidation.ValidateAsync(verifier, responseBytes, message.Id, ct).ConfigureAwait(false);
        _signals?.Store(message.Id, As4SignalEvidenceStore.SignalKind.Receipt, responseBytes);
        if (classification is not null)
            _statistics!.Record(classification, responseBytes);
        if (!_verifiedReceipts.TryAdd(message.Id, result.Evidence!))
            throw new InvalidOperationException("A verified receipt for this message is already pending reconciliation.");
        return new Receipt(message.Id, result.Evidence!);
    }

    /// <summary>Consumes the receipt attestation created by this transport instance.</summary>
    private async Task<HttpResponseMessage> SendProtectedAsync(Uri address, HttpContent content, CancellationToken ct)
    {
        if (_signals is null)
            return await As4HttpSender.SendAsync(_http, address, content, ct).ConfigureAwait(false);
        var bytes = await content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        async Task<HttpResponseMessage> Attempt(CancellationToken token)
        {
            using var copy = new ByteArrayContent(bytes);
            copy.Headers.ContentType = content.Headers.ContentType;
            var response = await As4HttpSender.SendAsync(_http, address, copy, token).ConfigureAwait(false);
            // An ebMS signal or SOAP fault in an error response must be processed before any retry.
            if (response.StatusCode is System.Net.HttpStatusCode.BadGateway or System.Net.HttpStatusCode.ServiceUnavailable
                    or System.Net.HttpStatusCode.GatewayTimeout && response.Content.Headers.ContentLength == 0)
            {
                var status = response.StatusCode;
                response.Dispose();
                throw new HttpRequestException("Temporary AS4 gateway failure.", null, status);
            }
            return response;
        }
        return await As4Retry.ExecuteAsync(Attempt, ex => ex is HttpRequestException http &&
            (http.HttpRequestError is HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError ||
             http.StatusCode is System.Net.HttpStatusCode.BadGateway or System.Net.HttpStatusCode.ServiceUnavailable or System.Net.HttpStatusCode.GatewayTimeout),
            maxAttempts: 3, initialDelay: TimeSpan.FromSeconds(1), cancellationToken: ct).ConfigureAwait(false);
    }

    public Task VerifyAsync(Message message, Receipt receipt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(receipt);
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.Equals(message.Id, receipt.MessageId, StringComparison.Ordinal) ||
            !_verifiedReceipts.TryRemove(message.Id, out var evidence) ||
            !string.Equals(evidence, receipt.Evidence, StringComparison.Ordinal))
            throw new InvalidDataException("Receipt was not verified by this transport instance.");
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _verifiedReceipts.Clear();
        _http.Dispose();
    }
}
