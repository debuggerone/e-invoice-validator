// Checks shutdown stops admission and waits or times out for admitted requests.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class RequestAdmissionTests
{
    [Fact]
    public async Task ShutdownRejectsNewRequestsAndWaitsForEveryAdmittedRequest()
    {
        var admission = new RequestAdmission();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new CountdownEvent(16);
        var requests = Enumerable.Range(0, 16).Select(_ => Task.Run(async () =>
        {
            Assert.True(admission.TryEnter());
            entered.Signal();
            try
            {
                await release.Task;
            }
            finally { admission.Exit(); }
        })).ToArray();
        Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
        var stopped = admission.Stop();
        Assert.False(stopped.IsCompleted);
        Assert.All(await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => Task.Run(admission.TryEnter))), value => Assert.False(value));
        release.SetResult();
        await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(10));
        await stopped.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Same(stopped, admission.Stop());
    }

    [Fact]
    public async Task HostStoppingStopsAdmissionAndShutdownDeadlineCancelsWait()
    {
        var admission = new RequestAdmission();
        using var lifetime = new TestLifetime();
        var service = new RequestDrainService(admission, lifetime);
        await service.StartAsync(CancellationToken.None);
        Assert.True(admission.TryEnter());
        lifetime.Stopping.Cancel();
        Assert.False(admission.TryEnter());
        using var deadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.StopAsync(deadline.Token));
        admission.Exit();
        await admission.Stop().WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task KestrelShutdownDeadlineDoesNotWaitForeverForNonCooperativeRequest()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddSingleton<RequestAdmission>();
        builder.Services.AddHostedService<RequestDrainService>();
        var app = builder.Build();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.UseMiddleware<RequestAdmissionMiddleware>();
        app.Run(async context =>
        {
            entered.TrySetResult();
            // Deliberately ignore RequestAborted to exercise the deadline.
            await release.Task;
            context.Response.StatusCode = 204;
        });
        await app.StartAsync();
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        var request = client.GetAsync(address + "/v1/invoices/probe");
        var replacementBuilder = WebApplication.CreateBuilder();
        replacementBuilder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        replacementBuilder.Services.AddSingleton<RequestAdmission>();
        replacementBuilder.Services.AddHostedService<RequestDrainService>();
        await using var replacement = replacementBuilder.Build();
        replacement.UseMiddleware<RequestAdmissionMiddleware>();
        replacement.Run(context => { context.Response.StatusCode = 204; return Task.CompletedTask; });
        await replacement.StartAsync();
        var replacementAddress = replacement.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync(replacementAddress + "/v1/invoices/probe")).StatusCode);
            app.Lifetime.StopApplication();
            Assert.False(app.Services.GetRequiredService<RequestAdmission>().TryEnter());
            using var deadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
            try
            {
                await app.StopAsync(deadline.Token).WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested) { }
            Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync(replacementAddress + "/v1/invoices/probe")).StatusCode);
        }
        finally
        {
            release.TrySetResult();
            try
            {
                await request.WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (HttpRequestException) { }
            catch (TaskCanceledException) { }
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task RacingAdmissionAndShutdownNeverLosesAnAdmittedRequest()
    {
        var admission = new RequestAdmission();
        using var gate = new ManualResetEventSlim();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = Enumerable.Range(0, 64).Select(_ => Task.Run(async () =>
        {
            gate.Wait();
            if (!admission.TryEnter())
                return;
            try
            {
                await release.Task;
            }
            finally { admission.Exit(); }
        })).ToArray();
        gate.Set();
        var stopped = admission.Stop();
        Assert.False(admission.TryEnter());
        release.TrySetResult();
        await Task.WhenAll(attempts).WaitAsync(TimeSpan.FromSeconds(10));
        await stopped.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(admission.TryEnter());
    }

    private sealed class TestLifetime : IHostApplicationLifetime, IDisposable
    {
        public CancellationTokenSource Stopping { get; } = new();
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => Stopping.Token;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() => Stopping.Cancel();
        public void Dispose() => Stopping.Dispose();
    }
}
