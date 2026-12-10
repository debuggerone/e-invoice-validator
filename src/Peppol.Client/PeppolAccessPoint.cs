// Coordinates Peppol access point message processing.

using System.Net;

namespace Peppol.Client;

/// <summary>
/// Coordinates the bounded inbound HTTP host and outbound queue worker. Runtime
/// configuration, TLS, durable storage, certificate trust and supervision are
/// supplied by the deployment. Unexpected component failure stops both loops.
/// </summary>
public sealed class PeppolAccessPoint
{
    private readonly AccessPointServer _server;
    private readonly OutboxWorker _outbox;
    private readonly int _batchSize;
    private readonly TimeSpan _interval;
    private readonly Func<IReadOnlyList<OutboxAttempt>, CancellationToken, Task> _observe;
    private readonly TimeSpan _shutdownTimeout;

    public PeppolAccessPoint(AccessPointServer server, OutboxWorker outbox, int batchSize, TimeSpan interval,
        Func<IReadOnlyList<OutboxAttempt>, CancellationToken, Task> observe)
        : this(server, outbox, batchSize, interval, observe, null) { }

    public PeppolAccessPoint(AccessPointServer server, OutboxWorker outbox, int batchSize, TimeSpan interval,
        Func<IReadOnlyList<OutboxAttempt>, CancellationToken, Task> observe, TimeSpan? shutdownTimeout)
    {
        _server = server ?? throw new ArgumentNullException(nameof(server));
        _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
        _observe = observe ?? throw new ArgumentNullException(nameof(observe));
        if (batchSize is < 1 or > 10000)
            throw new ArgumentOutOfRangeException(nameof(batchSize));
        if (interval <= TimeSpan.Zero || interval > TimeSpan.FromDays(1))
            throw new ArgumentOutOfRangeException(nameof(interval));
        _batchSize = batchSize;
        _interval = interval;
        _shutdownTimeout = shutdownTimeout ?? TimeSpan.FromSeconds(30);
        if (_shutdownTimeout <= TimeSpan.Zero || _shutdownTimeout > TimeSpan.FromMinutes(10))
            throw new ArgumentOutOfRangeException(nameof(shutdownTimeout));
    }

    public async Task RunAsync(HttpListener listener, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listener);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var inbound = _server.RunAsync(listener, lifetime.Token);
        var outbound = _outbox.RunAsync(_batchSize, _interval, _observe, lifetime.Token);
        try
        {
            var completed = await Task.WhenAny(inbound, outbound).ConfigureAwait(false);
            await completed.ConfigureAwait(false);
            if (!cancellationToken.IsCancellationRequested)
                throw new InvalidOperationException("An access-point component stopped unexpectedly.");
        }
        finally
        {
            lifetime.Cancel();
            // Preserve a component failure when stopping its companion, while
            // treating normal linked cancellation as shutdown.
            try
            {
                await ShutdownWait.WaitAsync(Task.WhenAll(inbound, outbound), _shutdownTimeout).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        }
    }
}
