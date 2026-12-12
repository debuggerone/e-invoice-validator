// Reads syntax-independent business data and maps it to the shared invoice model.
using System.Text.Json;
using System.Text.Json.Serialization;
using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

/// <summary>Syntax-independent input. Selecting a format is a separate operation.</summary>
public sealed record InvoiceJsonV2Input(string Version, InvoiceJsonV2Document Invoice);
/// <summary>Migration retains all representable fields and lists model paths that could not be preserved.</summary>
public sealed record InvoiceJsonV2Migration(InvoiceJsonV2Input Input, InvoiceSyntax Syntax, string? CustomizationId,
    string? ProcessId, IReadOnlyList<string> Losses);
public sealed record InvoiceJsonV2Document(
    string? InvoiceNumber, DateOnly? IssueDate, DateOnly? DueDate, string? InvoiceTypeCode,
    string? CurrencyCode, string? BuyerReference, InvoiceJsonV2Party? Seller,
    InvoiceJsonV2Party? Buyer, IReadOnlyList<InvoiceJsonV2Line>? InvoiceLines,
    DateOnly? DeliveryDate = null, DateOnly? TaxPointDate = null, DateOnly? PeriodStart = null,
    DateOnly? PeriodEnd = null, string? PurchaseOrderReference = null, string? ContractReference = null,
    string? PreviousInvoiceNumber = null, DateOnly? PreviousInvoiceDate = null, string? Note = null,
    string? PaymentTerms = null, string? PaymentReference = null, InvoiceJsonV2Payment? Payment = null,
    IReadOnlyList<InvoiceJsonV2Tax>? VatBreakdown = null, InvoiceJsonV2Totals? Totals = null,
    IReadOnlyList<InvoiceJsonV2Adjustment>? Adjustments = null,
    string? SalesOrderReference = null, string? DespatchAdviceReference = null, string? ReceivingAdviceReference = null,
    string? ProjectReference = null, InvoiceJsonV2Delivery? Delivery = null,
    IReadOnlyList<InvoiceJsonV2Reference>? AdditionalPreviousInvoices = null,
    IReadOnlyList<InvoiceJsonV2SupportingDocument>? SupportingDocuments = null);
public sealed record InvoiceJsonV2Delivery(string? Name, string? LocationIdentifier, string? LocationScheme, InvoiceJsonV2Address? Address);
public sealed record InvoiceJsonV2Reference(string? InvoiceNumber, DateOnly? IssueDate);
public sealed record InvoiceJsonV2SupportingDocument(string? Identifier, string? Description, string? Uri,
    byte[]? Content, string? MimeType, string? FileName);
public sealed record InvoiceJsonV2Party(string? Name, string? VatIdentifier, InvoiceJsonV2Address? Address,
    string? ElectronicAddress = null, string? ElectronicAddressScheme = null,
    string? LegalRegistrationIdentifier = null, string? LegalRegistrationScheme = null,
    string? ContactName = null, string? ContactTelephone = null, string? ContactEmail = null);
public sealed record InvoiceJsonV2Address(string? Street, string? PostalCode, string? City, string? CountryCode);
public sealed record InvoiceJsonV2Line(string? Id, string? ItemName, decimal? Quantity, string? UnitCode,
    decimal? NetUnitPrice, string? VatCategoryCode, decimal? VatRate, decimal? NetAmount,
    decimal? PriceBaseQuantity = null, string? Description = null, decimal? GrossUnitPrice = null,
    decimal? PriceDiscountAmount = null, IReadOnlyList<InvoiceJsonV2Adjustment>? Adjustments = null);
public sealed record InvoiceJsonV2Adjustment(bool? IsCharge, decimal? Amount, decimal? BaseAmount,
    decimal? Percentage, string? ReasonCode, string? Reason, string? VatCategoryCode, decimal? VatRate);
public sealed record InvoiceJsonV2Payment(string? MeansCode, string? AccountIdentifier, string? FinancialInstitutionIdentifier);
public sealed record InvoiceJsonV2Tax(string? CategoryCode, decimal? Rate, decimal? TaxableAmount,
    decimal? TaxAmount, string? ExemptionReasonCode, string? ExemptionReason);
public sealed record InvoiceJsonV2Totals(decimal? LineNetAmount, decimal? NetAmount, decimal? VatAmount,
    decimal? GrossAmount, decimal? AllowanceAmount, decimal? ChargeAmount, decimal? PaidAmount,
    decimal? RoundingAmount, decimal? PayableAmount);

