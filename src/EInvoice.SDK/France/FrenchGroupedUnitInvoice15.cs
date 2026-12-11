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
            var hasHeaderAdjustments = cii
                ? root.Elements(ciiNs + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement").Elements(ram + "SpecifiedTradeAllowanceCharge").Any()
                : root.Elements(XName.Get("AllowanceCharge", "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2")).Any();
            if (hasHeaderAdjustments) throw new InvalidDataException("Source header adjustments require explicit allocation.");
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
            var selectedSource = selection.Single(item => item.InvoiceId == view.InvoiceId);
            xml = RestoreSelectedLineFields(xml, selectedSource.Xml, cii, limits);
            xml = RestoreSellerTaxRepresentative(xml, snapshot, cii, view.Seller, limits);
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

    // A source seller tax representative follows that seller, not another group seller.
    private static byte[] RestoreSellerTaxRepresentative(byte[] generated, byte[] source, bool cii, FrenchReportingParty15 seller, XmlInputLimits limits)
    {
        XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var root = FrenchBoundedXml.Load(source);
        var agreement = cii ? root.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeAgreement").Single() : null;
        var representatives = cii ? agreement!.Elements(ram + "SellerTaxRepresentativeTradeParty").Take(2).ToArray() : root.Elements(cac + "TaxRepresentativeParty").Take(2).ToArray();
        if (representatives.Length > 1) throw new InvalidDataException("The source tax representative is ambiguous.");
        if (representatives.Length == 0) return generated;
        var ids = cii ? agreement!.Elements(ram + "SellerTradeParty").Elements(ram + "SpecifiedLegalOrganization").Elements(ram + "ID").Take(2).ToArray() :
            root.Elements(cac + "AccountingSupplierParty").Elements(cac + "Party").Elements(cac + "PartyLegalEntity").Elements(cbc + "CompanyID").Take(2).ToArray();
        if (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value)) throw new InvalidDataException("The source seller identity is ambiguous.");
        if (seller.Id != ids[0].Value) return generated;
        var sourceScheme = (string?)ids[0].Attribute("schemeID");
        if (sourceScheme != seller.IdScheme) throw new InvalidDataException("The source seller identifier scheme is ambiguous.");
        var target = FrenchBoundedXml.Load(generated);
        if (cii)
        {
            var targetAgreement = target.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeAgreement").Single();
            var buyer = targetAgreement.Elements(ram + "BuyerTradeParty").Single();
            buyer.AddAfterSelf(new XElement(representatives[0]));
        }
        else
        {
            var before = target.Elements().FirstOrDefault(e => e.Name == cac + "Delivery" || e.Name == cac + "PaymentMeans" || e.Name == cac + "PaymentTerms" || e.Name == cac + "AllowanceCharge" || e.Name == cac + "TaxTotal" || e.Name == cac + "LegalMonetaryTotal" || e.Name == cac + "InvoiceLine" || e.Name == cac + "CreditNoteLine");
            if (before is null) target.Add(new XElement(representatives[0])); else before.AddBeforeSelf(new XElement(representatives[0]));
        }
        return FrenchReporting15DocumentBuilder.SerializeBounded(target, limits);
    }

    // Restore fields that the syntax-neutral invoice model cannot represent.
    private static byte[] RestoreSelectedLineFields(byte[] generated, byte[] selectedSource, bool cii, XmlInputLimits limits)
    {
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var sourceRoot = FrenchBoundedXml.Load(selectedSource);
        var target = FrenchBoundedXml.Load(generated);
        XElement[] Lines(XElement root) => cii ? root.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "IncludedSupplyChainTradeLineItem").ToArray() :
            root.Elements(root.Name.LocalName == "Invoice" ? cac + "InvoiceLine" : cac + "CreditNoteLine").ToArray();
        string Id(XElement line)
        {
            var fields = cii ? line.Elements(ram + "AssociatedDocumentLineDocument").Elements(ram + "LineID").Take(2).ToArray() : line.Elements(cbc + "ID").Take(2).ToArray();
            if (fields.Length != 1 || fields[0].HasElements || string.IsNullOrWhiteSpace(fields[0].Value)) throw new InvalidDataException("A selected line identity is ambiguous.");
            return fields[0].Value;
        }
        var selected = Lines(sourceRoot).ToDictionary(Id, StringComparer.Ordinal);
        var outputLines = Lines(target);
        if (outputLines.Length != selected.Count) throw new InvalidDataException("Selected and generated lines do not match.");
        foreach (var line in outputLines)
        {
            if (!selected.TryGetValue(Id(line), out var original)) throw new InvalidDataException("A generated line cannot be bound to the source selection.");
            if (cii)
            {
                var originalDocument = original.Elements(ram + "AssociatedDocumentLineDocument").Single();
                var generatedDocument = line.Elements(ram + "AssociatedDocumentLineDocument").Single();
                generatedDocument.Elements(ram + "IncludedNote").Remove();
                foreach (var note in originalDocument.Elements(ram + "IncludedNote")) generatedDocument.Add(new XElement(note));
                var originalDelivery = original.Elements(ram + "SpecifiedLineTradeDelivery").SingleOrDefault();
                var generatedDelivery = line.Elements(ram + "SpecifiedLineTradeDelivery").Single();
                var shipTo = originalDelivery?.Elements(ram + "ShipToTradeParty").Take(2).ToArray() ?? [];
                if (shipTo.Length > 1) throw new InvalidDataException("A source line delivery is ambiguous.");
                if (shipTo.Length == 1) generatedDelivery.AddFirst(new XElement(shipTo[0]));
                var originalSettlement = original.Elements(ram + "SpecifiedLineTradeSettlement").SingleOrDefault();
                var generatedSettlement = line.Elements(ram + "SpecifiedLineTradeSettlement").Single();
                var before = generatedSettlement.Element(ram + "SpecifiedTradeSettlementLineMonetarySummation");
                foreach (var reference in originalSettlement?.Elements(ram + "InvoiceReferencedDocument") ?? [])
                    if (before is null) generatedSettlement.Add(new XElement(reference)); else before.AddBeforeSelf(new XElement(reference));
            }
            else
            {
                line.Elements(cbc + "Note").Remove();
                var id = line.Elements(cbc + "ID").Single();
                foreach (var note in original.Elements(cbc + "Note").Reverse()) id.AddAfterSelf(new XElement(note));
                var anchors = new HashSet<XName> { cac + "DocumentReference", cac + "Delivery", cac + "AllowanceCharge", cac + "Item", cac + "Price" };
                var before = line.Elements().FirstOrDefault(element => anchors.Contains(element.Name));
                foreach (var billing in original.Elements(cac + "BillingReference"))
                {
                    var refs = billing.Elements(cac + "InvoiceDocumentReference").Take(2).ToArray();
                    if (refs.Length != 1) throw new InvalidDataException("A source line billing reference is ambiguous.");
                    if (billing.Elements(cac + "BillingReferenceLine").Any() || refs[0].Elements(cbc + "DocumentStatusCode").Any()) continue;
                    if (before is null) line.Add(new XElement(billing)); else before.AddBeforeSelf(new XElement(billing));
                }
                var deliveries = original.Elements(cac + "Delivery").Take(2).ToArray();
                if (deliveries.Length > 1) throw new InvalidDataException("A source line delivery is ambiguous.");
                if (deliveries.Length == 1)
                {
                    var next = line.Elements().FirstOrDefault(element => element.Name == cac + "AllowanceCharge" || element.Name == cac + "Item" || element.Name == cac + "Price");
                    if (next is null) line.Add(new XElement(deliveries[0])); else next.AddBeforeSelf(new XElement(deliveries[0]));
                }
            }
        }
        return FrenchReporting15DocumentBuilder.SerializeBounded(target, limits);
    }

    private static InvoiceParty Party(FrenchReportingParty15 party) => new(party.Name, party.Endpoint, party.EndpointScheme, party.VatId,
        party.Country, party.Street, null, party.City, party.PostCode, null, party.Id, party.IdScheme);
}
