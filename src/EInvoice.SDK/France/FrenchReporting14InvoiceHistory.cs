namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated declaration role and complete prior transmitted seller-invoice identities for the exact report.</summary>
public sealed record FrenchReporting14InvoiceHistory(string InputSha256, bool SellerDeclaration, IReadOnlyCollection<FrenchInvoiceIdentity>? PriorInvoices);
