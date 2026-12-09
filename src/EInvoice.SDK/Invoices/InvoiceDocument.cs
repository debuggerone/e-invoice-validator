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
    public InvoiceSyntax Syntax { get; init; }
    public string? CustomizationId { get; init; }
    public string? ProcessId { get; init; }
    public string? Id { get; init; }
    public DateOnly? IssueDate { get; init; }
    public DateOnly? DueDate { get; init; }
    public DateOnly? DeliveryDate { get; init; }
    public DateOnly? PeriodStart { get; init; }
    public DateOnly? PeriodEnd { get; init; }
    public string? TypeCode { get; init; }
    public string? CurrencyCode { get; init; }
    public string? TaxAccountingCurrencyCode { get; init; }
    public decimal? TaxAccountingAmount { get; init; }
    public string? BuyerReference { get; init; }
    public string? BuyerAccountingReference { get; init; }
    public string? PurchaseOrderReference { get; init; }
    public string? SalesOrderReference { get; init; }
    public string? ContractReference { get; init; }
    public string? DespatchAdviceReference { get; init; }
    public string? ReceivingAdviceReference { get; init; }
    public string? ReferencedInvoiceId { get; init; }
    public DateOnly? ReferencedInvoiceDate { get; init; }
    /// <summary>Preceding invoices after the first entry represented by ReferencedInvoiceId/Date.</summary>
    public IReadOnlyList<InvoiceReference> AdditionalInvoiceReferences { get; init; } = Array.Empty<InvoiceReference>();
    public string? Note { get; init; }
    public string? NoteSubjectCode { get; init; }
    /// <summary>Additional unqualified header notes after Note, in document order.</summary>
    public IReadOnlyList<string> AdditionalNotes { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string?> AdditionalNoteSubjectCodes { get; init; } = Array.Empty<string?>();
    public IReadOnlyList<InvoiceSupportingDocument> SupportingDocuments { get; init; } = Array.Empty<InvoiceSupportingDocument>();
    public InvoiceParty? Seller { get; init; }
    public InvoiceParty? Buyer { get; init; }
    public InvoicePayee? Payee { get; init; }
    public InvoiceTaxRepresentative? TaxRepresentative { get; init; }
    public InvoiceDelivery? Delivery { get; init; }
    public InvoicePayment? Payment { get; init; }
    public string? PaymentAccountName { get; init; }
    public InvoicePaymentCard? PaymentCard { get; init; }
    public string? PaymentReference { get; init; }
    public string? PaymentTerms { get; init; }
    public IReadOnlyList<InvoiceLine> Lines { get; init; } = Array.Empty<InvoiceLine>();
    public IReadOnlyList<InvoiceAdjustment> Adjustments { get; init; } = Array.Empty<InvoiceAdjustment>();
    public IReadOnlyList<InvoiceTaxSubtotal> TaxSubtotals { get; init; } = Array.Empty<InvoiceTaxSubtotal>();
    public InvoiceTotals? Totals { get; init; }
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
public sealed record InvoicePaymentCard(string? PrimaryAccountNumber, string? HolderName);
public sealed record InvoicePayee(string? Name, string? Id, string? IdScheme, string? LegalRegistrationId, string? LegalRegistrationScheme);
public sealed record InvoicePostalAddress(string? Street, string? AdditionalStreet, string? ThirdAddressLine, string? City, string? PostalCode, string? Region, string? CountryCode);
public sealed record InvoiceDelivery(string? Name, string? LocationId, string? LocationScheme, InvoicePostalAddress? Address);
public sealed record InvoiceTaxRepresentative(string? Name, string? VatId, InvoicePostalAddress? Address);

public sealed record InvoiceReference(string? Id, DateOnly? IssueDate);

/// <summary>EN 16931 BG-24; locations are identifiers and are never fetched by the SDK.</summary>
public sealed record InvoiceSupportingDocument(string? Id, string? Description, string? Uri, byte[]? Content, string? MimeType, string? FileName);

public sealed record InvoiceAdjustment(bool? IsCharge, decimal? Amount, decimal? BaseAmount, decimal? Percent,
    string? ReasonCode, string? Reason, string? TaxCategoryCode, decimal? TaxPercent, string? TaxSchemeCode);

public sealed record InvoiceItemClassification(string? Code, string? Scheme, string? SchemeVersion);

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
            if (root is null) return Failure("Invoice XML has no document element.");
            if (root.Name == InvoiceNs + "Invoice") return ReadUbl(root, InvoiceSyntax.UblInvoice);
            if (root.Name == CreditNoteNs + "CreditNote") return ReadUbl(root, InvoiceSyntax.UblCreditNote);
            if (root.Name == Rsm + "CrossIndustryInvoice") return ReadCii(root);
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
        ValidateSupportingDocuments(document.SupportingDocuments);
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
        if (document.Syntax == InvoiceSyntax.UblCreditNote && document.DueDate is not null)
            throw new ArgumentException("UBL CreditNote does not support a document due date in this model.", nameof(document));
        if (document.Syntax == InvoiceSyntax.CrossIndustryInvoice && document.Totals?.PayableRoundingAmount is not null)
            throw new ArgumentException("Payable rounding is not mapped to CII in this model.", nameof(document));
        var root = document.Syntax switch
        {
            InvoiceSyntax.UblInvoice => WriteUbl(document, InvoiceNs, "Invoice"),
            InvoiceSyntax.UblCreditNote => WriteUbl(document, CreditNoteNs, "CreditNote"),
            InvoiceSyntax.CrossIndustryInvoice => WriteCii(document),
            _ => throw new ArgumentOutOfRangeException(nameof(document), "Unsupported invoice syntax.")
        };
        return System.Text.Encoding.UTF8.GetBytes(new XDocument(new XDeclaration("1.0", "utf-8", null), root)
            .ToString(SaveOptions.DisableFormatting));
    }

    private static InvoiceReadResult ReadUbl(XElement root, InvoiceSyntax syntax)
    {
        var unsupported = new List<string>();
        CollectUblLosses(root, syntax, unsupported, "/"+root.Name.LocalName, Text(root.Element(Cbc+"DocumentCurrencyCode")));

        var parties = ReadUblParties(root);
        var linesName = syntax == InvoiceSyntax.UblInvoice ? Cac+"InvoiceLine" : Cac+"CreditNoteLine";
        var lines = root.Elements(linesName).Select(ReadUblLine).ToArray();
        var documentCurrency = Text(root.Element(Cbc+"DocumentCurrencyCode"));
        var taxCurrency = Text(root.Element(Cbc+"TaxCurrencyCode"));
        var taxTotals = root.Elements(Cac+"TaxTotal").ToArray();
        var taxTotal = taxTotals.FirstOrDefault(x => IsAmountCurrency(x.Element(Cbc+"TaxAmount"), documentCurrency, allowMissing: true));
        var accountingTaxTotal = taxCurrency is null || taxCurrency == documentCurrency ? null : taxTotals.FirstOrDefault(x => IsAmountCurrency(x.Element(Cbc+"TaxAmount"), taxCurrency, allowMissing: false));
        var tax = taxTotal?.Elements(Cac+"TaxSubtotal").Select(ReadUblTax).ToArray() ?? Array.Empty<InvoiceTaxSubtotal>();
        var totals = root.Element(Cac+"LegalMonetaryTotal");
        var taxAmount = Amount(taxTotal?.Element(Cbc+"TaxAmount"));
        var doc = new InvoiceDocument
        {
            Syntax = syntax,
            CustomizationId = Text(root.Element(Cbc+"CustomizationID")),
            ProcessId = Text(root.Element(Cbc+"ProfileID")),
            Id = Text(root.Element(Cbc+"ID")),
            IssueDate = Date(root.Element(Cbc+"IssueDate")),
            DueDate = Date(root.Element(Cbc+"DueDate")),
            DeliveryDate = Date(root.Element(Cac+"Delivery")?.Element(Cbc+"ActualDeliveryDate")),
            PeriodStart = Date(root.Element(Cac+"InvoicePeriod")?.Element(Cbc+"StartDate")),
            PeriodEnd = Date(root.Element(Cac+"InvoicePeriod")?.Element(Cbc+"EndDate")),
            TypeCode = Text(root.Element(Cbc+(syntax == InvoiceSyntax.UblInvoice ? "InvoiceTypeCode" : "CreditNoteTypeCode"))),
            CurrencyCode = Text(root.Element(Cbc+"DocumentCurrencyCode")),
            TaxAccountingCurrencyCode = taxCurrency,
            TaxAccountingAmount = Amount(accountingTaxTotal?.Element(Cbc+"TaxAmount")),
            BuyerReference = Text(root.Element(Cbc+"BuyerReference")),
            BuyerAccountingReference = Text(root.Element(Cbc+"AccountingCost")),
            PurchaseOrderReference = Text(root.Element(Cac+"OrderReference")?.Element(Cbc+"ID")),
            SalesOrderReference = Text(root.Element(Cac+"OrderReference")?.Element(Cbc+"SalesOrderID")),
            ContractReference = Text(root.Element(Cac+"ContractDocumentReference")?.Element(Cbc+"ID")),
            DespatchAdviceReference = Text(root.Element(Cac+"DespatchDocumentReference")?.Element(Cbc+"ID")),
            ReceivingAdviceReference = Text(root.Element(Cac+"ReceiptDocumentReference")?.Element(Cbc+"ID")),
            ReferencedInvoiceId = Text(root.Element(Cac+"BillingReference")?.Element(Cac+"InvoiceDocumentReference")?.Element(Cbc+"ID")),
            ReferencedInvoiceDate = Date(root.Element(Cac+"BillingReference")?.Element(Cac+"InvoiceDocumentReference")?.Element(Cbc+"IssueDate")),
            AdditionalInvoiceReferences = root.Elements(Cac+"BillingReference").Skip(1).Select(x => new InvoiceReference(
                Text(x.Element(Cac+"InvoiceDocumentReference")?.Element(Cbc+"ID")),
                Date(x.Element(Cac+"InvoiceDocumentReference")?.Element(Cbc+"IssueDate")))).ToArray(),
            Note = RawText(root.Element(Cbc+"Note")),
            NoteSubjectCode = DecodeUblNote(RawText(root.Element(Cbc+"Note"))).Subject,
            AdditionalNotes = root.Elements(Cbc+"Note").Skip(1).Select(x => RawText(x) ?? "").ToArray(),
            AdditionalNoteSubjectCodes = NoteCodes(root.Elements(Cbc+"Note").Skip(1).Select(x => DecodeUblNote(RawText(x)).Subject)),
            SupportingDocuments = ReadUblSupportingDocuments(root),
            Seller = parties.Seller,
            Buyer = parties.Buyer,
            Payee = ReadUblPayee(root.Element(Cac+"PayeeParty")),
            TaxRepresentative = ReadUblTaxRepresentative(root.Element(Cac+"TaxRepresentativeParty")),
            Delivery = ReadUblDelivery(root.Element(Cac+"Delivery")),
            Payment = ReadUblPayment(root.Element(Cac+"PaymentMeans")),
            PaymentAccountName = Text(root.Element(Cac+"PaymentMeans")?.Element(Cac+"PayeeFinancialAccount")?.Element(Cbc+"Name")),
            PaymentCard = ReadUblCard(root.Element(Cac+"PaymentMeans")?.Element(Cac+"CardAccount")),
            PaymentReference = Text(root.Element(Cac+"PaymentMeans")?.Element(Cbc+"PaymentID")),
            PaymentTerms = Text(root.Element(Cac+"PaymentTerms")?.Element(Cbc+"Note")),
            Lines = lines,
            Adjustments = root.Elements(Cac+"AllowanceCharge").Select(ReadUblAdjustment).ToArray(),
            TaxSubtotals = tax,
            Totals = totals is null ? null : new InvoiceTotals(
                Amount(totals.Element(Cbc+"LineExtensionAmount")), Amount(totals.Element(Cbc+"TaxExclusiveAmount")), taxAmount,
                Amount(totals.Element(Cbc+"TaxInclusiveAmount")), Amount(totals.Element(Cbc+"AllowanceTotalAmount")),
                Amount(totals.Element(Cbc+"ChargeTotalAmount")), Amount(totals.Element(Cbc+"PrepaidAmount")),
                Amount(totals.Element(Cbc+"PayableRoundingAmount")), Amount(totals.Element(Cbc+"PayableAmount")))
        };
        return new(doc, unsupported, Array.Empty<Issue>());
    }

    private static (InvoiceParty? Seller, InvoiceParty? Buyer) ReadUblParties(XElement root) =>
        (ReadUblParty(root.Element(Cac+"AccountingSupplierParty")?.Element(Cac+"Party")),
         ReadUblParty(root.Element(Cac+"AccountingCustomerParty")?.Element(Cac+"Party")));

    private static InvoiceParty? ReadUblParty(XElement? party)
    {
        if (party is null) return null;
        var address = party.Element(Cac+"PostalAddress");
        return new InvoiceParty(
            Text(party.Element(Cac+"PartyLegalEntity")?.Element(Cbc+"RegistrationName")),
            Text(party.Element(Cbc+"EndpointID")), (string?)party.Element(Cbc+"EndpointID")?.Attribute("schemeID"),
            Text(party.Element(Cac+"PartyTaxScheme")?.Element(Cbc+"CompanyID")),
            Text(address?.Element(Cac+"Country")?.Element(Cbc+"IdentificationCode")),
            Text(address?.Element(Cbc+"StreetName")), Text(address?.Element(Cbc+"AdditionalStreetName")),
            Text(address?.Element(Cbc+"CityName")), Text(address?.Element(Cbc+"PostalZone")), Text(address?.Element(Cbc+"CountrySubentity")),
            Text(party.Element(Cac+"PartyLegalEntity")?.Element(Cbc+"CompanyID")), (string?)party.Element(Cac+"PartyLegalEntity")?.Element(Cbc+"CompanyID")?.Attribute("schemeID"),
            Text(party.Element(Cac+"Contact")?.Element(Cbc+"Name")), Text(party.Element(Cac+"Contact")?.Element(Cbc+"Telephone")), Text(party.Element(Cac+"Contact")?.Element(Cbc+"ElectronicMail")),
            Text(address?.Element(Cac+"AddressLine")?.Element(Cbc+"Line")),
            Text(party.Elements(Cac+"PartyIdentification").Select(x => x.Element(Cbc+"ID")).FirstOrDefault(x => x?.Attribute("schemeID") is not null)),
            (string?)party.Elements(Cac+"PartyIdentification").Select(x => x.Element(Cbc+"ID")).FirstOrDefault(x => x?.Attribute("schemeID") is not null)?.Attribute("schemeID"),
            Text(party.Element(Cac+"PartyName")?.Element(Cbc+"Name")), Text(party.Element(Cac+"PartyLegalEntity")?.Element(Cbc+"CompanyLegalForm")),
            Text(party.Elements(Cac+"PartyIdentification").Select(x => x.Element(Cbc+"ID")).FirstOrDefault(x => x is not null && x.Attribute("schemeID") is null)));
    }

    private static InvoicePayee? ReadUblPayee(XElement? party)
    {
        if (party is null) return null;
        var id = party.Element(Cac+"PartyIdentification")?.Element(Cbc+"ID");
        var legal = party.Element(Cac+"PartyLegalEntity")?.Element(Cbc+"CompanyID");
        return new InvoicePayee(Text(party.Element(Cac+"PartyName")?.Element(Cbc+"Name")), Text(id), (string?)id?.Attribute("schemeID"), Text(legal), (string?)legal?.Attribute("schemeID"));
    }

    private static InvoiceDelivery? ReadUblDelivery(XElement? delivery)
    {
        var location = delivery?.Element(Cac+"DeliveryLocation");
        var party = delivery?.Element(Cac+"DeliveryParty");
        if (location is null && party is null) return null;
        var id = location?.Element(Cbc+"ID");
        return new InvoiceDelivery(Text(party?.Element(Cac+"PartyName")?.Element(Cbc+"Name")), Text(id), (string?)id?.Attribute("schemeID"), ReadUblAddress(location?.Element(Cac+"Address")));
    }

    private static InvoiceTaxRepresentative? ReadUblTaxRepresentative(XElement? party) => party is null ? null : new(
        Text(party.Element(Cac+"PartyName")?.Element(Cbc+"Name")), Text(party.Element(Cac+"PartyTaxScheme")?.Element(Cbc+"CompanyID")), ReadUblAddress(party.Element(Cac+"PostalAddress")));

    private static InvoiceTaxRepresentative? ReadCiiTaxRepresentative(XElement? party) => party is null ? null : new(
        Text(party.Element(Ram+"Name")), Text(party.Element(Ram+"SpecifiedTaxRegistration")?.Element(Ram+"ID")), ReadCiiAddress(party.Element(Ram+"PostalTradeAddress")));

    private static void AddUblTaxRepresentative(XElement root, InvoiceTaxRepresentative? representative)
    {
        if (representative is null) return;
        var node = new XElement(Cac+"TaxRepresentativeParty");
        if (representative.Name is not null) node.Add(new XElement(Cac+"PartyName", new XElement(Cbc+"Name", representative.Name)));
        if (representative.Address is not null) node.Add(UblAddress("PostalAddress", representative.Address));
        if (representative.VatId is not null) node.Add(new XElement(Cac+"PartyTaxScheme", new XElement(Cbc+"CompanyID", representative.VatId), new XElement(Cac+"TaxScheme", new XElement(Cbc+"ID", "VAT"))));
        root.Add(node);
    }

    private static XElement? CiiTaxRepresentative(InvoiceTaxRepresentative? representative)
    {
        if (representative is null) return null;
        var node = new XElement(Ram+"SellerTaxRepresentativeTradeParty");
        Add(node, Ram+"Name", representative.Name);
        if (representative.Address is not null) node.Add(CiiAddress(representative.Address));
        if (representative.VatId is not null) node.Add(new XElement(Ram+"SpecifiedTaxRegistration", new XElement(Ram+"ID", new XAttribute("schemeID", "VA"), representative.VatId)));
        return node;
    }

    private static InvoiceDelivery? ReadCiiDelivery(XElement? party)
    {
        if (party is null) return null;
        var id = party.Element(Ram+"GlobalID");
        return new InvoiceDelivery(Text(party.Element(Ram+"Name")), Text(id), (string?)id?.Attribute("schemeID"), ReadCiiAddress(party.Element(Ram+"PostalTradeAddress")));
    }

    private static InvoicePostalAddress? ReadUblAddress(XElement? address) => address is null ? null : new(
        Text(address.Element(Cbc+"StreetName")), Text(address.Element(Cbc+"AdditionalStreetName")), Text(address.Element(Cac+"AddressLine")?.Element(Cbc+"Line")),
        Text(address.Element(Cbc+"CityName")), Text(address.Element(Cbc+"PostalZone")), Text(address.Element(Cbc+"CountrySubentity")), Text(address.Element(Cac+"Country")?.Element(Cbc+"IdentificationCode")));

    private static InvoicePostalAddress? ReadCiiAddress(XElement? address) => address is null ? null : new(
        Text(address.Element(Ram+"LineOne")), Text(address.Element(Ram+"LineTwo")), Text(address.Element(Ram+"LineThree")),
        Text(address.Element(Ram+"CityName")), Text(address.Element(Ram+"PostcodeCode")), Text(address.Element(Ram+"CountrySubDivisionName")), Text(address.Element(Ram+"CountryID")));

    private static XElement UblAddress(string name, InvoicePostalAddress address)
    {
        var node = new XElement(Cac+name);
        Add(node, Cbc+"StreetName", address.Street); Add(node, Cbc+"AdditionalStreetName", address.AdditionalStreet);
        Add(node, Cbc+"CityName", address.City); Add(node, Cbc+"PostalZone", address.PostalCode); Add(node, Cbc+"CountrySubentity", address.Region);
        if (address.ThirdAddressLine is not null) node.Add(new XElement(Cac+"AddressLine", new XElement(Cbc+"Line", address.ThirdAddressLine)));
        if (address.CountryCode is not null) node.Add(new XElement(Cac+"Country", new XElement(Cbc+"IdentificationCode", address.CountryCode)));
        return node;
    }

    private static XElement CiiAddress(InvoicePostalAddress address)
    {
        var node = new XElement(Ram+"PostalTradeAddress");
        Add(node, Ram+"PostcodeCode", address.PostalCode); Add(node, Ram+"LineOne", address.Street); Add(node, Ram+"LineTwo", address.AdditionalStreet);
        Add(node, Ram+"LineThree", address.ThirdAddressLine); Add(node, Ram+"CityName", address.City); Add(node, Ram+"CountrySubDivisionName", address.Region); Add(node, Ram+"CountryID", address.CountryCode);
        return node;
    }

    private static void AddUblDelivery(XElement root, InvoiceDelivery? delivery, DateOnly? date)
    {
        if (delivery is null && date is null) return;
        var node = new XElement(Cac+"Delivery");
        Add(node, Cbc+"ActualDeliveryDate", date?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        if (delivery is not null && (delivery.LocationId is not null || delivery.Address is not null))
        {
            var location = new XElement(Cac+"DeliveryLocation");
            if (delivery.LocationId is not null)
            {
                var id = new XElement(Cbc+"ID", delivery.LocationId);
                if (delivery.LocationScheme is not null) id.SetAttributeValue("schemeID", delivery.LocationScheme);
                location.Add(id);
            }
            if (delivery.Address is not null) location.Add(UblAddress("Address", delivery.Address));
            node.Add(location);
        }
        if (delivery?.Name is not null) node.Add(new XElement(Cac+"DeliveryParty", new XElement(Cac+"PartyName", new XElement(Cbc+"Name", delivery.Name))));
        root.Add(node);
    }

    private static XElement? CiiDelivery(InvoiceDelivery? delivery)
    {
        if (delivery is null) return null;
        var node = new XElement(Ram+"ShipToTradeParty");
        if (delivery.LocationId is not null)
        {
            var id = new XElement(Ram+"GlobalID", delivery.LocationId);
            if (delivery.LocationScheme is not null) id.SetAttributeValue("schemeID", delivery.LocationScheme);
            node.Add(id);
        }
        Add(node, Ram+"Name", delivery.Name);
        if (delivery.Address is not null) node.Add(CiiAddress(delivery.Address));
        return node;
    }

    private static InvoicePayee? ReadCiiPayee(XElement? party)
    {
        if (party is null) return null;
        var id = party.Element(Ram+"GlobalID");
        var legal = party.Element(Ram+"SpecifiedLegalOrganization")?.Element(Ram+"ID");
        return new InvoicePayee(Text(party.Element(Ram+"Name")), Text(id), (string?)id?.Attribute("schemeID"), Text(legal), (string?)legal?.Attribute("schemeID"));
    }

    private static void AddUblPayee(XElement root, InvoicePayee? payee)
    {
        if (payee is null) return;
        var party = new XElement(Cac+"PayeeParty");
        if (payee.Id is not null)
        {
            var id = new XElement(Cbc+"ID", payee.Id);
            if (payee.IdScheme is not null) id.SetAttributeValue("schemeID", payee.IdScheme);
            party.Add(new XElement(Cac+"PartyIdentification", id));
        }
        if (payee.Name is not null) party.Add(new XElement(Cac+"PartyName", new XElement(Cbc+"Name", payee.Name)));
        if (payee.LegalRegistrationId is not null)
        {
            var id = new XElement(Cbc+"CompanyID", payee.LegalRegistrationId);
            if (payee.LegalRegistrationScheme is not null) id.SetAttributeValue("schemeID", payee.LegalRegistrationScheme);
            party.Add(new XElement(Cac+"PartyLegalEntity", id));
        }
        root.Add(party);
    }

    private static XElement? CiiPayee(InvoicePayee? payee)
    {
        if (payee is null) return null;
        var party = new XElement(Ram+"PayeeTradeParty");
        if (payee.Id is not null)
        {
            var id = new XElement(Ram+"GlobalID", payee.Id);
            if (payee.IdScheme is not null) id.SetAttributeValue("schemeID", payee.IdScheme);
            party.Add(id);
        }
        Add(party, Ram+"Name", payee.Name);
        if (payee.LegalRegistrationId is not null)
        {
            var id = new XElement(Ram+"ID", payee.LegalRegistrationId);
            if (payee.LegalRegistrationScheme is not null) id.SetAttributeValue("schemeID", payee.LegalRegistrationScheme);
            party.Add(new XElement(Ram+"SpecifiedLegalOrganization", id));
        }
        return party;
    }

    private static InvoicePayment? ReadUblPayment(XElement? node)
    {
        if (node is null) return null;
        var account = node.Element(Cac+"PayeeFinancialAccount");
        var code = Text(node.Element(Cbc+"PaymentMeansCode"));
        var accountId = Text(account?.Element(Cbc+"ID"));
        var institution = Text(account?.Element(Cac+"FinancialInstitutionBranch")?.Element(Cbc+"ID"));
        return code is null && accountId is null && institution is null ? null : new InvoicePayment(code, accountId, institution);
    }

    private static InvoiceAdjustment ReadUblAdjustment(XElement element)
    {
        var tax = element.Element(Cac+"TaxCategory");
        return new InvoiceAdjustment(Bool(element.Element(Cbc+"ChargeIndicator")), Amount(element.Element(Cbc+"Amount")),
            Amount(element.Element(Cbc+"BaseAmount")), Decimal(element.Element(Cbc+"MultiplierFactorNumeric")),
            Text(element.Element(Cbc+"AllowanceChargeReasonCode")), Text(element.Element(Cbc+"AllowanceChargeReason")),
            Text(tax?.Element(Cbc+"ID")), Decimal(tax?.Element(Cbc+"Percent")), Text(tax?.Element(Cac+"TaxScheme")?.Element(Cbc+"ID")));
    }

    private static IReadOnlyList<InvoiceSupportingDocument> ReadUblSupportingDocuments(XElement root)
    {
        var documents = root.Elements(Cac+"AdditionalDocumentReference").Where(x => x.Element(Cbc+"DocumentTypeCode") is null).Select(x =>
        {
            var attachment = x.Element(Cac+"Attachment");
            var binary = attachment?.Element(Cbc+"EmbeddedDocumentBinaryObject");
            return new InvoiceSupportingDocument(Text(x.Element(Cbc+"ID")), RawText(x.Element(Cbc+"DocumentDescription")),
                Text(attachment?.Element(Cac+"ExternalReference")?.Element(Cbc+"URI")), DecodeSupportingDocument(binary),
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
        if (text is null) return null;
        if (subject is null) return text;
        var parsed = DecodeUblNote(text);
        if (parsed.Subject is null) return "#" + subject + "#" + text;
        if (parsed.Subject != subject) throw new ArgumentException("The note prefix conflicts with its subject code.");
        return text;
    }

    private static string? EncodeLegacyNote(string? content, string? subject) => content is null ? null : subject is null ? content : "#" + subject + "#" + content;

    private static XElement CiiNote(string content, string? subject)
    {
        var parsed = DecodeUblNote(content);
        if (subject is not null && parsed.Subject is not null && parsed.Subject != subject)
            throw new ArgumentException("The note prefix conflicts with its subject code.");
        var text = subject is not null && parsed.Subject == subject ? parsed.Content : content;
        return new XElement(Ram+"IncludedNote", new XElement(Ram+"Content", text), subject is null ? null : new XElement(Ram+"SubjectCode", subject));
    }

    private static IReadOnlyList<InvoiceSupportingDocument> ReadCiiSupportingDocuments(XElement? agreement)
    {
        var documents = agreement?.Elements(Ram+"AdditionalReferencedDocument").Where(x => Text(x.Element(Ram+"TypeCode")) == "916").Select(x =>
        {
            var binary = x.Element(Ram+"AttachmentBinaryObject");
            return new InvoiceSupportingDocument(Text(x.Element(Ram+"IssuerAssignedID")), RawText(x.Element(Ram+"Name")),
                Text(x.Element(Ram+"URIID")), DecodeSupportingDocument(binary), (string?)binary?.Attribute("mimeCode"), (string?)binary?.Attribute("filename"));
        }).ToArray() ?? Array.Empty<InvoiceSupportingDocument>();
        ValidateReadSupportingDocuments(documents);
        return documents;
    }

    private static byte[]? DecodeSupportingDocument(XElement? element)
    {
        if (element is null) return null;
        var text = RawText(element)!;
        if (text.Length > 7_000_000) throw new FormatException("Supporting document base64 exceeds the character limit.");
        var bytes = Convert.FromBase64String(text);
        if (bytes.Length > MaxSupportingDocumentBytes) throw new FormatException("Supporting document exceeds the byte limit.");
        return bytes;
    }

    private static void ValidateReadSupportingDocuments(IReadOnlyList<InvoiceSupportingDocument> documents)
    {
        try { ValidateSupportingDocuments(documents); }
        catch (ArgumentException ex) { throw new FormatException(ex.Message, ex); }
    }

    private static void ValidateSupportingDocuments(IReadOnlyList<InvoiceSupportingDocument> documents)
    {
        if (documents is null || documents.Any(x => x is null)) throw new ArgumentException("Supporting documents must not be null.");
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
        var quantity = line.Element(Cbc+"InvoicedQuantity") ?? line.Element(Cbc+"CreditedQuantity");
        var tax = line.Element(Cac+"Item")?.Element(Cac+"ClassifiedTaxCategory");
        return new InvoiceLine(Text(line.Element(Cbc+"ID")), Text(line.Element(Cac+"Item")?.Element(Cbc+"Name")),
            Decimal(quantity), (string?)quantity?.Attribute("unitCode"), Amount(line.Element(Cac+"Price")?.Element(Cbc+"PriceAmount")),
            Amount(line.Element(Cbc+"LineExtensionAmount")), Text(tax?.Element(Cbc+"ID")), Decimal(tax?.Element(Cbc+"Percent")),
            Text(tax?.Element(Cac+"TaxScheme")?.Element(Cbc+"ID")),
            line.Elements(Cac+"AllowanceCharge").Any() ? line.Elements(Cac+"AllowanceCharge").Select(ReadUblAdjustment).ToArray() : null,
            Decimal(line.Element(Cac+"Price")?.Element(Cbc+"BaseQuantity")),
            (string?)line.Element(Cac+"Price")?.Element(Cbc+"BaseQuantity")?.Attribute("unitCode"),
            Text(line.Element(Cac+"Item")?.Element(Cbc+"Description")),
            Text(line.Element(Cac+"Item")?.Element(Cac+"SellersItemIdentification")?.Element(Cbc+"ID")),
            Text(line.Element(Cac+"Item")?.Element(Cac+"BuyersItemIdentification")?.Element(Cbc+"ID")),
            Text(line.Element(Cac+"Item")?.Element(Cac+"StandardItemIdentification")?.Element(Cbc+"ID")),
            (string?)line.Element(Cac+"Item")?.Element(Cac+"StandardItemIdentification")?.Element(Cbc+"ID")?.Attribute("schemeID"),
            Text(line.Element(Cac+"OrderLineReference")?.Element(Cbc+"LineID")), Text(line.Element(Cbc+"Note")),
            Text(line.Element(Cac+"Item")?.Element(Cac+"OriginCountry")?.Element(Cbc+"IdentificationCode")),
            ReadUblClassifications(line.Element(Cac+"Item")), Text(line.Element(Cbc+"AccountingCost")),
            Date(line.Element(Cac+"InvoicePeriod")?.Element(Cbc+"StartDate")), Date(line.Element(Cac+"InvoicePeriod")?.Element(Cbc+"EndDate")));
    }

    private static IReadOnlyList<InvoiceItemClassification>? ReadUblClassifications(XElement? item)
    {
        var codes = item?.Elements(Cac+"CommodityClassification").Select(x => x.Element(Cbc+"ItemClassificationCode")).ToArray();
        return codes is { Length: > 0 } ? codes.Select(x => new InvoiceItemClassification(Text(x), (string?)x?.Attribute("listID"), (string?)x?.Attribute("listVersionID"))).ToArray() : null;
    }

    private static InvoiceTaxSubtotal ReadUblTax(XElement subtotal)
    {
        var category = subtotal.Element(Cac+"TaxCategory");
        return new InvoiceTaxSubtotal(Text(category?.Element(Cbc+"ID")), Decimal(category?.Element(Cbc+"Percent")),
            Amount(subtotal.Element(Cbc+"TaxableAmount")), Amount(subtotal.Element(Cbc+"TaxAmount")),
            Text(category?.Element(Cac+"TaxScheme")?.Element(Cbc+"ID")), Text(category?.Element(Cbc+"TaxExemptionReasonCode")),
            Text(category?.Element(Cbc+"TaxExemptionReason")));
    }

    private static void CollectUblLosses(XElement element, InvoiceSyntax syntax, List<string> losses, string path, string? documentCurrency)
    {
        HashSet<XName> supported = element.Name switch
        {
            var n when n == (syntax == InvoiceSyntax.UblInvoice ? InvoiceNs+"Invoice" : CreditNoteNs+"CreditNote") => new()
            {
                Cbc+"CustomizationID", Cbc+"ProfileID", Cbc+"ID", Cbc+"IssueDate", Cbc+"DueDate",
                Cbc+(syntax == InvoiceSyntax.UblInvoice ? "InvoiceTypeCode" : "CreditNoteTypeCode"), Cbc+"DocumentCurrencyCode", Cbc+"TaxCurrencyCode",
                Cbc+"BuyerReference", Cbc+"AccountingCost", Cbc+"Note", Cac+"InvoicePeriod", Cac+"OrderReference", Cac+"BillingReference", Cac+"DespatchDocumentReference", Cac+"ReceiptDocumentReference", Cac+"ContractDocumentReference", Cac+"AdditionalDocumentReference", Cac+"AccountingSupplierParty", Cac+"AccountingCustomerParty", Cac+"PayeeParty", Cac+"TaxRepresentativeParty", Cac+"Delivery", Cac+"PaymentMeans", Cac+"PaymentTerms", Cac+"AllowanceCharge",
                Cac+(syntax == InvoiceSyntax.UblInvoice ? "InvoiceLine" : "CreditNoteLine"), Cac+"TaxTotal", Cac+"LegalMonetaryTotal"
            },
            var n when n == Cac+"InvoicePeriod" => new() { Cbc+"StartDate", Cbc+"EndDate" },
            var n when n == Cac+"ContractDocumentReference" || n == Cac+"DespatchDocumentReference" || n == Cac+"ReceiptDocumentReference" => new() { Cbc+"ID" },
            var n when n == Cac+"OrderReference" => new() { Cbc+"ID", Cbc+"SalesOrderID" },
            var n when n == Cac+"BillingReference" => new() { Cac+"InvoiceDocumentReference" },
            var n when n == Cac+"InvoiceDocumentReference" => new() { Cbc+"ID", Cbc+"IssueDate" },
            var n when n == Cac+"AdditionalDocumentReference" => new() { Cbc+"ID", Cbc+"DocumentDescription", Cac+"Attachment" },
            var n when n == Cac+"Attachment" => new() { Cbc+"EmbeddedDocumentBinaryObject", Cac+"ExternalReference" },
            var n when n == Cac+"ExternalReference" => new() { Cbc+"URI" },
            var n when n == Cac+"AccountingSupplierParty" || n == Cac+"AccountingCustomerParty" => new() { Cac+"Party" },
            var n when n == Cac+"Party" => new() { Cbc+"EndpointID", Cac+"PartyIdentification", Cac+"PartyLegalEntity", Cac+"PartyName", Cac+"PartyTaxScheme", Cac+"PostalAddress", Cac+"Contact" },
            var n when n == Cac+"PayeeParty" => new() { Cac+"PartyIdentification", Cac+"PartyName", Cac+"PartyLegalEntity" },
            var n when n == Cac+"TaxRepresentativeParty" => new() { Cac+"PartyName", Cac+"PostalAddress", Cac+"PartyTaxScheme" },
            var n when n == Cac+"PartyIdentification" => new() { Cbc+"ID" },
            var n when n == Cac+"OrderLineReference" => new() { Cbc+"LineID" },
            var n when n == Cac+"Contact" => new() { Cbc+"Name", Cbc+"Telephone", Cbc+"ElectronicMail" },
            var n when n == Cac+"PartyLegalEntity" => new() { Cbc+"RegistrationName", Cbc+"CompanyID", Cbc+"CompanyLegalForm" },
            var n when n == Cac+"PartyName" => new() { Cbc+"Name" },
            var n when n == Cac+"PartyTaxScheme" => new() { Cbc+"CompanyID", Cac+"TaxScheme" },
            var n when n == Cac+"Delivery" => new() { Cbc+"ActualDeliveryDate", Cac+"DeliveryLocation", Cac+"DeliveryParty" },
            var n when n == Cac+"DeliveryLocation" => new() { Cbc+"ID", Cac+"Address" },
            var n when n == Cac+"DeliveryParty" => new() { Cac+"PartyName" },
            var n when n == Cac+"Address" && element.Parent?.Name == Cac+"DeliveryLocation" => new() { Cbc+"StreetName", Cbc+"AdditionalStreetName", Cbc+"CityName", Cbc+"PostalZone", Cbc+"CountrySubentity", Cac+"AddressLine", Cac+"Country" },
            var n when n == Cac+"AllowanceCharge" => new() { Cbc+"ChargeIndicator", Cbc+"AllowanceChargeReasonCode", Cbc+"AllowanceChargeReason", Cbc+"MultiplierFactorNumeric", Cbc+"Amount", Cbc+"BaseAmount", Cac+"TaxCategory" },
            var n when n == Cac+"PaymentTerms" => new() { Cbc+"Note" },
            var n when n == Cac+"PaymentMeans" => new() { Cbc+"PaymentMeansCode", Cbc+"PaymentID", Cac+"PayeeFinancialAccount", Cac+"CardAccount" },
            var n when n == Cac+"CardAccount" => new() { Cbc+"PrimaryAccountNumberID", Cbc+"NetworkID", Cbc+"HolderName" },
            var n when n == Cac+"PayeeFinancialAccount" => new() { Cbc+"ID", Cbc+"Name", Cac+"FinancialInstitutionBranch" },
            var n when n == Cac+"FinancialInstitutionBranch" => new() { Cbc+"ID" },
            var n when n == Cac+"PostalAddress" => new() { Cbc+"StreetName", Cbc+"AdditionalStreetName", Cbc+"CityName", Cbc+"PostalZone", Cbc+"CountrySubentity", Cac+"AddressLine", Cac+"Country" },
            var n when n == Cac+"AddressLine" => new() { Cbc+"Line" },
            var n when n == Cac+"Country" => new() { Cbc+"IdentificationCode" },
            var n when n == Cac+"InvoiceLine" || n == Cac+"CreditNoteLine" => new()
            {
                Cbc+"ID", Cbc+"Note", Cbc+"InvoicedQuantity", Cbc+"CreditedQuantity", Cbc+"LineExtensionAmount", Cbc+"AccountingCost", Cac+"InvoicePeriod", Cac+"OrderLineReference", Cac+"AllowanceCharge", Cac+"Item", Cac+"Price"
            },
            var n when n == Cac+"Item" => new() { Cbc+"Description", Cbc+"Name", Cac+"BuyersItemIdentification", Cac+"SellersItemIdentification", Cac+"StandardItemIdentification", Cac+"OriginCountry", Cac+"CommodityClassification", Cac+"ClassifiedTaxCategory" },
            var n when n == Cac+"CommodityClassification" => new() { Cbc+"ItemClassificationCode" },
            var n when n == Cac+"OriginCountry" => new() { Cbc+"IdentificationCode" },
            var n when n == Cac+"BuyersItemIdentification" || n == Cac+"SellersItemIdentification" || n == Cac+"StandardItemIdentification" => new() { Cbc+"ID" },
            var n when n == Cac+"ClassifiedTaxCategory" => new() { Cbc+"ID", Cbc+"Percent", Cac+"TaxScheme" },
            var n when n == Cac+"TaxScheme" => new() { Cbc+"ID" },
            var n when n == Cac+"Price" => new() { Cbc+"PriceAmount", Cbc+"BaseQuantity" },
            var n when n == Cac+"TaxTotal" => new() { Cbc+"TaxAmount", Cac+"TaxSubtotal" },
            var n when n == Cac+"TaxSubtotal" => new() { Cbc+"TaxableAmount", Cbc+"TaxAmount", Cac+"TaxCategory" },
            var n when n == Cac+"TaxCategory" => new() { Cbc+"ID", Cbc+"Percent", Cbc+"TaxExemptionReasonCode", Cbc+"TaxExemptionReason", Cac+"TaxScheme" },
            var n when n == Cac+"LegalMonetaryTotal" => new()
            {
                Cbc+"LineExtensionAmount", Cbc+"TaxExclusiveAmount", Cbc+"TaxInclusiveAmount", Cbc+"AllowanceTotalAmount",
                Cbc+"ChargeTotalAmount", Cbc+"PrepaidAmount", Cbc+"PayableRoundingAmount", Cbc+"PayableAmount"
            },
            _ => new()
        };
        if (element.Name == Cac+"Party")
        {
            var ids = element.Elements(Cac+"PartyIdentification").Select(x => x.Element(Cbc+"ID")).Where(x => x is not null).ToArray();
            if (ids.Count(x => x!.Attribute("schemeID") is null) > 1) losses.Add(path + "/PartyIdentification/ID (additional local identifier)");
            if (ids.Count(x => x!.Attribute("schemeID") is not null) > 1) losses.Add(path + "/PartyIdentification/ID (additional global identifier)");
        }
        if (element.Name == Cac+"AdditionalDocumentReference" && element.Element(Cbc+"DocumentTypeCode") is not null)
            losses.Add(path + "/DocumentTypeCode (non-BG-24 document reference is not modeled)");
        if (element.Name == Cac+"CardAccount" && Text(element.Element(Cbc+"NetworkID")) is { } network &&
            (Text(element.Element(Cbc+"PrimaryAccountNumberID")) is not { Length: > 0 } number || network != number[..1]))
            losses.Add(path + "/NetworkID (network identifier differs from the card number's first digit)");
        if (element.Name == Cac+"TaxCategory" && element.Parent?.Name == Cac+"AllowanceCharge")
            supported = new() { Cbc+"ID", Cbc+"Percent", Cac+"TaxScheme" };
        if (element.Name == Cac+"PartyLegalEntity" && element.Parent?.Name == Cac+"PayeeParty")
            supported = new() { Cbc+"CompanyID" };
        if (element.Name == Cac+"PartyTaxScheme" && element.Element(Cbc+"CompanyID") is not null &&
            !string.Equals(Text(element.Element(Cac+"TaxScheme")?.Element(Cbc+"ID")), "VAT", StringComparison.Ordinal))
            losses.Add(path + "/TaxScheme/ID (tax registration is not identified as VAT)");
        if (element.Name == InvoiceNs+"Invoice" || element.Name == CreditNoteNs+"CreditNote")
        {
            var totalsByCurrency = element.Elements(Cac+"TaxTotal").GroupBy(x => (string?)x.Element(Cbc+"TaxAmount")?.Attribute("currencyID") ?? documentCurrency);
            foreach (var group in totalsByCurrency.Where(x => x.Count() > 1)) losses.Add(path + "/TaxTotal (multiple totals in one currency)");
            var accountingCurrency = Text(element.Element(Cbc+"TaxCurrencyCode"));
            if (accountingCurrency is not null && accountingCurrency != documentCurrency)
                foreach (var accountingTotal in element.Elements(Cac+"TaxTotal").Where(x => IsAmountCurrency(x.Element(Cbc+"TaxAmount"), accountingCurrency, false)))
                    if (accountingTotal.Elements(Cac+"TaxSubtotal").Any()) losses.Add(path + "/TaxTotal/TaxSubtotal (tax accounting currency subtotals are not modeled)");
        }
        RecordRepeatedSingletons(element, losses, path, element.Name == Cac+"Party"
            ? new[] { Cac+"PartyIdentification" }
            : element.Name == Cac+"Item"
                ? new[] { Cac+"CommodityClassification" }
                : element.Name == InvoiceNs+"Invoice" || element.Name == CreditNoteNs+"CreditNote"
                    ? new[] { Cac+"InvoiceLine", Cac+"CreditNoteLine", Cac+"AllowanceCharge", Cac+"TaxTotal", Cac+"BillingReference", Cac+"AdditionalDocumentReference", Cbc+"Note" }
                    : new[] { Cac+"TaxSubtotal", Cac+"AllowanceCharge" });
        foreach (var (child, index, count) in element.Elements().GroupBy(x => x.Name).SelectMany(group => group.Select((child, index) => (child, index, count: group.Count()))))
        {
            var childPath = path + "/" + child.Name.LocalName + (count > 1 ? "[" + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]" : "");
            if (!supported.Contains(child.Name)) losses.Add(childPath);
            else CollectUblLosses(child, syntax, losses, childPath, documentCurrency);
        }
        if (element.Name.Namespace == Cbc && (element.Name.LocalName is "Amount" or "BaseAmount" or "PriceAmount" or "LineExtensionAmount" or "TaxableAmount" or "TaxAmount" or "TaxExclusiveAmount" or "TaxInclusiveAmount" or "AllowanceTotalAmount" or "ChargeTotalAmount" or "PrepaidAmount" or "PayableRoundingAmount" or "PayableAmount"))
        {
            if (element.Attribute("currencyID") is null) losses.Add(path + "/@currencyID (missing amount currency)");
        }
        foreach (var attribute in element.Attributes().Where(x => !x.IsNamespaceDeclaration))
        {
            var modeled = attribute.Name.NamespaceName.Length == 0 && (attribute.Name.LocalName switch
            {
                "currencyID" => string.Equals(attribute.Value, documentCurrency, StringComparison.Ordinal) ||
                    (element.Name == Cbc + "TaxAmount" && element.Parent?.Name == Cac + "TaxTotal" &&
                     string.Equals(attribute.Value, Text(element.Parent?.Parent?.Element(Cbc+"TaxCurrencyCode")), StringComparison.Ordinal)),
                "listID" or "listVersionID" => element.Name == Cbc + "ItemClassificationCode",
                "mimeCode" or "filename" => element.Name == Cbc + "EmbeddedDocumentBinaryObject",
                "schemeID" => element.Name == Cbc + "EndpointID" || (element.Name == Cbc + "CompanyID" && element.Parent?.Name == Cac + "PartyLegalEntity") || (element.Name == Cbc + "ID" && (element.Parent?.Name == Cac + "StandardItemIdentification" || element.Parent?.Name == Cac + "PartyIdentification" || element.Parent?.Name == Cac + "DeliveryLocation")),
                "unitCode" => element.Name == Cbc + "InvoicedQuantity" || element.Name == Cbc + "CreditedQuantity" || element.Name == Cbc + "BaseQuantity",
                _ => false
            });
            if (!modeled) losses.Add(path + "/@" + attribute.Name.LocalName);
        }
    }

    private static InvoiceReadResult ReadCii(XElement root)
    {
        var context = root.Element(Rsm+"ExchangedDocumentContext");
        var docNode = root.Element(Rsm+"ExchangedDocument");
        var transaction = root.Element(Rsm+"SupplyChainTradeTransaction");
        if (docNode is null || transaction is null) return Failure("CII document or transaction is missing.");
        var agreement = transaction.Element(Ram+"ApplicableHeaderTradeAgreement");
        var settlement = transaction.Element(Ram+"ApplicableHeaderTradeSettlement");
        var summation = settlement?.Element(Ram+"SpecifiedTradeSettlementHeaderMonetarySummation");
        var seller = agreement?.Element(Ram+"SellerTradeParty");
        var buyer = agreement?.Element(Ram+"BuyerTradeParty");
        var id = Text(docNode.Element(Ram+"ID"));
        var date = CiiDate(docNode.Element(Ram+"IssueDateTime")?.Element(Udt+"DateTimeString"));
        var model = new InvoiceDocument
        {
            Syntax = InvoiceSyntax.CrossIndustryInvoice,
            CustomizationId = Text(context?.Element(Ram+"GuidelineSpecifiedDocumentContextParameter")?.Element(Ram+"ID")),
            ProcessId = Text(context?.Element(Ram+"BusinessProcessSpecifiedDocumentContextParameter")?.Element(Ram+"ID")),
            Id = id,
            IssueDate = date,
            DueDate = CiiDate(settlement?.Element(Ram+"SpecifiedTradePaymentTerms")?.Element(Ram+"DueDateDateTime")?.Element(Udt+"DateTimeString")),
            DeliveryDate = CiiDate(transaction.Element(Ram+"ApplicableHeaderTradeDelivery")?.Element(Ram+"ActualDeliverySupplyChainEvent")?.Element(Ram+"OccurrenceDateTime")?.Element(Udt+"DateTimeString")),
            PeriodStart = CiiDate(settlement?.Element(Ram+"BillingSpecifiedPeriod")?.Element(Ram+"StartDateTime")?.Element(Udt+"DateTimeString")),
            PeriodEnd = CiiDate(settlement?.Element(Ram+"BillingSpecifiedPeriod")?.Element(Ram+"EndDateTime")?.Element(Udt+"DateTimeString")),
            TypeCode = Text(docNode.Element(Ram+"TypeCode")),
            CurrencyCode = Text(settlement?.Element(Ram+"InvoiceCurrencyCode")),
            TaxAccountingCurrencyCode = Text(settlement?.Element(Ram+"TaxCurrencyCode")),
            TaxAccountingAmount = AccountingTaxAmount(summation, Text(settlement?.Element(Ram+"InvoiceCurrencyCode")), Text(settlement?.Element(Ram+"TaxCurrencyCode"))),
            BuyerReference = Text(agreement?.Element(Ram+"BuyerReference")),
            BuyerAccountingReference = Text(settlement?.Element(Ram+"ReceivableSpecifiedTradeAccountingAccount")?.Element(Ram+"ID")),
            PurchaseOrderReference = Text(agreement?.Element(Ram+"BuyerOrderReferencedDocument")?.Element(Ram+"IssuerAssignedID")),
            SalesOrderReference = Text(agreement?.Element(Ram+"SellerOrderReferencedDocument")?.Element(Ram+"IssuerAssignedID")),
            ContractReference = Text(agreement?.Element(Ram+"ContractReferencedDocument")?.Element(Ram+"IssuerAssignedID")),
            DespatchAdviceReference = Text(transaction.Element(Ram+"ApplicableHeaderTradeDelivery")?.Element(Ram+"DespatchAdviceReferencedDocument")?.Element(Ram+"IssuerAssignedID")),
            ReceivingAdviceReference = Text(transaction.Element(Ram+"ApplicableHeaderTradeDelivery")?.Element(Ram+"ReceivingAdviceReferencedDocument")?.Element(Ram+"IssuerAssignedID")),
            ReferencedInvoiceId = Text(settlement?.Element(Ram+"InvoiceReferencedDocument")?.Element(Ram+"IssuerAssignedID")),
            ReferencedInvoiceDate = CiiDate(settlement?.Element(Ram+"InvoiceReferencedDocument")?.Element(Ram+"FormattedIssueDateTime")?.Element(Qdt+"DateTimeString")),
            AdditionalInvoiceReferences = settlement?.Elements(Ram+"InvoiceReferencedDocument").Skip(1).Select(x => new InvoiceReference(
                Text(x.Element(Ram+"IssuerAssignedID")),
                CiiDate(x.Element(Ram+"FormattedIssueDateTime")?.Element(Qdt+"DateTimeString")))).ToArray() ?? Array.Empty<InvoiceReference>(),
            Note = EncodeLegacyNote(RawText(docNode.Element(Ram+"IncludedNote")?.Element(Ram+"Content")), Text(docNode.Element(Ram+"IncludedNote")?.Element(Ram+"SubjectCode"))),
            NoteSubjectCode = Text(docNode.Element(Ram+"IncludedNote")?.Element(Ram+"SubjectCode")),
            AdditionalNotes = docNode.Elements(Ram+"IncludedNote").Skip(1).Select(x => EncodeLegacyNote(RawText(x.Element(Ram+"Content")), Text(x.Element(Ram+"SubjectCode"))) ?? "").ToArray(),
            AdditionalNoteSubjectCodes = NoteCodes(docNode.Elements(Ram+"IncludedNote").Skip(1).Select(x => Text(x.Element(Ram+"SubjectCode")))),
            SupportingDocuments = ReadCiiSupportingDocuments(agreement),
            Seller = ReadCiiParty(seller),
            Buyer = ReadCiiParty(buyer),
            Payee = ReadCiiPayee(settlement?.Element(Ram+"PayeeTradeParty")),
            TaxRepresentative = ReadCiiTaxRepresentative(agreement?.Element(Ram+"SellerTaxRepresentativeTradeParty")),
            Delivery = ReadCiiDelivery(transaction.Element(Ram+"ApplicableHeaderTradeDelivery")?.Element(Ram+"ShipToTradeParty")),
            Payment = ReadCiiPayment(settlement?.Element(Ram+"SpecifiedTradeSettlementPaymentMeans")),
            PaymentAccountName = Text(settlement?.Element(Ram+"SpecifiedTradeSettlementPaymentMeans")?.Element(Ram+"PayeePartyCreditorFinancialAccount")?.Element(Ram+"AccountName")),
            PaymentCard = ReadCiiCard(settlement?.Element(Ram+"SpecifiedTradeSettlementPaymentMeans")?.Element(Ram+"ApplicableTradeSettlementFinancialCard")),
            PaymentReference = Text(settlement?.Element(Ram+"PaymentReference")),
            PaymentTerms = Text(settlement?.Element(Ram+"SpecifiedTradePaymentTerms")?.Element(Ram+"Description")),
            Lines = transaction.Elements(Ram+"IncludedSupplyChainTradeLineItem").Select(ReadCiiLine).ToArray(),
            Adjustments = settlement?.Elements(Ram+"SpecifiedTradeAllowanceCharge").Select(ReadCiiAdjustment).ToArray() ?? Array.Empty<InvoiceAdjustment>(),
            TaxSubtotals = settlement?.Elements(Ram+"ApplicableTradeTax").Select(x => new InvoiceTaxSubtotal(
                Text(x.Element(Ram+"CategoryCode")), Decimal(x.Element(Ram+"RateApplicablePercent")),
                Decimal(x.Element(Ram+"BasisAmount")), Decimal(x.Element(Ram+"CalculatedAmount")), Text(x.Element(Ram+"TypeCode")),
                Text(x.Element(Ram+"ExemptionReasonCode")), Text(x.Element(Ram+"ExemptionReason")))).ToArray() ?? Array.Empty<InvoiceTaxSubtotal>(),
            Totals = summation is null ? null : new InvoiceTotals(
                CiiAmount(summation, "LineTotalAmount"), CiiAmount(summation, "TaxBasisTotalAmount"), DocumentTaxAmount(summation, Text(settlement?.Element(Ram+"InvoiceCurrencyCode"))),
                CiiAmount(summation, "GrandTotalAmount"), CiiAmount(summation, "AllowanceTotalAmount"), CiiAmount(summation, "ChargeTotalAmount"), CiiAmount(summation, "TotalPrepaidAmount"), null,
                CiiAmount(summation, "DuePayableAmount"))
        };
        var unsupported = new List<string>();
        CollectCiiLosses(root, unsupported, "/CrossIndustryInvoice", model.CurrencyCode);
        return new(model, unsupported.Distinct(StringComparer.Ordinal).ToArray(), Array.Empty<Issue>());
    }

    private static void CollectCiiLosses(XElement element, List<string> losses, string path, string? documentCurrency)
    {
        HashSet<XName> supported = element.Name switch
        {
            var n when n == Rsm+"CrossIndustryInvoice" => new() { Rsm+"ExchangedDocumentContext", Rsm+"ExchangedDocument", Rsm+"SupplyChainTradeTransaction" },
            var n when n == Rsm+"ExchangedDocumentContext" => new() { Ram+"GuidelineSpecifiedDocumentContextParameter", Ram+"BusinessProcessSpecifiedDocumentContextParameter" },
            var n when n == Ram+"GuidelineSpecifiedDocumentContextParameter" || n == Ram+"BusinessProcessSpecifiedDocumentContextParameter" => new() { Ram+"ID" },
            var n when n == Rsm+"ExchangedDocument" => new() { Ram+"ID", Ram+"TypeCode", Ram+"IssueDateTime", Ram+"IncludedNote" },
            var n when n == Ram+"IssueDateTime" => new() { Udt+"DateTimeString" },
            var n when n == Ram+"IncludedNote" && element.Parent?.Name == Rsm+"ExchangedDocument" => new() { Ram+"Content", Ram+"SubjectCode" },
            var n when n == Ram+"IncludedNote" => new() { Ram+"Content" },
            var n when n == Rsm+"SupplyChainTradeTransaction" => new() { Ram+"ApplicableHeaderTradeAgreement", Ram+"ApplicableHeaderTradeDelivery", Ram+"IncludedSupplyChainTradeLineItem", Ram+"ApplicableHeaderTradeSettlement" },
            var n when n == Ram+"ApplicableHeaderTradeDelivery" => new() { Ram+"ShipToTradeParty", Ram+"ActualDeliverySupplyChainEvent", Ram+"DespatchAdviceReferencedDocument", Ram+"ReceivingAdviceReferencedDocument" },
            var n when n == Ram+"ShipToTradeParty" => new() { Ram+"GlobalID", Ram+"Name", Ram+"PostalTradeAddress" },
            var n when n == Ram+"ActualDeliverySupplyChainEvent" => new() { Ram+"OccurrenceDateTime" },
            var n when n == Ram+"OccurrenceDateTime" => new() { Udt+"DateTimeString" },
            var n when n == Ram+"ApplicableHeaderTradeAgreement" => new() { Ram+"SellerTradeParty", Ram+"BuyerTradeParty", Ram+"SellerTaxRepresentativeTradeParty", Ram+"BuyerReference", Ram+"SellerOrderReferencedDocument", Ram+"BuyerOrderReferencedDocument", Ram+"ContractReferencedDocument", Ram+"AdditionalReferencedDocument" },
            var n when n == Ram+"SellerTaxRepresentativeTradeParty" => new() { Ram+"Name", Ram+"PostalTradeAddress", Ram+"SpecifiedTaxRegistration" },
            var n when n == Ram+"AdditionalReferencedDocument" && n == element.Name && element.Parent?.Name == Ram+"ApplicableHeaderTradeAgreement" && Text(element.Element(Ram+"TypeCode")) == "916" => new() { Ram+"IssuerAssignedID", Ram+"URIID", Ram+"TypeCode", Ram+"Name", Ram+"AttachmentBinaryObject" },
            var n when n == Ram+"BuyerOrderReferencedDocument" || n == Ram+"SellerOrderReferencedDocument" || n == Ram+"ContractReferencedDocument" || n == Ram+"DespatchAdviceReferencedDocument" || n == Ram+"ReceivingAdviceReferencedDocument" => new() { Ram+"IssuerAssignedID" },
            var n when n == Ram+"InvoiceReferencedDocument" => new() { Ram+"IssuerAssignedID", Ram+"FormattedIssueDateTime" },
            var n when n == Ram+"FormattedIssueDateTime" => new() { Qdt+"DateTimeString" },
            var n when n == Ram+"SellerTradeParty" || n == Ram+"BuyerTradeParty" => new() { Ram+"ID", Ram+"GlobalID", Ram+"Name", Ram+"Description", Ram+"SpecifiedLegalOrganization", Ram+"DefinedTradeContact", Ram+"URIUniversalCommunication", Ram+"SpecifiedTaxRegistration", Ram+"PostalTradeAddress" },
            var n when n == Ram+"DefinedTradeContact" => new() { Ram+"PersonName", Ram+"TelephoneUniversalCommunication", Ram+"EmailURIUniversalCommunication" },
            var n when n == Ram+"TelephoneUniversalCommunication" => new() { Ram+"CompleteNumber" },
            var n when n == Ram+"EmailURIUniversalCommunication" => new() { Ram+"URIID" },
            var n when n == Ram+"SpecifiedLegalOrganization" => new() { Ram+"ID", Ram+"TradingBusinessName" },
            var n when n == Ram+"URIUniversalCommunication" => new() { Ram+"URIID" },
            var n when n == Ram+"SpecifiedTaxRegistration" => new() { Ram+"ID" },
            var n when n == Ram+"PostalTradeAddress" => new() { Ram+"PostcodeCode", Ram+"LineOne", Ram+"LineTwo", Ram+"LineThree", Ram+"CityName", Ram+"CountrySubDivisionName", Ram+"CountryID" },
            var n when n == Ram+"IncludedSupplyChainTradeLineItem" => new() { Ram+"AssociatedDocumentLineDocument", Ram+"SpecifiedTradeProduct", Ram+"SpecifiedLineTradeAgreement", Ram+"SpecifiedLineTradeDelivery", Ram+"SpecifiedLineTradeSettlement" },
            var n when n == Ram+"AssociatedDocumentLineDocument" => new() { Ram+"LineID", Ram+"IncludedNote" },
            var n when n == Ram+"SpecifiedTradeProduct" => new() { Ram+"GlobalID", Ram+"SellerAssignedID", Ram+"BuyerAssignedID", Ram+"Name", Ram+"Description", Ram+"DesignatedProductClassification", Ram+"OriginTradeCountry" },
            var n when n == Ram+"DesignatedProductClassification" => new() { Ram+"ClassCode" },
            var n when n == Ram+"OriginTradeCountry" => new() { Ram+"ID" },
            var n when n == Ram+"SpecifiedLineTradeAgreement" => new() { Ram+"BuyerOrderReferencedDocument", Ram+"NetPriceProductTradePrice" },
            var n when n == Ram+"NetPriceProductTradePrice" => new() { Ram+"ChargeAmount", Ram+"BasisQuantity" },
            var n when n == Ram+"SpecifiedLineTradeDelivery" => new() { Ram+"BilledQuantity" },
            var n when n == Ram+"SpecifiedLineTradeSettlement" => new() { Ram+"ApplicableTradeTax", Ram+"BillingSpecifiedPeriod", Ram+"SpecifiedTradeAllowanceCharge", Ram+"SpecifiedTradeSettlementLineMonetarySummation", Ram+"ReceivableSpecifiedTradeAccountingAccount" },
            var n when n == Ram+"SpecifiedTradeSettlementLineMonetarySummation" => new() { Ram+"LineTotalAmount" },
            var n when n == Ram+"ApplicableHeaderTradeSettlement" => new() { Ram+"PaymentReference", Ram+"TaxCurrencyCode", Ram+"InvoiceCurrencyCode", Ram+"PayeeTradeParty", Ram+"SpecifiedTradeSettlementPaymentMeans", Ram+"ApplicableTradeTax", Ram+"BillingSpecifiedPeriod", Ram+"SpecifiedTradeAllowanceCharge", Ram+"SpecifiedTradePaymentTerms", Ram+"SpecifiedTradeSettlementHeaderMonetarySummation", Ram+"InvoiceReferencedDocument", Ram+"ReceivableSpecifiedTradeAccountingAccount" },
            var n when n == Ram+"PayeeTradeParty" => new() { Ram+"GlobalID", Ram+"Name", Ram+"SpecifiedLegalOrganization" },
            var n when n == Ram+"ReceivableSpecifiedTradeAccountingAccount" => new() { Ram+"ID" },
            var n when n == Ram+"ApplicableTradeTax" => new() { Ram+"TypeCode", Ram+"CategoryCode", Ram+"RateApplicablePercent", Ram+"BasisAmount", Ram+"CalculatedAmount", Ram+"ExemptionReasonCode", Ram+"ExemptionReason" },
            var n when n == Ram+"SpecifiedTradeAllowanceCharge" => new() { Ram+"ChargeIndicator", Ram+"CalculationPercent", Ram+"BasisAmount", Ram+"ActualAmount", Ram+"ReasonCode", Ram+"Reason", Ram+"CategoryTradeTax" },
            var n when n == Ram+"ChargeIndicator" => new() { Udt+"Indicator" },
            var n when n == Ram+"CategoryTradeTax" => new() { Ram+"TypeCode", Ram+"CategoryCode", Ram+"RateApplicablePercent" },
            var n when n == Ram+"SpecifiedTradeSettlementPaymentMeans" => new() { Ram+"TypeCode", Ram+"ApplicableTradeSettlementFinancialCard", Ram+"PayeePartyCreditorFinancialAccount", Ram+"PayeeSpecifiedCreditorFinancialInstitution" },
            var n when n == Ram+"ApplicableTradeSettlementFinancialCard" => new() { Ram+"ID", Ram+"CardholderName" },
            var n when n == Ram+"PayeePartyCreditorFinancialAccount" => new() { Ram+"IBANID", Ram+"AccountName" },
            var n when n == Ram+"PayeeSpecifiedCreditorFinancialInstitution" => new() { Ram+"BICID" },
            var n when n == Ram+"BillingSpecifiedPeriod" => new() { Ram+"StartDateTime", Ram+"EndDateTime" },
            var n when n == Ram+"StartDateTime" || n == Ram+"EndDateTime" => new() { Udt+"DateTimeString" },
            var n when n == Ram+"SpecifiedTradePaymentTerms" => new() { Ram+"Description", Ram+"DueDateDateTime" },
            var n when n == Ram+"DueDateDateTime" => new() { Udt+"DateTimeString" },
            var n when n == Ram+"SpecifiedTradeSettlementHeaderMonetarySummation" => new() { Ram+"LineTotalAmount", Ram+"ChargeTotalAmount", Ram+"AllowanceTotalAmount", Ram+"TaxBasisTotalAmount", Ram+"TaxTotalAmount", Ram+"GrandTotalAmount", Ram+"TotalPrepaidAmount", Ram+"DuePayableAmount" },
            _ => new()
        };
        if (element.Name == Ram + "BuyerOrderReferencedDocument" && element.Parent?.Name == Ram + "SpecifiedLineTradeAgreement")
            supported = new() { Ram + "LineID" };
        if (element.Name == Ram+"SpecifiedLegalOrganization" && element.Parent?.Name == Ram+"PayeeTradeParty")
            supported = new() { Ram+"ID" };
        if (element.Name == Ram+"AdditionalReferencedDocument" && element.Parent?.Name == Ram+"ApplicableHeaderTradeAgreement" && Text(element.Element(Ram+"TypeCode")) != "916")
            losses.Add(path + "/TypeCode (non-BG-24 document reference is not modeled)");
        if (element.Name == Ram + "ApplicableTradeTax" && path.Contains("/SpecifiedLineTradeSettlement/", StringComparison.Ordinal))
            supported = new() { Ram + "TypeCode", Ram + "CategoryCode", Ram + "RateApplicablePercent" };
        if (element.Name == Ram+"GlobalID" && (element.Parent?.Name == Ram+"SellerTradeParty" || element.Parent?.Name == Ram+"BuyerTradeParty") && element.Attribute("schemeID") is null)
            losses.Add(path + " (global party identifier has no scheme)");
        if (element.Name == Ram+"SpecifiedTaxRegistration" && element.Element(Ram+"ID") is { } taxId && (string?)taxId.Attribute("schemeID") != "VA")
            losses.Add(path + "/ID (tax registration is not identified as VAT)");
        if (element.Name == Ram+"SpecifiedTradeSettlementHeaderMonetarySummation")
        {
            var groups = element.Elements(Ram+"TaxTotalAmount").GroupBy(x => (string?)x.Attribute("currencyID") ?? documentCurrency);
            foreach (var group in groups.Where(x => x.Count() > 1)) losses.Add(path + "/TaxTotalAmount (multiple totals in one currency)");
        }
        var repeatable = element.Name == Ram+"SpecifiedTradeSettlementHeaderMonetarySummation"
            ? new[] { Ram+"TaxTotalAmount" }
            : element.Name == Rsm+"ExchangedDocument"
            ? new[] { Ram+"IncludedNote" }
            : element.Name == Ram+"ApplicableHeaderTradeAgreement"
            ? new[] { Ram+"AdditionalReferencedDocument" }
            : element.Name == Ram+"ApplicableHeaderTradeSettlement"
            ? new[] { Ram+"ApplicableTradeTax", Ram+"SpecifiedTradeAllowanceCharge", Ram+"InvoiceReferencedDocument" }
            : element.Name == Ram+"SpecifiedLineTradeSettlement"
                ? new[] { Ram+"SpecifiedTradeAllowanceCharge" }
                : element.Name == Ram+"SpecifiedTradeProduct"
                    ? new[] { Ram+"DesignatedProductClassification" }
                    : new[] { Ram+"IncludedSupplyChainTradeLineItem" };
        RecordRepeatedSingletons(element, losses, path, repeatable);
        foreach (var (child, index, count) in element.Elements().GroupBy(x => x.Name).SelectMany(group => group.Select((child, index) => (child, index, count: group.Count()))))
        {
            var childPath = path + "/" + child.Name.LocalName + (count > 1 ? "[" + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]" : "");
            if (!supported.Contains(child.Name)) losses.Add(childPath);
            else CollectCiiLosses(child, losses, childPath, documentCurrency);
        }
        if (element.Name == Ram+"TaxTotalAmount" && element.Parent?.Name == Ram+"SpecifiedTradeSettlementHeaderMonetarySummation" && element.Attribute("currencyID") is null)
            losses.Add(path + "/@currencyID (missing tax total currency)");
        foreach (var attribute in element.Attributes().Where(x => !x.IsNamespaceDeclaration))
        {
            var modeled = attribute.Name.NamespaceName.Length == 0 && (attribute.Name.LocalName switch
            {
                "currencyID" => string.Equals(attribute.Value, documentCurrency, StringComparison.Ordinal) ||
                    (element.Name == Ram+"TaxTotalAmount" && element.Parent?.Name == Ram+"SpecifiedTradeSettlementHeaderMonetarySummation" &&
                     string.Equals(attribute.Value, Text(element.Parent?.Parent?.Element(Ram+"TaxCurrencyCode")), StringComparison.Ordinal)),
                "listID" or "listVersionID" => element.Name == Ram + "ClassCode" && element.Parent?.Name == Ram + "DesignatedProductClassification",
                "mimeCode" or "filename" => element.Name == Ram + "AttachmentBinaryObject" && element.Parent?.Name == Ram + "AdditionalReferencedDocument" && Text(element.Parent?.Element(Ram+"TypeCode")) == "916",
                "unitCode" => element.Name == Ram + "BilledQuantity" || (element.Name == Ram + "BasisQuantity" && element.Parent?.Name == Ram + "NetPriceProductTradePrice"),
                "schemeID" => (element.Name == Ram + "GlobalID" && (element.Parent?.Name == Ram + "SpecifiedTradeProduct" || element.Parent?.Name == Ram + "SellerTradeParty" || element.Parent?.Name == Ram + "BuyerTradeParty" || element.Parent?.Name == Ram + "PayeeTradeParty" || element.Parent?.Name == Ram + "ShipToTradeParty")) || (element.Name == Ram + "URIID" && element.Parent?.Name == Ram + "URIUniversalCommunication") || (element.Name == Ram + "ID" && element.Parent?.Name == Ram + "SpecifiedLegalOrganization") || (element.Name == Ram + "ID" && element.Parent?.Name == Ram + "SpecifiedTaxRegistration" && attribute.Value == "VA"),
                "format" => (element.Name == Udt + "DateTimeString" || element.Name == Qdt + "DateTimeString") && attribute.Value == "102",
                _ => false
            });
            if (!modeled) losses.Add(path + "/@" + attribute.Name.LocalName);
        }
    }

    private static InvoicePayment? ReadCiiPayment(XElement? node)
    {
        if (node is null) return null;
        var type = Text(node.Element(Ram+"TypeCode"));
        var account = Text(node.Element(Ram+"PayeePartyCreditorFinancialAccount")?.Element(Ram+"IBANID"));
        var institution = Text(node.Element(Ram+"PayeeSpecifiedCreditorFinancialInstitution")?.Element(Ram+"BICID"));
        return type is null && account is null && institution is null ? null : new InvoicePayment(type, account, institution);
    }

    private static InvoiceAdjustment ReadCiiAdjustment(XElement element)
    {
        var tax = element.Element(Ram+"CategoryTradeTax");
        return new InvoiceAdjustment(Bool(element.Element(Ram+"ChargeIndicator")?.Element(Udt+"Indicator")),
            Decimal(element.Element(Ram+"ActualAmount")), Decimal(element.Element(Ram+"BasisAmount")),
            Decimal(element.Element(Ram+"CalculationPercent")), Text(element.Element(Ram+"ReasonCode")), Text(element.Element(Ram+"Reason")),
            Text(tax?.Element(Ram+"CategoryCode")), Decimal(tax?.Element(Ram+"RateApplicablePercent")), Text(tax?.Element(Ram+"TypeCode")));
    }

    private static InvoiceLine ReadCiiLine(XElement line)
    {
        var documentLine = line.Element(Ram+"AssociatedDocumentLineDocument");
        var product = line.Element(Ram+"SpecifiedTradeProduct");
        var agreement = line.Element(Ram+"SpecifiedLineTradeAgreement");
        var price = agreement?.Element(Ram+"NetPriceProductTradePrice")?.Element(Ram+"ChargeAmount");
        var delivery = line.Element(Ram+"SpecifiedLineTradeDelivery")?.Element(Ram+"BilledQuantity");
        var settlement = line.Element(Ram+"SpecifiedLineTradeSettlement");
        var amount = settlement?.Element(Ram+"SpecifiedTradeSettlementLineMonetarySummation")?.Element(Ram+"LineTotalAmount");
        var tax = settlement?.Element(Ram+"ApplicableTradeTax");
        return new InvoiceLine(Text(documentLine?.Element(Ram+"LineID")), Text(product?.Element(Ram+"Name")),
            Decimal(delivery), (string?)delivery?.Attribute("unitCode"), Decimal(price), Decimal(amount),
            Text(tax?.Element(Ram+"CategoryCode")), Decimal(tax?.Element(Ram+"RateApplicablePercent")), Text(tax?.Element(Ram+"TypeCode")),
            settlement?.Elements(Ram+"SpecifiedTradeAllowanceCharge").Any() == true
                ? settlement!.Elements(Ram+"SpecifiedTradeAllowanceCharge").Select(ReadCiiAdjustment).ToArray() : null,
            Decimal(agreement?.Element(Ram+"NetPriceProductTradePrice")?.Element(Ram+"BasisQuantity")),
            (string?)agreement?.Element(Ram+"NetPriceProductTradePrice")?.Element(Ram+"BasisQuantity")?.Attribute("unitCode"),
            Text(product?.Element(Ram+"Description")), Text(product?.Element(Ram+"SellerAssignedID")), Text(product?.Element(Ram+"BuyerAssignedID")),
            Text(product?.Element(Ram+"GlobalID")), (string?)product?.Element(Ram+"GlobalID")?.Attribute("schemeID"),
            Text(agreement?.Element(Ram+"BuyerOrderReferencedDocument")?.Element(Ram+"LineID")),
            Text(documentLine?.Element(Ram+"IncludedNote")?.Element(Ram+"Content")),
            Text(product?.Element(Ram+"OriginTradeCountry")?.Element(Ram+"ID")), ReadCiiClassifications(product),
            Text(settlement?.Element(Ram+"ReceivableSpecifiedTradeAccountingAccount")?.Element(Ram+"ID")),
            CiiDate(settlement?.Element(Ram+"BillingSpecifiedPeriod")?.Element(Ram+"StartDateTime")?.Element(Udt+"DateTimeString")),
            CiiDate(settlement?.Element(Ram+"BillingSpecifiedPeriod")?.Element(Ram+"EndDateTime")?.Element(Udt+"DateTimeString")));
    }

    private static IReadOnlyList<InvoiceItemClassification>? ReadCiiClassifications(XElement? product)
    {
        var codes = product?.Elements(Ram+"DesignatedProductClassification").Select(x => x.Element(Ram+"ClassCode")).ToArray();
        return codes is { Length: > 0 } ? codes.Select(x => new InvoiceItemClassification(Text(x), (string?)x?.Attribute("listID"), (string?)x?.Attribute("listVersionID"))).ToArray() : null;
    }

    private static XElement WriteUbl(InvoiceDocument d, XNamespace rootNs, string rootName)
    {
        var root = new XElement(rootNs+rootName,
            new XAttribute(XNamespace.Xmlns+"cbc", Cbc), new XAttribute(XNamespace.Xmlns+"cac", Cac));
        Add(root, Cbc+"CustomizationID", d.CustomizationId);
        Add(root, Cbc+"ProfileID", d.ProcessId);
        Add(root, Cbc+"ID", d.Id);
        Add(root, Cbc+"IssueDate", d.IssueDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        if (d.Syntax == InvoiceSyntax.UblInvoice)
            Add(root, Cbc+"DueDate", d.DueDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        Add(root, Cbc+(d.Syntax == InvoiceSyntax.UblInvoice ? "InvoiceTypeCode" : "CreditNoteTypeCode"), d.TypeCode);
        Add(root, Cbc+"Note", EncodeUblNote(d.Note, d.NoteSubjectCode));
        for (var i = 0; i < d.AdditionalNotes.Count; i++)
            Add(root, Cbc+"Note", EncodeUblNote(d.AdditionalNotes[i], d.AdditionalNoteSubjectCodes.Count == 0 ? null : d.AdditionalNoteSubjectCodes[i]));
        Add(root, Cbc+"DocumentCurrencyCode", d.CurrencyCode);
        Add(root, Cbc+"TaxCurrencyCode", d.TaxAccountingCurrencyCode);
        Add(root, Cbc+"AccountingCost", d.BuyerAccountingReference);
        Add(root, Cbc+"BuyerReference", d.BuyerReference);
        if (d.PeriodStart is not null || d.PeriodEnd is not null)
        {
            var period = new XElement(Cac+"InvoicePeriod");
            Add(period, Cbc+"StartDate", d.PeriodStart?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            Add(period, Cbc+"EndDate", d.PeriodEnd?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            root.Add(period);
        }
        if (d.PurchaseOrderReference is not null || d.SalesOrderReference is not null)
        {
            var order = new XElement(Cac+"OrderReference");
            Add(order, Cbc+"ID", d.PurchaseOrderReference);
            Add(order, Cbc+"SalesOrderID", d.SalesOrderReference);
            root.Add(order);
        }
        if (d.ReferencedInvoiceId is not null || d.ReferencedInvoiceDate is not null)
        {
            var reference = new XElement(Cac+"InvoiceDocumentReference");
            Add(reference, Cbc+"ID", d.ReferencedInvoiceId);
            Add(reference, Cbc+"IssueDate", d.ReferencedInvoiceDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            root.Add(new XElement(Cac+"BillingReference", reference));
        }
        foreach (var preceding in d.AdditionalInvoiceReferences)
        {
            var reference = new XElement(Cac+"InvoiceDocumentReference");
            Add(reference, Cbc+"ID", preceding.Id);
            Add(reference, Cbc+"IssueDate", preceding.IssueDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            root.Add(new XElement(Cac+"BillingReference", reference));
        }
        if (d.DespatchAdviceReference is not null)
            root.Add(new XElement(Cac+"DespatchDocumentReference", new XElement(Cbc+"ID", d.DespatchAdviceReference)));
        if (d.ReceivingAdviceReference is not null)
            root.Add(new XElement(Cac+"ReceiptDocumentReference", new XElement(Cbc+"ID", d.ReceivingAdviceReference)));
        if (d.ContractReference is not null)
            root.Add(new XElement(Cac+"ContractDocumentReference", new XElement(Cbc+"ID", d.ContractReference)));
        foreach (var document in d.SupportingDocuments)
        {
            var reference = new XElement(Cac+"AdditionalDocumentReference");
            Add(reference, Cbc+"ID", document.Id);
            Add(reference, Cbc+"DocumentDescription", document.Description);
            if (document.Uri is not null || document.Content is not null)
            {
                var attachment = new XElement(Cac+"Attachment");
                if (document.Content is not null)
                    attachment.Add(new XElement(Cbc+"EmbeddedDocumentBinaryObject", new XAttribute("mimeCode", document.MimeType!), new XAttribute("filename", document.FileName!), Convert.ToBase64String(document.Content)));
                if (document.Uri is not null) attachment.Add(new XElement(Cac+"ExternalReference", new XElement(Cbc+"URI", document.Uri)));
                reference.Add(attachment);
            }
            root.Add(reference);
        }
        AddParty(root, "AccountingSupplierParty", d.Seller);
        AddParty(root, "AccountingCustomerParty", d.Buyer);
        AddUblPayee(root, d.Payee);
        AddUblTaxRepresentative(root, d.TaxRepresentative);
        AddUblDelivery(root, d.Delivery, d.DeliveryDate);
        if (d.Payment is not null || d.PaymentReference is not null || d.PaymentAccountName is not null || d.PaymentCard is not null)
        {
            var payment = new XElement(Cac+"PaymentMeans");
            Add(payment, Cbc+"PaymentMeansCode", d.Payment?.MeansCode);
            Add(payment, Cbc+"PaymentID", d.PaymentReference);
            if (d.PaymentCard is { } card)
            {
                if (string.IsNullOrEmpty(card.PrimaryAccountNumber) || card.PrimaryAccountNumber[0] is < '0' or > '9')
                    throw new ArgumentException("A card account requires an initial network digit for UBL.");
                var cardNode = new XElement(Cac+"CardAccount", new XElement(Cbc+"PrimaryAccountNumberID", card.PrimaryAccountNumber), new XElement(Cbc+"NetworkID", card.PrimaryAccountNumber[..1]));
                Add(cardNode, Cbc+"HolderName", card.HolderName);
                payment.Add(cardNode);
            }
            if (d.PaymentAccountName is not null || d.Payment is not null && (d.Payment.AccountId is not null || d.Payment.FinancialInstitutionId is not null))
            {
                var account = new XElement(Cac+"PayeeFinancialAccount");
                Add(account, Cbc+"ID", d.Payment?.AccountId);
                Add(account, Cbc+"Name", d.PaymentAccountName);
                if (d.Payment?.FinancialInstitutionId is { } institutionId)
                    account.Add(new XElement(Cac+"FinancialInstitutionBranch", new XElement(Cbc+"ID", institutionId)));
                payment.Add(account);
            }
            root.Add(payment);
        }
        if (d.PaymentTerms is not null)
            root.Add(new XElement(Cac+"PaymentTerms", new XElement(Cbc+"Note", d.PaymentTerms)));
        foreach (var adjustment in d.Adjustments) root.Add(UblAdjustment(adjustment, d.CurrencyCode));
        var lineElements = new List<XElement>();
        foreach (var line in d.Lines)
        {
            var lineName = d.Syntax == InvoiceSyntax.UblInvoice ? "InvoiceLine" : "CreditNoteLine";
            var quantityName = d.Syntax == InvoiceSyntax.UblInvoice ? "InvoicedQuantity" : "CreditedQuantity";
            var element = new XElement(Cac+lineName);
            Add(element, Cbc+"ID", line.Id);
            Add(element, Cbc+"Note", line.LineNote);
            if (line.Quantity is not null)
            {
                var quantity = new XElement(Cbc+quantityName, Format(line.Quantity));
                if (line.UnitCode is not null) quantity.SetAttributeValue("unitCode", line.UnitCode);
                element.Add(quantity);
            }
            AddAmount(element, "LineExtensionAmount", line.NetAmount, d.CurrencyCode);
            Add(element, Cbc+"AccountingCost", line.BuyerAccountingReference);
            if (line.PeriodStart is not null || line.PeriodEnd is not null)
            {
                var period = new XElement(Cac+"InvoicePeriod");
                Add(period, Cbc+"StartDate", line.PeriodStart?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
                Add(period, Cbc+"EndDate", line.PeriodEnd?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
                element.Add(period);
            }
            if (line.PurchaseOrderLineId is not null)
                element.Add(new XElement(Cac+"OrderLineReference", new XElement(Cbc+"LineID", line.PurchaseOrderLineId)));
            if (line.Adjustments is not null)
                foreach (var adjustment in line.Adjustments) element.Add(UblAdjustment(adjustment, d.CurrencyCode));
            var item = new XElement(Cac+"Item");
            Add(item, Cbc+"Description", line.ItemDetail);
            Add(item, Cbc+"Name", line.Description);
            if (line.BuyerItemId is not null) item.Add(new XElement(Cac+"BuyersItemIdentification", new XElement(Cbc+"ID", line.BuyerItemId)));
            if (line.SellerItemId is not null) item.Add(new XElement(Cac+"SellersItemIdentification", new XElement(Cbc+"ID", line.SellerItemId)));
            if (line.StandardItemId is not null)
            {
                var itemId = new XElement(Cbc+"ID", line.StandardItemId);
                if (line.StandardItemScheme is not null) itemId.SetAttributeValue("schemeID", line.StandardItemScheme);
                item.Add(new XElement(Cac+"StandardItemIdentification", itemId));
            }
            if (line.OriginCountryCode is not null)
                item.Add(new XElement(Cac+"OriginCountry", new XElement(Cbc+"IdentificationCode", line.OriginCountryCode)));
            if (line.Classifications is not null)
                foreach (var classification in line.Classifications)
                {
                    var code = new XElement(Cbc+"ItemClassificationCode", classification.Code ?? "");
                    if (classification.Scheme is not null) code.SetAttributeValue("listID", classification.Scheme);
                    if (classification.SchemeVersion is not null) code.SetAttributeValue("listVersionID", classification.SchemeVersion);
                    item.Add(new XElement(Cac+"CommodityClassification", code));
                }
            if (line.TaxCategoryCode is not null)
            {
                var category = new XElement(Cac+"ClassifiedTaxCategory");
                Add(category, Cbc+"ID", line.TaxCategoryCode);
                Add(category, Cbc+"Percent", Format(line.TaxPercent));
                if (line.TaxSchemeCode is not null) category.Add(new XElement(Cac+"TaxScheme", new XElement(Cbc+"ID", line.TaxSchemeCode)));
                item.Add(category);
            }
            element.Add(item);
            var price = new XElement(Cac+"Price");
            AddAmount(price, "PriceAmount", line.UnitPrice, d.CurrencyCode);
            if (line.PriceBaseQuantity is not null)
            {
                var basis = new XElement(Cbc+"BaseQuantity", Format(line.PriceBaseQuantity));
                if (line.PriceBaseUnitCode is not null) basis.SetAttributeValue("unitCode", line.PriceBaseUnitCode);
                price.Add(basis);
            }
            element.Add(price);
            lineElements.Add(element);
        }
        if (d.TaxSubtotals.Count > 0 || d.Totals?.TaxAmount is not null)
        {
            var total = new XElement(Cac+"TaxTotal");
            AddAmount(total, "TaxAmount", d.Totals?.TaxAmount, d.CurrencyCode);
            foreach (var t in d.TaxSubtotals)
            {
                var sub = new XElement(Cac+"TaxSubtotal");
                AddAmount(sub, "TaxableAmount", t.TaxableAmount, d.CurrencyCode);
                AddAmount(sub, "TaxAmount", t.TaxAmount, d.CurrencyCode);
                var category = new XElement(Cac+"TaxCategory");
                Add(category, Cbc+"ID", t.CategoryCode);
                Add(category, Cbc+"Percent", Format(t.Percent));
                Add(category, Cbc+"TaxExemptionReasonCode", t.ExemptionReasonCode);
                Add(category, Cbc+"TaxExemptionReason", t.ExemptionReason);
                if (t.TaxSchemeCode is not null) category.Add(new XElement(Cac+"TaxScheme", new XElement(Cbc+"ID", t.TaxSchemeCode)));
                sub.Add(category);
                total.Add(sub);
            }
            root.Add(total);
        }
        if (d.TaxAccountingAmount is not null)
        {
            var accountingTax = new XElement(Cac+"TaxTotal");
            AddAmount(accountingTax, "TaxAmount", d.TaxAccountingAmount, d.TaxAccountingCurrencyCode);
            root.Add(accountingTax);
        }
        if (d.Totals is not null)
        {
            var t = d.Totals;
            var total = new XElement(Cac+"LegalMonetaryTotal");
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
        var root = new XElement(Rsm+"CrossIndustryInvoice", new XAttribute(XNamespace.Xmlns+"ram", Ram), new XAttribute(XNamespace.Xmlns+"udt", Udt), new XAttribute(XNamespace.Xmlns+"qdt", Qdt));
        root.Add(new XElement(Rsm+"ExchangedDocumentContext",
            d.ProcessId is null ? null : new XElement(Ram+"BusinessProcessSpecifiedDocumentContextParameter", new XElement(Ram+"ID", d.ProcessId)),
            new XElement(Ram+"GuidelineSpecifiedDocumentContextParameter", new XElement(Ram+"ID", d.CustomizationId ?? ""))));
        root.Add(new XElement(Rsm+"ExchangedDocument", new XElement(Ram+"ID", d.Id ?? ""),
            d.TypeCode is null ? null : new XElement(Ram+"TypeCode", d.TypeCode),
            d.IssueDate is null ? null : new XElement(Ram+"IssueDateTime", new XElement(Udt+"DateTimeString", new XAttribute("format", "102"), d.IssueDate.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))),
            d.Note is null ? null : CiiNote(d.Note, d.NoteSubjectCode),
            d.AdditionalNotes.Select((note, i) => CiiNote(note, d.AdditionalNoteSubjectCodes.Count == 0 ? null : d.AdditionalNoteSubjectCodes[i]))));
        var agreement = new XElement(Ram+"ApplicableHeaderTradeAgreement");
        Add(agreement, Ram+"BuyerReference", d.BuyerReference);
        agreement.Add(CiiParty("SellerTradeParty", d.Seller), CiiParty("BuyerTradeParty", d.Buyer));
        agreement.Add(CiiTaxRepresentative(d.TaxRepresentative));
        if (d.SalesOrderReference is not null)
            agreement.Add(new XElement(Ram+"SellerOrderReferencedDocument", new XElement(Ram+"IssuerAssignedID", d.SalesOrderReference)));
        if (d.PurchaseOrderReference is not null)
            agreement.Add(new XElement(Ram+"BuyerOrderReferencedDocument", new XElement(Ram+"IssuerAssignedID", d.PurchaseOrderReference)));
        if (d.ContractReference is not null)
            agreement.Add(new XElement(Ram+"ContractReferencedDocument", new XElement(Ram+"IssuerAssignedID", d.ContractReference)));
        foreach (var document in d.SupportingDocuments)
        {
            var reference = new XElement(Ram+"AdditionalReferencedDocument");
            Add(reference, Ram+"IssuerAssignedID", document.Id);
            Add(reference, Ram+"URIID", document.Uri);
            Add(reference, Ram+"TypeCode", "916");
            Add(reference, Ram+"Name", document.Description);
            if (document.Content is not null)
                reference.Add(new XElement(Ram+"AttachmentBinaryObject", new XAttribute("mimeCode", document.MimeType!), new XAttribute("filename", document.FileName!), Convert.ToBase64String(document.Content)));
            agreement.Add(reference);
        }
        var lines = d.Lines.Select(CiiLine).ToArray();
        var settlement = new XElement(Ram+"ApplicableHeaderTradeSettlement");
        Add(settlement, Ram+"PaymentReference", d.PaymentReference);
        Add(settlement, Ram+"TaxCurrencyCode", d.TaxAccountingCurrencyCode);
        Add(settlement, Ram+"InvoiceCurrencyCode", d.CurrencyCode);
        settlement.Add(CiiPayee(d.Payee));
        if (d.Payment is not null || d.PaymentAccountName is not null || d.PaymentCard is not null)
        {
            var payment = new XElement(Ram+"SpecifiedTradeSettlementPaymentMeans");
            Add(payment, Ram+"TypeCode", d.Payment?.MeansCode);
            if (d.PaymentCard is { } card)
            {
                var cardNode = new XElement(Ram+"ApplicableTradeSettlementFinancialCard");
                Add(cardNode, Ram+"ID", card.PrimaryAccountNumber); Add(cardNode, Ram+"CardholderName", card.HolderName);
                payment.Add(cardNode);
            }
            if (d.Payment?.AccountId is not null || d.PaymentAccountName is not null)
            {
                var account = new XElement(Ram+"PayeePartyCreditorFinancialAccount");
                Add(account, Ram+"IBANID", d.Payment?.AccountId);
                Add(account, Ram+"AccountName", d.PaymentAccountName);
                payment.Add(account);
            }
            if (d.Payment?.FinancialInstitutionId is { } institutionId)
                payment.Add(new XElement(Ram+"PayeeSpecifiedCreditorFinancialInstitution", new XElement(Ram+"BICID", institutionId)));
            settlement.Add(payment);
        }
        foreach (var t in d.TaxSubtotals)
        {
            var tax = new XElement(Ram+"ApplicableTradeTax");
            AddCiiAmount(tax, "CalculatedAmount", t.TaxAmount, d.CurrencyCode);
            Add(tax, Ram+"TypeCode", t.TaxSchemeCode);
            Add(tax, Ram+"ExemptionReason", t.ExemptionReason);
            AddCiiAmount(tax, "BasisAmount", t.TaxableAmount, d.CurrencyCode);
            Add(tax, Ram+"CategoryCode", t.CategoryCode);
            Add(tax, Ram+"ExemptionReasonCode", t.ExemptionReasonCode);
            Add(tax, Ram+"RateApplicablePercent", Format(t.Percent));
            settlement.Add(tax);
        }
        if (d.PeriodStart is not null || d.PeriodEnd is not null)
        {
            var period = new XElement(Ram+"BillingSpecifiedPeriod");
            if (d.PeriodStart is not null) period.Add(new XElement(Ram+"StartDateTime", new XElement(Udt+"DateTimeString", new XAttribute("format", "102"), d.PeriodStart.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            if (d.PeriodEnd is not null) period.Add(new XElement(Ram+"EndDateTime", new XElement(Udt+"DateTimeString", new XAttribute("format", "102"), d.PeriodEnd.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            settlement.Add(period);
        }
        foreach (var adjustment in d.Adjustments) settlement.Add(CiiAdjustment(adjustment));
        if (d.DueDate is not null || d.PaymentTerms is not null)
        {
            var terms = new XElement(Ram+"SpecifiedTradePaymentTerms");
            Add(terms, Ram+"Description", d.PaymentTerms);
            if (d.DueDate is not null) terms.Add(new XElement(Ram+"DueDateDateTime", new XElement(Udt+"DateTimeString", new XAttribute("format", "102"), d.DueDate.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            settlement.Add(terms);
        }
        if (d.Totals is not null)
        {
            var t = d.Totals;
            var sums = new XElement(Ram+"SpecifiedTradeSettlementHeaderMonetarySummation");
            AddCiiAmount(sums, "LineTotalAmount", t.LineExtensionAmount, d.CurrencyCode);
            AddCiiAmount(sums, "ChargeTotalAmount", t.ChargeTotalAmount, d.CurrencyCode);
            AddCiiAmount(sums, "AllowanceTotalAmount", t.AllowanceTotalAmount, d.CurrencyCode);
            AddCiiAmount(sums, "TaxBasisTotalAmount", t.TaxExclusiveAmount, d.CurrencyCode);
            AddCiiAmount(sums, "TaxTotalAmount", t.TaxAmount, d.CurrencyCode);
            AddCiiAmount(sums, "TaxTotalAmount", d.TaxAccountingAmount, d.TaxAccountingCurrencyCode);
            AddCiiAmount(sums, "GrandTotalAmount", t.TaxInclusiveAmount, d.CurrencyCode);
            AddCiiAmount(sums, "TotalPrepaidAmount", t.PrepaidAmount, d.CurrencyCode);
            AddCiiAmount(sums, "DuePayableAmount", t.PayableAmount, d.CurrencyCode);
            settlement.Add(sums);
        }
        if (d.ReferencedInvoiceId is not null || d.ReferencedInvoiceDate is not null)
        {
            var reference = new XElement(Ram+"InvoiceReferencedDocument");
            Add(reference, Ram+"IssuerAssignedID", d.ReferencedInvoiceId);
            if (d.ReferencedInvoiceDate is not null)
                reference.Add(new XElement(Ram+"FormattedIssueDateTime", new XElement(Qdt+"DateTimeString", new XAttribute("format", "102"), d.ReferencedInvoiceDate.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            settlement.Add(reference);
        }
        foreach (var preceding in d.AdditionalInvoiceReferences)
        {
            var reference = new XElement(Ram+"InvoiceReferencedDocument");
            Add(reference, Ram+"IssuerAssignedID", preceding.Id);
            if (preceding.IssueDate is not null)
                reference.Add(new XElement(Ram+"FormattedIssueDateTime", new XElement(Qdt+"DateTimeString", new XAttribute("format", "102"), preceding.IssueDate.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            settlement.Add(reference);
        }
        if (d.BuyerAccountingReference is not null)
            settlement.Add(new XElement(Ram+"ReceivableSpecifiedTradeAccountingAccount", new XElement(Ram+"ID", d.BuyerAccountingReference)));
        var headerDelivery = new XElement(Ram+"ApplicableHeaderTradeDelivery");
        headerDelivery.Add(CiiDelivery(d.Delivery));
        if (d.DeliveryDate is not null)
            headerDelivery.Add(new XElement(Ram+"ActualDeliverySupplyChainEvent", new XElement(Ram+"OccurrenceDateTime", new XElement(Udt+"DateTimeString", new XAttribute("format", "102"), d.DeliveryDate.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)))));
        if (d.DespatchAdviceReference is not null)
            headerDelivery.Add(new XElement(Ram+"DespatchAdviceReferencedDocument", new XElement(Ram+"IssuerAssignedID", d.DespatchAdviceReference)));
        if (d.ReceivingAdviceReference is not null)
            headerDelivery.Add(new XElement(Ram+"ReceivingAdviceReferencedDocument", new XElement(Ram+"IssuerAssignedID", d.ReceivingAdviceReference)));
        root.Add(new XElement(Rsm+"SupplyChainTradeTransaction", lines, agreement, headerDelivery, settlement));
        return root;
    }

    private static XElement UblAdjustment(InvoiceAdjustment adjustment, string? currency)
    {
        var node = new XElement(Cac+"AllowanceCharge");
        if (adjustment.IsCharge is not null) Add(node, Cbc+"ChargeIndicator", XmlConvert.ToString(adjustment.IsCharge.Value));
        Add(node, Cbc+"AllowanceChargeReasonCode", adjustment.ReasonCode);
        Add(node, Cbc+"AllowanceChargeReason", adjustment.Reason);
        Add(node, Cbc+"MultiplierFactorNumeric", Format(adjustment.Percent));
        AddAmount(node, "Amount", adjustment.Amount, currency);
        AddAmount(node, "BaseAmount", adjustment.BaseAmount, currency);
        if (adjustment.TaxCategoryCode is not null || adjustment.TaxPercent is not null || adjustment.TaxSchemeCode is not null)
        {
            var category = new XElement(Cac+"TaxCategory");
            Add(category, Cbc+"ID", adjustment.TaxCategoryCode);
            Add(category, Cbc+"Percent", Format(adjustment.TaxPercent));
            if (adjustment.TaxSchemeCode is not null) category.Add(new XElement(Cac+"TaxScheme", new XElement(Cbc+"ID", adjustment.TaxSchemeCode)));
            node.Add(category);
        }
        return node;
    }

    private static XElement CiiAdjustment(InvoiceAdjustment adjustment)
    {
        var node = new XElement(Ram+"SpecifiedTradeAllowanceCharge");
        if (adjustment.IsCharge is not null) node.Add(new XElement(Ram+"ChargeIndicator", new XElement(Udt+"Indicator", XmlConvert.ToString(adjustment.IsCharge.Value))));
        Add(node, Ram+"CalculationPercent", Format(adjustment.Percent));
        AddCiiAmount(node, "BasisAmount", adjustment.BaseAmount, null);
        AddCiiAmount(node, "ActualAmount", adjustment.Amount, null);
        Add(node, Ram+"ReasonCode", adjustment.ReasonCode);
        Add(node, Ram+"Reason", adjustment.Reason);
        if (adjustment.TaxCategoryCode is not null || adjustment.TaxPercent is not null || adjustment.TaxSchemeCode is not null)
        {
            var tax = new XElement(Ram+"CategoryTradeTax");
            Add(tax, Ram+"TypeCode", adjustment.TaxSchemeCode);
            Add(tax, Ram+"CategoryCode", adjustment.TaxCategoryCode);
            Add(tax, Ram+"RateApplicablePercent", Format(adjustment.TaxPercent));
            node.Add(tax);
        }
        return node;
    }

    private static XElement CiiLine(InvoiceLine line)
    {
        var delivery = new XElement(Ram+"SpecifiedLineTradeDelivery");
        if (line.Quantity is not null)
        {
            var quantity = new XElement(Ram+"BilledQuantity", Format(line.Quantity));
            if (line.UnitCode is not null) quantity.SetAttributeValue("unitCode", line.UnitCode);
            delivery.Add(quantity);
        }
        var settlement = new XElement(Ram+"SpecifiedLineTradeSettlement");
        var sums = new XElement(Ram+"SpecifiedTradeSettlementLineMonetarySummation");
        AddCiiAmount(sums, "LineTotalAmount", line.NetAmount, null);
        if (line.TaxCategoryCode is not null)
        {
            var tax = new XElement(Ram+"ApplicableTradeTax");
            Add(tax, Ram+"TypeCode", line.TaxSchemeCode);
            Add(tax, Ram+"CategoryCode", line.TaxCategoryCode);
            Add(tax, Ram+"RateApplicablePercent", Format(line.TaxPercent));
            settlement.Add(tax);
        }
        if (line.PeriodStart is not null || line.PeriodEnd is not null)
        {
            var period = new XElement(Ram+"BillingSpecifiedPeriod");
            if (line.PeriodStart is not null) period.Add(new XElement(Ram+"StartDateTime", new XElement(Udt+"DateTimeString", new XAttribute("format", "102"), line.PeriodStart.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            if (line.PeriodEnd is not null) period.Add(new XElement(Ram+"EndDateTime", new XElement(Udt+"DateTimeString", new XAttribute("format", "102"), line.PeriodEnd.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            settlement.Add(period);
        }
        if (line.Adjustments is not null)
            foreach (var adjustment in line.Adjustments) settlement.Add(CiiAdjustment(adjustment));
        settlement.Add(sums);
        if (line.BuyerAccountingReference is not null)
            settlement.Add(new XElement(Ram+"ReceivableSpecifiedTradeAccountingAccount", new XElement(Ram+"ID", line.BuyerAccountingReference)));
        var agreement = new XElement(Ram+"SpecifiedLineTradeAgreement", new XElement(Ram+"NetPriceProductTradePrice"));
        if (line.PurchaseOrderLineId is not null)
            agreement.AddFirst(new XElement(Ram+"BuyerOrderReferencedDocument", new XElement(Ram+"LineID", line.PurchaseOrderLineId)));
        AddCiiAmount(agreement.Element(Ram+"NetPriceProductTradePrice")!, "ChargeAmount", line.UnitPrice, null);
        if (line.PriceBaseQuantity is not null)
        {
            var basis = new XElement(Ram+"BasisQuantity", Format(line.PriceBaseQuantity));
            if (line.PriceBaseUnitCode is not null) basis.SetAttributeValue("unitCode", line.PriceBaseUnitCode);
            agreement.Element(Ram+"NetPriceProductTradePrice")!.Add(basis);
        }
        var product = new XElement(Ram+"SpecifiedTradeProduct");
        if (line.StandardItemId is not null)
        {
            var id = new XElement(Ram+"GlobalID", line.StandardItemId);
            if (line.StandardItemScheme is not null) id.SetAttributeValue("schemeID", line.StandardItemScheme);
            product.Add(id);
        }
        Add(product, Ram+"SellerAssignedID", line.SellerItemId);
        Add(product, Ram+"BuyerAssignedID", line.BuyerItemId);
        Add(product, Ram+"Name", line.Description);
        Add(product, Ram+"Description", line.ItemDetail);
        if (line.Classifications is not null)
            foreach (var classification in line.Classifications)
            {
                var code = new XElement(Ram+"ClassCode", classification.Code ?? "");
                if (classification.Scheme is not null) code.SetAttributeValue("listID", classification.Scheme);
                if (classification.SchemeVersion is not null) code.SetAttributeValue("listVersionID", classification.SchemeVersion);
                product.Add(new XElement(Ram+"DesignatedProductClassification", code));
            }
        if (line.OriginCountryCode is not null)
            product.Add(new XElement(Ram+"OriginTradeCountry", new XElement(Ram+"ID", line.OriginCountryCode)));
        var documentLine = new XElement(Ram+"AssociatedDocumentLineDocument", new XElement(Ram+"LineID", line.Id ?? ""));
        if (line.LineNote is not null) documentLine.Add(new XElement(Ram+"IncludedNote", new XElement(Ram+"Content", line.LineNote)));
        return new XElement(Ram+"IncludedSupplyChainTradeLineItem", documentLine, product, agreement, delivery, settlement);
    }

    private static InvoiceParty? ReadCiiParty(XElement? party)
    {
        if (party is null) return null;
        var uri = party.Element(Ram+"URIUniversalCommunication")?.Element(Ram+"URIID");
        var address = party.Element(Ram+"PostalTradeAddress");
        return new InvoiceParty(Text(party.Element(Ram+"Name")), Text(uri), (string?)uri?.Attribute("schemeID"),
            Text(party.Element(Ram+"SpecifiedTaxRegistration")?.Element(Ram+"ID")),
            Text(address?.Element(Ram+"CountryID")), Text(address?.Element(Ram+"LineOne")), Text(address?.Element(Ram+"LineTwo")),
            Text(address?.Element(Ram+"CityName")), Text(address?.Element(Ram+"PostcodeCode")), Text(address?.Element(Ram+"CountrySubDivisionName")),
            Text(party.Element(Ram+"SpecifiedLegalOrganization")?.Element(Ram+"ID")), (string?)party.Element(Ram+"SpecifiedLegalOrganization")?.Element(Ram+"ID")?.Attribute("schemeID"),
            Text(party.Element(Ram+"DefinedTradeContact")?.Element(Ram+"PersonName")),
            Text(party.Element(Ram+"DefinedTradeContact")?.Element(Ram+"TelephoneUniversalCommunication")?.Element(Ram+"CompleteNumber")),
            Text(party.Element(Ram+"DefinedTradeContact")?.Element(Ram+"EmailURIUniversalCommunication")?.Element(Ram+"URIID")),
            Text(address?.Element(Ram+"LineThree")), Text(party.Element(Ram+"GlobalID")), (string?)party.Element(Ram+"GlobalID")?.Attribute("schemeID"),
            Text(party.Element(Ram+"SpecifiedLegalOrganization")?.Element(Ram+"TradingBusinessName")), Text(party.Element(Ram+"Description")), Text(party.Element(Ram+"ID")));
    }

    private static XElement? CiiParty(string name, InvoiceParty? party)
    {
        if (party is null) return null;
        var result = new XElement(Ram+name);
        Add(result, Ram+"ID", party.PartyLocalId);
        if (party.PartyGlobalId is not null)
        {
            var id = new XElement(Ram+"GlobalID", party.PartyGlobalId);
            if (party.PartyGlobalScheme is not null) id.SetAttributeValue("schemeID", party.PartyGlobalScheme);
            result.Add(id);
        }
        Add(result, Ram+"Name", party.Name);
        Add(result, Ram+"Description", party.LegalInformation);
        if (party.CompanyId is not null || party.TradingName is not null)
        {
            var organization = new XElement(Ram+"SpecifiedLegalOrganization");
            if (party.CompanyId is not null)
            {
                var companyId = new XElement(Ram+"ID", party.CompanyId);
                if (party.CompanyScheme is not null) companyId.SetAttributeValue("schemeID", party.CompanyScheme);
                organization.Add(companyId);
            }
            Add(organization, Ram+"TradingBusinessName", party.TradingName);
            result.Add(organization);
        }
        if (party.ContactName is not null || party.ContactTelephone is not null || party.ContactEmail is not null)
        {
            var contact = new XElement(Ram+"DefinedTradeContact");
            Add(contact, Ram+"PersonName", party.ContactName);
            if (party.ContactTelephone is not null) contact.Add(new XElement(Ram+"TelephoneUniversalCommunication", new XElement(Ram+"CompleteNumber", party.ContactTelephone)));
            if (party.ContactEmail is not null) contact.Add(new XElement(Ram+"EmailURIUniversalCommunication", new XElement(Ram+"URIID", party.ContactEmail)));
            result.Add(contact);
        }
        if (HasAddress(party))
        {
            var address = new XElement(Ram+"PostalTradeAddress");
            Add(address, Ram+"PostcodeCode", party.PostalCode);
            Add(address, Ram+"LineOne", party.Street);
            Add(address, Ram+"LineTwo", party.AdditionalStreet);
            Add(address, Ram+"LineThree", party.ThirdAddressLine);
            Add(address, Ram+"CityName", party.City);
            Add(address, Ram+"CountrySubDivisionName", party.Region);
            Add(address, Ram+"CountryID", party.CountryCode);
            result.Add(address);
        }
        if (party.EndpointId is not null)
        {
            var uri = new XElement(Ram+"URIID", party.EndpointId);
            if (party.EndpointScheme is not null) uri.SetAttributeValue("schemeID", party.EndpointScheme);
            result.Add(new XElement(Ram+"URIUniversalCommunication", uri));
        }
        if (party.VatId is not null)
            result.Add(new XElement(Ram+"SpecifiedTaxRegistration", new XElement(Ram+"ID", new XAttribute("schemeID", "VA"), party.VatId)));
        return result;
    }

    private static void AddParty(XElement root, string name, InvoiceParty? party)
    {
        if (party is null) return;
        var node = new XElement(Cac+name, new XElement(Cac+"Party"));
        var p = node.Element(Cac+"Party")!;
        if (party.EndpointId is not null)
        {
            var endpoint = new XElement(Cbc+"EndpointID", party.EndpointId);
            if (party.EndpointScheme is not null) endpoint.SetAttributeValue("schemeID", party.EndpointScheme);
            p.Add(endpoint);
        }
        if (party.PartyLocalId is not null)
            p.Add(new XElement(Cac+"PartyIdentification", new XElement(Cbc+"ID", party.PartyLocalId)));
        if (party.PartyGlobalId is not null)
        {
            var id = new XElement(Cbc+"ID", party.PartyGlobalId);
            if (party.PartyGlobalScheme is not null) id.SetAttributeValue("schemeID", party.PartyGlobalScheme);
            p.Add(new XElement(Cac+"PartyIdentification", id));
        }
        if (party.TradingName is not null) p.Add(new XElement(Cac+"PartyName", new XElement(Cbc+"Name", party.TradingName)));
        if (HasAddress(party))
        {
            var address = new XElement(Cac+"PostalAddress");
            Add(address, Cbc+"StreetName", party.Street);
            Add(address, Cbc+"AdditionalStreetName", party.AdditionalStreet);
            Add(address, Cbc+"CityName", party.City);
            Add(address, Cbc+"PostalZone", party.PostalCode);
            Add(address, Cbc+"CountrySubentity", party.Region);
            if (party.ThirdAddressLine is not null) address.Add(new XElement(Cac+"AddressLine", new XElement(Cbc+"Line", party.ThirdAddressLine)));
            if (party.CountryCode is not null) address.Add(new XElement(Cac+"Country", new XElement(Cbc+"IdentificationCode", party.CountryCode)));
            p.Add(address);
        }
        if (party.VatId is not null) p.Add(new XElement(Cac+"PartyTaxScheme", new XElement(Cbc+"CompanyID", party.VatId), new XElement(Cac+"TaxScheme", new XElement(Cbc+"ID", "VAT"))));
        if (party.Name is not null || party.CompanyId is not null || party.LegalInformation is not null)
        {
            var legal = new XElement(Cac+"PartyLegalEntity");
            Add(legal, Cbc+"RegistrationName", party.Name);
            if (party.CompanyId is not null)
            {
                var id = new XElement(Cbc+"CompanyID", party.CompanyId);
                if (party.CompanyScheme is not null) id.SetAttributeValue("schemeID", party.CompanyScheme);
                legal.Add(id);
            }
            Add(legal, Cbc+"CompanyLegalForm", party.LegalInformation);
            p.Add(legal);
        }
        if (party.ContactName is not null || party.ContactTelephone is not null || party.ContactEmail is not null)
        {
            var contact = new XElement(Cac+"Contact");
            Add(contact, Cbc+"Name", party.ContactName);
            Add(contact, Cbc+"Telephone", party.ContactTelephone);
            Add(contact, Cbc+"ElectronicMail", party.ContactEmail);
            p.Add(contact);
        }
        root.Add(node);
    }

    private static bool HasAddress(InvoiceParty party) => party.CountryCode is not null || party.Street is not null ||
        party.AdditionalStreet is not null || party.ThirdAddressLine is not null || party.City is not null || party.PostalCode is not null || party.Region is not null;

    private static void RecordRepeatedSingletons(XElement element, List<string> losses, string path, IReadOnlyCollection<XName> repeatable)
    {
        foreach (var group in element.Elements().GroupBy(x => x.Name))
            if (group.Count() > 1 && !repeatable.Contains(group.Key))
                for (var index = 2; index <= group.Count(); index++)
                    losses.Add(path + "/" + group.Key.LocalName + "[" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + "] (additional occurrence)");
    }

    private static void Add(XElement parent, XName name, string? value) { if (value is not null) parent.Add(new XElement(name, value)); }
    private static void AddAmount(XElement parent, string name, decimal? value, string? currency)
    {
        if (value is null) return;
        var element = new XElement(Cbc+name, Format(value));
        if (currency is not null) element.SetAttributeValue("currencyID", currency);
        parent.Add(element);
    }
    private static void AddCiiAmount(XElement parent, string name, decimal? value, string? currency)
    {
        if (value is not null)
        {
            var element = new XElement(Ram+name, Format(value));
            if (currency is not null && name == "TaxTotalAmount") element.SetAttributeValue("currencyID", currency);
            parent.Add(element);
        }
    }
    private static bool IsAmountCurrency(XElement? element, string? currency, bool allowMissing) => element is not null &&
        ((string?)element.Attribute("currencyID") is { } amountCurrency ? string.Equals(amountCurrency, currency, StringComparison.Ordinal) : allowMissing);
    private static decimal? DocumentTaxAmount(XElement? summation, string? currency) =>
        Decimal(summation?.Elements(Ram+"TaxTotalAmount").FirstOrDefault(x => IsAmountCurrency(x, currency, allowMissing: true)));
    private static decimal? AccountingTaxAmount(XElement? summation, string? currency, string? taxCurrency) =>
        taxCurrency is null || taxCurrency == currency ? null : Decimal(summation?.Elements(Ram+"TaxTotalAmount").FirstOrDefault(x => IsAmountCurrency(x, taxCurrency, allowMissing: false)));
    private static bool? Bool(XElement? element) => element is null ? null : XmlConvert.ToBoolean(Text(element)!);
    private static decimal? CiiAmount(XElement? parent, string name) => Decimal(parent?.Element(Ram+name));
    private static string? Text(XElement? element) => element is null ? null : element.HasElements ? throw new FormatException("Expected simple text content.") : element.Value.Trim();
    private static string? RawText(XElement? element) => element is null ? null : element.HasElements ? throw new FormatException("Expected simple text content.") : element.Value;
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
            return document with
            {
                Note = Normalize(document.Note, document.NoteSubjectCode),
                AdditionalNotes = document.AdditionalNotes.Select((note, i) => Normalize(note, document.AdditionalNoteSubjectCodes.Count == 0 ? null : document.AdditionalNoteSubjectCodes[i])!).ToArray()
            };
        }

        void CompareValue(object? left, object? right, string path)
        {
            if (ReferenceEquals(left, right)) return;
            // Optional line collections historically treat null and an empty collection alike.
            if (left is null && right is System.Collections.IEnumerable r && right is not string && !r.Cast<object>().Any()) return;
            if (right is null && left is System.Collections.IEnumerable l && left is not string && !l.Cast<object>().Any()) return;
            if (left is null || right is null || left.GetType() != right.GetType() && !(left is System.Collections.IEnumerable && right is System.Collections.IEnumerable))
            {
                losses.Add(path + " (changed during serialization)");
                return;
            }
            var type = left.GetType();
            if (left is string || type.IsValueType)
            {
                if (!left.Equals(right)) losses.Add(path + " (changed during serialization)");
                return;
            }
            if (left is System.Collections.IEnumerable leftItems && right is System.Collections.IEnumerable rightItems)
            {
                var a = leftItems.Cast<object?>().ToArray();
                var b = rightItems.Cast<object?>().ToArray();
                if (a.Length != b.Length) losses.Add(path + " (count changed during serialization)");
                for (var i = 0; i < Math.Min(a.Length, b.Length); i++) CompareValue(a[i], b[i], path + "[" + i + "]");
                return;
            }
            foreach (var property in type.GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public))
            {
                if (path == "/model" && property.Name == nameof(InvoiceDocument.Syntax)) continue;
                if (path == "/model" && property.Name == nameof(InvoiceDocument.AdditionalNoteSubjectCodes))
                {
                    var leftCodes = ((InvoiceDocument)left).AdditionalNoteSubjectCodes;
                    var rightCodes = ((InvoiceDocument)right).AdditionalNoteSubjectCodes;
                    if (leftCodes.All(x => x is null) && rightCodes.All(x => x is null)) continue;
                }
                CompareValue(property.GetValue(left), property.GetValue(right), path + "/" + property.Name);
            }
        }
    }

    public static InvoiceConversionResult Convert(byte[] sourceXml, InvoiceSyntax targetSyntax, bool allowLossy = false)
    {
        var parsed = InvoiceXml.Read(sourceXml);
        if (parsed.Document is null) return new(null, parsed.UnsupportedPaths, parsed.Issues);
        var losses = parsed.UnsupportedPaths.ToList();
        var sourceRoot = parsed.Document.Syntax == InvoiceSyntax.UblCreditNote ? "/CreditNote" : "/Invoice";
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
        if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice && parsed.Document.Totals is { } totals)
        {
            if (totals.PayableRoundingAmount is not null) losses.Add(sourceRoot + "/LegalMonetaryTotal/PayableRoundingAmount (not mapped to CII)");
        }
        if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice && (parsed.Document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) &&
            parsed.Document.Payment?.AccountId is not null)
            losses.Add(sourceRoot + "/PaymentMeans/PayeeFinancialAccount/ID (UBL account identifier is not necessarily an IBAN)");
        if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice && (parsed.Document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) &&
            parsed.Document.Payment?.FinancialInstitutionId is not null)
            losses.Add(sourceRoot + "/PaymentMeans/PayeeFinancialAccount/FinancialInstitutionBranch/ID (UBL branch identifier is not necessarily a BIC)");
        if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && parsed.Document.SalesOrderReference is not null && parsed.Document.PurchaseOrderReference is null)
            losses.Add(parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice ? "/CrossIndustryInvoice/SupplyChainTradeTransaction/ApplicableHeaderTradeAgreement/SellerOrderReferencedDocument/IssuerAssignedID (UBL requires a buyer order identifier when a sales order reference is present)" : sourceRoot + "/OrderReference/SalesOrderID (UBL requires a buyer order identifier when a sales order reference is present)");
        if (targetSyntax == InvoiceSyntax.UblCreditNote && parsed.Document.DueDate is not null)
            losses.Add(parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice ? "/CrossIndustryInvoice/SupplyChainTradeTransaction/ApplicableHeaderTradeSettlement/SpecifiedTradePaymentTerms/DueDateDateTime/DateTimeString (not supported on UBL CreditNote)" : sourceRoot + "/DueDate (not supported on UBL CreditNote)");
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
        if (targetSyntax == InvoiceSyntax.UblInvoice && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice && typeCode is "380" or null) typeCode = "380";
        if (targetSyntax == InvoiceSyntax.UblCreditNote && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice && typeCode is "381" or null) typeCode = "381";
        var target = parsed.Document with { Syntax = targetSyntax, TypeCode = typeCode };
        if (targetSyntax == InvoiceSyntax.UblCreditNote) target = target with { DueDate = null };
        if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice && target.Totals is not null)
            target = target with { Totals = target.Totals with { PayableRoundingAmount = null } };
        try
        {
            var xml = InvoiceXml.Write(target);
            var replay = InvoiceXml.Read(xml);
            if (replay.Document is null)
                return new(null, losses, [new Issue("conversion", "error", "Generated XML could not be read back.")]);
            var roundTripLosses = CompareModel(target, replay.Document);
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
