// Routes each isolated validation through the currently authorized immutable rule snapshot.

using EInvoice.Validation;

namespace EInvoice.SDK.RuleUpdates;

public sealed record ActivatedValidationResult(Result Result, RuleActivationAuthorization Authorization);

/// <summary>
/// Captures an authorized snapshot once per request and reuses the worker supervisor for that snapshot.
/// Jobs already in flight retain their original worker and signature after an activation. Hosts must keep
/// versioned package directories available until those jobs complete and budget cross-version concurrency.
/// </summary>
public sealed class IsolatedRuleActivationValidator
{
    private readonly RuleActivationManager manager;
    private readonly ValidationWorkerOptions options;
    private readonly object gate = new();
    private readonly SemaphoreSlim slots;
    private int waiting;
    private ActiveRuleSnapshot? selected;
    private IsolatedActiveRuleSnapshot? worker;

    public IsolatedRuleActivationValidator(RuleActivationManager manager, ValidationWorkerOptions options)
    {
        this.manager = manager ?? throw new ArgumentNullException(nameof(manager));
        this.options = options ?? throw new ArgumentNullException(nameof(options));
        if (options.MaxConcurrency is < 1 or > 128 || options.MaxQueued is < 0 or > 10000 ||
            options.Timeout <= TimeSpan.Zero || options.Timeout > TimeSpan.FromHours(1))
            throw new ArgumentException("Invalid shared worker limits.", nameof(options));
        slots = new SemaphoreSlim(options.MaxConcurrency, options.MaxConcurrency);
    }

    public async Task<Result> ValidateAsync(byte[] invoice, CancellationToken cancellationToken = default) =>
        (await ValidateWithContextAsync(invoice, cancellationToken).ConfigureAwait(false)).Result;

    /// <summary>Returns the exact signed rule context used for this request, including across updates.</summary>
    public async Task<ActivatedValidationResult> ValidateWithContextAsync(byte[] invoice, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var snapshot = manager.Capture();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(options.Timeout);
        var acquired = false;
        try
        {
            acquired = await slots.WaitAsync(0, deadline.Token).ConfigureAwait(false);
            if (!acquired)
            {
                if (Interlocked.Increment(ref waiting) > options.MaxQueued)
                {
                    Interlocked.Decrement(ref waiting);
                    return new(new Result([new Issue("worker", "error", "Validation queue is full.")], false), snapshot.Authorization);
                }
                try { await slots.WaitAsync(deadline.Token).ConfigureAwait(false); acquired = true; }
                finally { Interlocked.Decrement(ref waiting); }
            }
            IsolatedActiveRuleSnapshot pinned;
            lock (gate)
            {
                if (!ReferenceEquals(snapshot, selected))
                {
                    worker = snapshot.CreateIsolated(options);
                    selected = snapshot;
                }
                pinned = worker!;
            }
            var result = await pinned.ValidateAsync(invoice, deadline.Token).ConfigureAwait(false);
            return new(result, snapshot.Authorization);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(new Result([new Issue("worker", "error", "Validation deadline expired.")], false), snapshot.Authorization);
        }
        finally { if (acquired) slots.Release(); }
    }
}
