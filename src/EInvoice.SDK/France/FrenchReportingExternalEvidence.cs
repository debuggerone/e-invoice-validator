namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated external facts for the captured report.</summary>
public sealed record FrenchReportingExternalEvidence(FrenchReportingCreationEvidence? Creation = null, FrenchReportingMarginEvidence? Margin = null);
