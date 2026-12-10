// Defines telemetry for batch validation.

using System.Diagnostics.Metrics;
namespace EInvoice.SDK.Batch;
/// <summary>Optional local batch metrics; consumers choose whether and how to export them.</summary>
public static class BatchTelemetry
{
    public const string InstrumentationName = "EInvoice.SDK.Batch";
    private static readonly Meter Meter = new(InstrumentationName);
    private static readonly Histogram<long> Queued = Meter.CreateHistogram<long>("einvoice.batch.queue.depth", "documents");
    private static readonly Histogram<long> Active = Meter.CreateHistogram<long>("einvoice.batch.workers.active", "workers");
    private static readonly Counter<long> Rejected = Meter.CreateCounter<long>("einvoice.batch.rejected");
    internal static void RecordDepth(int queued, int active)
    {
        Queued.Record(queued);
        Active.Record(active);
    }
    internal static void RecordRejection() => Rejected.Add(1);
}
