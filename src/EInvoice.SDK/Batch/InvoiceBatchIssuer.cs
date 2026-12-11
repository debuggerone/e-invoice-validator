// Prepares JSON invoices and reuses the bounded batch validator.

using System.Text.Json;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.SDK.Batch;

public sealed record BatchIssueDocument(string CorrelationId, string TenantId, byte[] Json, string RuleVersion);
public sealed record BatchIssueResult(int Index, string? CorrelationId, BatchDocumentStatus Status,
    byte[]? Xml, Result? Validation, string? Error);

/// <summary>A bounded finite batch. Each document is prepared independently before validation.</summary>
public sealed class InvoiceBatchIssuer
{
    private readonly InvoiceBatchValidator validator;

    public InvoiceBatchIssuer(EInvoiceSdk sdk, BatchValidationOptions? options = null) => validator = new InvoiceBatchValidator(sdk, options);

    internal InvoiceBatchIssuer(InvoiceBatchValidator validator) => this.validator = validator ?? throw new ArgumentNullException(nameof(validator));

    public async Task<IReadOnlyList<BatchIssueResult>> IssueAsync(IReadOnlyList<BatchIssueDocument> documents,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(documents);
        if (documents.Count > 100) throw new ArgumentException("A batch may contain at most 100 documents.", nameof(documents));
        long bytes = 0;
        foreach (var item in documents)
        {
            bytes += item?.Json?.Length ?? 0;
            if (bytes > 40_000_000) throw new ArgumentException("Batch JSON exceeds the total byte limit.", nameof(documents));
        }
        var output = new BatchIssueResult[documents.Count];
        var prepared = new List<(int Index, BatchValidationDocument Document)>();
        long xmlBytes = 0;
        for (var i = 0; i < documents.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = documents[i];
            try
            {
                if (item is null || item.Json is null) throw new ArgumentException("JSON document is required.");
                var xml = InvoiceJson.PrepareXml(InvoiceJson.Read(item.Json));
                if (xml.Length > 40_000_000 - xmlBytes) throw new ArgumentException("Batch XML exceeds the total byte limit.");
                xmlBytes += xml.Length;
                prepared.Add((i, new BatchValidationDocument(item.CorrelationId, item.TenantId, xml, item.RuleVersion)));
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or OverflowException or System.Xml.XmlException or NullReferenceException)
            {
                output[i] = new(i, item?.CorrelationId is { Length: <= 256 } id ? id : null, BatchDocumentStatus.Rejected, null, null, "Invoice input could not be prepared.");
            }
        }
        async IAsyncEnumerable<BatchValidationDocument> Inputs()
        {
            foreach (var item in prepared)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return item.Document;
                await Task.Yield();
            }
        }
        await foreach (var result in validator.ValidateAsync(Inputs(), cancellationToken).ConfigureAwait(false))
        {
            var item = prepared[checked((int)result.Index)];
            output[item.Index] = new(item.Index, result.CorrelationId, result.Status,
                result.Status == BatchDocumentStatus.Completed && result.Validation?.IsValid == true ? item.Document.Xml : null,
                result.Validation, result.Error);
        }
        return output;
    }
}
