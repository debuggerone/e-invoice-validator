// Checks failed-send metrics remain bounded and omit message identifiers.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class PeppolTelemetryTests
{
    [Fact]
    public async Task FailedSendProducesBoundedMetricsWithoutMessageIdentifiers()
    {
        Activity? completed = null;
        using var activities = new ActivityListener
        {
            ShouldListenTo = source => source.Name == PeppolTelemetry.InstrumentationName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => completed = activity
        };
        ActivitySource.AddActivityListener(activities);
        var tags = new List<KeyValuePair<string, object?>>();
        using var meter = new MeterListener();
        meter.InstrumentPublished = (instrument, listener) => { if (instrument.Meter.Name == PeppolTelemetry.InstrumentationName) listener.EnableMeasurementEvents(instrument); };
        meter.SetMeasurementEventCallback<long>((instrument, value, values, state) => { foreach (var tag in values) tags.Add(tag); });
        meter.Start();
        // Force an early failure before any transport or file access.
        var client = (PeppolAs4Client)RuntimeHelpers.GetUninitializedObject(typeof(PeppolAs4Client));
        await Assert.ThrowsAsync<NullReferenceException>(() => client.SendAsync("private-message-marker"));
        Assert.NotNull(completed);
        Assert.Equal("error", completed!.GetTagItem("delivery.outcome"));
        Assert.DoesNotContain("private-message-marker", string.Join(' ', completed.TagObjects.Select(x => $"{x.Key}={x.Value}")));
        Assert.Contains(tags, x => x.Key == "operation" && (string?)x.Value == "send");
        Assert.Contains(tags, x => x.Key == "outcome" && (string?)x.Value == "error");
        Assert.DoesNotContain(tags, x => x.Value?.ToString()?.Contains("private-message-marker", StringComparison.Ordinal) == true);
    }
}
