// Defines optional instrumentation for validation operations.

using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace EInvoice.Validation;

/// <summary>Optional local instrumentation. Listeners/exporters are configured by the host; no network exporter is installed.</summary>
public static class ValidationTelemetry
{
    public const string InstrumentationName = "EInvoice.Validation";
    internal static readonly ActivitySource Source = new(InstrumentationName);
    private static readonly Meter Meter = new(InstrumentationName);
    private static readonly Counter<long> Results = Meter.CreateCounter<long>("einvoice.validation.results");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("einvoice.validation.duration", "ms");
    internal static void Record(string outcome, double elapsedMs)
    {
        var tags = new TagList { { "outcome", outcome } };
        Results.Add(1, tags);
        Duration.Record(elapsedMs, tags);
    }
}
