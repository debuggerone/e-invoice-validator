// Builds selected-field unit invoices from source-bound grouped reporting views.
using System.Security.Cryptography;
using System.Xml.Linq;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>A selected-field unit invoice; further source fields and flow rules remain to be mapped.</summary>
public sealed record FrenchGroupedUnitInvoice15(string InvoiceId, string SourceSha256, byte[] Xml)
{
    public bool FullCoverageEstablished => false;
    public bool SelectedSchemaChecked { get; init; }
    public string? SchemaDescriptorSha256 { get; init; }
}

/// <summary>Builds selected-field unit invoice XML from multi-seller or bidirectional source groups.</summary>
public static class FrenchGroupedUnitInvoiceBuilder15
{
    /// <remarks>The caller authenticates the source, UBL gross evidence, and schema. Output covers selected mapped fields and does not establish full source preservation or conformance.</remarks>
    public static IReadOnlyList<FrenchGroupedUnitInvoice15> Create(byte[] source, IReadOnlyDictionary<string, string>? ublGroupGrossAmounts = null,
        XmlInputLimits? inputLimits = null, FrenchExchangeSchemaValidator? schema = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        var limits = inputLimits ?? new XmlInputLimits();
        using var scope = FrenchBoundedXml.UseLimits(limits);
        if (source.Length > limits.MaxBytes) throw new InvalidDataException("Grouped invoice exceeds its input limit.");
        var snapshot = (byte[])source.Clone();
        // Selection verifies signed input, group membership and breakdown allocation.
        var selection = FrenchGroupedFlow1Selection.Select(snapshot, ublGroupGrossAmounts, limits);
        var root = FrenchBoundedXml.Load(snapshot);
        XNamespace ciiNs = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var cii = root.Name == ciiNs + "CrossIndustryInvoice";
        var process = cii ? root.Elements(ciiNs + "ExchangedDocumentContext").Elements(ram + "BusinessProcessSpecifiedDocumentContextParameter").Elements(ram + "ID").Single().Value : root.Elements(cbc + "ProfileID").Single().Value;
        var multi = process is "S8" or "B8" or "M8";
        IReadOnlyList<FrenchReportingView15> views;
        if (multi) views = cii ? FrenchBidirectional15CiiReader.ReadMultiSeller(snapshot, limits) : FrenchBidirectional15UblReader.ReadMultiSeller(snapshot, ublGroupGrossAmounts!, limits);
        else
        {
            var pair = cii ? FrenchBidirectional15CiiReader.Read(snapshot, limits) : FrenchBidirectional15UblReader.Read(snapshot, ublGroupGrossAmounts!, limits);
            views = [pair.SelfBilled, pair.Inverse];
        }
        var sourceHash = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
        if (views.Count != selection.Count || views.Any(view => !selection.Any(item => item.InvoiceId == view.InvoiceId && item.SourceSha256 == sourceHash)))
            throw new InvalidDataException("Grouped views do not match selected source lines.");
        var output = new List<FrenchGroupedUnitInvoice15>(views.Count);
        foreach (var view in views)
        {
            if (view.HasUnallocatedSourceHeaderData) throw new InvalidDataException("Source header adjustments or tax representative require explicit allocation.");
            if (view.Details.Any(line => line.Notes.Count > 1 || line.Notes.Any(note => note.SubjectCode is not null) || line.Delivery is not null || line.PreviousInvoiceId is not null || line.PreviousInvoiceDate is not null))
                throw new InvalidDataException("Line notes, delivery or prior references cannot be fully retained by the unit invoice writer.");
            if (view.Details.Any(line => line.GrossPriceBaseQuantity is not null &&
                (line.GrossPriceBaseQuantity != line.PriceBaseQuantity || line.GrossPriceBaseUnit != line.PriceBaseUnit)) && !cii)
                throw new InvalidDataException("Distinct UBL price bases cannot be represented.");
            var notes = view.Notes.ToArray();
            var lines = view.Details.Select(line =>
            {
                var adjustments = line.LineCharges.Select(value => new InvoiceAdjustment(true, value, null, null, null, null, line.VatCategory, line.VatRate, "VAT"))
                    .Concat(line.LineAllowances.Select(value => new InvoiceAdjustment(false, value, null, null, null, null, line.VatCategory, line.VatRate, "VAT"))).ToArray();
                var priceDiscount = line.Allowances.Sum() - line.Charges.Sum();
                return new InvoiceLine(line.Id, line.Description, line.Quantity, line.QuantityUnit, line.UnitPrice, line.NetAmount,
                    line.VatCategory, line.VatRate, line.VatCategory is null ? null : "VAT", adjustments, line.PriceBaseQuantity, line.PriceBaseUnit,
                    line.ItemDescription, line.SellerItemId, line.BuyerItemId, line.StandardItemId, line.StandardItemScheme,
                    LineNote: line.Notes.SingleOrDefault()?.Content, PeriodStart: line.BillingPeriodStart, PeriodEnd: line.BillingPeriodEnd)
                {
                    GrossUnitPrice = line.GrossUnitPrice,
                    PriceDiscountAmount = line.GrossUnitPrice is not null || line.Allowances.Count + line.Charges.Count > 0 ? priceDiscount : null,
                    HasSeparateGrossPriceBase = line.GrossPriceBaseQuantity is not null,
                    GrossPriceBaseQuantity = line.GrossPriceBaseQuantity,
                    GrossPriceBaseUnitCode = line.GrossPriceBaseUnit
                };
            }).ToArray();
            var tax = view.TaxBreakdowns.Select(t => new InvoiceTaxSubtotal(t.CategoryCode, t.Rate, t.TaxableAmount, t.TaxAmount, "VAT", t.ExemptionCode, t.ExemptionReason)).ToArray();
            var semanticTaxCode = cii ? view.VatDueDateCode switch { null => null, "5" => "3", "29" => "35", "72" => "432", _ => throw new InvalidDataException("Unsupported group VAT due-date code.") } : view.VatDueDateCode;
            var document = new InvoiceDocument
            {
                Syntax = cii ? InvoiceSyntax.CrossIndustryInvoice : root.Name.LocalName == "Invoice" ? InvoiceSyntax.UblInvoice : InvoiceSyntax.UblCreditNote,
                Id = view.InvoiceId, TypeCode = view.InvoiceType, ProcessId = view.Framework, CustomizationId = view.ProfileId,
                IssueDate = view.IssueDate, DueDate = view.DueDate, CurrencyCode = view.InvoiceCurrency,
                DeliveryDate = view.Delivery?.ActualDate,
                Delivery = view.Delivery is null ? null : new InvoiceDelivery(view.Delivery.Name, view.Delivery.LocationId, view.Delivery.LocationScheme,
                    new InvoicePostalAddress(view.Delivery.Street, view.Delivery.AdditionalStreet, view.Delivery.ThirdAddressLine, view.Delivery.City,
                        view.Delivery.PostCode, view.Delivery.CountrySubdivision, view.Delivery.Country)),
                TaxAccountingCurrencyCode = view.AccountingCurrency, TaxAccountingAmount = view.AccountingCurrencyVatAmount, TaxPointDateCode = semanticTaxCode,
                ReferencedInvoiceId = view.PreviousInvoiceId, ReferencedInvoiceDate = view.PreviousInvoiceDate,
                ContractReference = view.ContractReference, PeriodStart = view.BillingPeriodStart, PeriodEnd = view.BillingPeriodEnd,
                Seller = Party(view.Seller), Buyer = Party(view.Buyer), Lines = lines, TaxSubtotals = tax,
                Totals = new InvoiceTotals(view.NetAmount, view.NetAmount, view.VatAmount, view.GrossAmount, null, null,
                    view.UnitInvoicePrepaidAmount, null, view.UnitInvoicePayableAmount),
                Note = notes.FirstOrDefault()?.Content, NoteSubjectCode = notes.FirstOrDefault()?.SubjectCode,
                AdditionalNotes = notes.Skip(1).Select(note => note.Content).ToArray(), AdditionalNoteSubjectCodes = notes.Skip(1).Select(note => note.SubjectCode).ToArray()
            };
            var xml = InvoiceXml.Write(document);
            if (xml.Length > limits.MaxBytes) throw new InvalidDataException("The selected unit invoice exceeds its output limit.");
            if (schema is not null)
            {
                var result = schema.CheckInvoice(xml, limits);
                if (!result.Complete || !result.SchemaConformant) throw new InvalidDataException("The selected schema rejected a unit invoice.");
            }
            output.Add(new(view.InvoiceId, sourceHash, xml) { SelectedSchemaChecked = schema is not null, SchemaDescriptorSha256 = schema?.DescriptorSha256 });
        }
        return output.AsReadOnly();
    }

    private static InvoiceParty Party(FrenchReportingParty15 party) => new(party.Name, party.Endpoint, party.EndpointScheme, party.VatId,
        party.Country, party.Street, null, party.City, party.PostCode, null, party.Id, party.IdScheme);
}
