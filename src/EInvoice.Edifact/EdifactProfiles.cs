namespace EInvoice.SDK.Edifact;

/// <summary>Uninterpreted FII institution and branch identification; qualifiers retain their directory meaning.</summary>
public sealed record EdifactInstitution(string? Identifier, string? CodeList, string? Agency,
    string? BranchIdentifier, string? BranchCodeList, string? BranchAgency, string? Name, string? BranchLocation, string? CountryCode);

/// <summary>Versioned identity and explicitly described support scope.</summary>
public sealed record EdifactProfile(EdifactDirectory Directory, string MessageType, string Syntax, string PartnerScope)
{
    /// <summary>Explicit UNH association code, where required.</summary>
    public string? AssociationCode { get; init; }
}

public static class EdifactProfiles
{
    private static readonly IReadOnlyList<EdifactProfile> profiles = Array.AsReadOnly(new[]
    {
        new EdifactProfile(EdifactDirectory.D96A, "INVOIC", "UNOC:3", "bilateral-subset"),
        new EdifactProfile(EdifactDirectory.D22A, "INVOIC", "UNOC:3", "bilateral-subset"),
        new EdifactProfile(EdifactDirectory.D96A, "ORDERS", "UNOC:3", "bilateral-subset"),
        new EdifactProfile(EdifactDirectory.D22A, "ORDERS", "UNOC:3", "bilateral-subset"),
        new EdifactProfile(EdifactDirectory.D01B, "INVOIC", "UNOC:3", "eancom-2002-s3-invoic-subset-unverified") { AssociationCode = "EAN010" },
        new EdifactProfile(EdifactDirectory.D01B, "ORDERS", "UNOC:3", "eancom-2002-s3-orders-subset-unverified") { AssociationCode = "EAN010" }
    });
    public static IReadOnlyList<EdifactProfile> Supported => profiles;
}

public sealed record EdifactInvoiceWriteRequest(EInvoice.SDK.Invoices.InvoiceDocument Document, EdifactEnvelope Envelope, bool AllowLossy = false);
public sealed record EdifactOrderWriteRequest(PurchaseOrder Order, EdifactEnvelope Envelope, bool AllowLossy = false);

public sealed record EdifactXmlWriteRequest(byte[] Xml, EdifactEnvelope Envelope, bool AllowLossy = false);
