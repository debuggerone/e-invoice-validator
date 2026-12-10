# Operational instrumentation

The library and API do not install a telemetry exporter. In an application that already uses the OpenTelemetry .NET SDK, explicitly subscribe to the activity sources `EInvoice.Validation`, `EInvoice.Api` and `Peppol.Client` and meters `EInvoice.Validation`, `EInvoice.Api`, `EInvoice.SDK.Batch` and `Peppol.Client`. Use the host's normal exporter configuration; validator-only consumers need no telemetry dependency or network access. For example, within an existing `OpenTelemetryBuilder`:

```csharp
builder.WithTracing(t => t.AddSource("EInvoice.Validation", "EInvoice.Api", "Peppol.Client"));
builder.WithMetrics(m => m.AddMeter("EInvoice.Validation", "EInvoice.Api", "EInvoice.SDK.Batch", "Peppol.Client"));
```

The API records request duration by a fixed operation and status class. The validator records outcome and duration; the batch runner samples queue depth and active worker count and counts rejections; the durable Peppol client counts and times sends and retransmits. Fixed operation and outcome labels keep cardinality bounded. A receipt indicates a transport outcome, not acceptance of an invoice by the recipient. These instruments intentionally omit invoice bodies, tenant IDs, message IDs, paths, credentials and diagnostic text. Do not enrich spans with those values. Sampling and collection intervals are operator choices. A histogram of sampled queue depths is not an instantaneous global queue gauge.

For the HTTP service use `/healthz` for process liveness and `/readyz` for the limited configured-package and worker-file check described in [api.md](api.md). Alert on sustained readiness failures, increased incomplete validation, error rate and tail latency; monitor batch rejections and queue depth, retries and the host's CPU, memory, process and disk limits. The built-in authenticated `/v1/invoices/metrics` is independent of the optional OpenTelemetry listeners. Configure scrape authentication, retention and network access at the deployment boundary. A ready response is not a guarantee of worker capacity, upstream service availability or future successful validation.

The provided instruments do not yet cover every API route, delivery reconciliation, persistent webhook queue, downstream transport or multi-instance saturation. Do not infer the health of those systems from missing measurements. Exporter availability and dashboard infrastructure are the host operator's responsibility.

The API's authenticated Prometheus endpoint also exposes the configured rule version and aggregate webhook delivery attempts, deferred attempts and outbox errors. It never labels metrics with endpoint URLs or event identifiers. The webhook outbox remains a single-instance file queue with a configurable pending-event count. Readiness reports unavailable when that queue is full or inaccessible. It does not check available disk bytes or external webhook delivery; monitor disk capacity and delivery deferrals separately.
