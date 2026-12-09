using System.Net;
using System.Net.Http.Headers;

namespace Peppol.Client;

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

    public AccessPointHttpHandler(AccessPointIngress ingress, PeppolSignedErrorFactory errors,
        int maxRequestBytes = 32 * 1024 * 1024, TimeSpan? timeout = null,
        PeppolStatisticsJournal? statistics = null, IPeppolStatisticsClassifier? classifier = null)
    {
        _ingress = ingress ?? throw new ArgumentNullException(nameof(ingress));
        _errors = errors ?? throw new ArgumentNullException(nameof(errors));
        if ((statistics is null) != (classifier is null)) throw new ArgumentException("Statistics journal and classifier must be supplied together.");
        _statistics = statistics;
        _classifier = classifier;
        if (maxRequestBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxRequestBytes));
        _timeout = timeout ?? TimeSpan.FromSeconds(60);
        if (_timeout <= TimeSpan.Zero || _timeout > TimeSpan.FromMinutes(10)) throw new ArgumentOutOfRangeException(nameof(timeout));
        _maxRequestBytes = maxRequestBytes;
    }

    public async Task HandleAsync(HttpListenerContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_timeout);
        var ct = deadline.Token;
        try
        {
            var request = context.Request;
            if (!string.Equals(request.HttpMethod, "POST", StringComparison.Ordinal))
            {
                context.Response.StatusCode = (int)HttpStatusCode.MethodNotAllowed;
                context.Response.Headers["Allow"] = "POST";
                return;
            }
            if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var type) ||
                !string.Equals(type.MediaType, "multipart/related", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = (int)HttpStatusCode.UnsupportedMediaType;
                return;
            }
            if (request.ContentLength64 > _maxRequestBytes)
            {
                context.Response.StatusCode = (int)HttpStatusCode.RequestEntityTooLarge;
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
                    return;
                }
                buffer.Write(chunk, 0, read);
            }
            if (request.ContentLength64 >= 0 && buffer.Length != request.ContentLength64)
                throw new InvalidDataException("AS4 request length mismatch.");
            var accepted = await _ingress.HandleAsync(buffer.ToArray(), request.ContentType!, ct).ConfigureAwait(false);
            var receipt = accepted.Receipt;
            StatisticsClassification? classification = null;
            if (_statistics is not null && _classifier is not null)
            {
                classification = await _classifier.ClassifyAsync(accepted.Message, PeppolTransactionDirection.Incoming, ct).ConfigureAwait(false);
                var record = classification.Transaction;
                if (record.MessageId != accepted.Message.Id || record.Direction != PeppolTransactionDirection.Incoming ||
                    record.DocumentTypeScheme != accepted.Message.Capability.DocumentTypeScheme || record.DocumentType != accepted.Message.Capability.DocumentType ||
                    record.ProcessScheme != accepted.Message.Capability.ProcessScheme || record.Process != accepted.Message.Capability.Process ||
                    record.TransportProfile != VerifiedSmpMetadata.As4Profile)
                    throw new InvalidDataException("Incoming statistics classification does not match the acknowledged message.");
                _statistics.Prepare(classification);
            }
            context.Response.StatusCode = (int)HttpStatusCode.OK;
            context.Response.ContentType = "application/soap+xml; charset=utf-8";
            context.Response.ContentLength64 = receipt.Length;
            await context.Response.OutputStream.WriteAsync(receipt, ct).ConfigureAwait(false);
            if (classification is not null) _statistics!.Record(classification, receipt);
        }
        catch (UnservicedRecipientException ex)
        {
            // This exception is produced only after signature and AP identity verification.
            var signal = _errors.CreateNotServiced(ex.MessageId, DateTimeOffset.UtcNow);
            context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
            context.Response.ContentType = "application/soap+xml; charset=utf-8";
            context.Response.ContentLength64 = signal.Length;
            await context.Response.OutputStream.WriteAsync(signal, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            context.Response.StatusCode = (int)HttpStatusCode.RequestTimeout;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or System.Security.Cryptography.CryptographicException)
        {
            context.Response.StatusCode = (int)HttpStatusCode.BadRequest;
        }
        catch (Exception)
        {
            context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
        }
        finally { context.Response.Close(); }
    }
}
