using System.Text.Json;
using System.Text.Json.Serialization;
using EInvoice.SDK.France;

internal static class CliFrenchReporting
{
    private sealed record Request<TItem>(FrenchReporting15Envelope Envelope, IReadOnlyList<TItem> Items);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        MaxDepth = 12
    };

    internal static FrenchReporting15Document Create(string flow, byte[] json, FrenchExchangeSchemaValidator? schema)
    {
        FrenchReporting15Document Build<TItem>(Func<FrenchReporting15Envelope, IReadOnlyList<TItem>, FrenchReporting15Document> create)
        {
            var request = JsonSerializer.Deserialize<Request<TItem>>(json, Options)
                ?? throw new InvalidDataException("Missing reporting request.");
            return create(request.Envelope, request.Items);
        }

        return flow switch
        {
            "10.1" => Build<FrenchReportingView15>((envelope, items) =>
                FrenchReporting15EntryPoints.CreateInvoiceTransactions(envelope, items, schema: schema)),
            "10.2" => Build<FrenchInvoicePayment15>((envelope, items) =>
                FrenchReporting15EntryPoints.CreateInvoicePayments(envelope, items, schema: schema)),
            "10.3" => Build<FrenchAggregateTransaction15>((envelope, items) =>
                FrenchReporting15EntryPoints.CreateAggregatedTransactions(envelope, items, schema: schema)),
            "10.4" => Build<FrenchTransactionPayment15>((envelope, items) =>
                FrenchReporting15EntryPoints.CreateAggregatedPayments(envelope, items, schema: schema)),
            _ => throw new ArgumentException("Unknown reporting flow.", nameof(flow))
        };
    }
}
