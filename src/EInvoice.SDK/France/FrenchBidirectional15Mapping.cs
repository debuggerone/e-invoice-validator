// Builds the two structured invoice views required for French bidirectional reporting.

namespace EInvoice.SDK.France;

/// <summary>Party identity and caller-owned party data for a reporting view.</summary>
/// <remarks>For a multi-seller buyer without a legal identifier, the ID may be the source VAT identifier or empty; selecting a reporting scheme remains the caller's responsibility.</remarks>
public sealed record FrenchReportingParty15(string Id, string Name)
{
    /// <summary>The captured party has no legal identifier; <see cref="Id"/> may be a VAT identifier or empty.</summary>
    public bool SourceLegalIdentifierMissing { get; init; }
    public string? IdScheme { get; init; }
    public string? Street { get; init; }
    public string? City { get; init; }
    public string? PostCode { get; init; }
    public string? Country { get; init; }
    public string? VatId { get; init; }
    public string? Endpoint { get; init; }
    public string? EndpointScheme { get; init; }
}

/// <summary>Amounts and references supplied by one bidirectional GROUP line.</summary>
public sealed record FrenchReportingGroup15(string SellerId, string InvoiceId, string Framework, string? VatDueDateCode,
    decimal VatAmount, decimal? AccountingCurrencyVatAmount, decimal NetAmount, decimal GrossAmount,
    string? PreviousInvoiceId, DateOnly? PreviousInvoiceDate)
{
    public string? LineId { get; init; }
}

/// <summary>A selected detail-line prior invoice reference; neither value authenticates the referenced document.</summary>
public sealed record FrenchReportingPriorInvoice15(string? InvoiceId, DateOnly? IssueDate);

/// <summary>A DETAIL line with signed values before bidirectional splitting.</summary>
public sealed record FrenchReportingDetail15(string Id, string SellerId, string InvoiceId, decimal UnitPrice,
    decimal NetAmount, IReadOnlyList<decimal> Charges, IReadOnlyList<decimal> Allowances)
{
    /// <summary>Individual line notes and their optional subject codes.</summary>
    public IReadOnlyList<FrenchReportingNote> Notes { get; init; } = Array.Empty<FrenchReportingNote>();
    public decimal? Quantity { get; init; }
    public string? QuantityUnit { get; init; }
    public decimal? PriceBaseQuantity { get; init; }
    public string? PriceBaseUnit { get; init; }
    public decimal? GrossUnitPrice { get; init; }
    /// <summary>Separate source gross-price base, when explicitly present.</summary>
    public decimal? GrossPriceBaseQuantity { get; init; }
    public string? GrossPriceBaseUnit { get; init; }
    public string? Description { get; init; }
    public string? ItemDescription { get; init; }
    public string? SellerItemId { get; init; }
    public string? BuyerItemId { get; init; }
    public string? StandardItemId { get; init; }
    public string? StandardItemScheme { get; init; }
    public string? ParentId { get; init; }
    /// <summary>Prior invoice reference carried by this detail line, when present.</summary>
    public string? PreviousInvoiceId { get; init; }
    /// <summary>Issue date of the line's prior invoice reference, when present.</summary>
    public DateOnly? PreviousInvoiceDate { get; init; }
    /// <summary>Further source-line prior references, in source order; flow 10.1 TG-40 allows at most one.</summary>
    public IReadOnlyList<FrenchReportingPriorInvoice15> AdditionalPreviousInvoiceReferences { get; init; } = Array.Empty<FrenchReportingPriorInvoice15>();
    public string? VatCategory { get; init; }
    public decimal? VatRate { get; init; }
    public string? VatExemptionCode { get; init; }
    public DateOnly? BillingPeriodStart { get; init; }
    public DateOnly? BillingPeriodEnd { get; init; }
    public FrenchReportingDelivery15? Delivery { get; init; }
    public IReadOnlyList<decimal> LineCharges { get; init; } = Array.Empty<decimal>();
    public IReadOnlyList<decimal> LineAllowances { get; init; } = Array.Empty<decimal>();
}

