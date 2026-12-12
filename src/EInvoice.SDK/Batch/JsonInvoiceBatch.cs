// Issues a bounded JSON batch through the shared batch validator.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.SDK.Batch;

public sealed record JsonBatchIssueResult(int Index, string? CorrelationId, string Outcome, byte[]? Xml, IReadOnlyList<Issue> Issues);

public static class JsonInvoiceBatch
{
    /// <summary>Validation must enforce the host's trusted rule selection and required process isolation.</summary>
    public static Task<IReadOnlyList<JsonBatchIssueResult>> IssueAsync(byte[] json,
        Func<byte[], CancellationToken, Task<Result>> validate, int maximumConcurrency = 2, CancellationToken cancellationToken = default)
        => IssueAsync(json, validate, new BatchValidationOptions { MaximumWorkers = maximumConcurrency, MaximumCpuWorkers = maximumConcurrency,
            MaximumWorkersPerTenant = maximumConcurrency, MaximumQueuedPerTenant = 100 }, maximumConcurrency, cancellationToken);

    /// <summary>Uses explicit input, prepared XML and attachment budgets with host-provided validation.</summary>
    public static async Task<IReadOnlyList<JsonBatchIssueResult>> IssueAsync(byte[] json,
        Func<byte[], CancellationToken, Task<Result>> validate, BatchValidationOptions limits, int maximumConcurrency = 2, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(validate);
        ArgumentNullException.ThrowIfNull(limits);
        limits.ValidateIssuanceLimits();
        if (json.Length > limits.MaximumBatchJsonBytes || maximumConcurrency is < 1 or > 4) throw new ArgumentException("Invalid batch limits.");
        using var parsed = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 68 });
        if (parsed.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException("A batch object is required.");
        JsonElement documents = default;
        var count = 0;
        foreach (var field in parsed.RootElement.EnumerateObject())
        {
            if (!field.NameEquals("documents") || ++count != 1) throw new JsonException("Unknown or duplicate batch property.");
            documents = field.Value;
        }
        if (documents.ValueKind != JsonValueKind.Array || documents.GetArrayLength() > 100)
            throw new JsonException("A batch requires an array of at most 100 documents.");
        var entries = documents.EnumerateArray().ToArray();
        var results = new JsonBatchIssueResult[entries.Length];
        var identifiers = new string?[entries.Length];
        byte[]?[] prepared = new byte[entries.Length][];
        long preparedBytes = 0;
        long diagnosticBytes = 0;
        var validator = new InvoiceBatchValidator(async (document, token) =>
        {
            var before = SHA256.HashData(document.Xml);
            var result = await validate(document.Xml, token).ConfigureAwait(false);
            return CryptographicOperations.FixedTimeEquals(before, SHA256.HashData(document.Xml)) ? result :
                new Result([new Issue("batch", "error", "Validation changed the invoice bytes.")], false);
        }, limits with
        {
            MaximumWorkers = Math.Min(limits.MaximumWorkers, maximumConcurrency),
            MaximumCpuWorkers = Math.Min(limits.MaximumCpuWorkers, maximumConcurrency),
            MaximumWorkersPerTenant = Math.Min(limits.MaximumWorkersPerTenant, maximumConcurrency),
            MaximumQueuedPerTenant = Math.Min(limits.MaximumQueuedPerTenant, 100),
            MaximumQueuedBytes = Math.Min(limits.MaximumQueuedBytes, limits.MaximumBatchXmlBytes)
        });
        async IAsyncEnumerable<BatchValidationDocument> Inputs([EnumeratorCancellation] CancellationToken token = default)
        {
            for (var i = 0; i < entries.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var item = Prepare(entries[i], limits);
                identifiers[i] = item.Id;
                if (item.Xml is null)
                {
                    results[i] = Failure(i, item.Id, "Invoice could not be prepared.", "rejected");
                    continue;
                }
                if (item.Xml.Length > limits.MaximumBatchXmlBytes - preparedBytes)
                {
                    results[i] = Failure(i, item.Id, "Batch output exceeds its byte limit.", "incomplete");
                    continue;
                }
                preparedBytes += item.Xml.Length;
                prepared[i] = item.Xml;
                yield return new BatchValidationDocument(i.ToString(CultureInfo.InvariantCulture), "erp", item.Xml, "selected-by-host");
                await Task.Yield();
            }
        }
        await foreach (var item in validator.ValidateAsync(Inputs(cancellationToken), cancellationToken).ConfigureAwait(false))
        {
            if (!int.TryParse(item.CorrelationId, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ||
                index < 0 || index >= entries.Length || prepared[index] is null)
                throw new InvalidDataException("Batch validation returned an invalid correlation index.");
            var id = identifiers[index];
            var xml = prepared[index]!;
            prepared[index] = null;
            if (item.Status != BatchDocumentStatus.Completed || item.Validation is null)
            {
                results[index] = Failure(index, id, "Invoice validation failed or exceeded batch limits.", "incomplete");
                continue;
            }
            var validation = item.Validation;
            var diagnosticSize = JsonSerializer.SerializeToUtf8Bytes(validation.Issues).Length;
            if (diagnosticSize > 1_000_000 - diagnosticBytes)
            {
                results[index] = Failure(index, id, "Batch diagnostics exceed their byte limit.", "incomplete");
                continue;
            }
            diagnosticBytes += diagnosticSize;
            results[index] = new(index, id, validation.Outcome, validation.IsValid ? xml : null, validation.Issues);
        }
        return results;
    }

    private static (string? Id, byte[]? Xml) Prepare(JsonElement entry, BatchValidationOptions limits)
    {
        string? id = null;
        try
        {
            if (entry.ValueKind != JsonValueKind.Object) throw new JsonException();
            JsonElement invoice = default;
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in entry.EnumerateObject())
            {
                if (!names.Add(field.Name)) throw new JsonException();
                if (field.NameEquals("correlationId") && field.Value.ValueKind == JsonValueKind.String) id = field.Value.GetString();
                else if (field.NameEquals("invoice")) invoice = field.Value;
                else throw new JsonException();
            }
            if (string.IsNullOrWhiteSpace(id) || id.Length > 256 || invoice.ValueKind != JsonValueKind.Object) throw new JsonException();
            var raw = invoice.GetRawText();
            if (Encoding.UTF8.GetByteCount(raw) > limits.MaximumJsonDocumentBytes) throw new JsonException();
            var input = InvoiceJson.Read(Encoding.UTF8.GetBytes(raw), limits.MaximumJsonDocumentBytes);
            return (id, limits.InvoiceProcessingLimits is null ? InvoiceJson.PrepareXml(input) : InvoiceJson.PrepareXml(input, limits.InvoiceProcessingLimits));
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or OverflowException or System.Xml.XmlException or NullReferenceException or InvalidDataException)
        { return (id is { Length: <= 256 } ? id : null, null); }
    }

    private static JsonBatchIssueResult Failure(int index, string? id, string message, string outcome) =>
        new(index, id, outcome, null, [new Issue("batch", "error", message)]);
}
