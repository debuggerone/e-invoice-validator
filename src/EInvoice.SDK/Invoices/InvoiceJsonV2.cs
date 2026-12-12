// Reads syntax-independent business data and maps it to the shared invoice model.
using System.Text.Json;
using System.Text.Json.Serialization;
using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

/// <summary>Syntax-independent input. Selecting a format is a separate operation.</summary>
public sealed record InvoiceJsonV2Input(string Version, InvoiceJsonV2Document Invoice);
public sealed record InvoiceJsonV2Document(
    string? InvoiceNumber, DateOnly? IssueDate, DateOnly? DueDate, string? InvoiceTypeCode,
    string? CurrencyCode, string? BuyerReference, InvoiceJsonV2Party? Seller,
    InvoiceJsonV2Party? Buyer, IReadOnlyList<InvoiceJsonV2Line>? InvoiceLines);
public sealed record InvoiceJsonV2Party(string? Name, string? VatIdentifier, InvoiceJsonV2Address? Address);
public sealed record InvoiceJsonV2Address(string? Street, string? PostalCode, string? City, string? CountryCode);
public sealed record InvoiceJsonV2Line(string? Id, string? ItemName, decimal? Quantity, string? UnitCode,
    decimal? NetUnitPrice, string? VatCategoryCode, decimal? VatRate, decimal? NetAmount);

/// <summary>Version 2 parsing and explicit target selection; profile validation remains mandatory.</summary>
public static class InvoiceJsonV2
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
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
        if (input.Invoice.InvoiceLines?.Any(line => line is null) == true)
            throw new JsonException("Invoice lines must not contain null objects.");
        return input;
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
            BuyerReference = invoice.BuyerReference,
            Seller = MapParty(invoice.Seller), Buyer = MapParty(invoice.Buyer),
            Lines = invoice.InvoiceLines?.Select(line => line is null
                ? throw new ArgumentException("Invoice lines must not contain null objects.", nameof(input))
                : new InvoiceLine(line.Id, line.ItemName, line.Quantity, line.UnitCode, line.NetUnitPrice,
                    line.NetAmount, line.VatCategoryCode, line.VatRate, line.VatCategoryCode is null ? null : "VAT")).ToArray()
                ?? Array.Empty<InvoiceLine>()
        }, calculate);
    }

    private static InvoiceParty? MapParty(InvoiceJsonV2Party? party) => party is null ? null : new InvoiceParty(
        Name: party.Name, VatId: party.VatIdentifier, CountryCode: party.Address?.CountryCode,
        Street: party.Address?.Street, City: party.Address?.City, PostalCode: party.Address?.PostalCode);
}
