// Named context for the selected French reporting composites.
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-supplied evidence and trusted artifacts for transaction reporting.</summary>
public sealed record FrenchTransactionReporting15Context
{
    public bool? SellerDeclaration { get; init; }
    public IReadOnlyCollection<FrenchInvoiceIdentity>? PriorAccepted { get; init; }
    public XmlInputLimits? InputLimits { get; init; }
    public French15CodeLists? CodeLists { get; init; }
    public FrenchReportingTaxCurrencyEvidence? TaxCurrency { get; init; }
    public FrenchExchangeSchemaValidator? Schema { get; init; }
    public FrenchReportingVatOptionEvidence? VatOptions { get; init; }
    public FrenchReportingDeliveryEvidence? Delivery { get; init; }
    public FrenchReportingProfileEvidence? SourceProfiles { get; init; }
    public FrenchReportingRegistrationEvidence? Registration { get; init; }
    public FrenchReportingInvoiceContextEvidence? InvoiceContext { get; init; }
    public FrenchReportingForeignEvidence? Foreign { get; init; }
    public FrenchReportingDeclarantEvidence? Declarant { get; init; }
    public FrenchReportingEcoNoteEvidence? EcoNotes { get; init; }
    public FrenchReportingNumberingEvidence? Numbering { get; init; }
    public FrenchReportingTimestampEvidence? Timestamp { get; init; }
    public FrenchReportingLegalFieldsEvidence? LegalFields { get; init; }
    public FrenchReportingExternalEvidence? External { get; init; }
}

/// <summary>Caller-supplied evidence and trusted artifacts for payment reporting.</summary>
public sealed record FrenchPaymentReporting15Context
{
    public XmlInputLimits? InputLimits { get; init; }
    public French15CodeLists? CodeLists { get; init; }
    public FrenchReportingTaxCurrencyEvidence? TaxCurrency { get; init; }
    public FrenchExchangeSchemaValidator? Schema { get; init; }
    public FrenchReportingDeclarantEvidence? Declarant { get; init; }
    public FrenchReportingTimestampEvidence? Timestamp { get; init; }
    public FrenchReportingExternalEvidence? External { get; init; }
}

/// <summary>Named-context entry points return the composite's complete diagnostic result unchanged.</summary>
public static class FrenchReporting15EntryPoints
{
    public static FrenchTransactionReporting15CompositeResult CheckTransaction(byte[] xml, DateOnly controlDate, FrenchTransactionReporting15Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return FrenchTransactionReporting15Composite.Check(xml, controlDate, context.SellerDeclaration, context.PriorAccepted,
            context.InputLimits, context.CodeLists, context.TaxCurrency, context.Schema, context.VatOptions, context.Delivery,
            context.SourceProfiles, context.Registration, context.InvoiceContext, context.Foreign, context.Declarant,
            context.EcoNotes, context.Numbering, context.Timestamp, context.LegalFields, context.External);
    }

    public static FrenchPaymentReporting15CompositeResult CheckPayment(byte[] xml, DateOnly controlDate, FrenchPaymentReporting15Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return FrenchPaymentReporting15Composite.Check(xml, controlDate, context.InputLimits, context.TaxCurrency, context.Schema,
            context.CodeLists, context.Declarant, context.Timestamp, context.External);
    }
}
