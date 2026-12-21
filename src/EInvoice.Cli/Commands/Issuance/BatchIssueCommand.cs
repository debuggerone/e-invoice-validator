using System.Text.Json;
using EInvoice.SDK.Invoices;
using EInvoice.SDK.Batch;
using EInvoice.SDK.Persistence;
using EInvoice.SDK.RuleUpdates;
using EInvoice.SDK.France;
using EInvoice.Validation;
using static CliOutput;
using static CliFiles;
using static IssuanceContext;

internal static class BatchIssueCommand
{
    internal static async Task<int?> Run(string[] args)
    {
        if ((args.Length == 5 || args.Length == 6 && args[5] == "--large-input") && args[0] == "issue-xml-batch")
        {
            var large = args.Length == 6;
            var inputLimit = large ? XmlInputLimits.HardMaxBytes : 40_000_000;
            var batch = args[3] == "-" ? await ReadStandardInputAsync(inputLimit) : ReadInput(args[3], inputLimit);
            var inputLimits = large ? FrenchInvoiceIntakePolicy.DefaultInvoiceXmlLimits : new XmlInputLimits();
            var batchLimits = large ? new BatchValidationOptions { MaximumDocumentBytes = inputLimit, MaximumJsonDocumentBytes = inputLimit,
                MaximumBatchJsonBytes = inputLimit, MaximumBatchXmlBytes = inputLimit, InvoiceProcessingLimits = new InvoiceReadLimits(inputLimit, inputLimit, inputLimit, inputLimit) }
                : new BatchValidationOptions();
            var maximumStoredContent = FileIssuanceIdempotency.DefaultMaximumContentBytes;
            var storeSetting = Environment.GetEnvironmentVariable("EINVOICE_MAX_IDEMPOTENCY_CONTENT_BYTES");
            if (storeSetting is not null && (!large || !int.TryParse(storeSetting, out maximumStoredContent) || maximumStoredContent is < 1 or > FileIssuanceIdempotency.HardMaximumContentBytes))
                throw new ArgumentException("Invalid idempotency content limit or large batch setting.");
            var shared = CliIdempotency.SharedEnabled();
            var activated = CliSharedRules.ActivationConfigured();
            if (activated && !shared && Environment.GetEnvironmentVariable("EINVOICE_IDEMPOTENCY_KEY") is not null)
                throw new InvalidOperationException("Activated issuance with an idempotency key requires shared-v1 mode.");
            var context = shared || activated ? CliSharedContext(args[1], args[2]) : null;
            var fingerprint = shared ? SharedIssuanceIdempotency.Fingerprint(context!, "issue-xml-batch",
                large ? ["large-input:100000000:100000000"] : [], batch) : CliIdempotency.Fingerprint(args, 4, batch);
            var issued = await CliIdempotency.ExecuteAsync(fingerprint, async () =>
            {
                var worker = ValidationWorker();
                if (string.IsNullOrWhiteSpace(worker) || !Path.IsPathFullyQualified(worker) || !File.Exists(worker))
                    throw new InvalidDataException("EINVOICE_VALIDATION_WORKER must identify an available absolute worker executable.");
                var validator = context?.ActivationAuthorizationSha256.Length > 0 ? null : IssuanceValidator(worker, args[1], context, inputLimits);
                var results = await JsonInvoiceBatch.IssueAsync(batch, (xml, token) => validator is null
                    ? CliValidateIssuanceAsync(worker, args[1], args[2], xml, context, token, inputLimits)
                    : validator.ValidateAsync(xml, Path.GetFullPath(args[1]), args[2], token), batchLimits);
                var output = JsonSerializer.SerializeToUtf8Bytes(new { documents = results }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                var outcome = results.Any(x => x.Outcome == "incomplete") ? "incomplete" : results.Any(x => x.Outcome == "rejected") ? "rejected" : "valid";
                return new CliIssueArtifact(output, JsonSerializer.Serialize(new { outcome, count = results.Count }), outcome == "valid" ? 0 : outcome == "rejected" ? 2 : 3);
            }, cachePartialBatch: true, shared: shared, checkContext: shared ? () =>
            {
                if (CliSharedContext(args[1], args[2]) != context) throw new InvalidOperationException("Shared validation context changed.");
            } : null, maximumContentBytes: maximumStoredContent);
            if (activated && !shared && CliSharedContext(args[1], args[2]) != context)
                throw new InvalidOperationException("The active validation authorization changed.");
            if (args[4] == "-") await Console.OpenStandardOutput().WriteAsync(issued.Output!);
            else await WriteOutputAsync(args[4], issued.Output!);
            Console.Error.WriteLine(issued.Diagnostic);
            return issued.ExitCode;
        }
        return null;
    }
}
