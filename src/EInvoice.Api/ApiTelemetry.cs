// Defines API tracing and telemetry instrumentation.

using System.Diagnostics;
using System.Diagnostics.Metrics;

internal static class ApiTelemetry
{
    internal const string Name = "EInvoice.Api";
    internal static readonly ActivitySource Source = new(Name);
    private static readonly Meter Meter = new(Name);
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("einvoice.api.duration", "ms");
    internal static void Record(string operation, int status, double elapsed)
    {
        var statusClass = status switch
        {
            >= 200 and < 300 => "2xx",
            >= 300 and < 400 => "3xx",
            >= 400 and < 500 => "4xx",
            >= 500 and < 600 => "5xx",
            _ => "other"
        };
        var tags = new TagList { { "operation", operation }, { "status_class", statusClass } };
        Duration.Record(elapsed, tags);
    }
}
