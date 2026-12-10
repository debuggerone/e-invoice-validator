// Bounds invoice requests and drains active work during shutdown.

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

/// <summary>Stops admitting invoice requests and waits for admitted requests during host shutdown.</summary>
internal sealed class RequestAdmission
{
    private readonly object gate = new();
    private readonly TaskCompletionSource drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool stopping;
    private int active;
    private readonly int maxActive;

    public RequestAdmission(int maxActive = 64)
    {
        if (maxActive is < 1 or > 10000)
            throw new ArgumentOutOfRangeException(nameof(maxActive));
        this.maxActive = maxActive;
    }

    public static RequestAdmission FromSetting(string? setting)
    {
        if (setting is null)
            return new RequestAdmission();
        if (!int.TryParse(setting, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var value) || value is < 1 or > 10000)
            throw new InvalidOperationException("EINVOICE_API_MAX_CONCURRENT_REQUESTS must be an integer between 1 and 10000.");
        return new RequestAdmission(value);
    }

    public bool TryEnter()
    {
        lock (gate)
        {
            if (stopping || active >= maxActive)
                return false;
            active++;
            return true;
        }
    }

    public void Exit()
    {
        lock (gate)
        {
            if (active == 0)
                throw new InvalidOperationException("Request admission count is invalid.");
            active--;
            if (stopping && active == 0)
                drained.TrySetResult();
        }
    }

    public Task Stop()
    {
        lock (gate)
        {
            stopping = true;
            if (active == 0)
                drained.TrySetResult();
            return drained.Task;
        }
    }
}

internal sealed class RequestDrainService(RequestAdmission admission, IHostApplicationLifetime lifetime) : IHostedService
{
    private CancellationTokenRegistration registration;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        registration = lifetime.ApplicationStopping.Register(() => { _ = admission.Stop(); });
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await admission.Stop().WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally { registration.Dispose(); }
    }
}

/// <summary>Applies admission to the invoice routes, including requests already in the pipeline.</summary>
internal sealed class RequestAdmissionMiddleware
{
    private readonly RequestDelegate next;
    public RequestAdmissionMiddleware(RequestDelegate next) => this.next = next;

    public async Task InvokeAsync(HttpContext context, RequestAdmission admission)
    {
        if (!context.Request.Path.StartsWithSegments("/v1/invoices"))
        {
            await next(context).ConfigureAwait(false);
            return;
        }
        if (!admission.TryEnter())
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            context.Response.Headers["Retry-After"] = "1";
            return;
        }
        try
        {
            await next(context).ConfigureAwait(false);
        }
        finally { admission.Exit(); }
    }
}
