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

/// <summary>Reads and writes the invoice fields currently represented by the public SDK model.</summary>
public static class InvoiceXml
{
    private const int MaxBytes = 40_000_000;
    private const long MaxCharacters = 20_000_000;
    private const int MaxSupportingDocumentBytes = 5_000_000;
    private const int MaxSupportingDocumentTotalBytes = 10_000_000;
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace InvoiceNs = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
    private static readonly XNamespace CreditNoteNs = "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2";
    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
    private static readonly XNamespace Qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";

    public static InvoiceReadResult Read(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > MaxBytes)
            return Failure("Invoice XML exceeds the byte limit.");

        try
        {
            using var stream = new MemoryStream(xml, writable: false);
            {
                using var reader = XmlReader.Create(stream, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    MaxCharactersInDocument = MaxCharacters,
                    MaxCharactersFromEntities = 0,
                    IgnoreComments = true,
                    IgnoreProcessingInstructions = true
                });
                while (reader.Read())
                {
                    if (reader.Depth > 128)
                        return Failure("Invoice XML nesting exceeds the depth limit.");
                }
            }
            stream.Position = 0;
            using var safeReader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxCharacters,
                MaxCharactersFromEntities = 0
            });
            var root = XDocument.Load(safeReader, LoadOptions.None).Root;
            if (root is null)
                return Failure("Invoice XML has no document element.");
            if (root.Name == InvoiceNs + "Invoice")
                return ReadUbl(root, InvoiceSyntax.UblInvoice);
            if (root.Name == CreditNoteNs + "CreditNote")
                return ReadUbl(root, InvoiceSyntax.UblCreditNote);
            if (root.Name == Rsm + "CrossIndustryInvoice")
                return ReadCii(root);
            return Failure("Unsupported invoice syntax or root element.");
        }
        catch (XmlException ex)
        {
            return Failure("Malformed or unsafe invoice XML: " + ex.Message);
        }
        catch (FormatException ex)
        {
            return Failure("Invalid invoice value: " + ex.Message);
        }
        catch (OverflowException ex)
        {
            return Failure("Invoice value exceeds the supported numeric range: " + ex.Message);
        }
    }

    public static byte[] Write(InvoiceDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Extensions is null || document.Extensions.Any(x => x is null))
            throw new ArgumentException("Extensions must not be null.", nameof(document));
        if (document.Extensions.Count > 0 && (document.Syntax != InvoiceSyntax.CrossIndustryInvoice || !IsExtendedProfile(document.CustomizationId)))
            throw new ArgumentException("Structured extensions require the CII EXTENDED profile.", nameof(document));
        if (document.IsTest is not null && document.Syntax != InvoiceSyntax.CrossIndustryInvoice)
            throw new ArgumentException("UBL has no modeled equivalent for the CII test indicator.", nameof(document));
        if (document.TaxSubtotals.Any(x => x.HasIndividualTaxPoint && x.TaxPointDateCode is not (null or "3" or "35" or "432")))
            throw new ArgumentException("Unsupported individual tax point date code.", nameof(document));
        if (document.Syntax != InvoiceSyntax.CrossIndustryInvoice &&
            (document.TaxSubtotals.Any(x => x.HasIndividualTaxPoint && (x.TaxPointDate != document.TaxPointDate || x.TaxPointDateCode != document.TaxPointDateCode)) ||
             document.Lines.Any(x => x.HasSeparateGrossPriceBase && (x.GrossPriceBaseQuantity != x.PriceBaseQuantity || x.GrossPriceBaseUnitCode != x.PriceBaseUnitCode))))
            throw new ArgumentException("UBL cannot represent different tax points or gross price bases.", nameof(document));
        ValidateSupportingDocuments(document.SupportingDocuments);
        if (document.AdditionalPayments is null || document.AdditionalPayments.Any(x => x is null))
            throw new ArgumentException("Additional payment instructions must not be null.", nameof(document));
        if ((document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) &&
            (document.PaymentAccountIsProprietary || document.DirectDebit?.AccountIsProprietary == true || document.AdditionalPayments.Any(x => x.AccountIsProprietary || x.DebitedAccountIsProprietary)))
            throw new ArgumentException("UBL does not preserve the proprietary-account distinction.", nameof(document));
        if (document.Syntax == InvoiceSyntax.CrossIndustryInvoice && document.CreditorIdentifierParty is not null)
            throw new ArgumentException("CII does not preserve the creditor's UBL party placement.", nameof(document));
        if ((document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && document.ProjectName is not null)
            throw new ArgumentException("UBL does not preserve a separate project name.", nameof(document));
        if (document.InvoicedObjectScheme is not null && document.InvoicedObjectId is null)
            throw new ArgumentException("An invoiced object scheme requires an identifier.", nameof(document));
        if (document.Lines.Any(line => line.InvoicedObjectScheme is not null && line.InvoicedObjectId is null))
            throw new ArgumentException("A line invoiced object scheme requires an identifier.", nameof(document));
        foreach (var line in document.Lines)
        {
            if (line.Quantity is null && line.UnitCode is not null)
                throw new ArgumentException("A line unit code requires a quantity.", nameof(document));
            if (line.PriceBaseQuantity is null && line.PriceBaseUnitCode is not null)
                throw new ArgumentException("A price base unit requires a price base quantity.", nameof(document));
            if (line.StandardItemId is null && line.StandardItemScheme is not null)
                throw new ArgumentException("A standard item scheme requires an identifier.", nameof(document));
            if (line.TaxCategoryCode is null && (line.TaxPercent is not null || line.TaxSchemeCode is not null))
                throw new ArgumentException("Line tax rate and scheme require a tax category.", nameof(document));
        }
        foreach (var party in new[] { document.Seller, document.Buyer }.OfType<InvoiceParty>())
        {
            if (party.AdditionalIdentifiers is null || party.AdditionalIdentifiers.Any(x => x is null || x.Value is null || x.Scheme == "SEPA"))
                throw new ArgumentException("Additional party identifiers require values and may not use the SEPA creditor scheme.", nameof(document));
            if (party.AdditionalIdentifiers.Any(x => x.Scheme is null) && party.PartyLocalId is null ||
                party.AdditionalIdentifiers.Any(x => x.Scheme is not null) && party.PartyGlobalId is null)
                throw new ArgumentException("Additional identifiers require the first identifier of the same kind.", nameof(document));
            if (party.TaxRegistrationId is null && party.TaxRegistrationScheme is not null)
                throw new ArgumentException("A tax registration scheme requires an identifier.", nameof(document));
            if (party.TaxRegistrationScheme == "VAT")
                throw new ArgumentException("The non-VAT registration must not use the VAT tax scheme.", nameof(document));
            if (document.Syntax == InvoiceSyntax.CrossIndustryInvoice && party.TaxRegistrationScheme is not (null or "FC"))
                throw new ArgumentException("CII tax registration scheme must be FC.", nameof(document));
            if (party.EndpointId is null && party.EndpointScheme is not null || party.CompanyId is null && party.CompanyScheme is not null || party.PartyGlobalId is null && party.PartyGlobalScheme is not null)
                throw new ArgumentException("A party identifier scheme requires its identifier.", nameof(document));
        }
        if (document.Payee is { } payee && (payee.Id is null && payee.IdScheme is not null || payee.LegalRegistrationId is null && payee.LegalRegistrationScheme is not null))
            throw new ArgumentException("A payee identifier scheme requires its identifier.", nameof(document));
        if (document.Delivery is { LocationId: null, LocationScheme: not null })
            throw new ArgumentException("A delivery location scheme requires an identifier.", nameof(document));
        if (document.PaymentAccountIsProprietary && document.Payment?.AccountId is null)
            throw new ArgumentException("A proprietary-account flag requires an account identifier.", nameof(document));
        if (document.DirectDebit is { AccountIsProprietary: true, DebitedAccountId: null })
            throw new ArgumentException("A proprietary debit-account flag requires an account identifier.", nameof(document));
        if ((document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && document.Lines.Any(line => line.GrossUnitPrice is not null && line.PriceDiscountAmount is null))
            throw new ArgumentException("A UBL price allowance requires a discount amount to carry the gross price.", nameof(document));
        if (document.TaxPointDateCode is not (null or "3" or "35" or "432"))
            throw new ArgumentException("Unsupported tax point date code.", nameof(document));
        if (document.Syntax == InvoiceSyntax.CrossIndustryInvoice && (document.TaxPointDate is not null || document.TaxPointDateCode is not null) && document.TaxSubtotals.Count == 0)
            throw new ArgumentException("CII tax point data requires a tax subtotal.", nameof(document));
        if (document.AdditionalPayments.Count > 0 && document.Payment is null && document.PaymentAccountName is null && document.PaymentMeansText is null && document.PaymentCard is null && document.DirectDebit?.DebitedAccountId is null && !(document.Syntax == InvoiceSyntax.UblCreditNote && document.DueDate is not null))
            throw new ArgumentException("Additional payment instructions require a first modeled payment instruction.", nameof(document));
        if (document.AdditionalInvoiceReferences is null || document.AdditionalInvoiceReferences.Any(x => x is null))
            throw new ArgumentException("Additional invoice references must not be null.", nameof(document));
        if (document.AdditionalNotes is null || document.AdditionalNotes.Any(x => x is null))
            throw new ArgumentException("Additional notes must not be null.", nameof(document));
        if (document.AdditionalNoteSubjectCodes is null || (document.AdditionalNoteSubjectCodes.Count != 0 && document.AdditionalNoteSubjectCodes.Count != document.AdditionalNotes.Count))
            throw new ArgumentException("Additional note subject codes must be empty or aligned with additional notes.", nameof(document));
        if (document.Note is null && document.NoteSubjectCode is not null)
            throw new ArgumentException("A note subject code requires a note.", nameof(document));
        foreach (var code in new[] { document.NoteSubjectCode }.Concat(document.AdditionalNoteSubjectCodes))
            if (code is not null && (code.Length != 3 || !code.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9')))
                throw new ArgumentException("A note subject code must consist of three uppercase ASCII letters or digits.", nameof(document));
        if (document.AdditionalNotes.Count != 0 && document.Note is null)
            throw new ArgumentException("Additional notes require a first header note.", nameof(document));
        if (document.AdditionalInvoiceReferences.Count != 0 && document.ReferencedInvoiceId is null && document.ReferencedInvoiceDate is null)
            throw new ArgumentException("Additional invoice references require a first preceding invoice reference.", nameof(document));
        if (document.TaxAccountingAmount is not null && (string.IsNullOrWhiteSpace(document.TaxAccountingCurrencyCode) || document.Totals is null ||
            string.Equals(document.TaxAccountingCurrencyCode, document.CurrencyCode, StringComparison.Ordinal)))
            throw new ArgumentException("Tax accounting amount requires a distinct accounting currency and invoice totals.", nameof(document));
        var root = document.Syntax switch
        {
            InvoiceSyntax.UblInvoice => WriteUbl(document, InvoiceNs, "Invoice"),
            InvoiceSyntax.UblCreditNote => WriteUbl(document, CreditNoteNs, "CreditNote"),
            InvoiceSyntax.CrossIndustryInvoice => WriteCii(document),
            _ => throw new ArgumentOutOfRangeException(nameof(document), "Unsupported invoice syntax.")
        };
        if (document.Extensions.Count > 0)
            ApplyCiiExtensions(root, document.Extensions);
        return System.Text.Encoding.UTF8.GetBytes(new XDocument(new XDeclaration("1.0", "utf-8", null), root)
            .ToString(SaveOptions.DisableFormatting));
    }

    private static InvoiceReadResult ReadUbl(XElement root, InvoiceSyntax syntax)
    {
        var unsupported = new List<string>();
        CollectUblLosses(root, syntax, unsupported, "/" + root.Name.LocalName, Text(root.Element(Cbc + "DocumentCurrencyCode")));

        var parties = ReadUblParties(root);
        var linesName = syntax == InvoiceSyntax.UblInvoice ? Cac + "InvoiceLine" : Cac + "CreditNoteLine";
        var lines = root.Elements(linesName).Select(ReadUblLine).ToArray();
        var documentCurrency = Text(root.Element(Cbc + "DocumentCurrencyCode"));
        var taxCurrency = Text(root.Element(Cbc + "TaxCurrencyCode"));
        var taxTotals = root.Elements(Cac + "TaxTotal").ToArray();
        var taxTotal = taxTotals.FirstOrDefault(x => IsAmountCurrency(x.Element(Cbc + "TaxAmount"), documentCurrency, allowMissing: true));
        var accountingTaxTotal = taxCurrency is null || taxCurrency == documentCurrency ? null : taxTotals.FirstOrDefault(x => IsAmountCurrency(x.Element(Cbc + "TaxAmount"), taxCurrency, allowMissing: false));
        var tax = taxTotal?.Elements(Cac + "TaxSubtotal").Select(ReadUblTax).ToArray() ?? Array.Empty<InvoiceTaxSubtotal>();
        var totals = root.Element(Cac + "LegalMonetaryTotal");
        var taxAmount = Amount(taxTotal?.Element(Cbc + "TaxAmount"));
        var doc = new InvoiceDocument
        {
            Syntax = syntax,
            CustomizationId = Text(root.Element(Cbc + "CustomizationID")),
            ProcessId = Text(root.Element(Cbc + "ProfileID")),
            Id = Text(root.Element(Cbc + "ID")),
            IsCopy = Bool(root.Element(Cbc + "CopyIndicator")),
            IssueDate = Date(root.Element(Cbc + "IssueDate")),
            TaxPointDate = Date(root.Element(Cbc + "TaxPointDate")),
            TaxPointDateCode = Text(root.Element(Cac + "InvoicePeriod")?.Element(Cbc + "DescriptionCode")),
            DueDate = syntax == InvoiceSyntax.UblCreditNote ? Date(root.Elements(Cac + "PaymentMeans").Select(x => x.Element(Cbc + "PaymentDueDate")).FirstOrDefault(x => x is not null)) : Date(root.Element(Cbc + "DueDate")),
            DeliveryDate = Date(root.Element(Cac + "Delivery")?.Element(Cbc + "ActualDeliveryDate")),
            PeriodStart = Date(root.Element(Cac + "InvoicePeriod")?.Element(Cbc + "StartDate")),
            PeriodEnd = Date(root.Element(Cac + "InvoicePeriod")?.Element(Cbc + "EndDate")),
            TypeCode = Text(root.Element(Cbc + (syntax == InvoiceSyntax.UblInvoice ? "InvoiceTypeCode" : "CreditNoteTypeCode"))),
            CurrencyCode = Text(root.Element(Cbc + "DocumentCurrencyCode")),
            TaxAccountingCurrencyCode = taxCurrency,
            TaxAccountingAmount = Amount(accountingTaxTotal?.Element(Cbc + "TaxAmount")),
            BuyerReference = Text(root.Element(Cbc + "BuyerReference")),
            BuyerAccountingReference = Text(root.Element(Cbc + "AccountingCost")),
            ProjectReference = Text(root.Element(Cac + "ProjectReference")?.Element(Cbc + "ID")) ?? Text(root.Elements(Cac + "AdditionalDocumentReference").FirstOrDefault(x => Text(x.Element(Cbc + "DocumentTypeCode")) == "50")?.Element(Cbc + "ID")),
            TenderReference = Text(root.Element(Cac + "OriginatorDocumentReference")?.Element(Cbc + "ID")),
            InvoicedObjectId = Text(root.Elements(Cac + "AdditionalDocumentReference").FirstOrDefault(x => Text(x.Element(Cbc + "DocumentTypeCode")) == "130")?.Element(Cbc + "ID")),
            InvoicedObjectScheme = (string?)root.Elements(Cac + "AdditionalDocumentReference").FirstOrDefault(x => Text(x.Element(Cbc + "DocumentTypeCode")) == "130")?.Element(Cbc + "ID")?.Attribute("schemeID"),
            PurchaseOrderReference = Text(root.Element(Cac + "OrderReference")?.Element(Cbc + "ID")),
            SalesOrderReference = Text(root.Element(Cac + "OrderReference")?.Element(Cbc + "SalesOrderID")),
            ContractReference = Text(root.Element(Cac + "ContractDocumentReference")?.Element(Cbc + "ID")),
            DespatchAdviceReference = Text(root.Element(Cac + "DespatchDocumentReference")?.Element(Cbc + "ID")),
            ReceivingAdviceReference = Text(root.Element(Cac + "ReceiptDocumentReference")?.Element(Cbc + "ID")),
            ReferencedInvoiceId = Text(root.Element(Cac + "BillingReference")?.Element(Cac + "InvoiceDocumentReference")?.Element(Cbc + "ID")),
            ReferencedInvoiceDate = Date(root.Element(Cac + "BillingReference")?.Element(Cac + "InvoiceDocumentReference")?.Element(Cbc + "IssueDate")),
            AdditionalInvoiceReferences = root.Elements(Cac + "BillingReference").Skip(1).Select(x => new InvoiceReference(
                Text(x.Element(Cac + "InvoiceDocumentReference")?.Element(Cbc + "ID")),
                Date(x.Element(Cac + "InvoiceDocumentReference")?.Element(Cbc + "IssueDate")))).ToArray(),
            Note = RawText(root.Element(Cbc + "Note")),
            NoteSubjectCode = DecodeUblNote(RawText(root.Element(Cbc + "Note"))).Subject,
            AdditionalNotes = root.Elements(Cbc + "Note").Skip(1).Select(x => RawText(x) ?? "").ToArray(),
            AdditionalNoteSubjectCodes = NoteCodes(root.Elements(Cbc + "Note").Skip(1).Select(x => DecodeUblNote(RawText(x)).Subject)),
            SupportingDocuments = ReadUblSupportingDocuments(root),
            Seller = parties.Seller,
            Buyer = parties.Buyer,
            Payee = ReadUblPayee(root.Element(Cac + "PayeeParty")),
            TaxRepresentative = ReadUblTaxRepresentative(root.Element(Cac + "TaxRepresentativeParty")),
            Delivery = ReadUblDelivery(root.Element(Cac + "Delivery")),
            Payment = ReadUblPayment(root.Element(Cac + "PaymentMeans")),
            PaymentAccountName = Text(root.Element(Cac + "PaymentMeans")?.Element(Cac + "PayeeFinancialAccount")?.Element(Cbc + "Name")),
            PaymentMeansText = RawText(root.Element(Cac + "PaymentMeans")?.Element(Cbc + "InstructionNote")),
            AdditionalPayments = root.Elements(Cac + "PaymentMeans").Skip(1).Select(ReadUblAdditionalPayment).ToArray(),
            PaymentCard = ReadUblCard(root.Element(Cac + "PaymentMeans")?.Element(Cac + "CardAccount")),
            DirectDebit = ReadUblDebit(root.Element(Cac + "PaymentMeans")?.Element(Cac + "PaymentMandate")),
            CreditorIdentifier = UblCreditorId(root).Id,
            CreditorIdentifierParty = UblCreditorId(root).Party,
            PaymentReference = Text(root.Element(Cac + "PaymentMeans")?.Element(Cbc + "PaymentID")),
            PaymentTerms = Text(root.Element(Cac + "PaymentTerms")?.Element(Cbc + "Note")),
            Lines = lines,
            Adjustments = root.Elements(Cac + "AllowanceCharge").Select(ReadUblAdjustment).ToArray(),
            TaxSubtotals = tax,
            Totals = totals is null ? null : new InvoiceTotals(
                Amount(totals.Element(Cbc + "LineExtensionAmount")), Amount(totals.Element(Cbc + "TaxExclusiveAmount")), taxAmount,
                Amount(totals.Element(Cbc + "TaxInclusiveAmount")), Amount(totals.Element(Cbc + "AllowanceTotalAmount")),
                Amount(totals.Element(Cbc + "ChargeTotalAmount")), Amount(totals.Element(Cbc + "PrepaidAmount")),
                Amount(totals.Element(Cbc + "PayableRoundingAmount")), Amount(totals.Element(Cbc + "PayableAmount")))
        };
        return new(doc, unsupported, Array.Empty<Issue>());
    }

    private static (InvoiceParty? Seller, InvoiceParty? Buyer) ReadUblParties(XElement root) =>
        (ReadUblParty(root.Element(Cac + "AccountingSupplierParty")?.Element(Cac + "Party")),
         ReadUblParty(root.Element(Cac + "AccountingCustomerParty")?.Element(Cac + "Party")));

    private static InvoiceParty? ReadUblParty(XElement? party)
    {
        if (party is null)
            return null;
        var address = party.Element(Cac + "PostalAddress");
        return new InvoiceParty(
            Text(party.Element(Cac + "PartyLegalEntity")?.Element(Cbc + "RegistrationName")),
            Text(party.Element(Cbc + "EndpointID")), (string?)party.Element(Cbc + "EndpointID")?.Attribute("schemeID"),
            Text(party.Elements(Cac + "PartyTaxScheme").FirstOrDefault(x => Text(x.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")) == "VAT")?.Element(Cbc + "CompanyID")),
            Text(address?.Element(Cac + "Country")?.Element(Cbc + "IdentificationCode")),
            Text(address?.Element(Cbc + "StreetName")), Text(address?.Element(Cbc + "AdditionalStreetName")),
            Text(address?.Element(Cbc + "CityName")), Text(address?.Element(Cbc + "PostalZone")), Text(address?.Element(Cbc + "CountrySubentity")),
            Text(party.Element(Cac + "PartyLegalEntity")?.Element(Cbc + "CompanyID")), (string?)party.Element(Cac + "PartyLegalEntity")?.Element(Cbc + "CompanyID")?.Attribute("schemeID"),
            Text(party.Element(Cac + "Contact")?.Element(Cbc + "Name")), Text(party.Element(Cac + "Contact")?.Element(Cbc + "Telephone")), Text(party.Element(Cac + "Contact")?.Element(Cbc + "ElectronicMail")),
            Text(address?.Element(Cac + "AddressLine")?.Element(Cbc + "Line")),
            Text(party.Elements(Cac + "PartyIdentification").Select(x => x.Element(Cbc + "ID")).FirstOrDefault(x => x is not null && x.Attribute("schemeID") is not null && (string?)x.Attribute("schemeID") != "SEPA")),
            (string?)party.Elements(Cac + "PartyIdentification").Select(x => x.Element(Cbc + "ID")).FirstOrDefault(x => x is not null && x.Attribute("schemeID") is not null && (string?)x.Attribute("schemeID") != "SEPA")?.Attribute("schemeID"),
            Text(party.Element(Cac + "PartyName")?.Element(Cbc + "Name")), Text(party.Element(Cac + "PartyLegalEntity")?.Element(Cbc + "CompanyLegalForm")),
            Text(party.Elements(Cac + "PartyIdentification").Select(x => x.Element(Cbc + "ID")).FirstOrDefault(x => x is not null && x.Attribute("schemeID") is null)))
        {
            TaxRegistrationId = Text(party.Elements(Cac + "PartyTaxScheme").FirstOrDefault(x => Text(x.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")) is { } code && code != "VAT")?.Element(Cbc + "CompanyID")),
            TaxRegistrationScheme = Text(party.Elements(Cac + "PartyTaxScheme").FirstOrDefault(x => Text(x.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")) is { } code && code != "VAT")?.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")),
            AdditionalIdentifiers = ReadUblAdditionalIdentifiers(party)
        };
    }

    private static IReadOnlyList<InvoiceIdentifier> ReadUblAdditionalIdentifiers(XElement party)
    {
        var ids = party.Elements(Cac + "PartyIdentification").Select(x => x.Element(Cbc + "ID"))
            .Where(x => x is not null && (string?)x.Attribute("schemeID") != "SEPA").ToArray();
        return ids.Where(x => x!.Attribute("schemeID") is null).Skip(1).Concat(ids.Where(x => x!.Attribute("schemeID") is not null).Skip(1))
            .Select(x => new InvoiceIdentifier(Text(x), (string?)x?.Attribute("schemeID"))).ToArray();
    }

    private static IReadOnlyList<InvoiceIdentifier> ReadCiiAdditionalIdentifiers(XElement party) =>
        party.Elements(Ram + "ID").Skip(1).Select(x => new InvoiceIdentifier(Text(x), null))
            .Concat(party.Elements(Ram + "GlobalID").Skip(1).Select(x => new InvoiceIdentifier(Text(x), (string?)x.Attribute("schemeID")))).ToArray();

    private static InvoicePayee? ReadUblPayee(XElement? party)
    {
        if (party is null)
            return null;
        var id = party.Elements(Cac + "PartyIdentification").Select(x => x.Element(Cbc + "ID")).FirstOrDefault(x => x is not null && (string?)x.Attribute("schemeID") != "SEPA");
        var legal = party.Element(Cac + "PartyLegalEntity")?.Element(Cbc + "CompanyID");
        return new InvoicePayee(Text(party.Element(Cac + "PartyName")?.Element(Cbc + "Name")), Text(id), (string?)id?.Attribute("schemeID"), Text(legal), (string?)legal?.Attribute("schemeID"));
    }

    private static InvoiceDelivery? ReadUblDelivery(XElement? delivery)
    {
        var location = delivery?.Element(Cac + "DeliveryLocation");
        var party = delivery?.Element(Cac + "DeliveryParty");
        if (location is null && party is null)
            return null;
        var id = location?.Element(Cbc + "ID");
        return new InvoiceDelivery(Text(party?.Element(Cac + "PartyName")?.Element(Cbc + "Name")), Text(id), (string?)id?.Attribute("schemeID"), ReadUblAddress(location?.Element(Cac + "Address")));
    }

    private static InvoiceTaxRepresentative? ReadUblTaxRepresentative(XElement? party) => party is null ? null : new(
        Text(party.Element(Cac + "PartyName")?.Element(Cbc + "Name")), Text(party.Elements(Cac + "PartyTaxScheme").FirstOrDefault(x => Text(x.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")) == "VAT")?.Element(Cbc + "CompanyID")), ReadUblAddress(party.Element(Cac + "PostalAddress")));

    private static InvoiceTaxRepresentative? ReadCiiTaxRepresentative(XElement? party) => party is null ? null : new(
        Text(party.Element(Ram + "Name")), Text(party.Elements(Ram + "SpecifiedTaxRegistration").FirstOrDefault(x => (string?)x.Element(Ram + "ID")?.Attribute("schemeID") == "VA")?.Element(Ram + "ID")), ReadCiiAddress(party.Element(Ram + "PostalTradeAddress")));

    private static void AddUblTaxRepresentative(XElement root, InvoiceTaxRepresentative? representative)
    {
        if (representative is null)
            return;
        var node = new XElement(Cac + "TaxRepresentativeParty");
        if (representative.Name is not null)
            node.Add(new XElement(Cac + "PartyName", new XElement(Cbc + "Name", representative.Name)));
        if (representative.Address is not null)
            node.Add(UblAddress("PostalAddress", representative.Address));
        if (representative.VatId is not null)
            node.Add(new XElement(Cac + "PartyTaxScheme", new XElement(Cbc + "CompanyID", representative.VatId), new XElement(Cac + "TaxScheme", new XElement(Cbc + "ID", "VAT"))));
        root.Add(node);
    }

    private static XElement? CiiTaxRepresentative(InvoiceTaxRepresentative? representative)
    {
        if (representative is null)
            return null;
        var node = new XElement(Ram + "SellerTaxRepresentativeTradeParty");
        Add(node, Ram + "Name", representative.Name);
        if (representative.Address is not null)
            node.Add(CiiAddress(representative.Address));
        if (representative.VatId is not null)
            node.Add(new XElement(Ram + "SpecifiedTaxRegistration", new XElement(Ram + "ID", new XAttribute("schemeID", "VA"), representative.VatId)));
        return node;
    }

    private static InvoiceDelivery? ReadCiiDelivery(XElement? party)
    {
        if (party is null)
            return null;
        var id = party.Element(Ram + "GlobalID") ?? party.Element(Ram + "ID");
        return new InvoiceDelivery(Text(party.Element(Ram + "Name")), Text(id), (string?)id?.Attribute("schemeID"), ReadCiiAddress(party.Element(Ram + "PostalTradeAddress")));
    }

    private static InvoicePostalAddress? ReadUblAddress(XElement? address) => address is null ? null : new(
        Text(address.Element(Cbc + "StreetName")), Text(address.Element(Cbc + "AdditionalStreetName")), Text(address.Element(Cac + "AddressLine")?.Element(Cbc + "Line")),
        Text(address.Element(Cbc + "CityName")), Text(address.Element(Cbc + "PostalZone")), Text(address.Element(Cbc + "CountrySubentity")), Text(address.Element(Cac + "Country")?.Element(Cbc + "IdentificationCode")));

    private static InvoicePostalAddress? ReadCiiAddress(XElement? address) => address is null ? null : new(
        Text(address.Element(Ram + "LineOne")), Text(address.Element(Ram + "LineTwo")), Text(address.Element(Ram + "LineThree")),
        Text(address.Element(Ram + "CityName")), Text(address.Element(Ram + "PostcodeCode")), Text(address.Element(Ram + "CountrySubDivisionName")), Text(address.Element(Ram + "CountryID")));

    private static XElement UblAddress(string name, InvoicePostalAddress address)
    {
        var node = new XElement(Cac + name);
        Add(node, Cbc + "StreetName", address.Street);
        Add(node, Cbc + "AdditionalStreetName", address.AdditionalStreet);
        Add(node, Cbc + "CityName", address.City);
        Add(node, Cbc + "PostalZone", address.PostalCode);
        Add(node, Cbc + "CountrySubentity", address.Region);
        if (address.ThirdAddressLine is not null)
            node.Add(new XElement(Cac + "AddressLine", new XElement(Cbc + "Line", address.ThirdAddressLine)));
        if (address.CountryCode is not null)
            node.Add(new XElement(Cac + "Country", new XElement(Cbc + "IdentificationCode", address.CountryCode)));
        return node;
    }

    private static XElement CiiAddress(InvoicePostalAddress address)
    {
        var node = new XElement(Ram + "PostalTradeAddress");
        Add(node, Ram + "PostcodeCode", address.PostalCode);
        Add(node, Ram + "LineOne", address.Street);
        Add(node, Ram + "LineTwo", address.AdditionalStreet);
        Add(node, Ram + "LineThree", address.ThirdAddressLine);
        Add(node, Ram + "CityName", address.City);
        Add(node, Ram + "CountryID", address.CountryCode);
        Add(node, Ram + "CountrySubDivisionName", address.Region);
        return node;
    }

    private static void AddUblDelivery(XElement root, InvoiceDelivery? delivery, DateOnly? date)
    {
        if (delivery is null && date is null)
            return;
        var node = new XElement(Cac + "Delivery");
        Add(node, Cbc + "ActualDeliveryDate", date?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        if (delivery is not null && (delivery.LocationId is not null || delivery.Address is not null))
        {
            var location = new XElement(Cac + "DeliveryLocation");
            if (delivery.LocationId is not null)
            {
                var id = new XElement(Cbc + "ID", delivery.LocationId);
                if (delivery.LocationScheme is not null)
                    id.SetAttributeValue("schemeID", delivery.LocationScheme);
                location.Add(id);
            }
            if (delivery.Address is not null)
                location.Add(UblAddress("Address", delivery.Address));
            node.Add(location);
        }
        if (delivery?.Name is not null)
            node.Add(new XElement(Cac + "DeliveryParty", new XElement(Cac + "PartyName", new XElement(Cbc + "Name", delivery.Name))));
        root.Add(node);
    }

    private static XElement? CiiDelivery(InvoiceDelivery? delivery)
    {
        if (delivery is null)
            return null;
        var node = new XElement(Ram + "ShipToTradeParty");
        if (delivery.LocationId is not null)
        {
            var id = new XElement(Ram + (delivery.LocationScheme is null ? "ID" : "GlobalID"), delivery.LocationId);
            if (delivery.LocationScheme is not null)
                id.SetAttributeValue("schemeID", delivery.LocationScheme);
            node.Add(id);
        }
        Add(node, Ram + "Name", delivery.Name);
        if (delivery.Address is not null)
            node.Add(CiiAddress(delivery.Address));
        return node;
    }

    private static InvoicePayee? ReadCiiPayee(XElement? party)
    {
        if (party is null)
            return null;
        var id = party.Element(Ram + "GlobalID") ?? party.Element(Ram + "ID");
        var legal = party.Element(Ram + "SpecifiedLegalOrganization")?.Element(Ram + "ID");
        return new InvoicePayee(Text(party.Element(Ram + "Name")), Text(id), (string?)id?.Attribute("schemeID"), Text(legal), (string?)legal?.Attribute("schemeID"));
    }

    private static void AddUblPayee(XElement root, InvoicePayee? payee)
    {
        if (payee is null)
            return;
        var party = new XElement(Cac + "PayeeParty");
        if (payee.Id is not null)
        {
            var id = new XElement(Cbc + "ID", payee.Id);
            if (payee.IdScheme is not null)
                id.SetAttributeValue("schemeID", payee.IdScheme);
            party.Add(new XElement(Cac + "PartyIdentification", id));
        }
        if (payee.Name is not null)
            party.Add(new XElement(Cac + "PartyName", new XElement(Cbc + "Name", payee.Name)));
        if (payee.LegalRegistrationId is not null)
        {
            var id = new XElement(Cbc + "CompanyID", payee.LegalRegistrationId);
            if (payee.LegalRegistrationScheme is not null)
                id.SetAttributeValue("schemeID", payee.LegalRegistrationScheme);
            party.Add(new XElement(Cac + "PartyLegalEntity", id));
        }
        root.Add(party);
    }

    private static XElement? CiiPayee(InvoicePayee? payee)
    {
        if (payee is null)
            return null;
        var party = new XElement(Ram + "PayeeTradeParty");
        if (payee.Id is not null)
        {
            var id = new XElement(Ram + (payee.IdScheme is null ? "ID" : "GlobalID"), payee.Id);
            if (payee.IdScheme is not null)
                id.SetAttributeValue("schemeID", payee.IdScheme);
            party.Add(id);
        }
        Add(party, Ram + "Name", payee.Name);
        if (payee.LegalRegistrationId is not null)
        {
            var id = new XElement(Ram + "ID", payee.LegalRegistrationId);
            if (payee.LegalRegistrationScheme is not null)
                id.SetAttributeValue("schemeID", payee.LegalRegistrationScheme);
            party.Add(new XElement(Ram + "SpecifiedLegalOrganization", id));
        }
        return party;
    }

    private static InvoicePayment? ReadUblPayment(XElement? node)
    {
        if (node is null)
            return null;
        var account = node.Element(Cac + "PayeeFinancialAccount");
        var code = Text(node.Element(Cbc + "PaymentMeansCode"));
        var accountId = Text(account?.Element(Cbc + "ID"));
        var institution = Text(account?.Element(Cac + "FinancialInstitutionBranch")?.Element(Cbc + "ID"));
        return code is null && accountId is null && institution is null ? null : new InvoicePayment(code, accountId, institution);
    }

    private static InvoicePaymentCard? ReadUblCard(XElement? card) => card is null ? null : new(
        Text(card.Element(Cbc + "PrimaryAccountNumberID")), Text(card.Element(Cbc + "HolderName")));

    private static InvoicePaymentCard? ReadCiiCard(XElement? card) => card is null ? null : new(
        Text(card.Element(Ram + "ID")), Text(card.Element(Ram + "CardholderName")));

    private static InvoiceAdditionalPayment ReadUblAdditionalPayment(XElement node) => new InvoiceAdditionalPayment(ReadUblPayment(node),
        Text(node.Element(Cac + "PayeeFinancialAccount")?.Element(Cbc + "Name")), ReadUblCard(node.Element(Cac + "CardAccount")), Text(node.Element(Cac + "PaymentMandate")?.Element(Cac + "PayerFinancialAccount")?.Element(Cbc + "ID")))
    {
        Information = RawText(node.Element(Cbc + "InstructionNote")),
        PaymentReference = Text(node.Element(Cbc + "PaymentID")),
        MandateId = Text(node.Element(Cac + "PaymentMandate")?.Element(Cbc + "ID"))
    };

    private static InvoiceAdditionalPayment ReadCiiAdditionalPayment(XElement node) => new InvoiceAdditionalPayment(ReadCiiPayment(node),
        Text(node.Element(Ram + "PayeePartyCreditorFinancialAccount")?.Element(Ram + "AccountName")), ReadCiiCard(node.Element(Ram + "ApplicableTradeSettlementFinancialCard")),
        Text(node.Element(Ram + "PayerPartyDebtorFinancialAccount")?.Element(Ram + "IBANID")) ?? Text(node.Element(Ram + "PayerPartyDebtorFinancialAccount")?.Element(Ram + "ProprietaryID")))
    {
        Information = RawText(node.Element(Ram + "Information")),
        AccountIsProprietary = node.Element(Ram + "PayeePartyCreditorFinancialAccount")?.Element(Ram + "IBANID") is null && node.Element(Ram + "PayeePartyCreditorFinancialAccount")?.Element(Ram + "ProprietaryID") is not null,
        DebitedAccountIsProprietary = node.Element(Ram + "PayerPartyDebtorFinancialAccount")?.Element(Ram + "IBANID") is null && node.Element(Ram + "PayerPartyDebtorFinancialAccount")?.Element(Ram + "ProprietaryID") is not null
    };

    private static XElement UblAdditionalPayment(InvoiceAdditionalPayment entry)
    {
        var node = new XElement(Cac + "PaymentMeans");
        Add(node, Cbc + "PaymentMeansCode", entry.Payment?.MeansCode);
        Add(node, Cbc + "InstructionNote", entry.Information);
        Add(node, Cbc + "PaymentID", entry.PaymentReference);
        if (entry.Card is { } card)
        {
            if (string.IsNullOrEmpty(card.PrimaryAccountNumber) || card.PrimaryAccountNumber[0] is < '0' or > '9')
                throw new ArgumentException("A card account requires an initial network digit for UBL.");
            var cardNode = new XElement(Cac + "CardAccount", new XElement(Cbc + "PrimaryAccountNumberID", card.PrimaryAccountNumber), new XElement(Cbc + "NetworkID", card.PrimaryAccountNumber[..1]));
            Add(cardNode, Cbc + "HolderName", card.HolderName);
            node.Add(cardNode);
        }
        if (entry.Payment?.AccountId is not null || entry.AccountName is not null || entry.Payment?.FinancialInstitutionId is not null)
        {
            var account = new XElement(Cac + "PayeeFinancialAccount");
            Add(account, Cbc + "ID", entry.Payment?.AccountId);
            Add(account, Cbc + "Name", entry.AccountName);
            if (entry.Payment?.FinancialInstitutionId is { } institution)
                account.Add(new XElement(Cac + "FinancialInstitutionBranch", new XElement(Cbc + "ID", institution)));
            node.Add(account);
        }
        if (entry.MandateId is not null || entry.DebitedAccountId is not null)
        {
            var mandate = new XElement(Cac + "PaymentMandate");
            Add(mandate, Cbc + "ID", entry.MandateId);
            if (entry.DebitedAccountId is not null)
                mandate.Add(new XElement(Cac + "PayerFinancialAccount", new XElement(Cbc + "ID", entry.DebitedAccountId)));
            node.Add(mandate);
        }
        return node;
    }

    private static XElement CiiAdditionalPayment(InvoiceAdditionalPayment entry)
    {
        var node = new XElement(Ram + "SpecifiedTradeSettlementPaymentMeans");
        if (entry.PaymentReference is not null || entry.MandateId is not null)
            throw new ArgumentException("Additional payment reference or mandate has no separate CII mapping.");
        Add(node, Ram + "TypeCode", entry.Payment?.MeansCode);
        Add(node, Ram + "Information", entry.Information);
        if (entry.Card is { } card)
        {
            var cardNode = new XElement(Ram + "ApplicableTradeSettlementFinancialCard");
            Add(cardNode, Ram + "ID", card.PrimaryAccountNumber);
            Add(cardNode, Ram + "CardholderName", card.HolderName);
            node.Add(cardNode);
        }
        if (entry.DebitedAccountId is not null)
            node.Add(new XElement(Ram + "PayerPartyDebtorFinancialAccount", new XElement(Ram + (entry.DebitedAccountIsProprietary ? "ProprietaryID" : "IBANID"), entry.DebitedAccountId)));
        if (entry.Payment?.AccountId is not null || entry.AccountName is not null)
        {
            var account = new XElement(Ram + "PayeePartyCreditorFinancialAccount");
            if (!entry.AccountIsProprietary)
                Add(account, Ram + "IBANID", entry.Payment?.AccountId);
            Add(account, Ram + "AccountName", entry.AccountName);
            if (entry.AccountIsProprietary)
                Add(account, Ram + "ProprietaryID", entry.Payment?.AccountId);
            node.Add(account);
        }
        if (entry.Payment?.FinancialInstitutionId is { } institution)
            node.Add(new XElement(Ram + "PayeeSpecifiedCreditorFinancialInstitution", new XElement(Ram + "BICID", institution)));
        return node;
    }

    private static InvoiceDirectDebit? ReadUblDebit(XElement? mandate) => mandate is null ? null : new(
        Text(mandate.Element(Cbc + "ID")), Text(mandate.Element(Cac + "PayerFinancialAccount")?.Element(Cbc + "ID")));

    private static IEnumerable<(string? Id, CreditorParty Party)> UblCreditorIdentifiers(XElement root)
    {
        foreach (var id in root.Element(Cac + "AccountingSupplierParty")?.Element(Cac + "Party")?.Elements(Cac + "PartyIdentification").Select(x => x.Element(Cbc + "ID")).Where(x => (string?)x?.Attribute("schemeID") == "SEPA") ?? Enumerable.Empty<XElement?>())
            yield return (Text(id), CreditorParty.Seller);
        foreach (var id in root.Element(Cac + "PayeeParty")?.Elements(Cac + "PartyIdentification").Select(x => x.Element(Cbc + "ID")).Where(x => (string?)x?.Attribute("schemeID") == "SEPA") ?? Enumerable.Empty<XElement?>())
            yield return (Text(id), CreditorParty.Payee);
    }

    private static (string? Id, CreditorParty? Party) UblCreditorId(XElement root)
    {
        var matches = UblCreditorIdentifiers(root).ToArray();
        return matches.Length == 0 ? (null, null) : (matches[0].Id, matches[0].Party);
    }

    private static void AddUblCreditor(XElement root, string? identifier, CreditorParty? party)
    {
        if (identifier is null && party is null)
            return;
        if (identifier is null || party is null)
            throw new ArgumentException("UBL creditor identifier requires an explicit seller or payee.");
        var target = party == CreditorParty.Seller ? root.Element(Cac + "AccountingSupplierParty")?.Element(Cac + "Party") : root.Element(Cac + "PayeeParty");
        if (target is null)
            throw new ArgumentException("The selected UBL creditor party is missing.");
        var identification = new XElement(Cac + "PartyIdentification", new XElement(Cbc + "ID", new XAttribute("schemeID", "SEPA"), identifier));
        var previous = target.Elements(Cac + "PartyIdentification").LastOrDefault();
        if (previous is not null)
            previous.AddAfterSelf(identification);
        else if (target.Element(Cbc + "EndpointID") is { } endpoint)
            endpoint.AddAfterSelf(identification);
        else
            target.AddFirst(identification);
    }

    private static InvoiceDirectDebit? ReadCiiDebit(XElement? settlement)
    {
        var mandate = Text(settlement?.Element(Ram + "SpecifiedTradePaymentTerms")?.Element(Ram + "DirectDebitMandateID"));
        var accountNode = settlement?.Element(Ram + "SpecifiedTradeSettlementPaymentMeans")?.Element(Ram + "PayerPartyDebtorFinancialAccount");
        var account = Text(accountNode?.Element(Ram + "IBANID")) ?? Text(accountNode?.Element(Ram + "ProprietaryID"));
        return mandate is null && account is null ? null : new InvoiceDirectDebit(mandate, account) { AccountIsProprietary = accountNode?.Element(Ram + "IBANID") is null && accountNode?.Element(Ram + "ProprietaryID") is not null };
    }

    private static InvoiceAdjustment ReadUblAdjustment(XElement element)
    {
        var tax = element.Element(Cac + "TaxCategory");
        return new InvoiceAdjustment(Bool(element.Element(Cbc + "ChargeIndicator")), Amount(element.Element(Cbc + "Amount")),
            Amount(element.Element(Cbc + "BaseAmount")), Decimal(element.Element(Cbc + "MultiplierFactorNumeric")),
            Text(element.Element(Cbc + "AllowanceChargeReasonCode")), Text(element.Element(Cbc + "AllowanceChargeReason")),
            Text(tax?.Element(Cbc + "ID")), Decimal(tax?.Element(Cbc + "Percent")), Text(tax?.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")));
    }

    private static IReadOnlyList<InvoiceSupportingDocument> ReadUblSupportingDocuments(XElement root)
    {
        var documents = root.Elements(Cac + "AdditionalDocumentReference").Where(x => x.Element(Cbc + "DocumentTypeCode") is null).Select(x =>
        {
            var attachment = x.Element(Cac + "Attachment");
            var binary = attachment?.Element(Cbc + "EmbeddedDocumentBinaryObject");
            return new InvoiceSupportingDocument(Text(x.Element(Cbc + "ID")), RawText(x.Element(Cbc + "DocumentDescription")),
                Text(attachment?.Element(Cac + "ExternalReference")?.Element(Cbc + "URI")), DecodeSupportingDocument(binary),
                (string?)binary?.Attribute("mimeCode"), (string?)binary?.Attribute("filename"));
        }).ToArray();
        ValidateReadSupportingDocuments(documents);
        return documents;
    }

    private static (string? Content, string? Subject) DecodeUblNote(string? text)
    {
        if (text is { Length: >= 5 } && text[0] == '#' && text[4] == '#' && text.AsSpan(1, 3).ToString().All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9'))
            return (text[5..], text.Substring(1, 3));
        return (text, null);
    }

    private static IReadOnlyList<string?> NoteCodes(IEnumerable<string?> codes)
    {
        var result = codes.ToArray();
        return result.Any(x => x is not null) ? result : Array.Empty<string?>();
    }

    private static string? EncodeUblNote(string? text, string? subject)
    {
        if (text is null)
            return null;
        if (subject is null)
            return text;
        var parsed = DecodeUblNote(text);
        if (parsed.Subject is null)
            return "#" + subject + "#" + text;
        if (parsed.Subject != subject)
            throw new ArgumentException("The note prefix conflicts with its subject code.");
        return text;
    }

    private static string? EncodeLegacyNote(string? content, string? subject) => content is null ? null : subject is null ? content : "#" + subject + "#" + content;

    private static XElement CiiNote(string content, string? subject)
    {
        var parsed = DecodeUblNote(content);
        if (subject is not null && parsed.Subject is not null && parsed.Subject != subject)
            throw new ArgumentException("The note prefix conflicts with its subject code.");
        var text = subject is not null && parsed.Subject == subject ? parsed.Content : content;
        return new XElement(Ram + "IncludedNote", new XElement(Ram + "Content", text), subject is null ? null : new XElement(Ram + "SubjectCode", subject));
    }

    private static IReadOnlyList<InvoiceSupportingDocument> ReadCiiSupportingDocuments(XElement? agreement)
    {
        var documents = agreement?.Elements(Ram + "AdditionalReferencedDocument").Where(x => Text(x.Element(Ram + "TypeCode")) == "916").Select(x =>
        {
            var binary = x.Element(Ram + "AttachmentBinaryObject");
            return new InvoiceSupportingDocument(Text(x.Element(Ram + "IssuerAssignedID")), RawText(x.Element(Ram + "Name")),
                Text(x.Element(Ram + "URIID")), DecodeSupportingDocument(binary), (string?)binary?.Attribute("mimeCode"), (string?)binary?.Attribute("filename"));
        }).ToArray() ?? Array.Empty<InvoiceSupportingDocument>();
        ValidateReadSupportingDocuments(documents);
        return documents;
    }

    private static byte[]? DecodeSupportingDocument(XElement? element)
    {
        if (element is null)
            return null;
        var text = RawText(element)!;
        if (text.Length > 7_000_000)
            throw new FormatException("Supporting document base64 exceeds the character limit.");
        var bytes = Convert.FromBase64String(text);
        if (bytes.Length > MaxSupportingDocumentBytes)
            throw new FormatException("Supporting document exceeds the byte limit.");
        return bytes;
    }

    private static void ValidateReadSupportingDocuments(IReadOnlyList<InvoiceSupportingDocument> documents)
    {
        try
        {
            ValidateSupportingDocuments(documents);
        }
        catch (ArgumentException ex) { throw new FormatException(ex.Message, ex); }
    }

    private static void ValidateSupportingDocuments(IReadOnlyList<InvoiceSupportingDocument> documents)
    {
        if (documents is null || documents.Any(x => x is null))
            throw new ArgumentException("Supporting documents must not be null.");
        long total = 0;
        foreach (var doc in documents)
        {
            if (new[] { doc.Id, doc.Description, doc.Uri, doc.MimeType, doc.FileName }.Any(x => x?.Length > 4096))
                throw new ArgumentException("Supporting document field exceeds the character limit.");
            if (doc.Content is { } content)
            {
                if (content.Length > MaxSupportingDocumentBytes || (total += content.Length) > MaxSupportingDocumentTotalBytes)
                    throw new ArgumentException("Supporting documents exceed the byte limit.");
                if (string.IsNullOrWhiteSpace(doc.MimeType) || string.IsNullOrWhiteSpace(doc.FileName))
                    throw new ArgumentException("Embedded supporting documents require a MIME type and filename.");
            }
            else if (doc.MimeType is not null || doc.FileName is not null)
                throw new ArgumentException("MIME type and filename require embedded content.");
        }
    }

    private static InvoiceLine ReadUblLine(XElement line)
    {
        var quantity = line.Element(Cbc + (line.Name == Cac + "CreditNoteLine" ? "CreditedQuantity" : "InvoicedQuantity"));
        var tax = line.Element(Cac + "Item")?.Element(Cac + "ClassifiedTaxCategory");
        return new InvoiceLine(Text(line.Element(Cbc + "ID")), Text(line.Element(Cac + "Item")?.Element(Cbc + "Name")),
            Decimal(quantity), (string?)quantity?.Attribute("unitCode"), Amount(line.Element(Cac + "Price")?.Element(Cbc + "PriceAmount")),
            Amount(line.Element(Cbc + "LineExtensionAmount")), Text(tax?.Element(Cbc + "ID")), Decimal(tax?.Element(Cbc + "Percent")),
            Text(tax?.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")),
            line.Elements(Cac + "AllowanceCharge").Any() ? line.Elements(Cac + "AllowanceCharge").Select(ReadUblAdjustment).ToArray() : null,
            Decimal(line.Element(Cac + "Price")?.Element(Cbc + "BaseQuantity")),
            (string?)line.Element(Cac + "Price")?.Element(Cbc + "BaseQuantity")?.Attribute("unitCode"),
            Text(line.Element(Cac + "Item")?.Element(Cbc + "Description")),
            Text(line.Element(Cac + "Item")?.Element(Cac + "SellersItemIdentification")?.Element(Cbc + "ID")),
            Text(line.Element(Cac + "Item")?.Element(Cac + "BuyersItemIdentification")?.Element(Cbc + "ID")),
            Text(line.Element(Cac + "Item")?.Element(Cac + "StandardItemIdentification")?.Element(Cbc + "ID")),
            (string?)line.Element(Cac + "Item")?.Element(Cac + "StandardItemIdentification")?.Element(Cbc + "ID")?.Attribute("schemeID"),
            Text(line.Element(Cac + "OrderLineReference")?.Element(Cbc + "LineID")), Text(line.Element(Cbc + "Note")),
            Text(line.Element(Cac + "Item")?.Element(Cac + "OriginCountry")?.Element(Cbc + "IdentificationCode")),
            ReadUblClassifications(line.Element(Cac + "Item")), Text(line.Element(Cbc + "AccountingCost")),
            Date(line.Element(Cac + "InvoicePeriod")?.Element(Cbc + "StartDate")), Date(line.Element(Cac + "InvoicePeriod")?.Element(Cbc + "EndDate")))
        {
            Attributes = line.Element(Cac + "Item")?.Elements(Cac + "AdditionalItemProperty").Select(x => new InvoiceItemAttribute(RawText(x.Element(Cbc + "Name")), RawText(x.Element(Cbc + "Value")))).ToArray() ?? Array.Empty<InvoiceItemAttribute>(),
            GrossUnitPrice = Amount(line.Element(Cac + "Price")?.Element(Cac + "AllowanceCharge")?.Element(Cbc + "BaseAmount")),
            PriceDiscountAmount = Amount(line.Element(Cac + "Price")?.Element(Cac + "AllowanceCharge")?.Element(Cbc + "Amount")),
            InvoicedObjectId = Text(line.Elements(Cac + "DocumentReference").FirstOrDefault(x => Text(x.Element(Cbc + "DocumentTypeCode")) == "130")?.Element(Cbc + "ID")),
            InvoicedObjectScheme = (string?)line.Elements(Cac + "DocumentReference").FirstOrDefault(x => Text(x.Element(Cbc + "DocumentTypeCode")) == "130")?.Element(Cbc + "ID")?.Attribute("schemeID")
        };
    }

    private static IReadOnlyList<InvoiceItemClassification>? ReadUblClassifications(XElement? item)
    {
        var codes = item?.Elements(Cac + "CommodityClassification").Select(x => x.Element(Cbc + "ItemClassificationCode")).ToArray();
        return codes is { Length: > 0 } ? codes.Select(x => new InvoiceItemClassification(Text(x), (string?)x?.Attribute("listID"), (string?)x?.Attribute("listVersionID"))).ToArray() : null;
    }

    private static InvoiceTaxSubtotal ReadUblTax(XElement subtotal)
    {
        var category = subtotal.Element(Cac + "TaxCategory");
        return new InvoiceTaxSubtotal(Text(category?.Element(Cbc + "ID")), Decimal(category?.Element(Cbc + "Percent")),
            Amount(subtotal.Element(Cbc + "TaxableAmount")), Amount(subtotal.Element(Cbc + "TaxAmount")),
            Text(category?.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")), Text(category?.Element(Cbc + "TaxExemptionReasonCode")),
            Text(category?.Element(Cbc + "TaxExemptionReason")));
    }

    private static void CollectUblLosses(XElement element, InvoiceSyntax syntax, List<string> losses, string path, string? documentCurrency)
    {
        HashSet<XName> supported = element.Name switch
        {
            var n when n == (syntax == InvoiceSyntax.UblInvoice ? InvoiceNs + "Invoice" : CreditNoteNs + "CreditNote") => new()
            {
                Cbc+"CustomizationID", Cbc+"ProfileID", Cbc+"ID", Cbc+"CopyIndicator", Cbc+"IssueDate", Cbc+"DueDate", Cbc+"TaxPointDate",
                Cbc+(syntax == InvoiceSyntax.UblInvoice ? "InvoiceTypeCode" : "CreditNoteTypeCode"), Cbc+"DocumentCurrencyCode", Cbc+"TaxCurrencyCode",
                Cbc+"BuyerReference", Cbc+"AccountingCost", Cbc+"Note", Cac+"InvoicePeriod", Cac+"OrderReference", Cac+"BillingReference", Cac+"DespatchDocumentReference", Cac+"ReceiptDocumentReference", Cac+"OriginatorDocumentReference", Cac+"ContractDocumentReference", Cac+"ProjectReference", Cac+"AdditionalDocumentReference", Cac+"AccountingSupplierParty", Cac+"AccountingCustomerParty", Cac+"PayeeParty", Cac+"TaxRepresentativeParty", Cac+"Delivery", Cac+"PaymentMeans", Cac+"PaymentTerms", Cac+"AllowanceCharge",
                Cac+(syntax == InvoiceSyntax.UblInvoice ? "InvoiceLine" : "CreditNoteLine"), Cac+"TaxTotal", Cac+"LegalMonetaryTotal"
            },
            var n when n == Cac + "InvoicePeriod" && (element.Parent?.Name == InvoiceNs + "Invoice" || element.Parent?.Name == CreditNoteNs + "CreditNote") => new() { Cbc + "StartDate", Cbc + "EndDate", Cbc + "DescriptionCode" },
            var n when n == Cac + "InvoicePeriod" => new() { Cbc + "StartDate", Cbc + "EndDate" },
            var n when n == Cac + "ContractDocumentReference" || n == Cac + "DespatchDocumentReference" || n == Cac + "ReceiptDocumentReference" || n == Cac + "OriginatorDocumentReference" => new() { Cbc + "ID" },
            var n when n == Cac + "OrderReference" => new() { Cbc + "ID", Cbc + "SalesOrderID" },
            var n when n == Cac + "BillingReference" => new() { Cac + "InvoiceDocumentReference" },
            var n when n == Cac + "InvoiceDocumentReference" => new() { Cbc + "ID", Cbc + "IssueDate" },
            var n when n == Cac + "ProjectReference" => new() { Cbc + "ID" },
            var n when n == Cac + "AdditionalDocumentReference" && (Text(element.Element(Cbc + "DocumentTypeCode")) is "50" or "130") => new() { Cbc + "ID", Cbc + "DocumentTypeCode" },
            var n when n == Cac + "AdditionalDocumentReference" => new() { Cbc + "ID", Cbc + "DocumentDescription", Cac + "Attachment" },
            var n when n == Cac + "Attachment" => new() { Cbc + "EmbeddedDocumentBinaryObject", Cac + "ExternalReference" },
            var n when n == Cac + "ExternalReference" => new() { Cbc + "URI" },
            var n when n == Cac + "AccountingSupplierParty" || n == Cac + "AccountingCustomerParty" => new() { Cac + "Party" },
            var n when n == Cac + "Party" => new() { Cbc + "EndpointID", Cac + "PartyIdentification", Cac + "PartyLegalEntity", Cac + "PartyName", Cac + "PartyTaxScheme", Cac + "PostalAddress", Cac + "Contact" },
            var n when n == Cac + "PayeeParty" => new() { Cac + "PartyIdentification", Cac + "PartyName", Cac + "PartyLegalEntity" },
            var n when n == Cac + "TaxRepresentativeParty" => new() { Cac + "PartyName", Cac + "PostalAddress", Cac + "PartyTaxScheme" },
            var n when n == Cac + "PartyIdentification" => new() { Cbc + "ID" },
            var n when n == Cac + "OrderLineReference" => new() { Cbc + "LineID" },
            var n when n == Cac + "Contact" => new() { Cbc + "Name", Cbc + "Telephone", Cbc + "ElectronicMail" },
            var n when n == Cac + "PartyLegalEntity" => new() { Cbc + "RegistrationName", Cbc + "CompanyID", Cbc + "CompanyLegalForm" },
            var n when n == Cac + "PartyName" => new() { Cbc + "Name" },
            var n when n == Cac + "PartyTaxScheme" => new() { Cbc + "CompanyID", Cac + "TaxScheme" },
            var n when n == Cac + "Delivery" => new() { Cbc + "ActualDeliveryDate", Cac + "DeliveryLocation", Cac + "DeliveryParty" },
            var n when n == Cac + "DeliveryLocation" => new() { Cbc + "ID", Cac + "Address" },
            var n when n == Cac + "DeliveryParty" => new() { Cac + "PartyName" },
            var n when n == Cac + "Address" && element.Parent?.Name == Cac + "DeliveryLocation" => new() { Cbc + "StreetName", Cbc + "AdditionalStreetName", Cbc + "CityName", Cbc + "PostalZone", Cbc + "CountrySubentity", Cac + "AddressLine", Cac + "Country" },
            var n when n == Cac + "AllowanceCharge" => new() { Cbc + "ChargeIndicator", Cbc + "AllowanceChargeReasonCode", Cbc + "AllowanceChargeReason", Cbc + "MultiplierFactorNumeric", Cbc + "Amount", Cbc + "BaseAmount", Cac + "TaxCategory" },
            var n when n == Cac + "PaymentTerms" => new() { Cbc + "Note" },
            var n when n == Cac + "PaymentMeans" => new() { Cbc + "PaymentMeansCode", Cbc + "PaymentDueDate", Cbc + "InstructionNote", Cbc + "PaymentID", Cac + "PayeeFinancialAccount", Cac + "CardAccount", Cac + "PaymentMandate" },
            var n when n == Cac + "CardAccount" => new() { Cbc + "PrimaryAccountNumberID", Cbc + "NetworkID", Cbc + "HolderName" },
            var n when n == Cac + "PaymentMandate" => new() { Cbc + "ID", Cac + "PayerFinancialAccount" },
            var n when n == Cac + "PayerFinancialAccount" => new() { Cbc + "ID" },
            var n when n == Cac + "PayeeFinancialAccount" => new() { Cbc + "ID", Cbc + "Name", Cac + "FinancialInstitutionBranch" },
            var n when n == Cac + "FinancialInstitutionBranch" => new() { Cbc + "ID" },
            var n when n == Cac + "PostalAddress" => new() { Cbc + "StreetName", Cbc + "AdditionalStreetName", Cbc + "CityName", Cbc + "PostalZone", Cbc + "CountrySubentity", Cac + "AddressLine", Cac + "Country" },
            var n when n == Cac + "AddressLine" => new() { Cbc + "Line" },
            var n when n == Cac + "Country" => new() { Cbc + "IdentificationCode" },
            var n when n == Cac + "InvoiceLine" || n == Cac + "CreditNoteLine" => new()
            {
                Cbc+"ID", Cbc+"Note", Cbc+"InvoicedQuantity", Cbc+"CreditedQuantity", Cbc+"LineExtensionAmount", Cbc+"AccountingCost", Cac+"InvoicePeriod", Cac+"OrderLineReference", Cac+"DocumentReference", Cac+"AllowanceCharge", Cac+"Item", Cac+"Price"
            },
            var n when n == Cac + "DocumentReference" && Text(element.Element(Cbc + "DocumentTypeCode")) == "130" => new() { Cbc + "ID", Cbc + "DocumentTypeCode" },
            var n when n == Cac + "Item" => new() { Cbc + "Description", Cbc + "Name", Cac + "BuyersItemIdentification", Cac + "SellersItemIdentification", Cac + "StandardItemIdentification", Cac + "OriginCountry", Cac + "CommodityClassification", Cac + "ClassifiedTaxCategory", Cac + "AdditionalItemProperty" },
            var n when n == Cac + "AdditionalItemProperty" => new() { Cbc + "Name", Cbc + "Value" },
            var n when n == Cac + "CommodityClassification" => new() { Cbc + "ItemClassificationCode" },
            var n when n == Cac + "OriginCountry" => new() { Cbc + "IdentificationCode" },
            var n when n == Cac + "BuyersItemIdentification" || n == Cac + "SellersItemIdentification" || n == Cac + "StandardItemIdentification" => new() { Cbc + "ID" },
            var n when n == Cac + "ClassifiedTaxCategory" => new() { Cbc + "ID", Cbc + "Percent", Cac + "TaxScheme" },
            var n when n == Cac + "TaxScheme" => new() { Cbc + "ID" },
            var n when n == Cac + "Price" => new() { Cbc + "PriceAmount", Cbc + "BaseQuantity", Cac + "AllowanceCharge" },
            var n when n == Cac + "TaxTotal" => new() { Cbc + "TaxAmount", Cac + "TaxSubtotal" },
            var n when n == Cac + "TaxSubtotal" => new() { Cbc + "TaxableAmount", Cbc + "TaxAmount", Cac + "TaxCategory" },
            var n when n == Cac + "TaxCategory" => new() { Cbc + "ID", Cbc + "Percent", Cbc + "TaxExemptionReasonCode", Cbc + "TaxExemptionReason", Cac + "TaxScheme" },
            var n when n == Cac + "LegalMonetaryTotal" => new()
            {
                Cbc+"LineExtensionAmount", Cbc+"TaxExclusiveAmount", Cbc+"TaxInclusiveAmount", Cbc+"AllowanceTotalAmount",
                Cbc+"ChargeTotalAmount", Cbc+"PrepaidAmount", Cbc+"PayableRoundingAmount", Cbc+"PayableAmount"
            },
            _ => new()
        };
        if (element.Name == CreditNoteNs + "CreditNote")
            supported.Remove(Cbc + "DueDate");
        if (element.Name == Cac + "InvoiceLine")
            supported.Remove(Cbc + "CreditedQuantity");
        if (element.Name == Cac + "CreditNoteLine")
            supported.Remove(Cbc + "InvoicedQuantity");
        if (element.Name == Cbc + "ID" && element.Parent?.Name == Cac + "PartyIdentification" && (string?)element.Attribute("schemeID") == "SEPA" &&
            element.Parent?.Parent?.Name != Cac + "PayeeParty" && element.Parent?.Parent?.Parent?.Name != Cac + "AccountingSupplierParty")
            losses.Add(path + " (SEPA creditor identifier outside seller or payee)");
        if (element.Name == InvoiceNs + "Invoice" || element.Name == CreditNoteNs + "CreditNote")
        {
            var creditorIds = element.Descendants(Cac + "PartyIdentification").Select(x => x.Element(Cbc + "ID"))
                .Where(x => (string?)x?.Attribute("schemeID") == "SEPA" && (x?.Parent?.Parent?.Name == Cac + "PayeeParty" || x?.Parent?.Parent?.Parent?.Name == Cac + "AccountingSupplierParty"));
            foreach (var extra in creditorIds.Skip(1))
                losses.Add(SourcePath(extra!) + " (additional SEPA creditor identifier)");
        }
        if (element.Name == Cac + "PayeeParty")
        {
            var identifiers = element.Elements(Cac + "PartyIdentification").ToArray();
            var nonSepa = identifiers.Select((value, index) => (value, index)).Where(x => (string?)x.value.Element(Cbc + "ID")?.Attribute("schemeID") != "SEPA").ToArray();
            foreach (var extra in nonSepa.Skip(1))
                losses.Add(path + "/PartyIdentification[" + (extra.index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]/ID (additional payee identifier)");
        }
        if (element.Name == Cac + "AdditionalDocumentReference" && element.Element(Cbc + "DocumentTypeCode") is not null && Text(element.Element(Cbc + "DocumentTypeCode")) is not ("50" or "130"))
            losses.Add(path + "/DocumentTypeCode (non-BG-24 document reference is not modeled)");
        if (element.Name == Cac + "DocumentReference" && Text(element.Element(Cbc + "DocumentTypeCode")) != "130")
            losses.Add(path + "/DocumentTypeCode (line document reference is not an invoiced object)");
        if (element.Name == Cbc + "DescriptionCode" && element.Parent?.Name == Cac + "InvoicePeriod" && Text(element) is not ("3" or "35" or "432"))
            losses.Add(path + " (unsupported tax point date code)");
        if (element.Name == InvoiceNs + "Invoice" || element.Name == CreditNoteNs + "CreditNote")
        {
            var projectReferences = element.Elements(Cac + "ProjectReference").Concat(element.Elements(Cac + "AdditionalDocumentReference").Where(x => Text(x.Element(Cbc + "DocumentTypeCode")) == "50"));
            foreach (var extra in projectReferences.Skip(1))
                CollectUnsupportedSubtree(extra, losses, SourcePath(extra));
            foreach (var extra in element.Elements(Cac + "AdditionalDocumentReference").Where(x => Text(x.Element(Cbc + "DocumentTypeCode")) == "130").Skip(1))
                CollectUnsupportedSubtree(extra, losses, SourcePath(extra));
        }
        if ((element.Name == InvoiceNs + "Invoice" || element.Name == CreditNoteNs + "CreditNote") && element.Elements(Cac + "PaymentMeans").Count(x => x.Element(Cbc + "PaymentDueDate") is not null) > 1)
            losses.Add(path + "/PaymentMeans/PaymentDueDate (multiple payment due dates cannot be represented)");
        if (element.Name == Cbc + "PaymentDueDate" && syntax == InvoiceSyntax.UblInvoice)
            losses.Add(path + " (invoice payment-level due date is not modeled as the document due date)");
        if (element.Name == Cac + "CardAccount" && Text(element.Element(Cbc + "NetworkID")) is { } network &&
            (Text(element.Element(Cbc + "PrimaryAccountNumberID")) is not { Length: > 0 } number || network != number[..1]))
            losses.Add(path + "/NetworkID (network identifier differs from the card number's first digit)");
        if (element.Name == Cac + "TaxCategory" && element.Parent?.Name == Cac + "AllowanceCharge")
            supported = new() { Cbc + "ID", Cbc + "Percent", Cac + "TaxScheme" };
        if (element.Name == Cac + "AllowanceCharge" && element.Parent?.Name == Cac + "Price")
        {
            supported = new() { Cbc + "ChargeIndicator", Cbc + "Amount", Cbc + "BaseAmount" };
            if (Bool(element.Element(Cbc + "ChargeIndicator")) != false)
                losses.Add(path + "/ChargeIndicator (price-level charge or missing indicator is not modeled as a discount)");
        }
        if (element.Name == Cac + "PartyLegalEntity" && element.Parent?.Name == Cac + "PayeeParty")
            supported = new() { Cbc + "CompanyID" };
        if (element.Name == Cac + "PartyTaxScheme" && element.Element(Cbc + "CompanyID") is not null && Text(element.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")) is null)
            losses.Add(path + "/TaxScheme/ID (tax registration scheme is missing)");
        if (element.Name == Cac + "PartyTaxScheme" && element.Element(Cbc + "CompanyID") is null && element.Element(Cac + "TaxScheme")?.Element(Cbc + "ID") is { } taxSchemeId)
            losses.Add(SourcePath(taxSchemeId) + " (tax scheme has no registration identifier)");
        if (element.Name == Cac + "PartyTaxScheme" && element.Parent?.Name == Cac + "TaxRepresentativeParty" && Text(element.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")) != "VAT")
            losses.Add(path + "/TaxScheme/ID (representative registration is not identified as VAT)");
        if (element.Name == Cac + "Party" && element.Elements(Cac + "PartyTaxScheme").GroupBy(x => Text(x.Element(Cac + "TaxScheme")?.Element(Cbc + "ID"))).Any(x => (x.Key is "VAT" or "FC") && x.Count() > 1))
            losses.Add(path + "/PartyTaxScheme (duplicate VAT or tax registration)");
        if (element.Name == Cac + "Party")
            foreach (var extra in element.Elements(Cac + "PartyTaxScheme").Where(x => Text(x.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")) is { } code && code != "VAT").Skip(1))
                CollectUnsupportedSubtree(extra, losses, SourcePath(extra));
        if (element.Name == InvoiceNs + "Invoice" || element.Name == CreditNoteNs + "CreditNote")
        {
            var totalsByCurrency = element.Elements(Cac + "TaxTotal").GroupBy(x => (string?)x.Element(Cbc + "TaxAmount")?.Attribute("currencyID") ?? documentCurrency);
            foreach (var group in totalsByCurrency.Where(x => x.Count() > 1))
                losses.Add(path + "/TaxTotal (multiple totals in one currency)");
            var accountingCurrency = Text(element.Element(Cbc + "TaxCurrencyCode"));
            if (accountingCurrency is not null && accountingCurrency != documentCurrency)
                foreach (var accountingTotal in element.Elements(Cac + "TaxTotal").Where(x => IsAmountCurrency(x.Element(Cbc + "TaxAmount"), accountingCurrency, false)))
                    if (accountingTotal.Elements(Cac + "TaxSubtotal").Any())
                        losses.Add(path + "/TaxTotal/TaxSubtotal (tax accounting currency subtotals are not modeled)");
        }
        RecordTrimmedTextLoss(element, losses, path);
        RecordRepeatedSingletons(element, losses, path, element.Name == Cac + "Party"
            ? new[] { Cac + "PartyIdentification", Cac + "PartyTaxScheme" }
            : element.Name == Cac + "PayeeParty"
                ? new[] { Cac + "PartyIdentification" }
            : element.Name == Cac + "Price"
                ? Array.Empty<XName>()
            : element.Name == Cac + "Item"
                ? new[] { Cac + "CommodityClassification", Cac + "AdditionalItemProperty" }
                : element.Name == InvoiceNs + "Invoice" || element.Name == CreditNoteNs + "CreditNote"
                    ? new[] { Cac + "InvoiceLine", Cac + "CreditNoteLine", Cac + "AllowanceCharge", Cac + "TaxTotal", Cac + "BillingReference", Cac + "AdditionalDocumentReference", Cac + "PaymentMeans", Cbc + "Note" }
                    : new[] { Cac + "TaxSubtotal", Cac + "AllowanceCharge" });
        foreach (var (child, index, count) in element.Elements().GroupBy(x => x.Name).SelectMany(group => group.Select((child, index) => (child, index, count: group.Count()))))
        {
            var childPath = path + "/" + LossPathName(child.Name) + (count > 1 ? "[" + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]" : "");
            if (!supported.Contains(child.Name))
                CollectUnsupportedSubtree(child, losses, childPath);
            else
                CollectUblLosses(child, syntax, losses, childPath, documentCurrency);
        }
        if (element.Name.Namespace == Cbc && (element.Name.LocalName is "Amount" or "BaseAmount" or "PriceAmount" or "LineExtensionAmount" or "TaxableAmount" or "TaxAmount" or "TaxExclusiveAmount" or "TaxInclusiveAmount" or "AllowanceTotalAmount" or "ChargeTotalAmount" or "PrepaidAmount" or "PayableRoundingAmount" or "PayableAmount"))
        {
            if (element.Attribute("currencyID") is null)
                losses.Add(path + "/@currencyID (missing amount currency)");
        }
        foreach (var attribute in element.Attributes().Where(x => !x.IsNamespaceDeclaration))
        {
            var modeled = attribute.Name.NamespaceName.Length == 0 && (attribute.Name.LocalName switch
            {
                "currencyID" => IsUblAmountElement(element.Name) && (string.Equals(attribute.Value, documentCurrency, StringComparison.Ordinal) ||
                    (element.Name == Cbc + "TaxAmount" && element.Parent?.Name == Cac + "TaxTotal" &&
                     string.Equals(attribute.Value, Text(element.Parent?.Parent?.Element(Cbc + "TaxCurrencyCode")), StringComparison.Ordinal))),
                "listID" or "listVersionID" => element.Name == Cbc + "ItemClassificationCode",
                "mimeCode" or "filename" => element.Name == Cbc + "EmbeddedDocumentBinaryObject",
                "schemeID" => element.Name == Cbc + "EndpointID" || (element.Name == Cbc + "CompanyID" && (element.Parent?.Name == Cac + "PartyLegalEntity" || element.Parent?.Name == Cac + "PartyTaxScheme" && attribute.Value == "VA")) || (element.Name == Cbc + "ID" && (element.Parent?.Name == Cac + "StandardItemIdentification" || element.Parent?.Name == Cac + "PartyIdentification" || element.Parent?.Name == Cac + "DeliveryLocation" || (element.Parent?.Name == Cac + "AdditionalDocumentReference" || element.Parent?.Name == Cac + "DocumentReference") && Text(element.Parent?.Element(Cbc + "DocumentTypeCode")) == "130")),
                "unitCode" => element.Name == Cbc + "InvoicedQuantity" || element.Name == Cbc + "CreditedQuantity" || element.Name == Cbc + "BaseQuantity",
                _ => false
            });
            if (!modeled)
                losses.Add(path + "/@" + LossPathName(attribute.Name));
        }
    }

    private static InvoiceReadResult ReadCii(XElement root)
    {
        var context = root.Element(Rsm + "ExchangedDocumentContext");
        var docNode = root.Element(Rsm + "ExchangedDocument");
        var transaction = root.Element(Rsm + "SupplyChainTradeTransaction");
        if (docNode is null || transaction is null)
            return Failure("CII document or transaction is missing.");
        var agreement = transaction.Element(Ram + "ApplicableHeaderTradeAgreement");
        var settlement = transaction.Element(Ram + "ApplicableHeaderTradeSettlement");
        var summation = settlement?.Element(Ram + "SpecifiedTradeSettlementHeaderMonetarySummation");
        var seller = agreement?.Element(Ram + "SellerTradeParty");
        var buyer = agreement?.Element(Ram + "BuyerTradeParty");
        var id = Text(docNode.Element(Ram + "ID"));
        var date = CiiDate(docNode.Element(Ram + "IssueDateTime")?.Element(Udt + "DateTimeString"));
        var headerNotes = docNode.Elements(Ram + "IncludedNote").Where(x => x.Element(Ram + "Content") is not null).ToArray();
        var model = new InvoiceDocument
        {
            Syntax = InvoiceSyntax.CrossIndustryInvoice,
            CustomizationId = Text(context?.Element(Ram + "GuidelineSpecifiedDocumentContextParameter")?.Element(Ram + "ID")),
            ProcessId = Text(context?.Element(Ram + "BusinessProcessSpecifiedDocumentContextParameter")?.Element(Ram + "ID")),
            Id = id,
            IsCopy = Bool(docNode.Element(Ram + "CopyIndicator")?.Element(Udt + "Indicator")),
            IsTest = Bool(context?.Element(Ram + "TestIndicator")?.Element(Udt + "Indicator")),
            IssueDate = date,
            TaxPointDate = settlement?.Elements(Ram + "ApplicableTradeTax").Select(x => CiiDate(x.Element(Ram + "TaxPointDate")?.Element(Udt + "DateString"))).FirstOrDefault(x => x is not null),
            TaxPointDateCode = settlement?.Elements(Ram + "ApplicableTradeTax").Select(x => CiiTaxPointCode(Text(x.Element(Ram + "DueDateTypeCode")))).FirstOrDefault(x => x is not null),
            DueDate = CiiDate(settlement?.Element(Ram + "SpecifiedTradePaymentTerms")?.Element(Ram + "DueDateDateTime")?.Element(Udt + "DateTimeString")),
            DeliveryDate = CiiDate(transaction.Element(Ram + "ApplicableHeaderTradeDelivery")?.Element(Ram + "ActualDeliverySupplyChainEvent")?.Element(Ram + "OccurrenceDateTime")?.Element(Udt + "DateTimeString")),
            PeriodStart = CiiDate(settlement?.Element(Ram + "BillingSpecifiedPeriod")?.Element(Ram + "StartDateTime")?.Element(Udt + "DateTimeString")),
            PeriodEnd = CiiDate(settlement?.Element(Ram + "BillingSpecifiedPeriod")?.Element(Ram + "EndDateTime")?.Element(Udt + "DateTimeString")),
            TypeCode = Text(docNode.Element(Ram + "TypeCode")),
            CurrencyCode = Text(settlement?.Element(Ram + "InvoiceCurrencyCode")),
            TaxAccountingCurrencyCode = Text(settlement?.Element(Ram + "TaxCurrencyCode")),
            TaxAccountingAmount = AccountingTaxAmount(summation, Text(settlement?.Element(Ram + "InvoiceCurrencyCode")), Text(settlement?.Element(Ram + "TaxCurrencyCode"))),
            BuyerReference = Text(agreement?.Element(Ram + "BuyerReference")),
            BuyerAccountingReference = Text(settlement?.Element(Ram + "ReceivableSpecifiedTradeAccountingAccount")?.Element(Ram + "ID")),
            ProjectReference = Text(agreement?.Element(Ram + "SpecifiedProcuringProject")?.Element(Ram + "ID")),
            ProjectName = Text(agreement?.Element(Ram + "SpecifiedProcuringProject")?.Element(Ram + "Name")),
            TenderReference = Text(agreement?.Elements(Ram + "AdditionalReferencedDocument").FirstOrDefault(x => Text(x.Element(Ram + "TypeCode")) == "50")?.Element(Ram + "IssuerAssignedID")),
            InvoicedObjectId = Text(agreement?.Elements(Ram + "AdditionalReferencedDocument").FirstOrDefault(x => Text(x.Element(Ram + "TypeCode")) == "130")?.Element(Ram + "IssuerAssignedID")),
            InvoicedObjectScheme = Text(agreement?.Elements(Ram + "AdditionalReferencedDocument").FirstOrDefault(x => Text(x.Element(Ram + "TypeCode")) == "130")?.Element(Ram + "ReferenceTypeCode")),
            PurchaseOrderReference = Text(agreement?.Element(Ram + "BuyerOrderReferencedDocument")?.Element(Ram + "IssuerAssignedID")),
            SalesOrderReference = Text(agreement?.Element(Ram + "SellerOrderReferencedDocument")?.Element(Ram + "IssuerAssignedID")),
            ContractReference = Text(agreement?.Element(Ram + "ContractReferencedDocument")?.Element(Ram + "IssuerAssignedID")),
            DespatchAdviceReference = Text(transaction.Element(Ram + "ApplicableHeaderTradeDelivery")?.Element(Ram + "DespatchAdviceReferencedDocument")?.Element(Ram + "IssuerAssignedID")),
            ReceivingAdviceReference = Text(transaction.Element(Ram + "ApplicableHeaderTradeDelivery")?.Element(Ram + "ReceivingAdviceReferencedDocument")?.Element(Ram + "IssuerAssignedID")),
            ReferencedInvoiceId = Text(settlement?.Element(Ram + "InvoiceReferencedDocument")?.Element(Ram + "IssuerAssignedID")),
            ReferencedInvoiceDate = CiiDate(settlement?.Element(Ram + "InvoiceReferencedDocument")?.Element(Ram + "FormattedIssueDateTime")?.Element(Qdt + "DateTimeString")),
            AdditionalInvoiceReferences = settlement?.Elements(Ram + "InvoiceReferencedDocument").Skip(1).Select(x => new InvoiceReference(
                Text(x.Element(Ram + "IssuerAssignedID")),
                CiiDate(x.Element(Ram + "FormattedIssueDateTime")?.Element(Qdt + "DateTimeString")))).ToArray() ?? Array.Empty<InvoiceReference>(),
            Note = EncodeLegacyNote(RawText(headerNotes.FirstOrDefault()?.Element(Ram + "Content")), Text(headerNotes.FirstOrDefault()?.Element(Ram + "SubjectCode"))),
            NoteSubjectCode = Text(headerNotes.FirstOrDefault()?.Element(Ram + "SubjectCode")),
            AdditionalNotes = headerNotes.Skip(1).Select(x => EncodeLegacyNote(RawText(x.Element(Ram + "Content")), Text(x.Element(Ram + "SubjectCode"))) ?? "").ToArray(),
            AdditionalNoteSubjectCodes = NoteCodes(headerNotes.Skip(1).Select(x => Text(x.Element(Ram + "SubjectCode")))),
            SupportingDocuments = ReadCiiSupportingDocuments(agreement),
            Seller = ReadCiiParty(seller),
            Buyer = ReadCiiParty(buyer),
            Payee = ReadCiiPayee(settlement?.Element(Ram + "PayeeTradeParty")),
            TaxRepresentative = ReadCiiTaxRepresentative(agreement?.Element(Ram + "SellerTaxRepresentativeTradeParty")),
            Delivery = ReadCiiDelivery(transaction.Element(Ram + "ApplicableHeaderTradeDelivery")?.Element(Ram + "ShipToTradeParty")),
            Payment = ReadCiiPayment(settlement?.Element(Ram + "SpecifiedTradeSettlementPaymentMeans")),
            PaymentAccountName = Text(settlement?.Element(Ram + "SpecifiedTradeSettlementPaymentMeans")?.Element(Ram + "PayeePartyCreditorFinancialAccount")?.Element(Ram + "AccountName")),
            PaymentAccountIsProprietary = settlement?.Element(Ram + "SpecifiedTradeSettlementPaymentMeans")?.Element(Ram + "PayeePartyCreditorFinancialAccount")?.Element(Ram + "IBANID") is null && settlement?.Element(Ram + "SpecifiedTradeSettlementPaymentMeans")?.Element(Ram + "PayeePartyCreditorFinancialAccount")?.Element(Ram + "ProprietaryID") is not null,
            PaymentMeansText = RawText(settlement?.Element(Ram + "SpecifiedTradeSettlementPaymentMeans")?.Element(Ram + "Information")),
            AdditionalPayments = settlement?.Elements(Ram + "SpecifiedTradeSettlementPaymentMeans").Skip(1).Select(ReadCiiAdditionalPayment).ToArray() ?? Array.Empty<InvoiceAdditionalPayment>(),
            PaymentCard = ReadCiiCard(settlement?.Element(Ram + "SpecifiedTradeSettlementPaymentMeans")?.Element(Ram + "ApplicableTradeSettlementFinancialCard")),
            DirectDebit = ReadCiiDebit(settlement),
            CreditorIdentifier = Text(settlement?.Element(Ram + "CreditorReferenceID")),
            PaymentReference = Text(settlement?.Element(Ram + "PaymentReference")),
            PaymentTerms = Text(settlement?.Element(Ram + "SpecifiedTradePaymentTerms")?.Element(Ram + "Description")),
            Lines = transaction.Elements(Ram + "IncludedSupplyChainTradeLineItem").Select(ReadCiiLine).ToArray(),
            Adjustments = settlement?.Elements(Ram + "SpecifiedTradeAllowanceCharge").Select(ReadCiiAdjustment).ToArray() ?? Array.Empty<InvoiceAdjustment>(),
            TaxSubtotals = settlement?.Elements(Ram + "ApplicableTradeTax").Select(x => new InvoiceTaxSubtotal(
                Text(x.Element(Ram + "CategoryCode")), Decimal(x.Element(Ram + "RateApplicablePercent")),
                Decimal(x.Element(Ram + "BasisAmount")), Decimal(x.Element(Ram + "CalculatedAmount")), Text(x.Element(Ram + "TypeCode")),
                Text(x.Element(Ram + "ExemptionReasonCode")), Text(x.Element(Ram + "ExemptionReason")))
            {
                HasIndividualTaxPoint = true,
                TaxPointDate = CiiDate(x.Element(Ram + "TaxPointDate")?.Element(Udt + "DateString")),
                TaxPointDateCode = CiiTaxPointCode(Text(x.Element(Ram + "DueDateTypeCode")))
            }).ToArray() ?? Array.Empty<InvoiceTaxSubtotal>(),
            Totals = summation is null ? null : new InvoiceTotals(
                CiiAmount(summation, "LineTotalAmount"), CiiAmount(summation, "TaxBasisTotalAmount"), DocumentTaxAmount(summation, Text(settlement?.Element(Ram + "InvoiceCurrencyCode"))),
                CiiAmount(summation, "GrandTotalAmount"), CiiAmount(summation, "AllowanceTotalAmount"), CiiAmount(summation, "ChargeTotalAmount"), CiiAmount(summation, "TotalPrepaidAmount"), CiiAmount(summation, "RoundingAmount"),
                CiiAmount(summation, "DuePayableAmount"))
        };
        var unsupported = new List<string>();
        var extensions = IsExtendedProfile(model.CustomizationId) ? new List<InvoiceExtension>() : null;
        if (extensions is not null && root.DescendantsAndSelf().Take(100_001).Count() > 100_000)
            throw new FormatException("CII EXTENDED element count exceeds the limit.");
        CollectCiiLosses(root, unsupported, "/CrossIndustryInvoice", model.CurrencyCode, extensions);
        return new(model with
        {
            Extensions = extensions?.ToArray() ?? Array.Empty<InvoiceExtension>()
        }, unsupported.Distinct(StringComparer.Ordinal).ToArray(), Array.Empty<Issue>());
    }

    private static void CollectCiiLosses(XElement element, List<string> losses, string path, string? documentCurrency, List<InvoiceExtension>? extensions)
    {
        HashSet<XName> supported = element.Name switch
        {
            var n when n == Rsm + "CrossIndustryInvoice" => new() { Rsm + "ExchangedDocumentContext", Rsm + "ExchangedDocument", Rsm + "SupplyChainTradeTransaction" },
            var n when n == Rsm + "ExchangedDocumentContext" => new() { Ram + "GuidelineSpecifiedDocumentContextParameter", Ram + "BusinessProcessSpecifiedDocumentContextParameter", Ram + "TestIndicator" },
            var n when n == Ram + "GuidelineSpecifiedDocumentContextParameter" || n == Ram + "BusinessProcessSpecifiedDocumentContextParameter" => new() { Ram + "ID" },
            var n when n == Rsm + "ExchangedDocument" => new() { Ram + "ID", Ram + "TypeCode", Ram + "IssueDateTime", Ram + "CopyIndicator", Ram + "IncludedNote" },
            var n when n == Ram + "TestIndicator" || n == Ram + "CopyIndicator" => new() { Udt + "Indicator" },
            var n when n == Ram + "IssueDateTime" => new() { Udt + "DateTimeString" },
            var n when n == Ram + "IncludedNote" && element.Parent?.Name == Rsm + "ExchangedDocument" => new() { Ram + "Content", Ram + "SubjectCode" },
            var n when n == Ram + "IncludedNote" => new() { Ram + "Content" },
            var n when n == Rsm + "SupplyChainTradeTransaction" => new() { Ram + "ApplicableHeaderTradeAgreement", Ram + "ApplicableHeaderTradeDelivery", Ram + "IncludedSupplyChainTradeLineItem", Ram + "ApplicableHeaderTradeSettlement" },
            var n when n == Ram + "ApplicableHeaderTradeDelivery" => new() { Ram + "ShipToTradeParty", Ram + "ActualDeliverySupplyChainEvent", Ram + "DespatchAdviceReferencedDocument", Ram + "ReceivingAdviceReferencedDocument" },
            var n when n == Ram + "ShipToTradeParty" => new() { Ram + "ID", Ram + "GlobalID", Ram + "Name", Ram + "PostalTradeAddress" },
            var n when n == Ram + "ActualDeliverySupplyChainEvent" => new() { Ram + "OccurrenceDateTime" },
            var n when n == Ram + "OccurrenceDateTime" => new() { Udt + "DateTimeString" },
            var n when n == Ram + "ApplicableHeaderTradeAgreement" => new() { Ram + "SellerTradeParty", Ram + "BuyerTradeParty", Ram + "SellerTaxRepresentativeTradeParty", Ram + "BuyerReference", Ram + "SellerOrderReferencedDocument", Ram + "BuyerOrderReferencedDocument", Ram + "ContractReferencedDocument", Ram + "AdditionalReferencedDocument", Ram + "SpecifiedProcuringProject" },
            var n when n == Ram + "SpecifiedProcuringProject" => new() { Ram + "ID", Ram + "Name" },
            var n when n == Ram + "SellerTaxRepresentativeTradeParty" => new() { Ram + "Name", Ram + "PostalTradeAddress", Ram + "SpecifiedTaxRegistration" },
            var n when n == Ram + "AdditionalReferencedDocument" && n == element.Name && element.Parent?.Name == Ram + "ApplicableHeaderTradeAgreement" && Text(element.Element(Ram + "TypeCode")) == "916" => new() { Ram + "IssuerAssignedID", Ram + "URIID", Ram + "TypeCode", Ram + "Name", Ram + "AttachmentBinaryObject" },
            var n when n == Ram + "AdditionalReferencedDocument" && element.Parent?.Name == Ram + "ApplicableHeaderTradeAgreement" && Text(element.Element(Ram + "TypeCode")) == "50" => new() { Ram + "IssuerAssignedID", Ram + "TypeCode" },
            var n when n == Ram + "AdditionalReferencedDocument" && (element.Parent?.Name == Ram + "ApplicableHeaderTradeAgreement" || element.Parent?.Name == Ram + "SpecifiedLineTradeSettlement") && Text(element.Element(Ram + "TypeCode")) == "130" => new() { Ram + "IssuerAssignedID", Ram + "TypeCode", Ram + "ReferenceTypeCode" },
            var n when n == Ram + "BuyerOrderReferencedDocument" || n == Ram + "SellerOrderReferencedDocument" || n == Ram + "ContractReferencedDocument" || n == Ram + "DespatchAdviceReferencedDocument" || n == Ram + "ReceivingAdviceReferencedDocument" => new() { Ram + "IssuerAssignedID" },
            var n when n == Ram + "InvoiceReferencedDocument" => new() { Ram + "IssuerAssignedID", Ram + "FormattedIssueDateTime" },
            var n when n == Ram + "FormattedIssueDateTime" => new() { Qdt + "DateTimeString" },
            var n when n == Ram + "SellerTradeParty" || n == Ram + "BuyerTradeParty" => new() { Ram + "ID", Ram + "GlobalID", Ram + "Name", Ram + "Description", Ram + "SpecifiedLegalOrganization", Ram + "DefinedTradeContact", Ram + "URIUniversalCommunication", Ram + "SpecifiedTaxRegistration", Ram + "PostalTradeAddress" },
            var n when n == Ram + "DefinedTradeContact" => new() { Ram + "PersonName", Ram + "TelephoneUniversalCommunication", Ram + "EmailURIUniversalCommunication" },
            var n when n == Ram + "TelephoneUniversalCommunication" => new() { Ram + "CompleteNumber" },
            var n when n == Ram + "EmailURIUniversalCommunication" => new() { Ram + "URIID" },
            var n when n == Ram + "SpecifiedLegalOrganization" => new() { Ram + "ID", Ram + "TradingBusinessName" },
            var n when n == Ram + "URIUniversalCommunication" => new() { Ram + "URIID" },
            var n when n == Ram + "SpecifiedTaxRegistration" => new() { Ram + "ID" },
            var n when n == Ram + "PostalTradeAddress" => new() { Ram + "PostcodeCode", Ram + "LineOne", Ram + "LineTwo", Ram + "LineThree", Ram + "CityName", Ram + "CountrySubDivisionName", Ram + "CountryID" },
            var n when n == Ram + "IncludedSupplyChainTradeLineItem" => new() { Ram + "AssociatedDocumentLineDocument", Ram + "SpecifiedTradeProduct", Ram + "SpecifiedLineTradeAgreement", Ram + "SpecifiedLineTradeDelivery", Ram + "SpecifiedLineTradeSettlement" },
            var n when n == Ram + "AssociatedDocumentLineDocument" => new() { Ram + "LineID", Ram + "IncludedNote" },
            var n when n == Ram + "SpecifiedTradeProduct" => new() { Ram + "GlobalID", Ram + "SellerAssignedID", Ram + "BuyerAssignedID", Ram + "Name", Ram + "Description", Ram + "ApplicableProductCharacteristic", Ram + "DesignatedProductClassification", Ram + "OriginTradeCountry" },
            var n when n == Ram + "ApplicableProductCharacteristic" => new() { Ram + "Description", Ram + "Value" },
            var n when n == Ram + "DesignatedProductClassification" => new() { Ram + "ClassCode" },
            var n when n == Ram + "OriginTradeCountry" => new() { Ram + "ID" },
            var n when n == Ram + "SpecifiedLineTradeAgreement" => new() { Ram + "BuyerOrderReferencedDocument", Ram + "GrossPriceProductTradePrice", Ram + "NetPriceProductTradePrice" },
            var n when n == Ram + "GrossPriceProductTradePrice" => new() { Ram + "ChargeAmount", Ram + "BasisQuantity", Ram + "AppliedTradeAllowanceCharge" },
            var n when n == Ram + "AppliedTradeAllowanceCharge" => new() { Ram + "ChargeIndicator", Ram + "ActualAmount" },
            var n when n == Ram + "NetPriceProductTradePrice" => new() { Ram + "ChargeAmount", Ram + "BasisQuantity" },
            var n when n == Ram + "SpecifiedLineTradeDelivery" => new() { Ram + "BilledQuantity" },
            var n when n == Ram + "SpecifiedLineTradeSettlement" => new() { Ram + "ApplicableTradeTax", Ram + "BillingSpecifiedPeriod", Ram + "SpecifiedTradeAllowanceCharge", Ram + "SpecifiedTradeSettlementLineMonetarySummation", Ram + "AdditionalReferencedDocument", Ram + "ReceivableSpecifiedTradeAccountingAccount" },
            var n when n == Ram + "SpecifiedTradeSettlementLineMonetarySummation" => new() { Ram + "LineTotalAmount" },
            var n when n == Ram + "ApplicableHeaderTradeSettlement" => new() { Ram + "CreditorReferenceID", Ram + "PaymentReference", Ram + "TaxCurrencyCode", Ram + "InvoiceCurrencyCode", Ram + "PayeeTradeParty", Ram + "SpecifiedTradeSettlementPaymentMeans", Ram + "ApplicableTradeTax", Ram + "BillingSpecifiedPeriod", Ram + "SpecifiedTradeAllowanceCharge", Ram + "SpecifiedTradePaymentTerms", Ram + "SpecifiedTradeSettlementHeaderMonetarySummation", Ram + "InvoiceReferencedDocument", Ram + "ReceivableSpecifiedTradeAccountingAccount" },
            var n when n == Ram + "PayeeTradeParty" => new() { Ram + "ID", Ram + "GlobalID", Ram + "Name", Ram + "SpecifiedLegalOrganization" },
            var n when n == Ram + "ReceivableSpecifiedTradeAccountingAccount" => new() { Ram + "ID" },
            var n when n == Ram + "ApplicableTradeTax" => new() { Ram + "TypeCode", Ram + "CategoryCode", Ram + "RateApplicablePercent", Ram + "BasisAmount", Ram + "CalculatedAmount", Ram + "ExemptionReasonCode", Ram + "ExemptionReason", Ram + "TaxPointDate", Ram + "DueDateTypeCode" },
            var n when n == Ram + "TaxPointDate" => new() { Udt + "DateString" },
            var n when n == Ram + "SpecifiedTradeAllowanceCharge" => new() { Ram + "ChargeIndicator", Ram + "CalculationPercent", Ram + "BasisAmount", Ram + "ActualAmount", Ram + "ReasonCode", Ram + "Reason", Ram + "CategoryTradeTax" },
            var n when n == Ram + "ChargeIndicator" => new() { Udt + "Indicator" },
            var n when n == Ram + "CategoryTradeTax" => new() { Ram + "TypeCode", Ram + "CategoryCode", Ram + "RateApplicablePercent" },
            var n when n == Ram + "SpecifiedTradeSettlementPaymentMeans" => new() { Ram + "TypeCode", Ram + "Information", Ram + "ApplicableTradeSettlementFinancialCard", Ram + "PayerPartyDebtorFinancialAccount", Ram + "PayeePartyCreditorFinancialAccount", Ram + "PayeeSpecifiedCreditorFinancialInstitution" },
            var n when n == Ram + "ApplicableTradeSettlementFinancialCard" => new() { Ram + "ID", Ram + "CardholderName" },
            var n when n == Ram + "PayerPartyDebtorFinancialAccount" => new() { Ram + "IBANID", Ram + "ProprietaryID" },
            var n when n == Ram + "PayeePartyCreditorFinancialAccount" => new() { Ram + "IBANID", Ram + "AccountName", Ram + "ProprietaryID" },
            var n when n == Ram + "PayeeSpecifiedCreditorFinancialInstitution" => new() { Ram + "BICID" },
            var n when n == Ram + "BillingSpecifiedPeriod" => new() { Ram + "StartDateTime", Ram + "EndDateTime" },
            var n when n == Ram + "StartDateTime" || n == Ram + "EndDateTime" => new() { Udt + "DateTimeString" },
            var n when n == Ram + "SpecifiedTradePaymentTerms" => new() { Ram + "Description", Ram + "DueDateDateTime", Ram + "DirectDebitMandateID" },
            var n when n == Ram + "DueDateDateTime" => new() { Udt + "DateTimeString" },
            var n when n == Ram + "SpecifiedTradeSettlementHeaderMonetarySummation" => new() { Ram + "LineTotalAmount", Ram + "ChargeTotalAmount", Ram + "AllowanceTotalAmount", Ram + "TaxBasisTotalAmount", Ram + "TaxTotalAmount", Ram + "RoundingAmount", Ram + "GrandTotalAmount", Ram + "TotalPrepaidAmount", Ram + "DuePayableAmount" },
            _ => new()
        };
        if (element.Name == Ram + "BuyerOrderReferencedDocument" && element.Parent?.Name == Ram + "SpecifiedLineTradeAgreement")
            supported = new() { Ram + "LineID" };
        if (element.Name == Ram + "AppliedTradeAllowanceCharge" && Bool(element.Element(Ram + "ChargeIndicator")?.Element(Udt + "Indicator")) != false)
            losses.Add(path + "/ChargeIndicator/Indicator (price-level charge or missing indicator is not modeled as a discount)");
        if (element.Name == Ram + "SpecifiedLegalOrganization" && element.Parent?.Name == Ram + "PayeeTradeParty")
            supported = new() { Ram + "ID" };
        if (element.Name == Ram + "AdditionalReferencedDocument" && element.Parent?.Name == Ram + "ApplicableHeaderTradeAgreement" && Text(element.Element(Ram + "TypeCode")) is not ("916" or "50" or "130"))
            losses.Add(path + "/TypeCode (non-BG-24 document reference is not modeled)");
        if (element.Name == Ram + "AdditionalReferencedDocument" && element.Parent?.Name == Ram + "SpecifiedLineTradeSettlement" && Text(element.Element(Ram + "TypeCode")) != "130")
            losses.Add(path + "/TypeCode (line document reference is not an invoiced object)");
        if (element.Name == Ram + "ApplicableHeaderTradeAgreement" && extensions is null)
            foreach (var code in new[] { "50", "130" })
                foreach (var extra in element.Elements(Ram + "AdditionalReferencedDocument").Where(x => Text(x.Element(Ram + "TypeCode")) == code).Skip(1))
                    CollectUnsupportedSubtree(extra, losses, SourcePath(extra));
        if (element.Name == Ram + "SpecifiedLineTradeSettlement" && extensions is null)
            foreach (var extra in element.Elements(Ram + "AdditionalReferencedDocument").Where(x => Text(x.Element(Ram + "TypeCode")) == "130").Skip(1))
                CollectUnsupportedSubtree(extra, losses, SourcePath(extra));
        if (element.Name == Ram + "DueDateTypeCode" && element.Parent?.Name == Ram + "ApplicableTradeTax" && Text(element) is not ("5" or "29" or "72"))
            losses.Add(path + " (unsupported tax point date code)");
        if (element.Name == Ram + "ApplicableTradeTax" && path.Contains("/SpecifiedLineTradeSettlement/", StringComparison.Ordinal))
            supported = new() { Ram + "TypeCode", Ram + "CategoryCode", Ram + "RateApplicablePercent" };
        if (element.Name == Ram + "GlobalID" && (element.Parent?.Name == Ram + "SellerTradeParty" || element.Parent?.Name == Ram + "BuyerTradeParty") && element.Attribute("schemeID") is null)
            losses.Add(path + " (global party identifier has no scheme)");
        if (extensions is null && (element.Name == Ram + "PayeeTradeParty" || element.Name == Ram + "ShipToTradeParty") && element.Element(Ram + "ID") is not null && element.Element(Ram + "GlobalID") is not null)
            losses.Add(path + "/ID (both local and global identifiers cannot be represented together)");
        if (element.Name == Ram + "GlobalID" && (element.Parent?.Name == Ram + "PayeeTradeParty" || element.Parent?.Name == Ram + "ShipToTradeParty") && element.Attribute("schemeID") is null)
            losses.Add(path + "/@schemeID (global identifier has no scheme)");
        if (extensions is null && element.Name == Ram + "SpecifiedTaxRegistration" && element.Element(Ram + "ID") is { } taxId && (string?)taxId.Attribute("schemeID") is not ("VA" or "FC"))
            losses.Add(path + "/ID (tax registration is not identified as VAT)");
        if (extensions is null && element.Name == Ram + "SpecifiedTaxRegistration" && element.Parent?.Name == Ram + "SellerTaxRepresentativeTradeParty" && (string?)element.Element(Ram + "ID")?.Attribute("schemeID") != "VA")
            losses.Add(path + "/ID/@schemeID (representative registration is not identified as VAT)");
        if (extensions is null && (element.Name == Ram + "SellerTradeParty" || element.Name == Ram + "BuyerTradeParty") && element.Elements(Ram + "SpecifiedTaxRegistration").GroupBy(x => (string?)x.Element(Ram + "ID")?.Attribute("schemeID")).Any(x => (x.Key is "VA" or "FC") && x.Count() > 1))
            losses.Add(path + "/SpecifiedTaxRegistration (duplicate VAT or tax registration)");
        if (extensions is null && element.Name == Ram + "SpecifiedTradeSettlementHeaderMonetarySummation")
        {
            var groups = element.Elements(Ram + "TaxTotalAmount").GroupBy(x => (string?)x.Attribute("currencyID") ?? documentCurrency);
            foreach (var group in groups.Where(x => x.Count() > 1))
                losses.Add(path + "/TaxTotalAmount (multiple totals in one currency)");
        }
        if (extensions is null && (element.Name == Ram + "PayeePartyCreditorFinancialAccount" || element.Name == Ram + "PayerPartyDebtorFinancialAccount") &&
            element.Element(Ram + "IBANID") is not null && element.Element(Ram + "ProprietaryID") is not null)
            losses.Add(path + "/ProprietaryID (both IBAN and proprietary identifiers cannot be represented together)");
        var repeatable = element.Name == Ram + "SpecifiedTradeSettlementHeaderMonetarySummation"
            ? new[] { Ram + "TaxTotalAmount" }
            : element.Name == Rsm + "ExchangedDocument" || extensions is not null && element.Name == Ram + "AssociatedDocumentLineDocument"
            ? new[] { Ram + "IncludedNote" }
            : element.Name == Ram + "ApplicableHeaderTradeAgreement"
            ? new[] { Ram + "AdditionalReferencedDocument" }
            : element.Name == Ram + "ApplicableHeaderTradeSettlement"
            ? new[] { Ram + "ApplicableTradeTax", Ram + "SpecifiedTradeAllowanceCharge", Ram + "InvoiceReferencedDocument", Ram + "SpecifiedTradeSettlementPaymentMeans" }
            : element.Name == Ram + "SpecifiedLineTradeSettlement"
                ? new[] { Ram + "SpecifiedTradeAllowanceCharge", Ram + "AdditionalReferencedDocument" }
                : element.Name == Ram + "SpecifiedTradeProduct"
                    ? new[] { Ram + "DesignatedProductClassification", Ram + "ApplicableProductCharacteristic" }
            : extensions is not null && element.Name == Ram + "SellerTaxRepresentativeTradeParty"
                    ? new[] { Ram + "SpecifiedTaxRegistration" }
            : element.Name == Ram + "SellerTradeParty" || element.Name == Ram + "BuyerTradeParty"
                        ? new[] { Ram + "SpecifiedTaxRegistration", Ram + "ID", Ram + "GlobalID" }
                    : new[] { Ram + "IncludedSupplyChainTradeLineItem" };
        RecordTrimmedTextLoss(element, losses, path);
        var capturedDuplicates = RecordRepeatedSingletons(element, losses, path, repeatable, extensions);
        foreach (var (child, index, count) in element.Elements().GroupBy(x => x.Name).SelectMany(group => group.Select((child, index) => (child, index, count: group.Count()))))
        {
            if (capturedDuplicates.Contains(child))
                continue;
            var childPath = path + "/" + LossPathName(child.Name) + (count > 1 ? "[" + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]" : "");
            if (extensions is not null && child.Name == Ram + "ID" &&
                (element.Name == Ram + "PayeeTradeParty" || element.Name == Ram + "ShipToTradeParty") && element.Element(Ram + "GlobalID") is not null)
            {
                CaptureCiiExtension(extensions, child, childPath);
                continue;
            }
            if (extensions is not null && child.Name == Ram + "SpecifiedTaxRegistration" &&
                (element.Name == Ram + "SellerTradeParty" || element.Name == Ram + "BuyerTradeParty" || element.Name == Ram + "SellerTaxRepresentativeTradeParty"))
            {
                var scheme = (string?)child.Element(Ram + "ID")?.Attribute("schemeID");
                var modeledScheme = element.Name == Ram + "SellerTaxRepresentativeTradeParty" ? scheme == "VA" : scheme is "VA" or "FC";
                if (!modeledScheme || element.Elements(child.Name).First(x => (string?)x.Element(Ram + "ID")?.Attribute("schemeID") == scheme) != child)
                {
                    CaptureCiiExtension(extensions, child, childPath);
                    continue;
                }
            }
            if (extensions is not null && child.Name == Ram + "ProprietaryID" &&
                (element.Name == Ram + "PayeePartyCreditorFinancialAccount" || element.Name == Ram + "PayerPartyDebtorFinancialAccount") && element.Element(Ram + "IBANID") is not null)
            {
                CaptureCiiExtension(extensions, child, childPath);
                continue;
            }
            if (extensions is not null && child.Name == Ram + "TaxTotalAmount" && element.Name == Ram + "SpecifiedTradeSettlementHeaderMonetarySummation")
            {
                var currency = (string?)child.Attribute("currencyID") ?? documentCurrency;
                var taxCurrency = Text(element.Parent?.Element(Ram + "TaxCurrencyCode"));
                if (currency != documentCurrency && currency != taxCurrency || element.Elements(child.Name).First(x => ((string?)x.Attribute("currencyID") ?? documentCurrency) == currency) != child)
                {
                    CaptureCiiExtension(extensions, child, childPath);
                    continue;
                }
            }
            if (extensions is null && child.Name == Ram + "IncludedNote" && child.Element(Ram + "Content") is null)
            {
                CollectUnsupportedSubtree(child, losses, childPath);
                continue;
            }
            if (extensions is not null && child.Name == Ram + "IncludedNote" &&
                (element.Name == Rsm + "ExchangedDocument" && child.Element(Ram + "Content") is null ||
                 element.Name == Ram + "AssociatedDocumentLineDocument" && child != element.Elements(Ram + "IncludedNote").FirstOrDefault(x => x.Element(Ram + "Content") is not null)))
            {
                CaptureCiiExtension(extensions, child, childPath);
                continue;
            }
            if (extensions is not null && child.Name == Ram + "AdditionalReferencedDocument" && (element.Name == Ram + "ApplicableHeaderTradeAgreement" || element.Name == Ram + "SpecifiedLineTradeSettlement"))
            {
                var code = Text(child.Element(Ram + "TypeCode"));
                var supportedCode = element.Name == Ram + "ApplicableHeaderTradeAgreement" ? code is "916" or "50" or "130" : code == "130";
                var duplicateSingleton = (code is "50" or "130") && element.Elements(child.Name).Where(x => Text(x.Element(Ram + "TypeCode")) == code).FirstOrDefault() != child;
                if (!supportedCode || duplicateSingleton)
                {
                    CaptureCiiExtension(extensions, child, childPath);
                    continue;
                }
            }
            if (!supported.Contains(child.Name))
            {
                if (extensions is null)
                    CollectUnsupportedSubtree(child, losses, childPath);
                else
                    CaptureCiiExtension(extensions, child, childPath);
            }
            else
                CollectCiiLosses(child, losses, childPath, documentCurrency, extensions);
        }
        if (element.Name == Ram + "TaxTotalAmount" && element.Parent?.Name == Ram + "SpecifiedTradeSettlementHeaderMonetarySummation" && element.Attribute("currencyID") is null)
            losses.Add(path + "/@currencyID (missing tax total currency)");
        foreach (var attribute in element.Attributes().Where(x => !x.IsNamespaceDeclaration))
        {
            var modeled = attribute.Name.NamespaceName.Length == 0 && (attribute.Name.LocalName switch
            {
                "currencyID" => element.Name == Ram + "TaxTotalAmount" && element.Parent?.Name == Ram + "SpecifiedTradeSettlementHeaderMonetarySummation" &&
                    (string.Equals(attribute.Value, documentCurrency, StringComparison.Ordinal) || string.Equals(attribute.Value, Text(element.Parent?.Parent?.Element(Ram + "TaxCurrencyCode")), StringComparison.Ordinal)),
                "listID" or "listVersionID" => element.Name == Ram + "ClassCode" && element.Parent?.Name == Ram + "DesignatedProductClassification",
                "mimeCode" or "filename" => element.Name == Ram + "AttachmentBinaryObject" && element.Parent?.Name == Ram + "AdditionalReferencedDocument" && Text(element.Parent?.Element(Ram + "TypeCode")) == "916",
                "unitCode" => element.Name == Ram + "BilledQuantity" || (element.Name == Ram + "BasisQuantity" && (element.Parent?.Name == Ram + "NetPriceProductTradePrice" || element.Parent?.Name == Ram + "GrossPriceProductTradePrice")),
                "schemeID" => (element.Name == Ram + "GlobalID" && (element.Parent?.Name == Ram + "SpecifiedTradeProduct" || element.Parent?.Name == Ram + "SellerTradeParty" || element.Parent?.Name == Ram + "BuyerTradeParty" || element.Parent?.Name == Ram + "PayeeTradeParty" || element.Parent?.Name == Ram + "ShipToTradeParty")) || (element.Name == Ram + "URIID" && element.Parent?.Name == Ram + "URIUniversalCommunication") || (element.Name == Ram + "ID" && element.Parent?.Name == Ram + "SpecifiedLegalOrganization") || (element.Name == Ram + "ID" && element.Parent?.Name == Ram + "SpecifiedTaxRegistration" && (attribute.Value is "VA" or "FC")),
                "format" => (element.Name == Udt + "DateTimeString" || element.Name == Qdt + "DateTimeString" || element.Name == Udt + "DateString" && element.Parent?.Name == Ram + "TaxPointDate") && attribute.Value == "102",
                _ => false
            });
            if (!modeled)
            {
                var attributePath = path + "/@" + LossPathName(attribute.Name);
                if (extensions is null)
                    losses.Add(attributePath);
                else
                {
                    if (extensions.Count >= 10_000)
                        throw new FormatException("CII extension count exceeds the limit.");
                    extensions.Add(new InvoiceExtension(attributePath, path, -1, null, new InvoiceExtensionAttribute(attribute.Name.NamespaceName, attribute.Name.LocalName, attribute.Value)) { ParentSignature = CiiAnchorSignature(element) });
                }
            }
        }
    }

    private static InvoicePayment? ReadCiiPayment(XElement? node)
    {
        if (node is null)
            return null;
        var type = Text(node.Element(Ram + "TypeCode"));
        var account = Text(node.Element(Ram + "PayeePartyCreditorFinancialAccount")?.Element(Ram + "IBANID")) ?? Text(node.Element(Ram + "PayeePartyCreditorFinancialAccount")?.Element(Ram + "ProprietaryID"));
        var institution = Text(node.Element(Ram + "PayeeSpecifiedCreditorFinancialInstitution")?.Element(Ram + "BICID"));
        return type is null && account is null && institution is null ? null : new InvoicePayment(type, account, institution);
    }

    private static InvoiceAdjustment ReadCiiAdjustment(XElement element)
    {
        var tax = element.Element(Ram + "CategoryTradeTax");
        return new InvoiceAdjustment(Bool(element.Element(Ram + "ChargeIndicator")?.Element(Udt + "Indicator")),
            Decimal(element.Element(Ram + "ActualAmount")), Decimal(element.Element(Ram + "BasisAmount")),
            Decimal(element.Element(Ram + "CalculationPercent")), Text(element.Element(Ram + "ReasonCode")), Text(element.Element(Ram + "Reason")),
            Text(tax?.Element(Ram + "CategoryCode")), Decimal(tax?.Element(Ram + "RateApplicablePercent")), Text(tax?.Element(Ram + "TypeCode")));
    }

    private static InvoiceLine ReadCiiLine(XElement line)
    {
        var documentLine = line.Element(Ram + "AssociatedDocumentLineDocument");
        var product = line.Element(Ram + "SpecifiedTradeProduct");
        var agreement = line.Element(Ram + "SpecifiedLineTradeAgreement");
        var price = agreement?.Element(Ram + "NetPriceProductTradePrice")?.Element(Ram + "ChargeAmount");
        var delivery = line.Element(Ram + "SpecifiedLineTradeDelivery")?.Element(Ram + "BilledQuantity");
        var settlement = line.Element(Ram + "SpecifiedLineTradeSettlement");
        var amount = settlement?.Element(Ram + "SpecifiedTradeSettlementLineMonetarySummation")?.Element(Ram + "LineTotalAmount");
        var tax = settlement?.Element(Ram + "ApplicableTradeTax");
        return new InvoiceLine(Text(documentLine?.Element(Ram + "LineID")), Text(product?.Element(Ram + "Name")),
            Decimal(delivery), (string?)delivery?.Attribute("unitCode"), Decimal(price), Decimal(amount),
            Text(tax?.Element(Ram + "CategoryCode")), Decimal(tax?.Element(Ram + "RateApplicablePercent")), Text(tax?.Element(Ram + "TypeCode")),
            settlement?.Elements(Ram + "SpecifiedTradeAllowanceCharge").Any() == true
                ? settlement!.Elements(Ram + "SpecifiedTradeAllowanceCharge").Select(ReadCiiAdjustment).ToArray() : null,
            Decimal(agreement?.Element(Ram + "NetPriceProductTradePrice")?.Element(Ram + "BasisQuantity") ?? agreement?.Element(Ram + "GrossPriceProductTradePrice")?.Element(Ram + "BasisQuantity")),
            (string?)(agreement?.Element(Ram + "NetPriceProductTradePrice")?.Element(Ram + "BasisQuantity") ?? agreement?.Element(Ram + "GrossPriceProductTradePrice")?.Element(Ram + "BasisQuantity"))?.Attribute("unitCode"),
            Text(product?.Element(Ram + "Description")), Text(product?.Element(Ram + "SellerAssignedID")), Text(product?.Element(Ram + "BuyerAssignedID")),
            Text(product?.Element(Ram + "GlobalID")), (string?)product?.Element(Ram + "GlobalID")?.Attribute("schemeID"),
            Text(agreement?.Element(Ram + "BuyerOrderReferencedDocument")?.Element(Ram + "LineID")),
            Text(documentLine?.Elements(Ram + "IncludedNote").FirstOrDefault(x => x.Element(Ram + "Content") is not null)?.Element(Ram + "Content")),
            Text(product?.Element(Ram + "OriginTradeCountry")?.Element(Ram + "ID")), ReadCiiClassifications(product),
            Text(settlement?.Element(Ram + "ReceivableSpecifiedTradeAccountingAccount")?.Element(Ram + "ID")),
            CiiDate(settlement?.Element(Ram + "BillingSpecifiedPeriod")?.Element(Ram + "StartDateTime")?.Element(Udt + "DateTimeString")),
            CiiDate(settlement?.Element(Ram + "BillingSpecifiedPeriod")?.Element(Ram + "EndDateTime")?.Element(Udt + "DateTimeString")))
        {
            Attributes = product?.Elements(Ram + "ApplicableProductCharacteristic").Select(x => new InvoiceItemAttribute(RawText(x.Element(Ram + "Description")), RawText(x.Element(Ram + "Value")))).ToArray() ?? Array.Empty<InvoiceItemAttribute>(),
            GrossUnitPrice = Decimal(agreement?.Element(Ram + "GrossPriceProductTradePrice")?.Element(Ram + "ChargeAmount")),
            HasSeparateGrossPriceBase = agreement?.Element(Ram + "GrossPriceProductTradePrice") is not null,
            GrossPriceBaseQuantity = Decimal(agreement?.Element(Ram + "GrossPriceProductTradePrice")?.Element(Ram + "BasisQuantity")),
            GrossPriceBaseUnitCode = (string?)agreement?.Element(Ram + "GrossPriceProductTradePrice")?.Element(Ram + "BasisQuantity")?.Attribute("unitCode"),
            SuppressNetPriceBase = agreement?.Element(Ram + "NetPriceProductTradePrice")?.Element(Ram + "BasisQuantity") is null && agreement?.Element(Ram + "GrossPriceProductTradePrice")?.Element(Ram + "BasisQuantity") is not null,
            PriceDiscountAmount = Decimal(agreement?.Element(Ram + "GrossPriceProductTradePrice")?.Element(Ram + "AppliedTradeAllowanceCharge")?.Element(Ram + "ActualAmount")),
            InvoicedObjectId = Text(settlement?.Elements(Ram + "AdditionalReferencedDocument").FirstOrDefault(x => Text(x.Element(Ram + "TypeCode")) == "130")?.Element(Ram + "IssuerAssignedID")),
            InvoicedObjectScheme = Text(settlement?.Elements(Ram + "AdditionalReferencedDocument").FirstOrDefault(x => Text(x.Element(Ram + "TypeCode")) == "130")?.Element(Ram + "ReferenceTypeCode"))
        };
    }

    private static IReadOnlyList<InvoiceItemClassification>? ReadCiiClassifications(XElement? product)
    {
        var codes = product?.Elements(Ram + "DesignatedProductClassification").Select(x => x.Element(Ram + "ClassCode")).ToArray();
        return codes is { Length: > 0 } ? codes.Select(x => new InvoiceItemClassification(Text(x), (string?)x?.Attribute("listID"), (string?)x?.Attribute("listVersionID"))).ToArray() : null;
    }

    private static XElement WriteUbl(InvoiceDocument d, XNamespace rootNs, string rootName)
    {
        var root = new XElement(rootNs + rootName,
            new XAttribute(XNamespace.Xmlns + "cbc", Cbc), new XAttribute(XNamespace.Xmlns + "cac", Cac));
        Add(root, Cbc + "CustomizationID", d.CustomizationId);
        Add(root, Cbc + "ProfileID", d.ProcessId);
        Add(root, Cbc + "ID", d.Id);
        if (d.IsCopy is not null)
            Add(root, Cbc + "CopyIndicator", XmlConvert.ToString(d.IsCopy.Value));
        Add(root, Cbc + "IssueDate", d.IssueDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        if (d.Syntax == InvoiceSyntax.UblInvoice)
            Add(root, Cbc + "DueDate", d.DueDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        Add(root, Cbc + (d.Syntax == InvoiceSyntax.UblInvoice ? "InvoiceTypeCode" : "CreditNoteTypeCode"), d.TypeCode);
        Add(root, Cbc + "Note", EncodeUblNote(d.Note, d.NoteSubjectCode));
        for (var i = 0; i < d.AdditionalNotes.Count; i++)
            Add(root, Cbc + "Note", EncodeUblNote(d.AdditionalNotes[i], d.AdditionalNoteSubjectCodes.Count == 0 ? null : d.AdditionalNoteSubjectCodes[i]));
        Add(root, Cbc + "TaxPointDate", d.TaxPointDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        Add(root, Cbc + "DocumentCurrencyCode", d.CurrencyCode);
        Add(root, Cbc + "TaxCurrencyCode", d.TaxAccountingCurrencyCode);
        Add(root, Cbc + "AccountingCost", d.BuyerAccountingReference);
        Add(root, Cbc + "BuyerReference", d.BuyerReference);
        if (d.PeriodStart is not null || d.PeriodEnd is not null || d.TaxPointDateCode is not null)
        {
            var period = new XElement(Cac + "InvoicePeriod");
            Add(period, Cbc + "StartDate", d.PeriodStart?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            Add(period, Cbc + "EndDate", d.PeriodEnd?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            Add(period, Cbc + "DescriptionCode", d.TaxPointDateCode);
            root.Add(period);
        }
        if (d.PurchaseOrderReference is not null || d.SalesOrderReference is not null)
        {
            var order = new XElement(Cac + "OrderReference");
            Add(order, Cbc + "ID", d.PurchaseOrderReference);
            Add(order, Cbc + "SalesOrderID", d.SalesOrderReference);
            root.Add(order);
        }
        if (d.ReferencedInvoiceId is not null || d.ReferencedInvoiceDate is not null)
        {
            var reference = new XElement(Cac + "InvoiceDocumentReference");
            Add(reference, Cbc + "ID", d.ReferencedInvoiceId);
            Add(reference, Cbc + "IssueDate", d.ReferencedInvoiceDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            root.Add(new XElement(Cac + "BillingReference", reference));
        }
        foreach (var preceding in d.AdditionalInvoiceReferences)
        {
            var reference = new XElement(Cac + "InvoiceDocumentReference");
            Add(reference, Cbc + "ID", preceding.Id);
            Add(reference, Cbc + "IssueDate", preceding.IssueDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            root.Add(new XElement(Cac + "BillingReference", reference));
        }
        if (d.DespatchAdviceReference is not null)
            root.Add(new XElement(Cac + "DespatchDocumentReference", new XElement(Cbc + "ID", d.DespatchAdviceReference)));
        if (d.ReceivingAdviceReference is not null)
            root.Add(new XElement(Cac + "ReceiptDocumentReference", new XElement(Cbc + "ID", d.ReceivingAdviceReference)));
        if (d.TenderReference is not null)
            root.Add(new XElement(Cac + "OriginatorDocumentReference", new XElement(Cbc + "ID", d.TenderReference)));
        if (d.ContractReference is not null)
            root.Add(new XElement(Cac + "ContractDocumentReference", new XElement(Cbc + "ID", d.ContractReference)));
        foreach (var document in d.SupportingDocuments)
        {
            var reference = new XElement(Cac + "AdditionalDocumentReference");
            Add(reference, Cbc + "ID", document.Id);
            Add(reference, Cbc + "DocumentDescription", document.Description);
            if (document.Uri is not null || document.Content is not null)
            {
                var attachment = new XElement(Cac + "Attachment");
                if (document.Content is not null)
                    attachment.Add(new XElement(Cbc + "EmbeddedDocumentBinaryObject", new XAttribute("mimeCode", document.MimeType!), new XAttribute("filename", document.FileName!), Convert.ToBase64String(document.Content)));
                if (document.Uri is not null)
                    attachment.Add(new XElement(Cac + "ExternalReference", new XElement(Cbc + "URI", document.Uri)));
                reference.Add(attachment);
            }
            root.Add(reference);
        }
        if (d.InvoicedObjectId is not null)
        {
            var id = new XElement(Cbc + "ID", d.InvoicedObjectId);
            if (d.InvoicedObjectScheme is not null)
                id.SetAttributeValue("schemeID", d.InvoicedObjectScheme);
            root.Add(new XElement(Cac + "AdditionalDocumentReference", id, new XElement(Cbc + "DocumentTypeCode", "130")));
        }
        if (d.ProjectReference is not null)
        {
            if (d.Syntax == InvoiceSyntax.UblCreditNote)
                root.Add(new XElement(Cac + "AdditionalDocumentReference", new XElement(Cbc + "ID", d.ProjectReference), new XElement(Cbc + "DocumentTypeCode", "50")));
            else
                root.Add(new XElement(Cac + "ProjectReference", new XElement(Cbc + "ID", d.ProjectReference)));
        }
        AddParty(root, "AccountingSupplierParty", d.Seller);
        AddParty(root, "AccountingCustomerParty", d.Buyer);
        AddUblPayee(root, d.Payee);
        AddUblCreditor(root, d.CreditorIdentifier, d.CreditorIdentifierParty);
        AddUblTaxRepresentative(root, d.TaxRepresentative);
        AddUblDelivery(root, d.Delivery, d.DeliveryDate);
        if (d.Payment is not null || d.PaymentReference is not null || d.PaymentAccountName is not null || d.PaymentMeansText is not null || d.PaymentCard is not null || d.DirectDebit is not null || d.Syntax == InvoiceSyntax.UblCreditNote && d.DueDate is not null)
        {
            var payment = new XElement(Cac + "PaymentMeans");
            Add(payment, Cbc + "PaymentMeansCode", d.Payment?.MeansCode);
            if (d.Syntax == InvoiceSyntax.UblCreditNote)
                Add(payment, Cbc + "PaymentDueDate", d.DueDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            Add(payment, Cbc + "InstructionNote", d.PaymentMeansText);
            Add(payment, Cbc + "PaymentID", d.PaymentReference);
            if (d.PaymentCard is { } card)
            {
                if (string.IsNullOrEmpty(card.PrimaryAccountNumber) || card.PrimaryAccountNumber[0] is < '0' or > '9')
                    throw new ArgumentException("A card account requires an initial network digit for UBL.");
                var cardNode = new XElement(Cac + "CardAccount", new XElement(Cbc + "PrimaryAccountNumberID", card.PrimaryAccountNumber), new XElement(Cbc + "NetworkID", card.PrimaryAccountNumber[..1]));
                Add(cardNode, Cbc + "HolderName", card.HolderName);
                payment.Add(cardNode);
            }
            if (d.PaymentAccountName is not null || d.Payment is not null && (d.Payment.AccountId is not null || d.Payment.FinancialInstitutionId is not null))
            {
                var account = new XElement(Cac + "PayeeFinancialAccount");
                Add(account, Cbc + "ID", d.Payment?.AccountId);
                Add(account, Cbc + "Name", d.PaymentAccountName);
                if (d.Payment?.FinancialInstitutionId is { } institutionId)
                    account.Add(new XElement(Cac + "FinancialInstitutionBranch", new XElement(Cbc + "ID", institutionId)));
                payment.Add(account);
            }
            if (d.DirectDebit is { } debit)
            {
                var mandate = new XElement(Cac + "PaymentMandate");
                Add(mandate, Cbc + "ID", debit.MandateId);
                if (debit.DebitedAccountId is not null)
                    mandate.Add(new XElement(Cac + "PayerFinancialAccount", new XElement(Cbc + "ID", debit.DebitedAccountId)));
                payment.Add(mandate);
            }
            root.Add(payment);
        }
        foreach (var additionalPayment in d.AdditionalPayments)
            root.Add(UblAdditionalPayment(additionalPayment));
        if (d.PaymentTerms is not null)
            root.Add(new XElement(Cac + "PaymentTerms", new XElement(Cbc + "Note", d.PaymentTerms)));
        foreach (var adjustment in d.Adjustments)
            root.Add(UblAdjustment(adjustment, d.CurrencyCode));
        var lineElements = new List<XElement>();
        foreach (var line in d.Lines)
        {
            var lineName = d.Syntax == InvoiceSyntax.UblInvoice ? "InvoiceLine" : "CreditNoteLine";
            var quantityName = d.Syntax == InvoiceSyntax.UblInvoice ? "InvoicedQuantity" : "CreditedQuantity";
            var element = new XElement(Cac + lineName);
            Add(element, Cbc + "ID", line.Id);
            Add(element, Cbc + "Note", line.LineNote);
            if (line.Quantity is not null)
            {
                var quantity = new XElement(Cbc + quantityName, Format(line.Quantity));
                if (line.UnitCode is not null)
                    quantity.SetAttributeValue("unitCode", line.UnitCode);
                element.Add(quantity);
            }
            AddAmount(element, "LineExtensionAmount", line.NetAmount, d.CurrencyCode);
            Add(element, Cbc + "AccountingCost", line.BuyerAccountingReference);
            if (line.PeriodStart is not null || line.PeriodEnd is not null)
            {
                var period = new XElement(Cac + "InvoicePeriod");
                Add(period, Cbc + "StartDate", line.PeriodStart?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
                Add(period, Cbc + "EndDate", line.PeriodEnd?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
                element.Add(period);
            }
            if (line.PurchaseOrderLineId is not null)
                element.Add(new XElement(Cac + "OrderLineReference", new XElement(Cbc + "LineID", line.PurchaseOrderLineId)));
            if (line.InvoicedObjectId is not null)
            {
                var id = new XElement(Cbc + "ID", line.InvoicedObjectId);
                if (line.InvoicedObjectScheme is not null)
                    id.SetAttributeValue("schemeID", line.InvoicedObjectScheme);
                element.Add(new XElement(Cac + "DocumentReference", id, new XElement(Cbc + "DocumentTypeCode", "130")));
            }
            if (line.Adjustments is not null)
                foreach (var adjustment in line.Adjustments)
                    element.Add(UblAdjustment(adjustment, d.CurrencyCode));
            var item = new XElement(Cac + "Item");
            Add(item, Cbc + "Description", line.ItemDetail);
            Add(item, Cbc + "Name", line.Description);
            if (line.BuyerItemId is not null)
                item.Add(new XElement(Cac + "BuyersItemIdentification", new XElement(Cbc + "ID", line.BuyerItemId)));
            if (line.SellerItemId is not null)
                item.Add(new XElement(Cac + "SellersItemIdentification", new XElement(Cbc + "ID", line.SellerItemId)));
            if (line.StandardItemId is not null)
            {
                var itemId = new XElement(Cbc + "ID", line.StandardItemId);
                if (line.StandardItemScheme is not null)
                    itemId.SetAttributeValue("schemeID", line.StandardItemScheme);
                item.Add(new XElement(Cac + "StandardItemIdentification", itemId));
            }
            if (line.OriginCountryCode is not null)
                item.Add(new XElement(Cac + "OriginCountry", new XElement(Cbc + "IdentificationCode", line.OriginCountryCode)));
            if (line.Classifications is not null)
                foreach (var classification in line.Classifications)
                {
                    var code = new XElement(Cbc + "ItemClassificationCode", classification.Code ?? "");
                    if (classification.Scheme is not null)
                        code.SetAttributeValue("listID", classification.Scheme);
                    if (classification.SchemeVersion is not null)
                        code.SetAttributeValue("listVersionID", classification.SchemeVersion);
                    item.Add(new XElement(Cac + "CommodityClassification", code));
                }
            if (line.TaxCategoryCode is not null)
            {
                var category = new XElement(Cac + "ClassifiedTaxCategory");
                Add(category, Cbc + "ID", line.TaxCategoryCode);
                Add(category, Cbc + "Percent", Format(line.TaxPercent));
                if (line.TaxSchemeCode is not null)
                    category.Add(new XElement(Cac + "TaxScheme", new XElement(Cbc + "ID", line.TaxSchemeCode)));
                item.Add(category);
            }
            foreach (var attribute in line.Attributes)
            {
                var property = new XElement(Cac + "AdditionalItemProperty");
                Add(property, Cbc + "Name", attribute.Name);
                Add(property, Cbc + "Value", attribute.Value);
                item.Add(property);
            }
            element.Add(item);
            var price = new XElement(Cac + "Price");
            AddAmount(price, "PriceAmount", line.UnitPrice, d.CurrencyCode);
            if (line.PriceBaseQuantity is not null)
            {
                var basis = new XElement(Cbc + "BaseQuantity", Format(line.PriceBaseQuantity));
                if (line.PriceBaseUnitCode is not null)
                    basis.SetAttributeValue("unitCode", line.PriceBaseUnitCode);
                price.Add(basis);
            }
            if (line.GrossUnitPrice is not null || line.PriceDiscountAmount is not null)
            {
                var priceDiscount = new XElement(Cac + "AllowanceCharge", new XElement(Cbc + "ChargeIndicator", "false"));
                AddAmount(priceDiscount, "Amount", line.PriceDiscountAmount, d.CurrencyCode);
                AddAmount(priceDiscount, "BaseAmount", line.GrossUnitPrice, d.CurrencyCode);
                price.Add(priceDiscount);
            }
            element.Add(price);
            lineElements.Add(element);
        }
        if (d.TaxSubtotals.Count > 0 || d.Totals?.TaxAmount is not null)
        {
            var total = new XElement(Cac + "TaxTotal");
            AddAmount(total, "TaxAmount", d.Totals?.TaxAmount, d.CurrencyCode);
            foreach (var t in d.TaxSubtotals)
            {
                var sub = new XElement(Cac + "TaxSubtotal");
                AddAmount(sub, "TaxableAmount", t.TaxableAmount, d.CurrencyCode);
                AddAmount(sub, "TaxAmount", t.TaxAmount, d.CurrencyCode);
                var category = new XElement(Cac + "TaxCategory");
                Add(category, Cbc + "ID", t.CategoryCode);
                Add(category, Cbc + "Percent", Format(t.Percent));
                Add(category, Cbc + "TaxExemptionReasonCode", t.ExemptionReasonCode);
                Add(category, Cbc + "TaxExemptionReason", t.ExemptionReason);
                if (t.TaxSchemeCode is not null)
                    category.Add(new XElement(Cac + "TaxScheme", new XElement(Cbc + "ID", t.TaxSchemeCode)));
                sub.Add(category);
                total.Add(sub);
            }
            root.Add(total);
        }
        if (d.TaxAccountingAmount is not null)
        {
            var accountingTax = new XElement(Cac + "TaxTotal");
            AddAmount(accountingTax, "TaxAmount", d.TaxAccountingAmount, d.TaxAccountingCurrencyCode);
            root.Add(accountingTax);
        }
        if (d.Totals is not null)
        {
            var t = d.Totals;
            var total = new XElement(Cac + "LegalMonetaryTotal");
            AddAmount(total, "LineExtensionAmount", t.LineExtensionAmount, d.CurrencyCode);
            AddAmount(total, "TaxExclusiveAmount", t.TaxExclusiveAmount, d.CurrencyCode);
            AddAmount(total, "TaxInclusiveAmount", t.TaxInclusiveAmount, d.CurrencyCode);
            AddAmount(total, "AllowanceTotalAmount", t.AllowanceTotalAmount, d.CurrencyCode);
            AddAmount(total, "ChargeTotalAmount", t.ChargeTotalAmount, d.CurrencyCode);
            AddAmount(total, "PrepaidAmount", t.PrepaidAmount, d.CurrencyCode);
            AddAmount(total, "PayableRoundingAmount", t.PayableRoundingAmount, d.CurrencyCode);
            AddAmount(total, "PayableAmount", t.PayableAmount, d.CurrencyCode);
            root.Add(total);
        }
        root.Add(lineElements);
        return root;
    }

    private static XElement WriteCii(InvoiceDocument d)
    {
        var root = new XElement(Rsm + "CrossIndustryInvoice", new XAttribute(XNamespace.Xmlns + "ram", Ram), new XAttribute(XNamespace.Xmlns + "udt", Udt), new XAttribute(XNamespace.Xmlns + "qdt", Qdt));
        root.Add(new XElement(Rsm + "ExchangedDocumentContext",
            d.IsTest is null ? null : new XElement(Ram + "TestIndicator", new XElement(Udt + "Indicator", XmlConvert.ToString(d.IsTest.Value))),
            d.ProcessId is null ? null : new XElement(Ram + "BusinessProcessSpecifiedDocumentContextParameter", new XElement(Ram + "ID", d.ProcessId)),
            new XElement(Ram + "GuidelineSpecifiedDocumentContextParameter", new XElement(Ram + "ID", d.CustomizationId ?? ""))));
        root.Add(new XElement(Rsm + "ExchangedDocument", new XElement(Ram + "ID", d.Id ?? ""),
            d.TypeCode is null ? null : new XElement(Ram + "TypeCode", d.TypeCode),
            d.IssueDate is null ? null : new XElement(Ram + "IssueDateTime", new XElement(Udt + "DateTimeString", new XAttribute("format", "102"), d.IssueDate.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))),
            d.IsCopy is null ? null : new XElement(Ram + "CopyIndicator", new XElement(Udt + "Indicator", XmlConvert.ToString(d.IsCopy.Value))),
            d.Note is null ? null : CiiNote(d.Note, d.NoteSubjectCode),
            d.AdditionalNotes.Select((note, i) => CiiNote(note, d.AdditionalNoteSubjectCodes.Count == 0 ? null : d.AdditionalNoteSubjectCodes[i]))));
        var agreement = new XElement(Ram + "ApplicableHeaderTradeAgreement");
        Add(agreement, Ram + "BuyerReference", d.BuyerReference);
        agreement.Add(CiiParty("SellerTradeParty", d.Seller), CiiParty("BuyerTradeParty", d.Buyer));
        agreement.Add(CiiTaxRepresentative(d.TaxRepresentative));
        if (d.SalesOrderReference is not null)
            agreement.Add(new XElement(Ram + "SellerOrderReferencedDocument", new XElement(Ram + "IssuerAssignedID", d.SalesOrderReference)));
        if (d.PurchaseOrderReference is not null)
            agreement.Add(new XElement(Ram + "BuyerOrderReferencedDocument", new XElement(Ram + "IssuerAssignedID", d.PurchaseOrderReference)));
        if (d.ContractReference is not null)
            agreement.Add(new XElement(Ram + "ContractReferencedDocument", new XElement(Ram + "IssuerAssignedID", d.ContractReference)));
        foreach (var document in d.SupportingDocuments)
        {
            var reference = new XElement(Ram + "AdditionalReferencedDocument");
            Add(reference, Ram + "IssuerAssignedID", document.Id);
            Add(reference, Ram + "URIID", document.Uri);
            Add(reference, Ram + "TypeCode", "916");
            Add(reference, Ram + "Name", document.Description);
            if (document.Content is not null)
                reference.Add(new XElement(Ram + "AttachmentBinaryObject", new XAttribute("mimeCode", document.MimeType!), new XAttribute("filename", document.FileName!), Convert.ToBase64String(document.Content)));
            agreement.Add(reference);
        }
        if (d.TenderReference is not null)
            agreement.Add(new XElement(Ram + "AdditionalReferencedDocument", new XElement(Ram + "IssuerAssignedID", d.TenderReference), new XElement(Ram + "TypeCode", "50")));
        if (d.InvoicedObjectId is not null)
        {
            var reference = new XElement(Ram + "AdditionalReferencedDocument", new XElement(Ram + "IssuerAssignedID", d.InvoicedObjectId), new XElement(Ram + "TypeCode", "130"));
            Add(reference, Ram + "ReferenceTypeCode", d.InvoicedObjectScheme);
            agreement.Add(reference);
        }
        if (d.ProjectReference is not null || d.ProjectName is not null)
        {
            var project = new XElement(Ram + "SpecifiedProcuringProject");
            Add(project, Ram + "ID", d.ProjectReference);
            Add(project, Ram + "Name", d.ProjectName);
            agreement.Add(project);
        }
        var lines = d.Lines.Select(CiiLine).ToArray();
        var settlement = new XElement(Ram + "ApplicableHeaderTradeSettlement");
        Add(settlement, Ram + "CreditorReferenceID", d.CreditorIdentifier);
        Add(settlement, Ram + "PaymentReference", d.PaymentReference);
        Add(settlement, Ram + "TaxCurrencyCode", d.TaxAccountingCurrencyCode);
        Add(settlement, Ram + "InvoiceCurrencyCode", d.CurrencyCode);
        settlement.Add(CiiPayee(d.Payee));
        if (d.Payment is not null || d.PaymentAccountName is not null || d.PaymentMeansText is not null || d.PaymentCard is not null || d.DirectDebit?.DebitedAccountId is not null)
        {
            var payment = new XElement(Ram + "SpecifiedTradeSettlementPaymentMeans");
            Add(payment, Ram + "TypeCode", d.Payment?.MeansCode);
            Add(payment, Ram + "Information", d.PaymentMeansText);
            if (d.PaymentCard is { } card)
            {
                var cardNode = new XElement(Ram + "ApplicableTradeSettlementFinancialCard");
                Add(cardNode, Ram + "ID", card.PrimaryAccountNumber);
                Add(cardNode, Ram + "CardholderName", card.HolderName);
                payment.Add(cardNode);
            }
            if (d.DirectDebit?.DebitedAccountId is { } debtorAccount)
                payment.Add(new XElement(Ram + "PayerPartyDebtorFinancialAccount", new XElement(Ram + (d.DirectDebit?.AccountIsProprietary == true ? "ProprietaryID" : "IBANID"), debtorAccount)));
            if (d.Payment?.AccountId is not null || d.PaymentAccountName is not null)
            {
                var account = new XElement(Ram + "PayeePartyCreditorFinancialAccount");
                if (!d.PaymentAccountIsProprietary)
                    Add(account, Ram + "IBANID", d.Payment?.AccountId);
                Add(account, Ram + "AccountName", d.PaymentAccountName);
                if (d.PaymentAccountIsProprietary)
                    Add(account, Ram + "ProprietaryID", d.Payment?.AccountId);
                payment.Add(account);
            }
            if (d.Payment?.FinancialInstitutionId is { } institutionId)
                payment.Add(new XElement(Ram + "PayeeSpecifiedCreditorFinancialInstitution", new XElement(Ram + "BICID", institutionId)));
            settlement.Add(payment);
        }
        foreach (var additionalPayment in d.AdditionalPayments)
            settlement.Add(CiiAdditionalPayment(additionalPayment));
        foreach (var t in d.TaxSubtotals)
        {
            var tax = new XElement(Ram + "ApplicableTradeTax");
            AddCiiAmount(tax, "CalculatedAmount", t.TaxAmount, d.CurrencyCode);
            Add(tax, Ram + "TypeCode", t.TaxSchemeCode);
            Add(tax, Ram + "ExemptionReason", t.ExemptionReason);
            AddCiiAmount(tax, "BasisAmount", t.TaxableAmount, d.CurrencyCode);
            Add(tax, Ram + "CategoryCode", t.CategoryCode);
            Add(tax, Ram + "ExemptionReasonCode", t.ExemptionReasonCode);
            var taxPointDate = t.HasIndividualTaxPoint ? t.TaxPointDate : d.TaxPointDate;
            var taxPointCode = t.HasIndividualTaxPoint ? t.TaxPointDateCode : d.TaxPointDateCode;
            if (taxPointDate is not null)
                tax.Add(new XElement(Ram + "TaxPointDate", new XElement(Udt + "DateString", new XAttribute("format", "102"), taxPointDate.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            Add(tax, Ram + "DueDateTypeCode", UblTaxPointCode(taxPointCode));
            Add(tax, Ram + "RateApplicablePercent", Format(t.Percent));
            settlement.Add(tax);
        }
        if (d.PeriodStart is not null || d.PeriodEnd is not null)
        {
            var period = new XElement(Ram + "BillingSpecifiedPeriod");
            if (d.PeriodStart is not null)
                period.Add(new XElement(Ram + "StartDateTime", new XElement(Udt + "DateTimeString", new XAttribute("format", "102"), d.PeriodStart.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            if (d.PeriodEnd is not null)
                period.Add(new XElement(Ram + "EndDateTime", new XElement(Udt + "DateTimeString", new XAttribute("format", "102"), d.PeriodEnd.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            settlement.Add(period);
        }
        foreach (var adjustment in d.Adjustments)
            settlement.Add(CiiAdjustment(adjustment));
        if (d.DueDate is not null || d.PaymentTerms is not null || d.DirectDebit?.MandateId is not null)
        {
            var terms = new XElement(Ram + "SpecifiedTradePaymentTerms");
            Add(terms, Ram + "Description", d.PaymentTerms);
            if (d.DueDate is not null)
                terms.Add(new XElement(Ram + "DueDateDateTime", new XElement(Udt + "DateTimeString", new XAttribute("format", "102"), d.DueDate.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            Add(terms, Ram + "DirectDebitMandateID", d.DirectDebit?.MandateId);
            settlement.Add(terms);
        }
        if (d.Totals is not null)
        {
            var t = d.Totals;
            var sums = new XElement(Ram + "SpecifiedTradeSettlementHeaderMonetarySummation");
            AddCiiAmount(sums, "LineTotalAmount", t.LineExtensionAmount, d.CurrencyCode);
            AddCiiAmount(sums, "ChargeTotalAmount", t.ChargeTotalAmount, d.CurrencyCode);
            AddCiiAmount(sums, "AllowanceTotalAmount", t.AllowanceTotalAmount, d.CurrencyCode);
            AddCiiAmount(sums, "TaxBasisTotalAmount", t.TaxExclusiveAmount, d.CurrencyCode);
            AddCiiAmount(sums, "TaxTotalAmount", t.TaxAmount, d.CurrencyCode);
            AddCiiAmount(sums, "TaxTotalAmount", d.TaxAccountingAmount, d.TaxAccountingCurrencyCode);
            AddCiiAmount(sums, "RoundingAmount", t.PayableRoundingAmount, d.CurrencyCode);
            AddCiiAmount(sums, "GrandTotalAmount", t.TaxInclusiveAmount, d.CurrencyCode);
            AddCiiAmount(sums, "TotalPrepaidAmount", t.PrepaidAmount, d.CurrencyCode);
            AddCiiAmount(sums, "DuePayableAmount", t.PayableAmount, d.CurrencyCode);
            settlement.Add(sums);
        }
        if (d.ReferencedInvoiceId is not null || d.ReferencedInvoiceDate is not null)
        {
            var reference = new XElement(Ram + "InvoiceReferencedDocument");
            Add(reference, Ram + "IssuerAssignedID", d.ReferencedInvoiceId);
            if (d.ReferencedInvoiceDate is not null)
                reference.Add(new XElement(Ram + "FormattedIssueDateTime", new XElement(Qdt + "DateTimeString", new XAttribute("format", "102"), d.ReferencedInvoiceDate.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            settlement.Add(reference);
        }
        foreach (var preceding in d.AdditionalInvoiceReferences)
        {
            var reference = new XElement(Ram + "InvoiceReferencedDocument");
            Add(reference, Ram + "IssuerAssignedID", preceding.Id);
            if (preceding.IssueDate is not null)
                reference.Add(new XElement(Ram + "FormattedIssueDateTime", new XElement(Qdt + "DateTimeString", new XAttribute("format", "102"), preceding.IssueDate.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            settlement.Add(reference);
        }
        if (d.BuyerAccountingReference is not null)
            settlement.Add(new XElement(Ram + "ReceivableSpecifiedTradeAccountingAccount", new XElement(Ram + "ID", d.BuyerAccountingReference)));
        var headerDelivery = new XElement(Ram + "ApplicableHeaderTradeDelivery");
        headerDelivery.Add(CiiDelivery(d.Delivery));
        if (d.DeliveryDate is not null)
            headerDelivery.Add(new XElement(Ram + "ActualDeliverySupplyChainEvent", new XElement(Ram + "OccurrenceDateTime", new XElement(Udt + "DateTimeString", new XAttribute("format", "102"), d.DeliveryDate.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)))));
        if (d.DespatchAdviceReference is not null)
            headerDelivery.Add(new XElement(Ram + "DespatchAdviceReferencedDocument", new XElement(Ram + "IssuerAssignedID", d.DespatchAdviceReference)));
        if (d.ReceivingAdviceReference is not null)
            headerDelivery.Add(new XElement(Ram + "ReceivingAdviceReferencedDocument", new XElement(Ram + "IssuerAssignedID", d.ReceivingAdviceReference)));
        root.Add(new XElement(Rsm + "SupplyChainTradeTransaction", lines, agreement, headerDelivery, settlement));
        return root;
    }

    private static XElement UblAdjustment(InvoiceAdjustment adjustment, string? currency)
    {
        var node = new XElement(Cac + "AllowanceCharge");
        if (adjustment.IsCharge is not null)
            Add(node, Cbc + "ChargeIndicator", XmlConvert.ToString(adjustment.IsCharge.Value));
        Add(node, Cbc + "AllowanceChargeReasonCode", adjustment.ReasonCode);
        Add(node, Cbc + "AllowanceChargeReason", adjustment.Reason);
        Add(node, Cbc + "MultiplierFactorNumeric", Format(adjustment.Percent));
        AddAmount(node, "Amount", adjustment.Amount, currency);
        AddAmount(node, "BaseAmount", adjustment.BaseAmount, currency);
        if (adjustment.TaxCategoryCode is not null || adjustment.TaxPercent is not null || adjustment.TaxSchemeCode is not null)
        {
            var category = new XElement(Cac + "TaxCategory");
            Add(category, Cbc + "ID", adjustment.TaxCategoryCode);
            Add(category, Cbc + "Percent", Format(adjustment.TaxPercent));
            if (adjustment.TaxSchemeCode is not null)
                category.Add(new XElement(Cac + "TaxScheme", new XElement(Cbc + "ID", adjustment.TaxSchemeCode)));
            node.Add(category);
        }
        return node;
    }

    private static XElement CiiAdjustment(InvoiceAdjustment adjustment)
    {
        var node = new XElement(Ram + "SpecifiedTradeAllowanceCharge");
        if (adjustment.IsCharge is not null)
            node.Add(new XElement(Ram + "ChargeIndicator", new XElement(Udt + "Indicator", XmlConvert.ToString(adjustment.IsCharge.Value))));
        Add(node, Ram + "CalculationPercent", Format(adjustment.Percent));
        AddCiiAmount(node, "BasisAmount", adjustment.BaseAmount, null);
        AddCiiAmount(node, "ActualAmount", adjustment.Amount, null);
        Add(node, Ram + "ReasonCode", adjustment.ReasonCode);
        Add(node, Ram + "Reason", adjustment.Reason);
        if (adjustment.TaxCategoryCode is not null || adjustment.TaxPercent is not null || adjustment.TaxSchemeCode is not null)
        {
            var tax = new XElement(Ram + "CategoryTradeTax");
            Add(tax, Ram + "TypeCode", adjustment.TaxSchemeCode);
            Add(tax, Ram + "CategoryCode", adjustment.TaxCategoryCode);
            Add(tax, Ram + "RateApplicablePercent", Format(adjustment.TaxPercent));
            node.Add(tax);
        }
        return node;
    }

    private static XElement CiiLine(InvoiceLine line)
    {
        var delivery = new XElement(Ram + "SpecifiedLineTradeDelivery");
        if (line.Quantity is not null)
        {
            var quantity = new XElement(Ram + "BilledQuantity", Format(line.Quantity));
            if (line.UnitCode is not null)
                quantity.SetAttributeValue("unitCode", line.UnitCode);
            delivery.Add(quantity);
        }
        var settlement = new XElement(Ram + "SpecifiedLineTradeSettlement");
        var sums = new XElement(Ram + "SpecifiedTradeSettlementLineMonetarySummation");
        AddCiiAmount(sums, "LineTotalAmount", line.NetAmount, null);
        if (line.TaxCategoryCode is not null)
        {
            var tax = new XElement(Ram + "ApplicableTradeTax");
            Add(tax, Ram + "TypeCode", line.TaxSchemeCode);
            Add(tax, Ram + "CategoryCode", line.TaxCategoryCode);
            Add(tax, Ram + "RateApplicablePercent", Format(line.TaxPercent));
            settlement.Add(tax);
        }
        if (line.PeriodStart is not null || line.PeriodEnd is not null)
        {
            var period = new XElement(Ram + "BillingSpecifiedPeriod");
            if (line.PeriodStart is not null)
                period.Add(new XElement(Ram + "StartDateTime", new XElement(Udt + "DateTimeString", new XAttribute("format", "102"), line.PeriodStart.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            if (line.PeriodEnd is not null)
                period.Add(new XElement(Ram + "EndDateTime", new XElement(Udt + "DateTimeString", new XAttribute("format", "102"), line.PeriodEnd.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            settlement.Add(period);
        }
        if (line.Adjustments is not null)
            foreach (var adjustment in line.Adjustments)
                settlement.Add(CiiAdjustment(adjustment));
        settlement.Add(sums);
        if (line.InvoicedObjectId is not null)
        {
            var reference = new XElement(Ram + "AdditionalReferencedDocument", new XElement(Ram + "IssuerAssignedID", line.InvoicedObjectId), new XElement(Ram + "TypeCode", "130"));
            Add(reference, Ram + "ReferenceTypeCode", line.InvoicedObjectScheme);
            settlement.Add(reference);
        }
        if (line.BuyerAccountingReference is not null)
            settlement.Add(new XElement(Ram + "ReceivableSpecifiedTradeAccountingAccount", new XElement(Ram + "ID", line.BuyerAccountingReference)));
        var agreement = new XElement(Ram + "SpecifiedLineTradeAgreement", new XElement(Ram + "NetPriceProductTradePrice"));
        if (line.GrossUnitPrice is not null || line.PriceDiscountAmount is not null)
        {
            var gross = new XElement(Ram + "GrossPriceProductTradePrice");
            AddCiiAmount(gross, "ChargeAmount", line.GrossUnitPrice, null);
            var grossBasisQuantity = line.HasSeparateGrossPriceBase ? line.GrossPriceBaseQuantity : line.PriceBaseQuantity;
            var grossBasisUnit = line.HasSeparateGrossPriceBase ? line.GrossPriceBaseUnitCode : line.PriceBaseUnitCode;
            if (grossBasisQuantity is not null)
            {
                var basis = new XElement(Ram + "BasisQuantity", Format(grossBasisQuantity));
                if (grossBasisUnit is not null)
                    basis.SetAttributeValue("unitCode", grossBasisUnit);
                gross.Add(basis);
            }
            if (line.PriceDiscountAmount is not null)
                gross.Add(new XElement(Ram + "AppliedTradeAllowanceCharge", new XElement(Ram + "ChargeIndicator", new XElement(Udt + "Indicator", "false")), new XElement(Ram + "ActualAmount", Format(line.PriceDiscountAmount))));
            agreement.AddFirst(gross);
        }
        if (line.PurchaseOrderLineId is not null)
            agreement.AddFirst(new XElement(Ram + "BuyerOrderReferencedDocument", new XElement(Ram + "LineID", line.PurchaseOrderLineId)));
        AddCiiAmount(agreement.Element(Ram + "NetPriceProductTradePrice")!, "ChargeAmount", line.UnitPrice, null);
        if (line.PriceBaseQuantity is not null && !line.SuppressNetPriceBase)
        {
            var basis = new XElement(Ram + "BasisQuantity", Format(line.PriceBaseQuantity));
            if (line.PriceBaseUnitCode is not null)
                basis.SetAttributeValue("unitCode", line.PriceBaseUnitCode);
            agreement.Element(Ram + "NetPriceProductTradePrice")!.Add(basis);
        }
        var product = new XElement(Ram + "SpecifiedTradeProduct");
        if (line.StandardItemId is not null)
        {
            var id = new XElement(Ram + "GlobalID", line.StandardItemId);
            if (line.StandardItemScheme is not null)
                id.SetAttributeValue("schemeID", line.StandardItemScheme);
            product.Add(id);
        }
        Add(product, Ram + "SellerAssignedID", line.SellerItemId);
        Add(product, Ram + "BuyerAssignedID", line.BuyerItemId);
        Add(product, Ram + "Name", line.Description);
        Add(product, Ram + "Description", line.ItemDetail);
        foreach (var attribute in line.Attributes)
        {
            var property = new XElement(Ram + "ApplicableProductCharacteristic");
            Add(property, Ram + "Description", attribute.Name);
            Add(property, Ram + "Value", attribute.Value);
            product.Add(property);
        }
        if (line.Classifications is not null)
            foreach (var classification in line.Classifications)
            {
                var code = new XElement(Ram + "ClassCode", classification.Code ?? "");
                if (classification.Scheme is not null)
                    code.SetAttributeValue("listID", classification.Scheme);
                if (classification.SchemeVersion is not null)
                    code.SetAttributeValue("listVersionID", classification.SchemeVersion);
                product.Add(new XElement(Ram + "DesignatedProductClassification", code));
            }
        if (line.OriginCountryCode is not null)
            product.Add(new XElement(Ram + "OriginTradeCountry", new XElement(Ram + "ID", line.OriginCountryCode)));
        var documentLine = new XElement(Ram + "AssociatedDocumentLineDocument", new XElement(Ram + "LineID", line.Id ?? ""));
        if (line.LineNote is not null)
            documentLine.Add(new XElement(Ram + "IncludedNote", new XElement(Ram + "Content", line.LineNote)));
        return new XElement(Ram + "IncludedSupplyChainTradeLineItem", documentLine, product, agreement, delivery, settlement);
    }

    private static InvoiceParty? ReadCiiParty(XElement? party)
    {
        if (party is null)
            return null;
        var uri = party.Element(Ram + "URIUniversalCommunication")?.Element(Ram + "URIID");
        var address = party.Element(Ram + "PostalTradeAddress");
        return new InvoiceParty(Text(party.Element(Ram + "Name")), Text(uri), (string?)uri?.Attribute("schemeID"),
            Text(party.Elements(Ram + "SpecifiedTaxRegistration").FirstOrDefault(x => (string?)x.Element(Ram + "ID")?.Attribute("schemeID") == "VA")?.Element(Ram + "ID")),
            Text(address?.Element(Ram + "CountryID")), Text(address?.Element(Ram + "LineOne")), Text(address?.Element(Ram + "LineTwo")),
            Text(address?.Element(Ram + "CityName")), Text(address?.Element(Ram + "PostcodeCode")), Text(address?.Element(Ram + "CountrySubDivisionName")),
            Text(party.Element(Ram + "SpecifiedLegalOrganization")?.Element(Ram + "ID")), (string?)party.Element(Ram + "SpecifiedLegalOrganization")?.Element(Ram + "ID")?.Attribute("schemeID"),
            Text(party.Element(Ram + "DefinedTradeContact")?.Element(Ram + "PersonName")),
            Text(party.Element(Ram + "DefinedTradeContact")?.Element(Ram + "TelephoneUniversalCommunication")?.Element(Ram + "CompleteNumber")),
            Text(party.Element(Ram + "DefinedTradeContact")?.Element(Ram + "EmailURIUniversalCommunication")?.Element(Ram + "URIID")),
            Text(address?.Element(Ram + "LineThree")), Text(party.Element(Ram + "GlobalID")), (string?)party.Element(Ram + "GlobalID")?.Attribute("schemeID"),
            Text(party.Element(Ram + "SpecifiedLegalOrganization")?.Element(Ram + "TradingBusinessName")), Text(party.Element(Ram + "Description")), Text(party.Element(Ram + "ID")))
        {
            TaxRegistrationId = Text(party.Elements(Ram + "SpecifiedTaxRegistration").FirstOrDefault(x => (string?)x.Element(Ram + "ID")?.Attribute("schemeID") == "FC")?.Element(Ram + "ID")),
            TaxRegistrationScheme = party.Elements(Ram + "SpecifiedTaxRegistration").Any(x => (string?)x.Element(Ram + "ID")?.Attribute("schemeID") == "FC") ? "FC" : null,
            AdditionalIdentifiers = ReadCiiAdditionalIdentifiers(party)
        };
    }

    private static XElement? CiiParty(string name, InvoiceParty? party)
    {
        if (party is null)
            return null;
        var result = new XElement(Ram + name);
        Add(result, Ram + "ID", party.PartyLocalId);
        foreach (var extra in party.AdditionalIdentifiers.Where(x => x.Scheme is null))
            Add(result, Ram + "ID", extra.Value);
        if (party.PartyGlobalId is not null)
        {
            var id = new XElement(Ram + "GlobalID", party.PartyGlobalId);
            if (party.PartyGlobalScheme is not null)
                id.SetAttributeValue("schemeID", party.PartyGlobalScheme);
            result.Add(id);
        }
        foreach (var extra in party.AdditionalIdentifiers.Where(x => x.Scheme is not null))
            result.Add(new XElement(Ram + "GlobalID", new XAttribute("schemeID", extra.Scheme!), extra.Value));
        Add(result, Ram + "Name", party.Name);
        Add(result, Ram + "Description", party.LegalInformation);
        if (party.CompanyId is not null || party.TradingName is not null)
        {
            var organization = new XElement(Ram + "SpecifiedLegalOrganization");
            if (party.CompanyId is not null)
            {
                var companyId = new XElement(Ram + "ID", party.CompanyId);
                if (party.CompanyScheme is not null)
                    companyId.SetAttributeValue("schemeID", party.CompanyScheme);
                organization.Add(companyId);
            }
            Add(organization, Ram + "TradingBusinessName", party.TradingName);
            result.Add(organization);
        }
        if (party.ContactName is not null || party.ContactTelephone is not null || party.ContactEmail is not null)
        {
            var contact = new XElement(Ram + "DefinedTradeContact");
            Add(contact, Ram + "PersonName", party.ContactName);
            if (party.ContactTelephone is not null)
                contact.Add(new XElement(Ram + "TelephoneUniversalCommunication", new XElement(Ram + "CompleteNumber", party.ContactTelephone)));
            if (party.ContactEmail is not null)
                contact.Add(new XElement(Ram + "EmailURIUniversalCommunication", new XElement(Ram + "URIID", party.ContactEmail)));
            result.Add(contact);
        }
        if (HasAddress(party))
        {
            var address = new XElement(Ram + "PostalTradeAddress");
            Add(address, Ram + "PostcodeCode", party.PostalCode);
            Add(address, Ram + "LineOne", party.Street);
            Add(address, Ram + "LineTwo", party.AdditionalStreet);
            Add(address, Ram + "LineThree", party.ThirdAddressLine);
            Add(address, Ram + "CityName", party.City);
            Add(address, Ram + "CountryID", party.CountryCode);
            Add(address, Ram + "CountrySubDivisionName", party.Region);
            result.Add(address);
        }
        if (party.EndpointId is not null)
        {
            var uri = new XElement(Ram + "URIID", party.EndpointId);
            if (party.EndpointScheme is not null)
                uri.SetAttributeValue("schemeID", party.EndpointScheme);
            result.Add(new XElement(Ram + "URIUniversalCommunication", uri));
        }
        if (party.VatId is not null)
            result.Add(new XElement(Ram + "SpecifiedTaxRegistration", new XElement(Ram + "ID", new XAttribute("schemeID", "VA"), party.VatId)));
        if (party.TaxRegistrationId is not null)
            result.Add(new XElement(Ram + "SpecifiedTaxRegistration", new XElement(Ram + "ID", new XAttribute("schemeID", "FC"), party.TaxRegistrationId)));
        return result;
    }

    private static void AddParty(XElement root, string name, InvoiceParty? party)
    {
        if (party is null)
            return;
        var node = new XElement(Cac + name, new XElement(Cac + "Party"));
        var p = node.Element(Cac + "Party")!;
        if (party.EndpointId is not null)
        {
            var endpoint = new XElement(Cbc + "EndpointID", party.EndpointId);
            if (party.EndpointScheme is not null)
                endpoint.SetAttributeValue("schemeID", party.EndpointScheme);
            p.Add(endpoint);
        }
        if (party.PartyLocalId is not null)
            p.Add(new XElement(Cac + "PartyIdentification", new XElement(Cbc + "ID", party.PartyLocalId)));
        if (party.PartyGlobalId is not null)
        {
            var id = new XElement(Cbc + "ID", party.PartyGlobalId);
            if (party.PartyGlobalScheme is not null)
                id.SetAttributeValue("schemeID", party.PartyGlobalScheme);
            p.Add(new XElement(Cac + "PartyIdentification", id));
        }
        foreach (var extra in party.AdditionalIdentifiers)
        {
            var id = new XElement(Cbc + "ID", extra.Value);
            if (extra.Scheme is not null)
                id.SetAttributeValue("schemeID", extra.Scheme);
            p.Add(new XElement(Cac + "PartyIdentification", id));
        }
        if (party.TradingName is not null)
            p.Add(new XElement(Cac + "PartyName", new XElement(Cbc + "Name", party.TradingName)));
        if (HasAddress(party))
        {
            var address = new XElement(Cac + "PostalAddress");
            Add(address, Cbc + "StreetName", party.Street);
            Add(address, Cbc + "AdditionalStreetName", party.AdditionalStreet);
            Add(address, Cbc + "CityName", party.City);
            Add(address, Cbc + "PostalZone", party.PostalCode);
            Add(address, Cbc + "CountrySubentity", party.Region);
            if (party.ThirdAddressLine is not null)
                address.Add(new XElement(Cac + "AddressLine", new XElement(Cbc + "Line", party.ThirdAddressLine)));
            if (party.CountryCode is not null)
                address.Add(new XElement(Cac + "Country", new XElement(Cbc + "IdentificationCode", party.CountryCode)));
            p.Add(address);
        }
        if (party.VatId is not null)
            p.Add(new XElement(Cac + "PartyTaxScheme", new XElement(Cbc + "CompanyID", party.VatId), new XElement(Cac + "TaxScheme", new XElement(Cbc + "ID", "VAT"))));
        if (party.TaxRegistrationId is not null)
            p.Add(new XElement(Cac + "PartyTaxScheme", new XElement(Cbc + "CompanyID", party.TaxRegistrationId), new XElement(Cac + "TaxScheme", new XElement(Cbc + "ID", party.TaxRegistrationScheme ?? "FC"))));
        if (party.Name is not null || party.CompanyId is not null || party.LegalInformation is not null)
        {
            var legal = new XElement(Cac + "PartyLegalEntity");
            Add(legal, Cbc + "RegistrationName", party.Name);
            if (party.CompanyId is not null)
            {
                var id = new XElement(Cbc + "CompanyID", party.CompanyId);
                if (party.CompanyScheme is not null)
                    id.SetAttributeValue("schemeID", party.CompanyScheme);
                legal.Add(id);
            }
            Add(legal, Cbc + "CompanyLegalForm", party.LegalInformation);
            p.Add(legal);
        }
        if (party.ContactName is not null || party.ContactTelephone is not null || party.ContactEmail is not null)
        {
            var contact = new XElement(Cac + "Contact");
            Add(contact, Cbc + "Name", party.ContactName);
            Add(contact, Cbc + "Telephone", party.ContactTelephone);
            Add(contact, Cbc + "ElectronicMail", party.ContactEmail);
            p.Add(contact);
        }
        root.Add(node);
    }

    private static bool HasAddress(InvoiceParty party) => party.CountryCode is not null || party.Street is not null ||
        party.AdditionalStreet is not null || party.ThirdAddressLine is not null || party.City is not null || party.PostalCode is not null || party.Region is not null;

    private static HashSet<XElement> RecordRepeatedSingletons(XElement element, List<string> losses, string path, IReadOnlyCollection<XName> repeatable, List<InvoiceExtension>? extensions = null)
    {
        var captured = new HashSet<XElement>();
        foreach (var group in element.Elements().GroupBy(x => x.Name))
            if (group.Count() > 1 && !repeatable.Contains(group.Key))
            {
                var children = group.ToArray();
                for (var index = 1; index < children.Length; index++)
                {
                    var extraPath = path + "/" + LossPathName(group.Key) + "[" + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]";
                    if (extensions is null)
                    {
                        losses.Add(extraPath + " (additional occurrence)");
                        CollectUnsupportedSubtree(children[index], losses, extraPath);
                    }
                    else
                    {
                        CaptureCiiExtension(extensions, children[index], extraPath);
                        captured.Add(children[index]);
                    }
                }
            }
        return captured;
    }

    private static void CollectUnsupportedSubtree(XElement element, List<string> losses, string path)
    {
        losses.Add(path);
        foreach (var attribute in element.Attributes().Where(x => !x.IsNamespaceDeclaration))
            losses.Add(path + "/@" + LossPathName(attribute.Name));
        foreach (var group in element.Elements().GroupBy(x => x.Name))
        {
            var children = group.ToArray();
            for (var i = 0; i < children.Length; i++)
                CollectUnsupportedSubtree(children[i], losses, path + "/" + LossPathName(children[i].Name) +
                    (children.Length > 1 ? "[" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]" : ""));
        }
    }

    private static bool IsExtendedProfile(string? profile) => profile is not null &&
        (profile.Equals("urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended", StringComparison.OrdinalIgnoreCase) ||
         profile.Equals("urn:ferd:CrossIndustryDocument:invoice:1p0:extended", StringComparison.OrdinalIgnoreCase));

    private static void CaptureCiiExtension(List<InvoiceExtension> extensions, XElement element, string sourcePath)
    {
        if (extensions.Count >= 10_000)
            throw new FormatException("CII extension count exceeds the limit.");
        var parent = element.Parent ?? throw new FormatException("CII extension has no parent.");
        var position = parent.Elements().TakeWhile(x => !ReferenceEquals(x, element)).Count();
        var count = 0;
        extensions.Add(new InvoiceExtension(sourcePath, SourcePath(parent), position, CaptureNode(element, ref count, 0), null) { ParentSignature = CiiAnchorSignature(parent), ParentElementOrder = parent.Elements().Select(x => x.Name.ToString()).ToArray() });
    }

    private static InvoiceExtensionNode CaptureNode(XElement element, ref int count, int depth)
    {
        if (++count > 100_000 || depth > 128)
            throw new FormatException("CII extension structure exceeds the limit.");
        var attributes = element.Attributes().Where(x => !x.IsNamespaceDeclaration)
            .Select(x => new InvoiceExtensionAttribute(x.Name.NamespaceName, x.Name.LocalName, x.Value)).ToArray();
        var content = new List<InvoiceExtensionContent>();
        foreach (var item in element.Nodes())
        {
            if (item is XElement child)
                content.Add(new InvoiceExtensionContent(null, CaptureNode(child, ref count, depth + 1)));
            else if (item is XText text)
                content.Add(new InvoiceExtensionContent(text.Value, null));
            else
                throw new FormatException("Unsupported CII extension content.");
        }
        return new InvoiceExtensionNode(element.Name.NamespaceName, element.Name.LocalName, attributes, content);
    }

    private static void ApplyCiiExtensions(XElement root, IReadOnlyList<InvoiceExtension> extensions)
    {
        if (extensions.Count > 10_000)
            throw new ArgumentException("CII extension count exceeds the limit.");
        if (extensions.Any(x => x is null || string.IsNullOrEmpty(x.SourcePath) || string.IsNullOrEmpty(x.ParentPath)))
            throw new ArgumentException("CII extension paths must be specified.");
        var count = 0;
        long characters = 0;
        var active = new HashSet<InvoiceExtensionNode>(ReferenceEqualityComparer.Instance);
        var sourceOrders = new Dictionary<XElement, IReadOnlyList<string>>();
        foreach (var extension in extensions.Where(x => x.Node is not null).OrderBy(x => x.ParentPath.Count(c => c == '/')).ThenBy(x => x.Position))
        {
            if (extension.Attribute is not null || extension.Position < 0)
                throw new ArgumentException("Invalid CII child extension at " + extension.SourcePath + ".");
            var parent = ResolveCiiExtensionParent(root, extension.ParentPath, extension.ParentSignature);
            if (extension.ParentElementOrder is not null)
            {
                if (sourceOrders.TryGetValue(parent, out var previous) && !previous.SequenceEqual(extension.ParentElementOrder))
                    throw new ArgumentException("Inconsistent CII extension sibling order: " + extension.SourcePath);
                sourceOrders[parent] = extension.ParentElementOrder;
            }
            var child = BuildNode(extension.Node!, 0);
            var siblings = parent.Elements().ToArray();
            if (extension.Position > siblings.Length)
                throw new ArgumentException("CII extension position is no longer available: " + extension.SourcePath);
            if (extension.Position == siblings.Length)
                parent.Add(child);
            else
                siblings[extension.Position].AddBeforeSelf(child);
        }
        foreach (var (parent, order) in sourceOrders)
        {
            var remaining = parent.Elements().ToList();
            var ordered = new List<XElement>(remaining.Count);
            foreach (var name in order)
            {
                var match = remaining.FindIndex(x => x.Name.ToString() == name);
                if (match < 0)
                    throw new ArgumentException("A CII extension sibling is missing: " + SourcePath(parent));
                ordered.Add(remaining[match]);
                remaining.RemoveAt(match);
            }
            if (remaining.Count != 0)
                throw new ArgumentException("Unexpected CII extension sibling: " + SourcePath(parent));
            foreach (var child in ordered)
                child.Remove();
            parent.Add(ordered);
        }
        foreach (var extension in extensions.Where(x => x.Attribute is not null))
        {
            if (extension.Node is not null || extension.Position != -1)
                throw new ArgumentException("Invalid CII attribute extension at " + extension.SourcePath + ".");
            var parent = ResolveCiiExtensionParent(root, extension.ParentPath, extension.ParentSignature);
            var attribute = extension.Attribute!;
            var name = ExtensionName(attribute.NamespaceUri, attribute.LocalName);
            if (parent.Attribute(name) is not null)
                throw new ArgumentException("CII extension attribute collides with a modeled attribute: " + extension.SourcePath);
            AddCharacters(attribute.Value);
            parent.Add(new XAttribute(name, attribute.Value));
        }
        if (extensions.Any(x => x.Node is null && x.Attribute is null))
            throw new ArgumentException("Empty CII extension entry.");

        XElement BuildNode(InvoiceExtensionNode node, int depth)
        {
            if (node.Attributes is null || node.Content is null)
                throw new ArgumentException("CII extension node collections must be specified.");
            if (++count > 100_000 || depth > 128 || !active.Add(node))
                throw new ArgumentException("CII extension structure exceeds limits or contains a cycle.");
            var result = new XElement(ExtensionName(node.NamespaceUri, node.LocalName));
            foreach (var attribute in node.Attributes)
            {
                if (attribute is null || attribute.Value is null)
                    throw new ArgumentException("Invalid CII extension attribute.");
                AddCharacters(attribute.Value);
                result.Add(new XAttribute(ExtensionName(attribute.NamespaceUri, attribute.LocalName), attribute.Value));
            }
            foreach (var content in node.Content)
            {
                if (content is null)
                    throw new ArgumentException("Invalid CII extension content.");
                if ((content.Text is null) == (content.Node is null))
                    throw new ArgumentException("CII extension content must contain exactly one text or element value.");
                if (content.Node is not null)
                    result.Add(BuildNode(content.Node, depth + 1));
                else
                {
                    AddCharacters(content.Text!);
                    result.Add(new XText(content.Text!));
                }
            }
            active.Remove(node);
            return result;
        }
        void AddCharacters(string value)
        {
            characters += value.Length;
            if (characters > MaxCharacters)
                throw new ArgumentException("CII extension character limit exceeded.");
        }
    }

    private static XName ExtensionName(string namespaceUri, string localName)
    {
        if (namespaceUri is null || localName is null || namespaceUri == "http://www.w3.org/2000/xmlns/" || localName == "xmlns")
            throw new ArgumentException("Invalid CII extension name.");
        XmlConvert.VerifyNCName(localName);
        return XName.Get(localName, namespaceUri);
    }

    private static XElement ResolveCiiExtensionParent(XElement root, string path, string? expectedSignature)
    {
        if (string.IsNullOrEmpty(path) || path[0] != '/')
            throw new ArgumentException("Invalid CII extension parent path.");
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments[0] != LossPathName(root.Name))
            throw new ArgumentException("CII extension parent root does not match.");
        XElement? current = root;
        var names = new List<string>();
        foreach (var segment in segments.Skip(1))
        {
            var name = segment;
            var index = 1;
            var bracket = segment.LastIndexOf('[');
            if (bracket >= 0)
            {
                if (!segment.EndsWith(']') || !int.TryParse(segment.AsSpan(bracket + 1, segment.Length - bracket - 2), out index) || index < 1)
                    throw new ArgumentException("Invalid CII extension parent index: " + path);
                name = segment[..bracket];
            }
            names.Add(name);
            current = current?.Elements().Where(x => LossPathName(x.Name) == name).Skip(index - 1).FirstOrDefault();
        }
        if (current is not null && (expectedSignature is null || string.Equals(expectedSignature, CiiAnchorSignature(current), StringComparison.Ordinal)))
            return current;
        if (!string.IsNullOrEmpty(expectedSignature))
        {
            var candidates = new List<XElement> { root };
            foreach (var name in names)
            {
                candidates = candidates.SelectMany(x => x.Elements().Where(y => LossPathName(y.Name) == name)).Take(10_001).ToList();
                if (candidates.Count > 10_000)
                    throw new ArgumentException("CII extension parent search exceeds the limit: " + path);
            }
            var matching = candidates.Where(x => string.Equals(expectedSignature, CiiAnchorSignature(x), StringComparison.Ordinal)).Take(2).ToArray();
            if (matching.Length == 1)
                return matching[0];
        }
        throw new ArgumentException("CII extension parent is missing or ambiguous: " + path);
    }

    private static string CiiAnchorSignature(XElement element)
    {
        var keys = new List<string>();
        foreach (var node in element.AncestorsAndSelf().Reverse())
        {
            if (node.Name == Ram + "AdditionalReferencedDocument")
                keys.Add("reference:" + Text(node.Element(Ram + "TypeCode")) + "|" + Text(node.Element(Ram + "IssuerAssignedID")));
            else if (node.Name == Ram + "IncludedSupplyChainTradeLineItem")
                keys.Add("line:" + Text(node.Element(Ram + "AssociatedDocumentLineDocument")?.Element(Ram + "LineID")));
            else if (node.Name == Ram + "ApplicableTradeTax")
                keys.Add("tax:" + Text(node.Element(Ram + "CategoryCode")) + "|" + Decimal(node.Element(Ram + "RateApplicablePercent"))?.ToString("G29", System.Globalization.CultureInfo.InvariantCulture));
            else if (node.Name == Ram + "SpecifiedTradeSettlementPaymentMeans")
                keys.Add("payment:" + Text(node.Element(Ram + "TypeCode")) + "|" + (Text(node.Element(Ram + "PayeePartyCreditorFinancialAccount")?.Element(Ram + "IBANID")) ?? Text(node.Element(Ram + "PayeePartyCreditorFinancialAccount")?.Element(Ram + "ProprietaryID"))));
        }
        return string.Join("\n", keys);
    }

    internal static string LossPathName(XName name) => name.Namespace == XNamespace.None || name.Namespace == Cbc || name.Namespace == Cac ||
        name.Namespace == InvoiceNs || name.Namespace == CreditNoteNs || name.Namespace == Rsm || name.Namespace == Ram || name.Namespace == Udt || name.Namespace == Qdt
        ? name.LocalName : "{" + name.NamespaceName + "}" + name.LocalName;

    private static void RecordTrimmedTextLoss(XElement element, List<string> losses, string path)
    {
        if (element.HasElements || element.Value.Length == element.Value.Trim().Length)
            return;
        if (element.Name == Cbc + "Note" && (element.Parent?.Name == InvoiceNs + "Invoice" || element.Parent?.Name == CreditNoteNs + "CreditNote"))
            return;
        if (element.Name == Cbc + "Name" && element.Parent?.Name == Cac + "AdditionalItemProperty")
            return;
        if (element.Name == Ram + "Content" && element.Parent?.Parent?.Name == Rsm + "ExchangedDocument")
            return;
        if (element.Name == Ram + "Name" && element.Parent?.Name == Ram + "AdditionalReferencedDocument")
            return;
        if (element.Name == Ram + "Description" && element.Parent?.Name == Ram + "ApplicableProductCharacteristic")
            return;
        if ((element.Name.Namespace == Cbc || element.Name.Namespace == Ram) && element.Name.LocalName is
            "ID" or "LineID" or "IssuerAssignedID" or "GlobalID" or "URIID" or "EndpointID" or "CompanyID" or "Name" or "RegistrationName" or
            "TradingBusinessName" or "Description" or "Note" or "Content" or "PersonName" or "ElectronicMail" or "CompleteNumber" or "Telephone" or
            "StreetName" or "AdditionalStreetName" or "Line" or "LineOne" or "LineTwo" or "LineThree" or "CityName" or "PostalZone" or "PostcodeCode" or
            "CountrySubentity" or "CountrySubDivisionName" or "CompanyLegalForm" or "PaymentID" or "PaymentReference" or "AccountName" or
            "IBANID" or "ProprietaryID" or "BICID" or "HolderName" or "CardholderName" or "DirectDebitMandateID" or "BuyerReference" or
            "AccountingCost" or "SalesOrderID" or "BuyerAssignedID" or "SellerAssignedID" or "Reason" or "AllowanceChargeReason" or "ExemptionReason" or "TaxExemptionReason")
            losses.Add(path + " (leading or trailing whitespace would be removed)");
    }

    private static string SourcePath(XElement element)
    {
        var segments = element.AncestorsAndSelf().Reverse().Select(node =>
        {
            var siblings = node.Parent?.Elements(node.Name).ToArray();
            var index = siblings is { Length: > 1 } ? "[" + (Array.IndexOf(siblings, node) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]" : "";
            return LossPathName(node.Name) + index;
        });
        return "/" + string.Join("/", segments);
    }

    private static bool IsUblAmountElement(XName name) => name.Namespace == Cbc && name.LocalName is
        "Amount" or "BaseAmount" or "PriceAmount" or "LineExtensionAmount" or "TaxableAmount" or "TaxAmount" or "TaxExclusiveAmount" or
        "TaxInclusiveAmount" or "AllowanceTotalAmount" or "ChargeTotalAmount" or "PrepaidAmount" or "PayableRoundingAmount" or "PayableAmount";

    private static void Add(XElement parent, XName name, string? value)
    {
        if (value is not null)
            parent.Add(new XElement(name, value));
    }
    private static void AddAmount(XElement parent, string name, decimal? value, string? currency)
    {
        if (value is null)
            return;
        var element = new XElement(Cbc + name, Format(value));
        if (currency is not null)
            element.SetAttributeValue("currencyID", currency);
        parent.Add(element);
    }
    private static void AddCiiAmount(XElement parent, string name, decimal? value, string? currency)
    {
        if (value is not null)
        {
            var element = new XElement(Ram + name, Format(value));
            if (currency is not null && name == "TaxTotalAmount")
                element.SetAttributeValue("currencyID", currency);
            parent.Add(element);
        }
    }
    private static bool IsAmountCurrency(XElement? element, string? currency, bool allowMissing) => element is not null &&
        ((string?)element.Attribute("currencyID") is { } amountCurrency ? string.Equals(amountCurrency, currency, StringComparison.Ordinal) : allowMissing);
    private static decimal? DocumentTaxAmount(XElement? summation, string? currency) =>
        Decimal(summation?.Elements(Ram + "TaxTotalAmount").FirstOrDefault(x => IsAmountCurrency(x, currency, allowMissing: true)));
    private static decimal? AccountingTaxAmount(XElement? summation, string? currency, string? taxCurrency) =>
        taxCurrency is null || taxCurrency == currency ? null : Decimal(summation?.Elements(Ram + "TaxTotalAmount").FirstOrDefault(x => IsAmountCurrency(x, taxCurrency, allowMissing: false)));
    private static bool? Bool(XElement? element) => element is null ? null : XmlConvert.ToBoolean(Text(element)!);
    private static decimal? CiiAmount(XElement? parent, string name) => Decimal(parent?.Element(Ram + name));
    private static string? Text(XElement? element) => element is null ? null : element.HasElements ? throw new FormatException("Expected simple text content.") : element.Value.Trim();
    private static string? RawText(XElement? element) => element is null ? null : element.HasElements ? throw new FormatException("Expected simple text content.") : element.Value;
    private static string? CiiTaxPointCode(string? code) => code switch { "5" => "3", "29" => "35", "72" => "432", _ => null };
    private static string? UblTaxPointCode(string? code) => code switch { "3" => "5", "35" => "29", "432" => "72", _ => null };
    private static DateOnly? Date(XElement? element) => element is null ? null : DateOnly.ParseExact(Text(element)!, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    private static DateOnly? CiiDate(XElement? element) => element is null ? null : DateOnly.ParseExact(Text(element)!, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
    private static decimal? Decimal(XElement? element) => element is null ? null : decimal.Parse(Text(element)!,
        System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
        System.Globalization.CultureInfo.InvariantCulture);
    private static decimal? Amount(XElement? element) => Decimal(element);
    private static string? Format(decimal? value) => value?.ToString(System.Globalization.CultureInfo.InvariantCulture);
    private static InvoiceReadResult Failure(string message) => new(null, Array.Empty<string>(), [new Issue("document", "error", message)]);
}

public sealed record InvoiceConversionResult(byte[]? Xml, IReadOnlyList<string> Losses, IReadOnlyList<Issue> Issues)
{
    public bool Succeeded => Xml is not null && Issues.Count == 0;
}

/// <summary>Converts only modeled fields and refuses silent data loss by default.</summary>
public static class InvoiceConverter
{
    private static void AddExtensionLosses(InvoiceExtension extension, List<string> losses)
    {
        if (extension.Attribute is not null)
        {
            losses.Add(extension.SourcePath + " (CII extension attribute has no UBL mapping)");
            return;
        }
        if (extension.Node is not null)
            Visit(extension.Node, extension.SourcePath);
        void Visit(InvoiceExtensionNode node, string path)
        {
            losses.Add(path + " (CII extension has no UBL mapping)");
            foreach (var attribute in node.Attributes)
                losses.Add(path + "/@" + InvoiceXml.LossPathName(XName.Get(attribute.LocalName, attribute.NamespaceUri)) + " (CII extension attribute has no UBL mapping)");
            var children = node.Content.Where(x => x.Node is not null).Select(x => x.Node!).ToArray();
            var groups = children.GroupBy(x => (x.NamespaceUri, x.LocalName));
            foreach (var group in groups)
            {
                var matching = group.ToArray();
                for (var i = 0; i < matching.Length; i++)
                {
                    var child = matching[i];
                    var name = InvoiceXml.LossPathName(XName.Get(child.LocalName, child.NamespaceUri));
                    Visit(child, path + "/" + name + (matching.Length > 1 ? "[" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]" : ""));
                }
            }
        }
    }

    private static bool DecodeUblNoteForConversion(string? text) =>
        text is { Length: >= 5 } && text[0] == '#' && text[4] == '#' && text.AsSpan(1, 3).ToString().All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9');

    internal static List<string> CompareModel(InvoiceDocument expected, InvoiceDocument actual)
    {
        var losses = new List<string>();
        CompareValue(NormalizeNotes(expected), NormalizeNotes(actual), "/model");
        return losses;

        static InvoiceDocument NormalizeNotes(InvoiceDocument document)
        {
            static string? Normalize(string? text, string? code) => text is null || code is null || text.StartsWith("#" + code + "#", StringComparison.Ordinal) ? text : "#" + code + "#" + text;
            static InvoiceParty? NormalizeParty(InvoiceParty? party) => party is null ? null : party with
            {
                AdditionalIdentifiers = party.AdditionalIdentifiers.OrderBy(x => x.Scheme is null ? 0 : 1).ToArray(),
                TaxRegistrationScheme = party.TaxRegistrationId is not null ? party.TaxRegistrationScheme ?? "FC" : party.TaxRegistrationScheme
            };
            return document with
            {
                Note = Normalize(document.Note, document.NoteSubjectCode),
                AdditionalNotes = document.AdditionalNotes.Select((note, i) => Normalize(note, document.AdditionalNoteSubjectCodes.Count == 0 ? null : document.AdditionalNoteSubjectCodes[i])!).ToArray(),
                Seller = NormalizeParty(document.Seller),
                Buyer = NormalizeParty(document.Buyer)
            };
        }

        void CompareValue(object? left, object? right, string path)
        {
            if (ReferenceEquals(left, right))
                return;
            // Optional line collections historically treat null and an empty collection alike.
            if (left is null && right is System.Collections.IEnumerable r && right is not string && !r.Cast<object>().Any())
                return;
            if (right is null && left is System.Collections.IEnumerable l && left is not string && !l.Cast<object>().Any())
                return;
            if (left is null || right is null || left.GetType() != right.GetType() && !(left is System.Collections.IEnumerable && right is System.Collections.IEnumerable))
            {
                losses.Add(path + " (changed during serialization)");
                return;
            }
            var type = left.GetType();
            if (left is byte[] leftBytes && right is byte[] rightBytes)
            {
                if (!leftBytes.AsSpan().SequenceEqual(rightBytes))
                    losses.Add(path + " (binary content changed during serialization)");
                return;
            }
            if (left is string || type.IsValueType)
            {
                if (!left.Equals(right))
                    losses.Add(path + " (changed during serialization)");
                return;
            }
            if (left is System.Collections.IEnumerable leftItems && right is System.Collections.IEnumerable rightItems)
            {
                var a = leftItems.Cast<object?>().ToArray();
                var b = rightItems.Cast<object?>().ToArray();
                if (a.Length != b.Length)
                    losses.Add(path + " (count changed during serialization)");
                for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
                    CompareValue(a[i], b[i], path + "[" + i + "]");
                return;
            }
            foreach (var property in type.GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public))
            {
                if (path == "/model" && property.Name == nameof(InvoiceDocument.Syntax))
                    continue;
                if (path == "/model" && property.Name == nameof(InvoiceDocument.AdditionalNoteSubjectCodes))
                {
                    var leftCodes = ((InvoiceDocument)left).AdditionalNoteSubjectCodes;
                    var rightCodes = ((InvoiceDocument)right).AdditionalNoteSubjectCodes;
                    if (leftCodes.All(x => x is null) && rightCodes.All(x => x is null))
                        continue;
                }
                CompareValue(property.GetValue(left), property.GetValue(right), path + "/" + property.Name);
            }
        }
    }

    public static InvoiceConversionResult Convert(byte[] sourceXml, InvoiceSyntax targetSyntax, bool allowLossy = false)
    {
        var parsed = InvoiceXml.Read(sourceXml);
        if (parsed.Document is null)
            return new(null, parsed.UnsupportedPaths, parsed.Issues);
        // A no-op target does not need to reconstruct an incomplete model. Preserve the exact
        // source bytes, including extension and profile data that the model cannot interpret.
        if (parsed.Document.Syntax == targetSyntax)
            return new((byte[])sourceXml.Clone(), Array.Empty<string>(), Array.Empty<Issue>());
        var losses = parsed.UnsupportedPaths.ToList();
        if (targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote)
            foreach (var extension in parsed.Document.Extensions)
                AddExtensionLosses(extension, losses);
        if (targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote && parsed.Document.IsTest is not null)
            losses.Add("/CrossIndustryInvoice/ExchangedDocumentContext/TestIndicator/Indicator (no UBL equivalent)");
        if (targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice)
        {
            for (var i = 0; i < parsed.Document.Lines.Count; i++)
            {
                var line = parsed.Document.Lines[i];
                var path = "/CrossIndustryInvoice/SupplyChainTradeTransaction/IncludedSupplyChainTradeLineItem[" + (i + 1) + "]/SpecifiedLineTradeAgreement/GrossPriceProductTradePrice/BasisQuantity";
                if (line.HasSeparateGrossPriceBase && line.GrossPriceBaseQuantity != line.PriceBaseQuantity)
                    losses.Add(path + " (UBL has one price base)");
                if (line.HasSeparateGrossPriceBase && line.GrossPriceBaseUnitCode != line.PriceBaseUnitCode)
                    losses.Add(path + "/@unitCode (UBL has one price base unit)");
            }
            for (var i = 0; i < parsed.Document.TaxSubtotals.Count; i++)
            {
                var tax = parsed.Document.TaxSubtotals[i];
                var path = "/CrossIndustryInvoice/SupplyChainTradeTransaction/ApplicableHeaderTradeSettlement/ApplicableTradeTax[" + (i + 1) + "]";
                if (tax.HasIndividualTaxPoint && tax.TaxPointDate != parsed.Document.TaxPointDate)
                    losses.Add(path + "/TaxPointDate/DateString (UBL has one document tax point date)");
                if (tax.HasIndividualTaxPoint && tax.TaxPointDateCode != parsed.Document.TaxPointDateCode)
                    losses.Add(path + "/DueDateTypeCode (UBL has one document tax point code)");
            }
        }
        var sourceRoot = parsed.Document.Syntax == InvoiceSyntax.UblCreditNote ? "/CreditNote" : "/Invoice";
        if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice && (parsed.Document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote))
        {
            if (parsed.Document.Seller?.TaxRegistrationScheme is { } sellerScheme && sellerScheme != "FC")
                losses.Add(sourceRoot + "/AccountingSupplierParty/Party/PartyTaxScheme[TaxScheme/ID!='VAT']/TaxScheme/ID (CII maps the non-VAT registration to scheme FC)");
            if (parsed.Document.Buyer?.TaxRegistrationScheme is { } buyerScheme && buyerScheme != "FC")
                losses.Add(sourceRoot + "/AccountingCustomerParty/Party/PartyTaxScheme[TaxScheme/ID!='VAT']/TaxScheme/ID (CII maps the non-VAT registration to scheme FC)");
        }
        for (var i = 0; i < parsed.Document.Lines.Count; i++)
        {
            var line = parsed.Document.Lines[i];
            if (line.TaxCategoryCode is not null)
                continue;
            var index = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var sourceTax = parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice
                ? "/CrossIndustryInvoice/SupplyChainTradeTransaction/IncludedSupplyChainTradeLineItem[" + index + "]/SpecifiedLineTradeSettlement/ApplicableTradeTax/"
                : sourceRoot + "/" + (parsed.Document.Syntax == InvoiceSyntax.UblCreditNote ? "CreditNoteLine" : "InvoiceLine") + "[" + index + "]/Item/ClassifiedTaxCategory/";
            if (line.TaxPercent is not null)
                losses.Add(sourceTax + (parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice ? "RateApplicablePercent" : "Percent") + " (line tax rate has no category)");
            if (line.TaxSchemeCode is not null)
                losses.Add(sourceTax + (parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice ? "TypeCode" : "TaxScheme/ID") + " (line tax scheme has no category)");
        }
        if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice)
            for (var i = 0; i < parsed.Document.Lines.Count; i++)
                if (parsed.Document.Lines[i].GrossUnitPrice is not null && parsed.Document.Lines[i].PriceDiscountAmount is null)
                    losses.Add("/CrossIndustryInvoice/SupplyChainTradeTransaction/IncludedSupplyChainTradeLineItem[" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]/SpecifiedLineTradeAgreement/GrossPriceProductTradePrice/ChargeAmount (UBL price allowance requires a discount amount)");
        if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice && parsed.Document.TaxSubtotals.Count == 0)
        {
            if (parsed.Document.TaxPointDate is not null)
                losses.Add(sourceRoot + "/TaxPointDate (CII requires a tax subtotal to carry the date)");
            if (parsed.Document.TaxPointDateCode is not null)
                losses.Add(sourceRoot + "/InvoicePeriod/DescriptionCode (CII requires a tax subtotal to carry the date code)");
        }
        if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice &&
            parsed.Document.ProjectName is not null && parsed.Document.ProjectName != parsed.Document.ProjectReference)
            losses.Add("/CrossIndustryInvoice/SupplyChainTradeTransaction/ApplicableHeaderTradeAgreement/SpecifiedProcuringProject/Name (UBL does not preserve a separate project name)");
        if (parsed.Document.CreditorIdentifier is not null && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice && (targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote))
            losses.Add("/CrossIndustryInvoice/SupplyChainTradeTransaction/ApplicableHeaderTradeSettlement/CreditorReferenceID (CII does not identify seller or payee for UBL)");
        if (parsed.Document.CreditorIdentifier is not null && (parsed.Document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && targetSyntax == InvoiceSyntax.CrossIndustryInvoice)
            losses.Add(sourceRoot + (parsed.Document.CreditorIdentifierParty == CreditorParty.Payee ? "/PayeeParty" : "/AccountingSupplierParty/Party") + "/PartyIdentification/ID (CII does not preserve the creditor's party placement)");
        if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice)
        {
            if (parsed.Document.PaymentAccountIsProprietary)
                losses.Add("/CrossIndustryInvoice/SupplyChainTradeTransaction/ApplicableHeaderTradeSettlement/SpecifiedTradeSettlementPaymentMeans/PayeePartyCreditorFinancialAccount/ProprietaryID (UBL does not identify the account as proprietary)");
            if (parsed.Document.DirectDebit?.AccountIsProprietary == true)
                losses.Add("/CrossIndustryInvoice/SupplyChainTradeTransaction/ApplicableHeaderTradeSettlement/SpecifiedTradeSettlementPaymentMeans/PayerPartyDebtorFinancialAccount/ProprietaryID (UBL does not identify the account as proprietary)");
        }
        if (targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote)
        {
            var notes = new[] { parsed.Document.Note }.Concat(parsed.Document.AdditionalNotes).ToArray();
            for (var i = 0; i < notes.Length; i++)
            {
                var subject = i == 0 ? parsed.Document.NoteSubjectCode : parsed.Document.AdditionalNoteSubjectCodes.Count == 0 ? null : parsed.Document.AdditionalNoteSubjectCodes[i - 1];
                if (subject is null && DecodeUblNoteForConversion(notes[i]))
                {
                    var sourcePath = parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice
                        ? "/CrossIndustryInvoice/ExchangedDocument/IncludedNote" + (notes.Length > 1 ? "[" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]" : "") + "/Content"
                        : sourceRoot + "/Note" + (notes.Length > 1 ? "[" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]" : "");
                    losses.Add(sourcePath + " (unqualified text begins with a UBL note subject prefix)");
                }
            }
        }
        if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) &&
            parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice &&
            parsed.Document.CustomizationId is { } sourceGuideline &&
            (sourceGuideline.StartsWith("urn:factur-x.eu:", StringComparison.OrdinalIgnoreCase) ||
             sourceGuideline.StartsWith("urn:ferd:", StringComparison.OrdinalIgnoreCase) ||
             sourceGuideline.Contains("#compliant#urn:factur-x.eu:", StringComparison.OrdinalIgnoreCase) ||
             sourceGuideline.Contains("#conformant#urn:factur-x.eu:", StringComparison.OrdinalIgnoreCase)))
            losses.Add("/CrossIndustryInvoice/ExchangedDocumentContext/GuidelineSpecifiedDocumentContextParameter/ID (Factur-X/ZUGFeRD identifier has no automatic UBL profile mapping)");
        if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice && (parsed.Document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) &&
            ((parsed.Document.CustomizationId?.Contains("urn:fdc:peppol.eu:", StringComparison.OrdinalIgnoreCase) ?? false) ||
             (parsed.Document.ProcessId?.StartsWith("urn:fdc:peppol.eu:", StringComparison.OrdinalIgnoreCase) ?? false)))
        {
            if (parsed.Document.CustomizationId?.Contains("urn:fdc:peppol.eu:", StringComparison.OrdinalIgnoreCase) == true)
                losses.Add(sourceRoot + "/CustomizationID (Peppol UBL profile has no automatic CII profile mapping)");
            if (parsed.Document.ProcessId?.StartsWith("urn:fdc:peppol.eu:", StringComparison.OrdinalIgnoreCase) == true)
                losses.Add(sourceRoot + "/ProfileID (Peppol UBL process has no automatic CII profile mapping)");
        }
        if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice && (parsed.Document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) &&
            parsed.Document.Payment?.AccountId is not null)
            losses.Add(sourceRoot + "/PaymentMeans/PayeeFinancialAccount/ID (UBL account identifier is not necessarily an IBAN)");
        if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice && (parsed.Document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) &&
            parsed.Document.Payment?.FinancialInstitutionId is not null)
            losses.Add(sourceRoot + "/PaymentMeans/PayeeFinancialAccount/FinancialInstitutionBranch/ID (UBL branch identifier is not necessarily a BIC)");
        if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice && (parsed.Document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) &&
            parsed.Document.DirectDebit?.DebitedAccountId is not null)
            losses.Add(sourceRoot + "/PaymentMeans/PaymentMandate/PayerFinancialAccount/ID (UBL account identifier is not necessarily an IBAN)");
        for (var i = 0; i < parsed.Document.AdditionalPayments.Count; i++)
        {
            var extra = parsed.Document.AdditionalPayments[i];
            var ublPath = sourceRoot + "/PaymentMeans[" + (i + 2).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]";
            var ciiPath = "/CrossIndustryInvoice/SupplyChainTradeTransaction/ApplicableHeaderTradeSettlement/SpecifiedTradeSettlementPaymentMeans[" + (i + 2).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]";
            if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice && (parsed.Document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote))
            {
                if (extra.Payment?.AccountId is not null)
                    losses.Add(ublPath + "/PayeeFinancialAccount/ID (UBL account identifier is not necessarily an IBAN)");
                if (extra.Payment?.FinancialInstitutionId is not null)
                    losses.Add(ublPath + "/PayeeFinancialAccount/FinancialInstitutionBranch/ID (UBL branch identifier is not necessarily a BIC)");
                if (extra.PaymentReference is not null)
                    losses.Add(ublPath + "/PaymentID (additional payment reference has no separate CII mapping)");
                if (extra.MandateId is not null)
                    losses.Add(ublPath + "/PaymentMandate/ID (additional mandate has no separate CII mapping)");
                if (extra.DebitedAccountId is not null)
                    losses.Add(ublPath + "/PaymentMandate/PayerFinancialAccount/ID (UBL account identifier is not necessarily an IBAN)");
            }
            if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice && extra.DebitedAccountId is not null)
                losses.Add(ciiPath + "/PayerPartyDebtorFinancialAccount/" + (extra.DebitedAccountIsProprietary ? "ProprietaryID" : "IBANID") + " (CII does not identify a separate UBL mandate for this account)");
            if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice && extra.AccountIsProprietary)
                losses.Add(ciiPath + "/PayeePartyCreditorFinancialAccount/ProprietaryID (UBL does not identify the account as proprietary)");
        }
        if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && parsed.Document.SalesOrderReference is not null && parsed.Document.PurchaseOrderReference is null)
            losses.Add(parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice ? "/CrossIndustryInvoice/SupplyChainTradeTransaction/ApplicableHeaderTradeAgreement/SellerOrderReferencedDocument/IssuerAssignedID (UBL requires a buyer order identifier when a sales order reference is present)" : sourceRoot + "/OrderReference/SalesOrderID (UBL requires a buyer order identifier when a sales order reference is present)");
        if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice &&
            parsed.Document.TypeCode is null)
            losses.Add("/CrossIndustryInvoice/ExchangedDocument/TypeCode (missing document type requires an assumed target code)");
        if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice &&
            parsed.Document.TypeCode is not (null or "380" or "381"))
            losses.Add("/CrossIndustryInvoice/ExchangedDocument/TypeCode (invoice type code mapping is not defined)");
        if ((targetSyntax == InvoiceSyntax.UblInvoice && parsed.Document.TypeCode == "381") ||
            (targetSyntax == InvoiceSyntax.UblCreditNote && parsed.Document.TypeCode == "380"))
            losses.Add(parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice ? "/CrossIndustryInvoice/ExchangedDocument/TypeCode (invoice versus credit-note type cannot be changed without loss)" : sourceRoot + (parsed.Document.Syntax == InvoiceSyntax.UblInvoice ? "/InvoiceTypeCode" : "/CreditNoteTypeCode") + " (invoice versus credit-note type cannot be changed without loss)");
        losses = losses.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (losses.Count > 0 && !allowLossy)
            return new(null, losses, [new Issue("conversion", "error", "Conversion would discard or reinterpret unsupported invoice data.")]);
        var typeCode = parsed.Document.TypeCode;
        if (targetSyntax == InvoiceSyntax.UblInvoice && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice && typeCode is "380" or null)
            typeCode = "380";
        if (targetSyntax == InvoiceSyntax.UblCreditNote && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice && typeCode is "381" or null)
            typeCode = "381";
        var target = parsed.Document with
        {
            Syntax = targetSyntax,
            TypeCode = typeCode
        };
        if (targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote)
            target = target with
            {
                Extensions = Array.Empty<InvoiceExtension>(),
                IsTest = null,
                Lines = target.Lines.Select(x => x with { HasSeparateGrossPriceBase = false, GrossPriceBaseQuantity = null, GrossPriceBaseUnitCode = null, SuppressNetPriceBase = false }).ToArray(),
                TaxSubtotals = target.TaxSubtotals.Select(x => x with { HasIndividualTaxPoint = false, TaxPointDate = null, TaxPointDateCode = null }).ToArray()
            };
        else
            target = target with
            {
                TaxSubtotals = target.TaxSubtotals.Select(x => x.HasIndividualTaxPoint ? x : x with { HasIndividualTaxPoint = true, TaxPointDate = target.TaxPointDate, TaxPointDateCode = target.TaxPointDateCode }).ToArray(),
                Lines = target.Lines.Select(x => !x.HasSeparateGrossPriceBase && (x.GrossUnitPrice is not null || x.PriceDiscountAmount is not null) ? x with { HasSeparateGrossPriceBase = true, GrossPriceBaseQuantity = x.PriceBaseQuantity, GrossPriceBaseUnitCode = x.PriceBaseUnitCode } : x).ToArray()
            };
        target = target with
        {
            Lines = target.Lines.Select(x => x.TaxCategoryCode is null ? x with { TaxPercent = null, TaxSchemeCode = null } : x).ToArray()
        };
        if (target.TaxPointDateCode is not (null or "3" or "35" or "432"))
            target = target with
            {
                TaxPointDateCode = null
            };
        if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice && parsed.Document.Syntax != InvoiceSyntax.CrossIndustryInvoice && target.ProjectReference is not null)
            target = target with
            {
                ProjectName = target.ProjectReference
            };
        if (targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote)
            target = target with
            {
                ProjectName = null
            };
        if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice)
            target = target with
            {
                CreditorIdentifierParty = null,
                AdditionalPayments = target.AdditionalPayments.Select(x => x with { PaymentReference = null, MandateId = null }).ToArray(),
                Seller = target.Seller?.TaxRegistrationId is null ? target.Seller : (target.Seller! with
                {
                    TaxRegistrationScheme = "FC"
                }),
                Buyer = target.Buyer?.TaxRegistrationId is null ? target.Buyer : (target.Buyer! with
                {
                    TaxRegistrationScheme = "FC"
                })
            };
        if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice && target.TaxSubtotals.Count == 0)
            target = target with
            {
                TaxPointDate = null,
                TaxPointDateCode = null
            };
        if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && target.CreditorIdentifier is not null && target.CreditorIdentifierParty is null)
            target = target with
            {
                CreditorIdentifier = null
            };
        if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice)
            target = target with
            {
                PaymentAccountIsProprietary = false,
                DirectDebit = target.DirectDebit is null ? null : target.DirectDebit with
                {
                    AccountIsProprietary = false
                },
                AdditionalPayments = target.AdditionalPayments.Select(x => x with { DebitedAccountId = null, DebitedAccountIsProprietary = false, AccountIsProprietary = false }).ToArray(),
                Lines = target.Lines.Select(x => x.GrossUnitPrice is not null && x.PriceDiscountAmount is null ? x with { GrossUnitPrice = null } : x).ToArray()
            };
        try
        {
            var xml = InvoiceXml.Write(target);
            var replay = InvoiceXml.Read(xml);
            if (replay.Document is null)
                return new(null, losses, [new Issue("conversion", "error", "Generated XML could not be read back.")]);
            var roundTripLosses = CompareModel(target, replay.Document);
            roundTripLosses.AddRange(replay.UnsupportedPaths.Select(path => "/target" + path + " (generated target contains unsupported data)"));
            losses.AddRange(roundTripLosses);
            losses = losses.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            if (roundTripLosses.Count != 0 && !allowLossy)
                return new(null, losses, [new Issue("conversion", "error", "Target serialization would change modeled invoice data.")]);
            return new(xml, losses, Array.Empty<Issue>());
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or XmlException)
        {
            return new(null, losses, [new Issue("conversion", "error", "Target serialization failed: " + ex.Message)]);
        }
    }
}