/// <summary>A VAT breakdown tagged with its group invoice identifier in the exemption-reason prefix.</summary>
public sealed record FrenchReportingTax15(string ExemptionReason, decimal TaxableAmount, decimal TaxAmount)
{
    public string? CategoryCode { get; init; }
    public decimal? Rate { get; init; }
    public string? ExemptionCode { get; init; }
}

/// <summary>Selected invoice-level delivery details for a reporting view.</summary>
public sealed record FrenchReportingDelivery15(string? Name, string? LocationId, string? LocationScheme,
    DateOnly? ActualDate, string? Street, string? AdditionalStreet, string? City, string? PostCode, string? Country)
{
    public string? CountrySubdivision { get; init; }
    public string? ThirdAddressLine { get; init; }
    internal bool IsEmpty => Name is null && LocationId is null && LocationScheme is null && ActualDate is null && Street is null &&
        AdditionalStreet is null && ThirdAddressLine is null && City is null && PostCode is null && Country is null && CountrySubdivision is null;
}

/// <summary>A document-level allowance or charge and its VAT category.</summary>
public sealed record FrenchReportingAdjustment15(bool IsCharge, decimal Amount, string TaxCategoryCode, decimal? TaxPercent);

/// <summary>The seller tax representative VAT identifier and its scheme.</summary>
public sealed record FrenchReportingTaxRepresentative15(string VatId, string SchemeId);

/// <summary>One of the two structured reporting views. Serialization and complete flow validation are separate.</summary>
/// <remarks>For grouped views, NetAmount is the group line net before allocated document allowances and charges.</remarks>
public sealed record FrenchReportingView15(string InvoiceId, string InvoiceType, string Framework,
    FrenchReportingParty15 Seller, FrenchReportingParty15 Buyer, string? VatDueDateCode,
    decimal VatAmount, decimal? AccountingCurrencyVatAmount, decimal NetAmount, decimal GrossAmount,
    string? PreviousInvoiceId, DateOnly? PreviousInvoiceDate,
    IReadOnlyList<FrenchReportingDetail15> Details, IReadOnlyList<FrenchReportingTax15> TaxBreakdowns)
{
    /// <summary>Further header prior invoice references, in source order; flow 10.1 TG-11 permits multiple occurrences.</summary>
    public IReadOnlyList<FrenchReportingPriorInvoice15> AdditionalPreviousInvoiceReferences { get; init; } = Array.Empty<FrenchReportingPriorInvoice15>();
    /// <summary>VAT exemption reasons begin with the source group invoice tag and need group-aware interpretation.</summary>
    public bool HasTaggedGroupTaxBreakdowns { get; init; }
    /// <summary>Multi-seller unit-invoice paid amount under BR-FR-MVMAP-01, when mapped.</summary>
    public decimal? UnitInvoicePrepaidAmount { get; init; }
    /// <summary>Multi-seller unit-invoice payable amount under BR-FR-MVMAP-01, when mapped.</summary>
    public decimal? UnitInvoicePayableAmount { get; init; }
    /// <summary>Header adjustments or representative data need allocation before generating this group.</summary>
    public bool HasUnallocatedSourceHeaderData { get; init; }
    /// <summary>Explicit invoice-level allowances and charges; source readers do not populate these yet.</summary>
    public IReadOnlyList<FrenchReportingAdjustment15> DocumentAdjustments { get; init; } = Array.Empty<FrenchReportingAdjustment15>();
    /// <summary>Explicit tax representative; source readers do not populate this yet.</summary>
    public FrenchReportingTaxRepresentative15? SellerTaxRepresentative { get; init; }
    public DateOnly? IssueDate { get; init; }
    public DateOnly? DueDate { get; init; }
    public string? InvoiceCurrency { get; init; }
    public string? AccountingCurrency { get; init; }
    public string? ProfileId { get; init; }
    public string? SourceSha256 { get; init; }
    public string? SourceSyntax { get; init; }
    public string? GroupGrossEvidenceSha256 { get; init; }
    /// <summary>Contract reference used when mapping a global-rebate credit note.</summary>
    public string? ContractReference { get; init; }
    /// <summary>Billing-period start used when mapping a global-rebate credit note.</summary>
    public DateOnly? BillingPeriodStart { get; init; }
    /// <summary>End of the invoice-level billing period, when present.</summary>
    public DateOnly? BillingPeriodEnd { get; init; }
    /// <summary>Authenticated VATEX descriptions indexed by code, used when an exemption has no text.</summary>
    public IReadOnlyDictionary<string, string>? VatExemptionDescriptions { get; init; }
    public FrenchReportingDelivery15? Delivery { get; init; }
    public IReadOnlyList<FrenchReportingNote> Notes { get; init; } = Array.Empty<FrenchReportingNote>();
}

