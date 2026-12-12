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

/// <summary>Builds selected reporting fields or checks existing documents using named contexts.</summary>
public static class FrenchReporting15EntryPoints
{
    /// <summary>Builds flow 10.1 from individual invoice views.</summary>
    public static FrenchReporting15Document CreateInvoiceTransactions(FrenchReporting15Envelope envelope,
        IReadOnlyList<FrenchReportingView15> invoices, XmlInputLimits? inputLimits = null, FrenchExchangeSchemaValidator? schema = null) =>
        FrenchReporting15DocumentBuilder.Create(envelope, invoices, inputLimits ?? new XmlInputLimits(), schema);

    /// <summary>Builds flow 10.3 from caller-aggregated transaction groups.</summary>
    public static FrenchReporting15Document CreateAggregatedTransactions(FrenchReporting15Envelope envelope,
        IReadOnlyList<FrenchAggregateTransaction15> transactions, XmlInputLimits? inputLimits = null,
        FrenchExchangeSchemaValidator? schema = null, French15CodeLists? codeLists = null, FrenchReportingVatOptionEvidence? vatOptionEvidence = null) =>
        FrenchAggregateTransaction15DocumentBuilder.Create(envelope, transactions, inputLimits, schema, codeLists, vatOptionEvidence);

    /// <summary>Builds flow 10.2 with invoice payments only.</summary>
    public static FrenchReporting15Document CreateInvoicePayments(FrenchReporting15Envelope envelope,
        IReadOnlyList<FrenchInvoicePayment15> payments, XmlInputLimits? inputLimits = null, FrenchExchangeSchemaValidator? schema = null) =>
        FrenchPaymentReporting15DocumentBuilder.Create(envelope, payments, [], inputLimits, schema);

    /// <summary>Builds flow 10.4 with caller-aggregated payments only.</summary>
    public static FrenchReporting15Document CreateAggregatedPayments(FrenchReporting15Envelope envelope,
        IReadOnlyList<FrenchTransactionPayment15> payments, XmlInputLimits? inputLimits = null, FrenchExchangeSchemaValidator? schema = null) =>
        FrenchPaymentReporting15DocumentBuilder.Create(envelope, [], payments, inputLimits, schema);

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
