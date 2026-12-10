// Hosts the access point HTTP listener and manages its lifecycle.

using System.Net;

namespace Peppol.Client;

/// <summary>
/// Bounded HttpListener host for an access-point handler. The caller configures
/// prefixes, TLS or a trusted reverse proxy, network restrictions and lifecycle.
/// This class owns the listener while running and stops it on shutdown.
/// </summary>
public sealed class AccessPointServer
{
    private readonly AccessPointHttpHandler _handler;
    private readonly int _maxConcurrentRequests;
    private readonly TimeSpan _shutdownTimeout;

    public AccessPointServer(AccessPointHttpHandler handler, int maxConcurrentRequests = 16)
        : this(handler, maxConcurrentRequests, null) { }

    public AccessPointServer(AccessPointHttpHandler handler, int maxConcurrentRequests, TimeSpan? shutdownTimeout)
    {
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
        if (maxConcurrentRequests is < 1 or > 1024)
            throw new ArgumentOutOfRangeException(nameof(maxConcurrentRequests));
        _maxConcurrentRequests = maxConcurrentRequests;
        _shutdownTimeout = shutdownTimeout ?? TimeSpan.FromSeconds(30);
        if (_shutdownTimeout <= TimeSpan.Zero || _shutdownTimeout > TimeSpan.FromMinutes(10))
            throw new ArgumentOutOfRangeException(nameof(shutdownTimeout));
    }

    public async Task RunAsync(HttpListener listener, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listener);
        if (listener.Prefixes.Count == 0)
            throw new ArgumentException("At least one listener prefix is required.", nameof(listener));
        var active = new HashSet<Task>();
        listener.Start();
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (active.Count >= _maxConcurrentRequests)
                {
                    var finished = await Task.WhenAny(active).WaitAsync(cancellationToken).ConfigureAwait(false);
                    active.Remove(finished);
                    await finished.ConfigureAwait(false);
                }
                var context = await listener.GetContextAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
                active.Add(_handler.HandleAsync(context, cancellationToken));
                foreach (var finished in active.Where(x => x.IsCompleted).ToArray())
                {
                    active.Remove(finished);
                    await finished.ConfigureAwait(false);
                }
            }
        }
        finally
        {
            listener.Stop();
            // Active handlers share the caller's cancellation token. Propagate
            // non-cancellation failures so the supervisor can restart/report.
            if (active.Count != 0)
            {
                try
                {
                    await ShutdownWait.WaitAsync(Task.WhenAll(active), _shutdownTimeout).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
            }
        }
    }
}