/// <summary>Creates the self-billed and inverse structured views described by BR-FR-BDMAP-01.</summary>
public static class FrenchBidirectional15Mapping
{
    public static (FrenchReportingView15 SelfBilled, FrenchReportingView15 Inverse) Split(
        string invoiceId, string invoiceType, string framework, FrenchReportingParty15 seller, FrenchReportingParty15 buyer,
        IReadOnlyList<FrenchReportingGroup15> groups, IReadOnlyList<FrenchReportingDetail15> details,
        IReadOnlyList<FrenchReportingTax15> taxes)
    {
        ArgumentNullException.ThrowIfNull(invoiceId);
        ArgumentNullException.ThrowIfNull(seller);
        ArgumentNullException.ThrowIfNull(buyer);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(taxes);
        if (framework is not ("S9" or "B9" or "M9") || string.IsNullOrWhiteSpace(invoiceId) ||
            string.IsNullOrWhiteSpace(seller.Id) || string.IsNullOrWhiteSpace(buyer.Id) || seller.Id == buyer.Id ||
            groups.Count != 2 || details.Count > 10_000 || taxes.Count > 10_000)
            throw new InvalidDataException("Bidirectional reporting context is incomplete or ambiguous.");
        var inverseType = FrenchReporting15Mapping.MapBidirectionalInverseType(invoiceType);
        if (groups.Any(g => g is null || string.IsNullOrWhiteSpace(g.InvoiceId) || g.InvoiceId.Length >= 35 ||
                g.InvoiceId.Any(c => !(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '+' or '_' or '/')) ||
                string.IsNullOrWhiteSpace(g.Framework) || !FrenchInvoice15IdentitySupplement.IsSupportedFramework(g.Framework)) ||
            groups.Select(g => g.InvoiceId).Distinct(StringComparer.Ordinal).Count() != 2 ||
            details.Any(d => d is null || string.IsNullOrWhiteSpace(d.Id) || d.Charges is null || d.Allowances is null || d.LineCharges is null || d.LineAllowances is null ||
                d.Charges.Count > 10_000 || d.Allowances.Count > 10_000 || d.LineCharges.Count > 10_000 || d.LineAllowances.Count > 10_000) ||
            details.Select(d => d.Id).Distinct(StringComparer.Ordinal).Count() != details.Count ||
            taxes.Any(t => t is null || t.ExemptionReason is null))
            throw new InvalidDataException("Bidirectional reporting data is incomplete or ambiguous.");
        long adjustmentCount = 0;
        foreach (var detail in details)
        {
            adjustmentCount += (long)detail.Charges.Count + detail.Allowances.Count + detail.LineCharges.Count + detail.LineAllowances.Count;
            if (adjustmentCount > 100_000) throw new InvalidDataException("Too many bidirectional price adjustments.");
        }
        var selfGroups = groups.Where(g => g.SellerId == seller.Id && g.InvoiceId == invoiceId).ToArray();
        var inverseGroups = groups.Where(g => g.SellerId == buyer.Id).ToArray();
        if (selfGroups.Length != 1 || inverseGroups.Length != 1 || details.Any(d =>
                !(d.SellerId == seller.Id && d.InvoiceId == selfGroups[0].InvoiceId) &&
                !(d.SellerId == buyer.Id && d.InvoiceId == inverseGroups[0].InvoiceId)))
            throw new InvalidDataException("DETAIL lines and GROUP lines must identify the corresponding parties and invoices.");
        if (details.Any(d => d.ParentId is not null))
        {
            if (groups.Any(g => string.IsNullOrWhiteSpace(g.LineId))) throw new InvalidDataException("Parent references require GROUP line identifiers.");
            var owners = new Dictionary<string, (string Seller, string Invoice, string? Parent)>(StringComparer.Ordinal);
            foreach (var group in groups)
                if (!owners.TryAdd(group.LineId!, (group.SellerId, group.InvoiceId, null))) throw new InvalidDataException("Duplicate line identifier.");
            foreach (var detail in details)
                if (!owners.TryAdd(detail.Id, (detail.SellerId, detail.InvoiceId, detail.ParentId))) throw new InvalidDataException("Duplicate line identifier.");
            foreach (var detail in details)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal) { detail.Id };
                var parent = detail.ParentId;
                while (parent is not null)
                {
                    if (seen.Count >= 128 || !seen.Add(parent) || !owners.TryGetValue(parent, out var owner) || owner.Seller != detail.SellerId || owner.Invoice != detail.InvoiceId)
                        throw new InvalidDataException("Parent line references must be acyclic and remain within the same seller and invoice.");
                    parent = owner.Parent;
                }
            }
        }
        var selfPrefix = "#" + selfGroups[0].InvoiceId + "#";
        var inversePrefix = "#" + inverseGroups[0].InvoiceId + "#";
        if (taxes.Any(t => !t.ExemptionReason.StartsWith(selfPrefix, StringComparison.Ordinal) &&
                           !t.ExemptionReason.StartsWith(inversePrefix, StringComparison.Ordinal)))
            throw new InvalidDataException("Every VAT breakdown must identify one of the two group invoices.");

        FrenchReportingView15 Build(FrenchReportingGroup15 group, FrenchReportingParty15 from, FrenchReportingParty15 to, string type, bool reverse)
        {
            decimal Signed(decimal value) => reverse ? checked(-value) : value;
            var selected = details.Where(d => d.SellerId == group.SellerId && d.InvoiceId == group.InvoiceId).Select(d => d with
            {
                UnitPrice = Signed(d.UnitPrice), NetAmount = Signed(d.NetAmount),
                GrossUnitPrice = d.GrossUnitPrice is decimal grossPrice ? Signed(grossPrice) : null,
                SellerItemId = reverse ? d.BuyerItemId : d.SellerItemId,
                BuyerItemId = reverse ? d.SellerItemId : d.BuyerItemId,
                Charges = Array.AsReadOnly(d.Charges.Select(Signed).ToArray()),
                Allowances = Array.AsReadOnly(d.Allowances.Select(Signed).ToArray()),
                LineCharges = Array.AsReadOnly(d.LineCharges.Select(Signed).ToArray()),
                LineAllowances = Array.AsReadOnly(d.LineAllowances.Select(Signed).ToArray())
            }).ToArray();
            if (selected.Length == 0) throw new InvalidDataException("Each reporting view requires DETAIL lines.");
            var prefix = "#" + group.InvoiceId + "#";
            var selectedTaxes = taxes.Where(t => t.ExemptionReason.StartsWith(prefix, StringComparison.Ordinal))
                .Select(t => t with { TaxableAmount = Signed(t.TaxableAmount), TaxAmount = Signed(t.TaxAmount) }).ToArray();
            return new(group.InvoiceId, type, group.Framework, from, to, group.VatDueDateCode, Signed(group.VatAmount),
                group.AccountingCurrencyVatAmount is decimal accounting ? Signed(accounting) : null, Signed(group.NetAmount), Signed(group.GrossAmount), group.PreviousInvoiceId,
                group.PreviousInvoiceDate, Array.AsReadOnly(selected), Array.AsReadOnly(selectedTaxes))
                { HasTaggedGroupTaxBreakdowns = true };
        }
        return (Build(selfGroups[0], seller, buyer, invoiceType, false), Build(inverseGroups[0], buyer, seller, inverseType, true));
    }
}
