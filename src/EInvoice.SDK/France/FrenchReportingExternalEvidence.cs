namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated external facts for the captured report.</summary>
public sealed record FrenchReportingExternalEvidence(FrenchReportingCreationEvidence? Creation = null, FrenchReportingMarginEvidence? Margin = null)
{
    /// <summary>Complete caller-authenticated transmission history for G8.05.</summary>
    public FrenchReportingTransmissionHistory? TransmissionHistory { get; init; }
    /// <summary>Authenticated public-platform exchange context.</summary>
    public FrenchReportingPublicPlatformEvidence? PublicPlatform { get; init; }
}
