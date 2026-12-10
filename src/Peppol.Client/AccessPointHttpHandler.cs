// Routes inbound HTTP requests to the access point and records outcomes.

using System.Net;
using System.Net.Http.Headers;

namespace Peppol.Client;

public enum AccessPointRoutingOutcome
{
    Accepted, NotServiced, InvalidRequest, Timeout, Failure, RejectedMethod, RejectedMediaType, TooLarge, ReceiptRetentionExpired
}
public sealed record AccessPointRoutingEvent(AccessPointRoutingOutcome Outcome, TimeSpan Duration);

/// <summary>
/// Handles one inbound AS4 HTTP exchange. Host this only behind an appropriately
/// configured HTTPS endpoint, authentication/egress policy and request scheduler.
/// The ingress must contain a complete AS4 verifier, durable inbox and secure
/// receipt factory; this HTTP adapter does not provide those security controls.
/// </summary>
public sealed class AccessPointHttpHandler
{
    private readonly AccessPointIngress _ingress;
    private readonly PeppolSignedErrorFactory _errors;
    private readonly PeppolStatisticsJournal? _statistics;
    private readonly IPeppolStatisticsClassifier? _classifier;
    private readonly int _maxRequestBytes;
    private readonly TimeSpan _timeout;
    private readonly Action<AccessPointRoutingEvent>? _observe;

