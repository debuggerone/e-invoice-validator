// Collects and renders API validation metrics.

using System.Text;

internal sealed class ApiMetrics
{
    private readonly string ruleVersion;
    private readonly Func<string>? activeRuleVersion;
    public ApiMetrics(string ruleVersion, Func<string>? activeRuleVersion = null)
    {
        if (ruleVersion.Length is < 1 or > 128 || ruleVersion.Any(c => char.IsControl(c)))
            throw new ArgumentException("Invalid rule version for metrics.", nameof(ruleVersion));
        this.ruleVersion = ruleVersion.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
        this.activeRuleVersion = activeRuleVersion;
    }
    private static readonly string[] Operations = ["inspect", "validate", "convert"];
    private static readonly string[] StatusClasses = ["2xx", "3xx", "4xx", "5xx", "other"];
    private readonly long[] counts = new long[Operations.Length * StatusClasses.Length];
    private readonly long[] validationCounts = new long[3];
    private long webhookAttempts, webhookDeferred, webhookErrors;
    public void RecordWebhookBatch(int attempts, int deferred)
    {
        Interlocked.Add(ref webhookAttempts, attempts);
        Interlocked.Add(ref webhookDeferred, deferred);
    }
    public void RecordWebhookError() => Interlocked.Increment(ref webhookErrors);

    public void Record(int operation, int status)
    {
        var bucket = status switch
        {
            >= 200 and < 300 => 0,
            >= 300 and < 400 => 1,
            >= 400 and < 500 => 2,
            >= 500 and < 600 => 3,
            _ => 4
        };
        Interlocked.Increment(ref counts[operation * StatusClasses.Length + bucket]);
    }

    public void RecordValidation(bool complete, bool valid) =>
        Interlocked.Increment(ref validationCounts[!complete ? 2 : valid ? 0 : 1]);

    public string Render()
    {
        var output = new StringBuilder("# HELP einvoice_api_requests_total Invoice API requests by operation and status class.\n# TYPE einvoice_api_requests_total counter\n");
        for (var operation = 0; operation < Operations.Length; operation++)
        {
            for (var status = 0; status < StatusClasses.Length; status++)
            {
                var value = Interlocked.Read(ref counts[operation * StatusClasses.Length + status]);
                output.Append("einvoice_api_requests_total{operation=\"").Append(Operations[operation])
                    .Append("\",status_class=\"").Append(StatusClasses[status]).Append("\"} ")
                    .Append(value.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
            }
        }
        output.Append("# HELP einvoice_validation_results_total Completed and incomplete validation results.\n# TYPE einvoice_validation_results_total counter\n");
        string[] outcomes = ["valid", "invalid", "incomplete"];
        for (var index = 0; index < outcomes.Length; index++)
            output.Append("einvoice_validation_results_total{outcome=\"").Append(outcomes[index]).Append("\"} ")
                .Append(Interlocked.Read(ref validationCounts[index]).ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        var version = ruleVersion;
        if (activeRuleVersion is not null)
        {
            try
            {
                var active = activeRuleVersion();
                version = active.Length is < 1 or > 128 || active.Any(char.IsControl) ? "unavailable" :
                    active.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or OperationCanceledException)) { version = "unavailable"; }
        }
        output.Append("# HELP einvoice_rule_package_info Active rule package version.\n# TYPE einvoice_rule_package_info gauge\n").Append("einvoice_rule_package_info{version=\"").Append(version).Append("\"} 1\n");
        output.Append("# HELP einvoice_webhook_delivery_attempts_total Webhook delivery attempts.\n# TYPE einvoice_webhook_delivery_attempts_total counter\n").Append("einvoice_webhook_delivery_attempts_total ").Append(Interlocked.Read(ref webhookAttempts)).Append('\n');
        output.Append("# HELP einvoice_webhook_delivery_deferred_total Webhook attempts deferred for retry.\n# TYPE einvoice_webhook_delivery_deferred_total counter\n").Append("einvoice_webhook_delivery_deferred_total ").Append(Interlocked.Read(ref webhookDeferred)).Append('\n');
        output.Append("# HELP einvoice_webhook_outbox_errors_total Webhook outbox processing errors.\n# TYPE einvoice_webhook_outbox_errors_total counter\n").Append("einvoice_webhook_outbox_errors_total ").Append(Interlocked.Read(ref webhookErrors)).Append('\n');
        return output.ToString();
    }
}