/// <summary>Version 2 parsing and explicit target selection; profile validation remains mandatory.</summary>
public static class InvoiceJsonV2
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 64
    };

    public static InvoiceJsonV2Input Read(byte[] json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (json.Length > InvoiceJson.MaximumBytes) throw new JsonException("JSON input exceeds the byte limit.");
        using var parsed = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 64 });
        InvoiceJson.CheckDuplicates(parsed.RootElement);
        var input = JsonSerializer.Deserialize<InvoiceJsonV2Input>(json, Options)
            ?? throw new JsonException("An invoice input is required.");
        if (input.Version != "2" || input.Invoice is null)
            throw new JsonException("Unsupported contract version or missing invoice.");
        if (input.Invoice.InvoiceLines?.Any(line => line is null) == true || input.Invoice.VatBreakdown?.Any(tax => tax is null) == true ||
            input.Invoice.Adjustments?.Any(adjustment => adjustment is null) == true ||
            input.Invoice.SupportingDocuments?.Any(document => document is null) == true ||
            input.Invoice.AdditionalPreviousInvoices?.Any(reference => reference is null) == true ||
            input.Invoice.InvoiceLines?.Any(line => line?.Adjustments?.Any(adjustment => adjustment is null) == true) == true)
            throw new JsonException("Invoice collections must not contain null objects.");
        return input;
    }

    /// <summary>Writes the v2 envelope with the same bounds and input validation as reading.</summary>
    public static byte[] Write(InvoiceJsonV2Input input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(input, Options);
        _ = Read(bytes);
        return bytes;
    }

    /// <summary>Migrates without silently omitting v1 model data. Profile selection and calculation remain caller decisions.</summary>
    public static InvoiceJsonV2Migration MigrateFromV1(InvoiceJsonInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Version != "1" || input.Document is null)
            throw new ArgumentException("A version 1 document is required.", nameof(input));
        var d = input.Document;
        static InvoiceJsonV2Party? Party(InvoiceParty? p) => p is null ? null : new(
            p.Name, p.VatId, new InvoiceJsonV2Address(p.Street, p.PostalCode, p.City, p.CountryCode),
            p.EndpointId, p.EndpointScheme, p.CompanyId, p.CompanyScheme, p.ContactName, p.ContactTelephone, p.ContactEmail);
        static InvoiceJsonV2Adjustment Adjustment(InvoiceAdjustment a) => new(a.IsCharge, a.Amount, a.BaseAmount,
            a.Percent, a.ReasonCode, a.Reason, a.TaxCategoryCode, a.TaxPercent);
        var migrated = new InvoiceJsonV2Input("2", new InvoiceJsonV2Document(
            d.Id, d.IssueDate, d.DueDate, d.TypeCode, d.CurrencyCode, d.BuyerReference,
            Party(d.Seller), Party(d.Buyer), d.Lines.Select(line => new InvoiceJsonV2Line(line.Id, line.Description,
                line.Quantity, line.UnitCode, line.UnitPrice, line.TaxCategoryCode, line.TaxPercent, line.NetAmount,
                line.PriceBaseQuantity, line.ItemDetail, line.GrossUnitPrice, line.PriceDiscountAmount,
                line.Adjustments?.Select(Adjustment).ToArray())).ToArray(),
            d.DeliveryDate, d.TaxPointDate, d.PeriodStart, d.PeriodEnd, d.PurchaseOrderReference,
            d.ContractReference, d.ReferencedInvoiceId, d.ReferencedInvoiceDate, d.Note, d.PaymentTerms,
            d.PaymentReference, d.Payment is null ? null : new InvoiceJsonV2Payment(d.Payment.MeansCode,
                d.Payment.AccountId, d.Payment.FinancialInstitutionId),
            d.TaxSubtotals.Select(tax => new InvoiceJsonV2Tax(tax.CategoryCode, tax.Percent, tax.TaxableAmount,
                tax.TaxAmount, tax.ExemptionReasonCode, tax.ExemptionReason)).ToArray(),
            d.Totals is null ? null : new InvoiceJsonV2Totals(d.Totals.LineExtensionAmount, d.Totals.TaxExclusiveAmount,
                d.Totals.TaxAmount, d.Totals.TaxInclusiveAmount, d.Totals.AllowanceTotalAmount, d.Totals.ChargeTotalAmount,
                d.Totals.PrepaidAmount, d.Totals.PayableRoundingAmount, d.Totals.PayableAmount),
            d.Adjustments.Select(Adjustment).ToArray(), d.SalesOrderReference, d.DespatchAdviceReference,
            d.ReceivingAdviceReference, d.ProjectReference,
            d.Delivery is null ? null : new InvoiceJsonV2Delivery(d.Delivery.Name, d.Delivery.LocationId, d.Delivery.LocationScheme,
                d.Delivery.Address is null ? null : new InvoiceJsonV2Address(d.Delivery.Address.Street, d.Delivery.Address.PostalCode,
                    d.Delivery.Address.City, d.Delivery.Address.CountryCode)),
            d.AdditionalInvoiceReferences.Select(reference => new InvoiceJsonV2Reference(reference.Id, reference.IssueDate)).ToArray(),
            d.SupportingDocuments.Select(document => new InvoiceJsonV2SupportingDocument(document.Id, document.Description,
                document.Uri, document.Content, document.MimeType, document.FileName)).ToArray()));
        var replay = SelectTarget(migrated, d.Syntax, d.CustomizationId, d.ProcessId).Document;
        var losses = InvoiceConverter.CompareModel(d, replay);
        if (input.Calculate) losses.Add("/calculate (must be selected separately)");
        return new InvoiceJsonV2Migration(migrated, d.Syntax, d.CustomizationId, d.ProcessId, losses);
    }

    /// <summary>Maps supplied values only. The caller chooses syntax and profile identifiers.</summary>
    public static InvoiceJsonInput SelectTarget(InvoiceJsonV2Input input, InvoiceSyntax syntax,
        string? customizationId = null, string? processId = null, bool calculate = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Version != "2" || input.Invoice is null) throw new ArgumentException("Unsupported contract version or missing invoice.", nameof(input));
        if (syntax is not (InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote or InvoiceSyntax.CrossIndustryInvoice))
            throw new ArgumentException("Unsupported invoice syntax.", nameof(syntax));
        var invoice = input.Invoice;
        return new InvoiceJsonInput("1", new InvoiceDocument
        {
            Syntax = syntax, CustomizationId = customizationId, ProcessId = processId,
            Id = invoice.InvoiceNumber, IssueDate = invoice.IssueDate, DueDate = invoice.DueDate,
            TypeCode = invoice.InvoiceTypeCode, CurrencyCode = invoice.CurrencyCode,
            BuyerReference = invoice.BuyerReference, DeliveryDate = invoice.DeliveryDate,
            TaxPointDate = invoice.TaxPointDate, PeriodStart = invoice.PeriodStart, PeriodEnd = invoice.PeriodEnd,
            PurchaseOrderReference = invoice.PurchaseOrderReference, ContractReference = invoice.ContractReference,
            ReferencedInvoiceId = invoice.PreviousInvoiceNumber, ReferencedInvoiceDate = invoice.PreviousInvoiceDate,
            Note = invoice.Note, PaymentTerms = invoice.PaymentTerms, PaymentReference = invoice.PaymentReference,
            Payment = invoice.Payment is null ? null : new InvoicePayment(invoice.Payment.MeansCode,
                invoice.Payment.AccountIdentifier, invoice.Payment.FinancialInstitutionIdentifier),
            TaxSubtotals = invoice.VatBreakdown?.Select(tax => tax is null
                ? throw new ArgumentException("VAT breakdown must not contain null objects.", nameof(input))
                : new InvoiceTaxSubtotal(tax.CategoryCode, tax.Rate, tax.TaxableAmount, tax.TaxAmount,
                    tax.CategoryCode is null ? null : "VAT", tax.ExemptionReasonCode, tax.ExemptionReason)).ToArray()
                ?? Array.Empty<InvoiceTaxSubtotal>(),
            Totals = invoice.Totals is null ? null : new InvoiceTotals(invoice.Totals.LineNetAmount,
                invoice.Totals.NetAmount, invoice.Totals.VatAmount, invoice.Totals.GrossAmount,
                invoice.Totals.AllowanceAmount, invoice.Totals.ChargeAmount, invoice.Totals.PaidAmount,
                invoice.Totals.RoundingAmount, invoice.Totals.PayableAmount),
            SalesOrderReference = invoice.SalesOrderReference, DespatchAdviceReference = invoice.DespatchAdviceReference,
            ReceivingAdviceReference = invoice.ReceivingAdviceReference, ProjectReference = invoice.ProjectReference,
            Delivery = invoice.Delivery is null ? null : new InvoiceDelivery(invoice.Delivery.Name, invoice.Delivery.LocationIdentifier,
                invoice.Delivery.LocationScheme, invoice.Delivery.Address is null ? null : new InvoicePostalAddress(
                    invoice.Delivery.Address.Street, null, null, invoice.Delivery.Address.City,
                    invoice.Delivery.Address.PostalCode, null, invoice.Delivery.Address.CountryCode)),
            AdditionalInvoiceReferences = invoice.AdditionalPreviousInvoices?.Select(reference => reference is null
                ? throw new ArgumentException("References must not contain null objects.", nameof(input))
                : new InvoiceReference(reference.InvoiceNumber, reference.IssueDate)).ToArray() ?? Array.Empty<InvoiceReference>(),
            SupportingDocuments = invoice.SupportingDocuments?.Select(document => document is null
                ? throw new ArgumentException("Supporting documents must not contain null objects.", nameof(input))
                : new InvoiceSupportingDocument(document.Identifier, document.Description, document.Uri, document.Content,
                    document.MimeType, document.FileName)).ToArray() ?? Array.Empty<InvoiceSupportingDocument>(),
            Seller = MapParty(invoice.Seller), Buyer = MapParty(invoice.Buyer),
            Adjustments = MapAdjustments(invoice.Adjustments) ?? Array.Empty<InvoiceAdjustment>(),
            Lines = invoice.InvoiceLines?.Select(line => line is null
                ? throw new ArgumentException("Invoice lines must not contain null objects.", nameof(input))
                : new InvoiceLine(line.Id, line.ItemName, line.Quantity, line.UnitCode, line.NetUnitPrice,
                    line.NetAmount, line.VatCategoryCode, line.VatRate, line.VatCategoryCode is null ? null : "VAT",
                    Adjustments: MapAdjustments(line.Adjustments), PriceBaseQuantity: line.PriceBaseQuantity,
                    ItemDetail: line.Description) { GrossUnitPrice = line.GrossUnitPrice, PriceDiscountAmount = line.PriceDiscountAmount }).ToArray()
                ?? Array.Empty<InvoiceLine>()
        }, calculate);
    }

    /// <summary>Resolves published format names to their technical profile identifiers.</summary>
    public static InvoiceJsonInput SelectFormat(InvoiceJsonV2Input input, string format, bool calculate = false)
    {
        const string xrechnung = "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0";
        const string process = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0";
        const string en16931 = "urn:cen.eu:en16931:2017";
        return format switch
        {
            "xrechnung-ubl" => SelectTarget(input, InvoiceSyntax.UblInvoice, xrechnung, process, calculate),
            "xrechnung-ubl-creditnote" => SelectTarget(input, InvoiceSyntax.UblCreditNote, xrechnung, process, calculate),
            "xrechnung-cii" => SelectTarget(input, InvoiceSyntax.CrossIndustryInvoice, xrechnung, process, calculate),
            "zugferd-en16931" => SelectTarget(input, InvoiceSyntax.CrossIndustryInvoice, en16931, null, calculate),
            _ => throw new ArgumentException("Unsupported invoice format.", nameof(format))
        };
    }

    private static IReadOnlyList<InvoiceAdjustment>? MapAdjustments(IReadOnlyList<InvoiceJsonV2Adjustment>? adjustments) =>
        adjustments?.Select(adjustment => adjustment is null
            ? throw new ArgumentException("Adjustments must not contain null objects.", nameof(adjustments))
            : new InvoiceAdjustment(adjustment.IsCharge, adjustment.Amount, adjustment.BaseAmount,
                adjustment.Percentage, adjustment.ReasonCode, adjustment.Reason, adjustment.VatCategoryCode,
                adjustment.VatRate, adjustment.VatCategoryCode is null ? null : "VAT")).ToArray();

    private static InvoiceParty? MapParty(InvoiceJsonV2Party? party) => party is null ? null : new InvoiceParty(
        Name: party.Name, EndpointId: party.ElectronicAddress, EndpointScheme: party.ElectronicAddressScheme,
        VatId: party.VatIdentifier, CompanyId: party.LegalRegistrationIdentifier, CompanyScheme: party.LegalRegistrationScheme,
        ContactName: party.ContactName, ContactTelephone: party.ContactTelephone, ContactEmail: party.ContactEmail,
        CountryCode: party.Address?.CountryCode,
        Street: party.Address?.Street, City: party.Address?.City, PostalCode: party.Address?.PostalCode);
}
