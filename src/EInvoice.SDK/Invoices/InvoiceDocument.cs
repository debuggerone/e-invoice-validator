// Defines the invoice document model and related values.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

/// <summary>
/// A deliberately syntax-neutral subset of an invoice. Values that the model does not
/// represent are reported by <see cref="InvoiceXml.Read"/> and must not be silently
/// discarded by a conversion.
/// </summary>
public sealed record InvoiceDocument
{
    public InvoiceSyntax Syntax
    {
        get; init;
    }
    public string? CustomizationId
    {
        get; init;
    }
    public string? ProcessId
    {
        get; init;
    }
    public string? Id
    {
        get; init;
    }
    public bool? IsCopy
    {
        get; init;
    }
    public bool? IsTest
    {
        get; init;
    }
    public DateOnly? IssueDate
    {
        get; init;
    }
    public DateOnly? DueDate
    {
        get; init;
    }
    public DateOnly? DeliveryDate
    {
        get; init;
    }
    public DateOnly? TaxPointDate
    {
        get; init;
    }
    /// <summary>BT-8 semantic code in UNTDID 2005 (3, 35 or 432).</summary>
    public string? TaxPointDateCode
    {
        get; init;
    }
    public DateOnly? PeriodStart
    {
        get; init;
    }
    public DateOnly? PeriodEnd
    {
        get; init;
    }
    public string? TypeCode
    {
        get; init;
    }
    public string? CurrencyCode
    {
        get; init;
    }
    public string? TaxAccountingCurrencyCode
    {
        get; init;
    }
    public decimal? TaxAccountingAmount
    {
        get; init;
    }
    public string? BuyerReference
    {
        get; init;
    }
    public string? BuyerAccountingReference
    {
        get; init;
    }
    public string? ProjectReference
    {
        get; init;
    }
    public string? ProjectName
    {
        get; init;
    }
    public string? TenderReference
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
    public string? PurchaseOrderReference
    {
        get; init;
    }
    public string? SalesOrderReference
    {
        get; init;
    }
    public string? ContractReference
    {
        get; init;
    }
    public string? DespatchAdviceReference
    {
        get; init;
    }
    public string? ReceivingAdviceReference
    {
        get; init;
    }
    public string? ReferencedInvoiceId
    {
        get; init;
    }
    public DateOnly? ReferencedInvoiceDate
    {
        get; init;
    }
    /// <summary>Preceding invoices after the first entry represented by ReferencedInvoiceId/Date.</summary>
    public IReadOnlyList<InvoiceReference> AdditionalInvoiceReferences { get; init; } = Array.Empty<InvoiceReference>();
    public string? Note
    {
        get; init;
    }
    public string? NoteSubjectCode
    {
        get; init;
    }
    /// <summary>Additional unqualified header notes after Note, in document order.</summary>
    public IReadOnlyList<string> AdditionalNotes { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string?> AdditionalNoteSubjectCodes { get; init; } = Array.Empty<string?>();
    public IReadOnlyList<InvoiceSupportingDocument> SupportingDocuments { get; init; } = Array.Empty<InvoiceSupportingDocument>();
    /// <summary>Unmodeled CII EXTENDED nodes and attributes with their structural locations.</summary>
    public IReadOnlyList<InvoiceExtension> Extensions { get; init; } = Array.Empty<InvoiceExtension>();
    public InvoiceParty? Seller
    {
        get; init;
    }
    public InvoiceParty? Buyer
    {
        get; init;
    }
    public InvoicePayee? Payee
    {
        get; init;
    }
    public InvoiceTaxRepresentative? TaxRepresentative
    {
        get; init;
    }
    public InvoiceDelivery? Delivery
    {
        get; init;
    }
    public InvoicePayment? Payment
    {
        get; init;
    }
    public string? PaymentAccountName
    {
        get; init;
    }
    public bool PaymentAccountIsProprietary
    {
        get; init;
    }
    public string? PaymentMeansText
    {
        get; init;
    }
    public IReadOnlyList<InvoiceAdditionalPayment> AdditionalPayments { get; init; } = Array.Empty<InvoiceAdditionalPayment>();
    public InvoicePaymentCard? PaymentCard
    {
        get; init;
    }
    public InvoiceDirectDebit? DirectDebit
    {
        get; init;
    }
    public string? CreditorIdentifier
    {
        get; init;
    }
    public CreditorParty? CreditorIdentifierParty
    {
        get; init;
    }
    public string? PaymentReference
    {
        get; init;
    }
    public string? PaymentTerms
    {
        get; init;
    }
    public IReadOnlyList<InvoiceLine> Lines { get; init; } = Array.Empty<InvoiceLine>();
    public IReadOnlyList<InvoiceAdjustment> Adjustments { get; init; } = Array.Empty<InvoiceAdjustment>();
    public IReadOnlyList<InvoiceTaxSubtotal> TaxSubtotals { get; init; } = Array.Empty<InvoiceTaxSubtotal>();
    public InvoiceTotals? Totals
    {
        get; init;
    }
}

[method: System.Text.Json.Serialization.JsonConstructor]
public sealed partial record InvoiceParty(
    string? Name,
    string? EndpointId = null,
    string? EndpointScheme = null,
    string? VatId = null,
    string? CountryCode = null,
    string? Street = null,
    string? AdditionalStreet = null,
    string? City = null,
    string? PostalCode = null,
    string? Region = null,
    string? CompanyId = null,
    string? CompanyScheme = null,
    string? ContactName = null,
    string? ContactTelephone = null,
    string? ContactEmail = null,
    string? ThirdAddressLine = null,
    string? PartyGlobalId = null,
    string? PartyGlobalScheme = null,
    string? TradingName = null,
    string? LegalInformation = null,
    string? PartyLocalId = null);

public sealed record InvoicePayment(string? MeansCode, string? AccountId, string? FinancialInstitutionId);
public sealed record InvoiceIdentifier(string? Value, string? Scheme);
public sealed record InvoicePaymentCard(string? PrimaryAccountNumber, string? HolderName);
public sealed record InvoiceAdditionalPayment(InvoicePayment? Payment, string? AccountName, InvoicePaymentCard? Card, string? DebitedAccountId)
{
    public string? Information
    {
        get; init;
    }
    public string? PaymentReference
    {
        get; init;
    }
    public string? MandateId
    {
        get; init;
    }
    public bool AccountIsProprietary
    {
        get; init;
    }
    public bool DebitedAccountIsProprietary
    {
        get; init;
    }
}
public sealed record InvoiceDirectDebit(string? MandateId, string? DebitedAccountId)
{
    public bool AccountIsProprietary
    {
        get; init;
    }
}
public enum CreditorParty
{
    Seller, Payee
}
public sealed record InvoicePayee(string? Name, string? Id, string? IdScheme, string? LegalRegistrationId, string? LegalRegistrationScheme);
public sealed record InvoicePostalAddress(string? Street, string? AdditionalStreet, string? ThirdAddressLine, string? City, string? PostalCode, string? Region, string? CountryCode);
public sealed record InvoiceDelivery(string? Name, string? LocationId, string? LocationScheme, InvoicePostalAddress? Address);
public sealed record InvoiceTaxRepresentative(string? Name, string? VatId, InvoicePostalAddress? Address);

public sealed record InvoiceReference(string? Id, DateOnly? IssueDate);

/// <summary>EN 16931 BG-24; locations are identifiers and are never fetched by the SDK.</summary>
public sealed record InvoiceSupportingDocument(string? Id, string? Description, string? Uri, byte[]? Content, string? MimeType, string? FileName);

public sealed record InvoiceExtensionAttribute(string NamespaceUri, string LocalName, string Value);
public sealed record InvoiceExtensionContent(string? Text, InvoiceExtensionNode? Node);
public sealed record InvoiceExtensionNode(string NamespaceUri, string LocalName,
    IReadOnlyList<InvoiceExtensionAttribute> Attributes, IReadOnlyList<InvoiceExtensionContent> Content);
/// <summary>One unmodeled child at its zero-based element position, or one attribute on the addressed element.</summary>
public sealed record InvoiceExtension(string SourcePath, string ParentPath, int Position,
    InvoiceExtensionNode? Node, InvoiceExtensionAttribute? Attribute)
{
    /// <summary>Identity of relevant source ancestors, used to reject an extension placed on a different business object.</summary>
    public string? ParentSignature
    {
        get; init;
    }
    /// <summary>Expanded sibling names in source order, used to retain the parent's XML sequence.</summary>
    public IReadOnlyList<string>? ParentElementOrder
    {
        get; init;
    }
}

public sealed record InvoiceAdjustment(bool? IsCharge, decimal? Amount, decimal? BaseAmount, decimal? Percent,
    string? ReasonCode, string? Reason, string? TaxCategoryCode, decimal? TaxPercent, string? TaxSchemeCode);

public sealed record InvoiceItemClassification(string? Code, string? Scheme, string? SchemeVersion);
public sealed record InvoiceItemAttribute(string? Name, string? Value);

[method: System.Text.Json.Serialization.JsonConstructor]
public sealed partial record InvoiceLine(
    string? Id,
    string? Description,
    decimal? Quantity,
    string? UnitCode,
    decimal? UnitPrice,
    decimal? NetAmount,
    string? TaxCategoryCode,
    decimal? TaxPercent,
    string? TaxSchemeCode = null,
    IReadOnlyList<InvoiceAdjustment>? Adjustments = null,
    decimal? PriceBaseQuantity = null,
    string? PriceBaseUnitCode = null,
    string? ItemDetail = null,
    string? SellerItemId = null,
    string? BuyerItemId = null,
    string? StandardItemId = null,
    string? StandardItemScheme = null,
    string? PurchaseOrderLineId = null,
    string? LineNote = null,
    string? OriginCountryCode = null,
    IReadOnlyList<InvoiceItemClassification>? Classifications = null,
    string? BuyerAccountingReference = null,
    DateOnly? PeriodStart = null,
    DateOnly? PeriodEnd = null);

[method: System.Text.Json.Serialization.JsonConstructor]
public sealed partial record InvoiceTaxSubtotal(string? CategoryCode, decimal? Percent, decimal? TaxableAmount, decimal? TaxAmount,
    string? TaxSchemeCode = null, string? ExemptionReasonCode = null, string? ExemptionReason = null);

public sealed partial record InvoiceLine
{
    public bool HasSeparateGrossPriceBase
    {
        get; init;
    }
    public decimal? GrossPriceBaseQuantity
    {
        get; init;
    }
    public string? GrossPriceBaseUnitCode
    {
        get; init;
    }
    public bool SuppressNetPriceBase
    {
        get; init;
    }
}

public sealed partial record InvoiceTaxSubtotal
{
    public bool HasIndividualTaxPoint
    {
        get; init;
    }
    public DateOnly? TaxPointDate
    {
        get; init;
    }
    public string? TaxPointDateCode
    {
        get; init;
    }
}

public sealed record InvoiceTotals(
    decimal? LineExtensionAmount,
    decimal? TaxExclusiveAmount,
    decimal? TaxAmount,
    decimal? TaxInclusiveAmount,
    decimal? AllowanceTotalAmount,
    decimal? ChargeTotalAmount,
    decimal? PrepaidAmount,
    decimal? PayableRoundingAmount,
    decimal? PayableAmount);

public sealed record InvoiceReadResult(
    InvoiceDocument? Document,
    IReadOnlyList<string> UnsupportedPaths,
    IReadOnlyList<Issue> Issues)
{
    public bool Succeeded => Document is not null && Issues.Count == 0;
}