    public AccessPointHttpHandler(AccessPointIngress ingress, PeppolSignedErrorFactory errors,
        int maxRequestBytes = 32 * 1024 * 1024, TimeSpan? timeout = null,
        PeppolStatisticsJournal? statistics = null, IPeppolStatisticsClassifier? classifier = null,
        Action<AccessPointRoutingEvent>? observe = null)
    {
        _ingress = ingress ?? throw new ArgumentNullException(nameof(ingress));
        _errors = errors ?? throw new ArgumentNullException(nameof(errors));
        if ((statistics is null) != (classifier is null))
            throw new ArgumentException("Statistics journal and classifier must be supplied together.");
        _statistics = statistics;
        _classifier = classifier;
        _observe = observe;
        if (maxRequestBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxRequestBytes));
        _timeout = timeout ?? TimeSpan.FromSeconds(60);
        if (_timeout <= TimeSpan.Zero || _timeout > TimeSpan.FromMinutes(10))
            throw new ArgumentOutOfRangeException(nameof(timeout));
        _maxRequestBytes = maxRequestBytes;
    }

    public async Task HandleAsync(HttpListenerContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_timeout);
        var ct = deadline.Token;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var outcome = AccessPointRoutingOutcome.Failure;
        ReadOnlyMemory<byte> package = default;
        try
        {
            var request = context.Request;
            if (!string.Equals(request.HttpMethod, "POST", StringComparison.Ordinal))
            {
                context.Response.StatusCode = (int)HttpStatusCode.MethodNotAllowed;
                context.Response.Headers["Allow"] = "POST";
                outcome = AccessPointRoutingOutcome.RejectedMethod;
                return;
            }
            if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var type) ||
                !string.Equals(type.MediaType, "multipart/related", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = (int)HttpStatusCode.UnsupportedMediaType;
                outcome = AccessPointRoutingOutcome.RejectedMediaType;
                return;
            }
            if (request.ContentLength64 > _maxRequestBytes)
            {
                context.Response.StatusCode = (int)HttpStatusCode.RequestEntityTooLarge;
                outcome = AccessPointRoutingOutcome.TooLarge;
                return;
            }
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            int read;
            while ((read = await request.InputStream.ReadAsync(chunk, ct).ConfigureAwait(false)) != 0)
            {
                if (buffer.Length + read > _maxRequestBytes)
                {
                    context.Response.StatusCode = (int)HttpStatusCode.RequestEntityTooLarge;
                    outcome = AccessPointRoutingOutcome.TooLarge;
                    return;
                }
                buffer.Write(chunk, 0, read);
            }
            if (request.ContentLength64 >= 0 && buffer.Length != request.ContentLength64)
                throw new InvalidDataException("AS4 request length mismatch.");
            package = buffer.ToArray();
            var accepted = await _ingress.HandleAsync(package, request.ContentType!, ct).ConfigureAwait(false);
            var receipt = accepted.Receipt;
            StatisticsClassification? classification = null;
            if (_statistics is not null && _classifier is not null && !PeppolReportingDocument.IsStatistics(accepted.Message))
            {
                try
                {
                    classification = _statistics.ReadIntent(PeppolTransactionDirection.Incoming, accepted.Message.Id);
                }
                catch (FileNotFoundException)
                {
                    classification = await _classifier.ClassifyAsync(accepted.Message, PeppolTransactionDirection.Incoming, ct).ConfigureAwait(false);
                }
                var record = classification.Transaction;
                if (record.MessageId != accepted.Message.Id || record.Direction != PeppolTransactionDirection.Incoming ||
                    record.DocumentTypeScheme != accepted.Message.Capability.DocumentTypeScheme || record.DocumentType != accepted.Message.Capability.DocumentType ||
                    record.ProcessScheme != accepted.Message.Capability.ProcessScheme || record.Process != accepted.Message.Capability.Process ||
                    record.TransportProfile != VerifiedSmpMetadata.As4Profile ||
                    string.IsNullOrWhiteSpace(accepted.PeerAccessPointId) || record.CounterpartyProviderId != accepted.PeerAccessPointId)
                    throw new InvalidDataException("Incoming statistics classification does not match the acknowledged message.");
                _statistics.Prepare(classification);
            }
            context.Response.StatusCode = (int)HttpStatusCode.OK;
            context.Response.ContentType = "application/soap+xml; charset=utf-8";
            context.Response.ContentLength64 = receipt.Length;
            await context.Response.OutputStream.WriteAsync(receipt, ct).ConfigureAwait(false);
            if (classification is not null)
                _statistics!.Record(classification, receipt);
            outcome = AccessPointRoutingOutcome.Accepted;
        }
        catch (AuthenticatedAs4Failure ex)
        {
            outcome = AccessPointRoutingOutcome.InvalidRequest;
            await WriteFailureAsync(context.Response, _errors.CreateForPackage(package, context.Request.ContentType!, ex.MessageId, ex.ErrorCode), ct).ConfigureAwait(false);
        }
        catch (UnservicedRecipientException ex)
        {
            // This exception is produced only after signature and AP identity verification.
            var signal = _errors.CreateForPackage(package, context.Request.ContentType!, ex.MessageId, "EBMS:0004", "PEPPOL:NOT_SERVICED");
            outcome = AccessPointRoutingOutcome.NotServiced;
            await WriteFailureAsync(context.Response, signal, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            context.Response.StatusCode = (int)HttpStatusCode.RequestTimeout;
            outcome = AccessPointRoutingOutcome.Timeout;
        }
        catch (ReceiptRetentionExpiredException)
        {
            context.Response.StatusCode = (int)HttpStatusCode.Conflict;
            outcome = AccessPointRoutingOutcome.ReceiptRetentionExpired;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or System.Security.Cryptography.CryptographicException)
        {
            context.Response.StatusCode = (int)HttpStatusCode.BadRequest;
            outcome = AccessPointRoutingOutcome.InvalidRequest;
        }
        catch (Exception)
        {
            context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
        }
        finally
        {
            context.Response.Close();
            try
            {
                _observe?.Invoke(new AccessPointRoutingEvent(outcome, System.Diagnostics.Stopwatch.GetElapsedTime(started)));
            }
            catch (Exception) { /* Observability must not change the delivery result. */ }
        }
    }

    private static async Task WriteFailureAsync(HttpListenerResponse response, byte[] signal, CancellationToken cancellationToken)
    {
        response.StatusCode = (int)HttpStatusCode.InternalServerError;
        response.ContentType = "application/soap+xml; charset=utf-8";
        response.ContentLength64 = signal.Length;
        await response.OutputStream.WriteAsync(signal, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class AuthenticatedAs4Failure(string messageId, string errorCode, Exception cause)
    : Exception("The authenticated ebMS message could not be processed.", cause)
{
    internal string MessageId { get; } = messageId;
    internal string ErrorCode { get; } = errorCode;
}
