// Named context for CDAR composite validation.
namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated CDAR context and independently trusted artifacts.</summary>
public sealed record FrenchCdar15Context
{
    public bool AddressedToPublicPlatform { get; init; }
    public FrenchCdarReferenceEvidence15? Reference { get; init; }
    public FrenchCdarPlatformEvidence15? Platform { get; init; }
    public FrenchCdarStatusTime15Evidence? StatusTime { get; init; }
    public FrenchCdar15ReasonEvidence? Reasons { get; init; }
    public bool? TimestampIsCet { get; init; }
    public string? OriginalFileName { get; init; }
    public string? SbdhInstanceId { get; init; }
    public string? InvoiceSellerId { get; init; }
    public French15CodeLists? CodeLists { get; init; }
    public FrenchExchangeSchemaValidator? Schema { get; init; }
    public bool? RejectedAtEmission { get; init; }
    public IReadOnlyDictionary<string, DateOnly>? InvoiceDates { get; init; }
    public IReadOnlyDictionary<string, string>? InvoiceSellerIds { get; init; }
    public IReadOnlyDictionary<string, FrenchReportingPeriod15>? ReportingPeriods { get; init; }
    public bool? IsB2g { get; init; }
    public FrenchStatusSubject? StatusSubject { get; init; }
    public bool? EmittedByPublicPlatform { get; init; }
    public IReadOnlyDictionary<int, FrenchCdarTransportEvidence15>? Transport { get; init; }
    public IReadOnlyDictionary<int, FrenchCdarInvoiceEvidence15>? Invoice { get; init; }
    public IReadOnlyDictionary<string, bool>? ParisTimestamps { get; init; }
}

/// <summary>Returns the selected CDAR composite result with all supplied context.</summary>
public static class FrenchCdar15EntryPoint
{
    public static French15CompositeResult Check(French15CompositeValidator validator, byte[] xml, FrenchCdar15Context context)
    {
        ArgumentNullException.ThrowIfNull(validator);
        ArgumentNullException.ThrowIfNull(context);
        if (context.Schema is { } schema)
            return validator.CheckCdarWithSchemaAndStatusTime(xml, context.AddressedToPublicPlatform, schema,
                context.Reference, context.Platform, context.StatusTime, context.Reasons, context.TimestampIsCet,
                context.OriginalFileName, context.SbdhInstanceId, context.InvoiceSellerId, context.CodeLists,
                context.RejectedAtEmission, context.InvoiceDates, context.InvoiceSellerIds, context.ReportingPeriods,
                context.IsB2g, context.StatusSubject, context.EmittedByPublicPlatform, context.Transport, context.Invoice, context.ParisTimestamps);
        return validator.CheckCdarWithStatusTime(xml, context.AddressedToPublicPlatform,
            context.Reference, context.Platform, context.StatusTime, context.Reasons, context.TimestampIsCet,
            context.OriginalFileName, context.SbdhInstanceId, context.InvoiceSellerId, context.CodeLists,
            context.RejectedAtEmission, context.InvoiceDates, context.InvoiceSellerIds, context.ReportingPeriods,
            context.IsB2g, context.StatusSubject, context.EmittedByPublicPlatform, context.Transport, context.Invoice, context.ParisTimestamps);
    }
}
