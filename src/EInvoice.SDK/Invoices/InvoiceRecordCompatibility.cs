// Preserves compatibility for invoice record APIs.

namespace EInvoice.SDK.Invoices;

// Keep constructors and deconstruction available to clients compiled against the original records.
public sealed partial record InvoiceParty
{
    public string? TaxRegistrationId
    {
        get; init;
    }
    public string? TaxRegistrationScheme
    {
        get; init;
    }
    public IReadOnlyList<InvoiceIdentifier> AdditionalIdentifiers { get; init; } = Array.Empty<InvoiceIdentifier>();
    public InvoiceParty(
        string? Name,
        string? EndpointId,
        string? EndpointScheme,
        string? VatId,
        string? CountryCode)
        : this(Name, EndpointId, EndpointScheme, VatId, CountryCode, Street: null) { }

    public void Deconstruct(
        out string? Name,
        out string? EndpointId,
        out string? EndpointScheme,
        out string? VatId,
        out string? CountryCode)
    {
        Name = this.Name;
        EndpointId = this.EndpointId;
        EndpointScheme = this.EndpointScheme;
        VatId = this.VatId;
        CountryCode = this.CountryCode;
    }
}

public sealed partial record InvoiceLine
{
    public IReadOnlyList<InvoiceItemAttribute> Attributes { get; init; } = Array.Empty<InvoiceItemAttribute>();
    public decimal? GrossUnitPrice
    {
        get; init;
    }
    public decimal? PriceDiscountAmount
    {
        get; init;
    }
    public string? InvoicedObjectId
    {
        get; init;
    }
    public string? InvoicedObjectScheme
    {
        get; init;
    }
    public InvoiceLine(
        string? Id,
        string? Description,
        decimal? Quantity,
        string? UnitCode,
        decimal? UnitPrice,
        decimal? NetAmount,
        string? TaxCategoryCode,
        decimal? TaxPercent,
        string? TaxSchemeCode)
        : this(Id, Description, Quantity, UnitCode, UnitPrice, NetAmount, TaxCategoryCode, TaxPercent, TaxSchemeCode, Adjustments: null) { }

    public void Deconstruct(
        out string? Id,
        out string? Description,
        out decimal? Quantity,
        out string? UnitCode,
        out decimal? UnitPrice,
        out decimal? NetAmount,
        out string? TaxCategoryCode,
        out decimal? TaxPercent,
        out string? TaxSchemeCode)
    {
        Id = this.Id;
        Description = this.Description;
        Quantity = this.Quantity;
        UnitCode = this.UnitCode;
        UnitPrice = this.UnitPrice;
        NetAmount = this.NetAmount;
        TaxCategoryCode = this.TaxCategoryCode;
        TaxPercent = this.TaxPercent;
        TaxSchemeCode = this.TaxSchemeCode;
    }
}

public sealed partial record InvoiceTaxSubtotal
{
    public InvoiceTaxSubtotal(
        string? CategoryCode,
        decimal? Percent,
        decimal? TaxableAmount,
        decimal? TaxAmount,
        string? TaxSchemeCode)
        : this(CategoryCode, Percent, TaxableAmount, TaxAmount, TaxSchemeCode, ExemptionReasonCode: null) { }

    public void Deconstruct(
        out string? CategoryCode,
        out decimal? Percent,
        out decimal? TaxableAmount,
        out decimal? TaxAmount,
        out string? TaxSchemeCode)
    {
        CategoryCode = this.CategoryCode;
        Percent = this.Percent;
        TaxableAmount = this.TaxableAmount;
        TaxAmount = this.TaxAmount;
        TaxSchemeCode = this.TaxSchemeCode;
    }
}
