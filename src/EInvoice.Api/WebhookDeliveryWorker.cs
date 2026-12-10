// Dispatches queued validation webhooks in the background.

using EInvoice.SDK.Webhooks;

internal sealed class WebhookDeliveryWorker(FileWebhookOutbox outbox, IWebhookSender sender, ILogger<WebhookDeliveryWorker> logger, ApiMetrics metrics) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var deliveries = await outbox.DispatchAsync(sender, 100, stoppingToken);
                var failures = deliveries.Count(x => x.Status is null || (int)x.Status < 200 || (int)x.Status >= 300);
                metrics.RecordWebhookBatch(deliveries.Count, failures);
                var quarantined = deliveries.Count(x => x.Error == "Invalid event moved to quarantine.");
                if (quarantined != 0)
                    logger.LogError("Webhook outbox quarantined {Count} invalid event records; operator review required", quarantined);
                var quarantineErrors = deliveries.Count(x => x.Error == "Event could not be fully quarantined; operator review required.");
                if (quarantineErrors != 0)
                    logger.LogError("Webhook outbox could not quarantine {Count} records; operator review required", quarantineErrors);
                if (failures > quarantined + quarantineErrors)
                    logger.LogWarning("Webhook delivery deferred for {Count} events", failures - quarantined - quarantineErrors);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Text.Json.JsonException || ex is InvalidDataException)
            {
                metrics.RecordWebhookError();
                logger.LogError("Webhook outbox is unavailable or contains an invalid event");
            }
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }
}
