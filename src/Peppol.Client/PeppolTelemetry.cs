// Defines telemetry instruments for Peppol processing.

using System.Diagnostics;
using System.Diagnostics.Metrics;
namespace Peppol.Client;
/// <summary>Optional, identifier-free Peppol delivery telemetry. No exporter is configured by the SDK.</summary>
public static class PeppolTelemetry
{
    public const string InstrumentationName = "Peppol.Client";
    internal static readonly ActivitySource Source = new(InstrumentationName);
    private static readonly Meter Meter = new(InstrumentationName);
    private static readonly Counter<long> Attempts = Meter.CreateCounter<long>("peppol.delivery.attempts");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("peppol.delivery.duration", "ms");
    internal static void Record(string operation, string outcome, double elapsed)
    {
        var tags = new TagList { { "operation", operation }, { "outcome", outcome } };
        Attempts.Add(1, tags);
        Duration.Record(elapsed, tags);
    }
}
