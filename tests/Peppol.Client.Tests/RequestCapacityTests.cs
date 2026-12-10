// Checks atomic concurrent admission limits, retry hints and capacity release.

using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class RequestCapacityTests
{
    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("10001")]
    [InlineData("not-a-number")]
    public void InvalidCapacityFailsClosed(string value) => Assert.Throws<InvalidOperationException>(() => RequestAdmission.FromSetting(value));

    [Fact]
    public async Task ConcurrentLimitReturnsRetryHintAndReleasesCapacity()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddSingleton(RequestAdmission.FromSetting("2"));
        builder.Services.AddHostedService<RequestDrainService>();
        await using var app = builder.Build();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;
        app.UseMiddleware<RequestAdmissionMiddleware>();
        app.Run(async context =>
        {
            if (context.Request.Path.StartsWithSegments("/v1/invoices") && Interlocked.Increment(ref count) <= 2)
            {
                if (Volatile.Read(ref count) == 2)
                    entered.TrySetResult();
                await release.Task;
            }
            context.Response.StatusCode = 204;
        });
        await app.StartAsync();
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        var first = client.GetAsync(address + "/v1/invoices/probe");
        var second = client.GetAsync(address + "/v1/invoices/probe");
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            using var rejected = await client.GetAsync(address + "/v1/invoices/probe");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, rejected.StatusCode);
            Assert.Equal(TimeSpan.FromSeconds(1), rejected.Headers.RetryAfter!.Delta);
            using var health = await client.GetAsync(address + "/healthz");
            Assert.Equal(HttpStatusCode.NoContent, health.StatusCode);
            release.TrySetResult();
            using var firstResponse = await first.WaitAsync(TimeSpan.FromSeconds(10));
            using var secondResponse = await second.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(HttpStatusCode.NoContent, firstResponse.StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, secondResponse.StatusCode);
            using var recovered = await client.GetAsync(address + "/v1/invoices/probe");
            Assert.Equal(HttpStatusCode.NoContent, recovered.StatusCode);
        }
        finally
        {
            release.TrySetResult();
            await app.StopAsync();
        }
    }

    [Fact]
    public async Task LimitIsAtomicUnderConcurrentAdmission()
    {
        var admission = new RequestAdmission(3);
        var admitted = await Task.WhenAll(Enumerable.Range(0, 100).Select(_ => Task.Run(admission.TryEnter)));
        Assert.Equal(3, admitted.Count(value => value));
        var stopped = admission.Stop();
        Assert.False(stopped.IsCompleted);
        for (var i = 0; i < 3; i++)
            admission.Exit();
        await stopped.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(admission.TryEnter());
    }
}
