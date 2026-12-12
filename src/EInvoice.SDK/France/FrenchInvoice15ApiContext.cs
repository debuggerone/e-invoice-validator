namespace EInvoice.SDK.France;

/// <summary>Caller-supplied invoice processing context and authenticated business evidence.</summary>
public sealed record FrenchInvoice15ApiContext
{
    public bool ProcessedAsB2CInternational { get; init; }
    public bool? SellerSirenListedInDirectory { get; init; }
    public bool AddressedToChorusPro { get; init; }
    public bool? BuyerEndpointListedInDirectory { get; init; }
    public FrenchInvoiceContext15Evidence? InvoiceContext { get; init; }
    public bool? SellerInFranchise { get; init; }
    public FrenchBusinessContext15Evidence? BusinessContext { get; init; }
    public IReadOnlyDictionary<string, string>? GroupGrossAmounts { get; init; }
    public IReadOnlyDictionary<int, FrenchNoteMeaning>? NoteMeanings { get; init; }
    public bool? ProcessedAsB2B { get; init; }
    public bool? ExpectsLifecycleStatuses { get; init; }
    public bool? SellerDirectoryActive { get; init; }
    public bool? BuyerDirectoryActive { get; init; }
    public IReadOnlyDictionary<string, string>? DeliverySirens { get; init; }
    public IReadOnlyDictionary<string, bool>? RequiredNoteContent { get; init; }
    public string? ChorusBuyerSiren { get; init; }
    public FrenchChorusDirectoryEvidence? ChorusDirectoryEvidence { get; init; }
    public string? SellerLegalSiren { get; init; }
    public string? BuyerLegalSiren { get; init; }
    public DateOnly? ActualPaymentDate { get; init; }
    public FrenchCorrection15Evidence? CorrectionEvidence { get; init; }
}
