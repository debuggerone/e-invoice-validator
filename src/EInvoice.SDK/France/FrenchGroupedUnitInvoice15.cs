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
    /// <summary>Digest of supplied UBL gross evidence, when applicable; this does not authenticate it.</summary>
    public string? GroupGrossEvidenceSha256 { get; init; }
}

/// <summary>Authenticated applicability of all source header prior references to selected unit invoices.</summary>
public sealed record FrenchGroupedHeaderReferenceContext15(string InputSha256, IReadOnlyDictionary<string, bool> ByInvoice)
{
    /// <summary>For inverse units, authenticated applicability of all otherwise unallocated party-specific fields on each selected source line.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>>? InverseLineFieldsByInvoice { get; init; }
    /// <summary>For inverse units, authenticated applicability of source header notes, copy indicator, delivery, accounting and non-invoice references.</summary>
    public IReadOnlyDictionary<string, bool>? InverseHeaderFieldsByInvoice { get; init; }
    /// <summary>For inverse units, authenticated applicability of source payment, payee and due-date fields.</summary>
    public IReadOnlyDictionary<string, bool>? InversePaymentFieldsByInvoice { get; init; }
    /// <summary>Per-occurrence inverse decisions keyed by invoice; cannot be combined with coarse inverse decisions for that invoice.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<FrenchGroupedInverseFieldFact15>>? InverseFieldFactsByInvoice { get; init; }
    /// <summary>For multi-seller units, authenticated per-occurrence decisions for supported selected line fields.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<FrenchGroupedInverseFieldFact15>>? GroupLineFieldFactsByInvoice { get; init; }
    /// <summary>For multi-seller units, source-bound applicability of the additional CII header agreement fields as a group.</summary>
    public IReadOnlyDictionary<string, bool>? AdditionalCiiAgreementFieldsByInvoice { get; init; }
    /// <summary>For multi-seller units, source-bound applicability of the additional CII settlement fields as a group.</summary>
    public IReadOnlyDictionary<string, bool>? AdditionalCiiSettlementFieldsByInvoice { get; init; }
    /// <summary>For multi-seller units, source-bound applicability of additional UBL currency, exchange rate and accounting fields.</summary>
    public IReadOnlyDictionary<string, bool>? AdditionalUblHeaderFieldsByInvoice { get; init; }
    /// <summary>For multi-seller units, source-bound applicability of additional UBL process, party, statement and delivery terms fields.</summary>
    public IReadOnlyDictionary<string, bool>? AdditionalUblPartyFieldsByInvoice { get; init; }
    /// <summary>For multi-seller units, source-bound applicability of the CII header billing period.</summary>
    public IReadOnlyDictionary<string, bool>? CiiBillingPeriodByInvoice { get; init; }
    /// <summary>For multi-seller units, source-bound applicability of all UBL header invoice periods.</summary>
    public IReadOnlyDictionary<string, bool>? UblInvoicePeriodsByInvoice { get; init; }
    /// <summary>Per-occurrence applicability of source header prior-invoice references, keyed by invoice and zero-based source position.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<int, bool>>? HeaderReferenceOccurrencesByInvoice { get; init; }
}

/// <summary>Builds selected-field unit invoice XML from multi-seller or bidirectional source groups.</summary>
public static class FrenchGroupedUnitInvoiceBuilder15
{
    /// <remarks>The caller authenticates the source, UBL gross evidence, and schema. Output covers selected mapped fields and does not establish full source preservation or conformance.</remarks>
    public static IReadOnlyList<FrenchGroupedUnitInvoice15> Create(byte[] source, IReadOnlyDictionary<string, string>? ublGroupGrossAmounts = null,
        XmlInputLimits? inputLimits = null, FrenchExchangeSchemaValidator? schema = null)
        => CreateWithHeaderReferenceContext(source, null, ublGroupGrossAmounts, inputLimits, schema);

    /// <summary>Builds selected-field unit invoices with source-bound header-reference applicability facts.</summary>
    public static IReadOnlyList<FrenchGroupedUnitInvoice15> CreateWithHeaderReferenceContext(byte[] source,
        FrenchGroupedHeaderReferenceContext15? referenceContext,
        IReadOnlyDictionary<string, string>? ublGroupGrossAmounts = null, XmlInputLimits? inputLimits = null, FrenchExchangeSchemaValidator? schema = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        var limits = inputLimits ?? new XmlInputLimits();
        using var scope = FrenchBoundedXml.UseLimits(limits);
        if (source.Length > limits.MaxBytes) throw new InvalidDataException("Grouped invoice exceeds its input limit.");
        var snapshot = (byte[])source.Clone();
        var grossSnapshot = ublGroupGrossAmounts is null ? null : new Dictionary<string, string>(ublGroupGrossAmounts, StringComparer.Ordinal);
        // Selection and views use the same captured source and evidence.
        var selection = FrenchGroupedFlow1Selection.Select(snapshot, grossSnapshot, limits);
        var root = FrenchBoundedXml.Load(snapshot);
        XNamespace ciiNs = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var cii = root.Name == ciiNs + "CrossIndustryInvoice";
        var process = cii ? root.Elements(ciiNs + "ExchangedDocumentContext").Elements(ram + "BusinessProcessSpecifiedDocumentContextParameter").Elements(ram + "ID").Single().Value : root.Elements(cbc + "ProfileID").Single().Value;
        var multi = process is "S8" or "B8" or "M8";
        IReadOnlyList<FrenchReportingView15> views = cii
            ? FrenchBidirectional15CiiReader.ReadForUnit(snapshot, multi, limits)
            : FrenchBidirectional15UblReader.ReadForUnit(snapshot, grossSnapshot, multi, limits);
        var sourceHash = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
        var selectionsByInvoice = new Dictionary<string, FrenchGroupedFlow1Selection15>(StringComparer.Ordinal);
        foreach (var item in selection)
            if (string.IsNullOrWhiteSpace(item.InvoiceId) || !selectionsByInvoice.TryAdd(item.InvoiceId, item))
                throw new InvalidDataException("Grouped selections are ambiguous.");
        if (views.Count != selectionsByInvoice.Count || views.Any(view => !selectionsByInvoice.TryGetValue(view.InvoiceId, out var item) ||
            item.SourceSha256 != sourceHash || item.GroupGrossEvidenceSha256 != view.GroupGrossEvidenceSha256))
            throw new InvalidDataException("Grouped views do not match selected source lines.");
        if (referenceContext is not null && (referenceContext.ByInvoice is null || referenceContext.ByInvoice.Count > 10000 ||
            !string.Equals(referenceContext.InputSha256, sourceHash, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Header reference context is not bound to the captured source.");
        var referenceFacts = referenceContext is null ? null : new Dictionary<string, bool>(referenceContext.ByInvoice, StringComparer.Ordinal);
        var viewIds = views.Select(view => view.InvoiceId).ToHashSet(StringComparer.Ordinal);
        if (viewIds.Count != views.Count || (referenceFacts is not null && referenceFacts.Keys.Any(key => string.IsNullOrWhiteSpace(key) || !viewIds.Contains(key))))
            throw new InvalidDataException("A header reference context does not match a unit invoice.");
        var inverseLineFacts = new Dictionary<string, IReadOnlyDictionary<string, bool>>(StringComparer.Ordinal);
        if (referenceContext?.InverseLineFieldsByInvoice is { } suppliedLines)
        {
            if (suppliedLines.Count > 10000) throw new InvalidDataException("Too many inverse line allocations.");
            var sourceId = SourceInvoiceId(root, cii);
            foreach (var entry in suppliedLines)
            {
                var matching = views.Where(view => view.InvoiceId == entry.Key).Take(2).ToArray();
                if (multi || matching.Length != 1 || entry.Key == sourceId || entry.Value is null || entry.Value.Count > 10000)
                    throw new InvalidDataException("An inverse line allocation does not identify an inverse invoice.");
                var lineIds = matching[0].Details.Select(line => line.Id).ToHashSet(StringComparer.Ordinal);
                var facts = new Dictionary<string, bool>(StringComparer.Ordinal);
                foreach (var fact in entry.Value)
                    if (string.IsNullOrWhiteSpace(fact.Key) || !lineIds.Contains(fact.Key) || !facts.TryAdd(fact.Key, fact.Value))
                        throw new InvalidDataException("An inverse line allocation does not identify a selected detail.");
                inverseLineFacts.Add(entry.Key, facts);
            }
        }
        Dictionary<string, bool> InverseFacts(IReadOnlyDictionary<string, bool>? supplied)
        {
            var facts = new Dictionary<string, bool>(StringComparer.Ordinal);
            if (supplied is null) return facts;
            if (supplied.Count > 10000) throw new InvalidDataException("Too many inverse invoice allocations.");
            var sourceId = SourceInvoiceId(root, cii);
            foreach (var entry in supplied)
                if (multi || string.IsNullOrWhiteSpace(entry.Key) || entry.Key == sourceId || !viewIds.Contains(entry.Key) || !facts.TryAdd(entry.Key, entry.Value))
                    throw new InvalidDataException("An inverse allocation does not identify an inverse invoice.");
            return facts;
        }
        var inverseHeaderFacts = InverseFacts(referenceContext?.InverseHeaderFieldsByInvoice);
        var inversePaymentFacts = InverseFacts(referenceContext?.InversePaymentFieldsByInvoice);
        var referenceAllocation = FrenchGroupedReportingHeaderReferences15.Allocate(root, sourceHash, views, referenceContext);
        var fineFacts = new Dictionary<string, IReadOnlyList<FrenchGroupedInverseFieldFact15>>(StringComparer.Ordinal);
        if (referenceContext?.InverseFieldFactsByInvoice is { } suppliedFineFacts)
        {
            if (suppliedFineFacts.Count > 10000) throw new InvalidDataException("Too many inverse field allocations.");
            var sourceId = SourceInvoiceId(root, cii);
            foreach (var entry in suppliedFineFacts)
            {
                if (multi || string.IsNullOrWhiteSpace(entry.Key) || entry.Key == sourceId || !viewIds.Contains(entry.Key) ||
                    entry.Value is null || entry.Value.Count > 100000 || inverseLineFacts.ContainsKey(entry.Key) ||
                    inverseHeaderFacts.ContainsKey(entry.Key) || inversePaymentFacts.ContainsKey(entry.Key))
                    throw new InvalidDataException("A fine-grained inverse allocation is ambiguous or conflicts with a coarse allocation.");
                fineFacts.Add(entry.Key, entry.Value.ToArray());
            }
        }
        var groupLineFacts = new Dictionary<string, IReadOnlyList<FrenchGroupedInverseFieldFact15>>(StringComparer.Ordinal);
        if (referenceContext?.GroupLineFieldFactsByInvoice is { } suppliedGroupLines)
        {
            if (!multi || suppliedGroupLines.Count > 10000)
                throw new InvalidDataException("Grouped line allocations require a multi-seller source.");
            foreach (var entry in suppliedGroupLines)
            {
                if (string.IsNullOrWhiteSpace(entry.Key) || !viewIds.Contains(entry.Key) || entry.Value is null || entry.Value.Count > 100000)
                    throw new InvalidDataException("A grouped line allocation does not identify a selected invoice.");
                groupLineFacts.Add(entry.Key, entry.Value.ToArray());
            }
        }
        var extraCiiFields = new HashSet<XName> { ram + "SalesAgentTradeParty", ram + "BuyerTaxRepresentativeTradeParty",
            ram + "ProductEndUserTradeParty", ram + "ApplicableTradeDeliveryTerms", ram + "QuotationReferencedDocument",
            ram + "BuyerAgentTradeParty", ram + "UltimateCustomerOrderReferencedDocument" };
        var extraSourceFields = cii && root.Elements(ciiNs + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeAgreement")
            .Elements().Any(element => extraCiiFields.Contains(element.Name));
        var extraFacts = referenceContext?.AdditionalCiiAgreementFieldsByInvoice is { } suppliedExtra
            ? new Dictionary<string, bool>(suppliedExtra, StringComparer.Ordinal) : null;
        if (extraFacts is not null && (!cii || !multi || extraFacts.Count != viewIds.Count ||
            extraFacts.Keys.Any(key => !viewIds.Contains(key)) || !extraSourceFields))
            throw new InvalidDataException("Additional CII agreement allocations do not match the captured multi-seller invoice.");
        if (multi && extraSourceFields && extraFacts is null)
            throw new InvalidDataException("Additional CII agreement fields require source-bound allocation for every group.");
        var extraSettlementFields = new HashSet<XName> { ram + "InvoiceIssuerReference", ram + "InvoicerTradeParty",
            ram + "InvoiceeTradeParty", ram + "PayerTradeParty", ram + "TaxApplicableTradeCurrencyExchange" };
        var extraSettlementPresent = cii && root.Elements(ciiNs + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement")
            .Elements().Any(element => extraSettlementFields.Contains(element.Name));
        var extraSettlementFacts = referenceContext?.AdditionalCiiSettlementFieldsByInvoice is { } suppliedSettlement
            ? new Dictionary<string, bool>(suppliedSettlement, StringComparer.Ordinal) : null;
        if (extraSettlementFacts is not null && (!cii || !multi || extraSettlementFacts.Count != viewIds.Count ||
            extraSettlementFacts.Keys.Any(key => !viewIds.Contains(key)) || !extraSettlementPresent))
            throw new InvalidDataException("Additional CII settlement allocations do not match the captured multi-seller invoice.");
        if (multi && extraSettlementPresent && extraSettlementFacts is null)
            throw new InvalidDataException("Additional CII settlement fields require source-bound allocation for every group.");
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        var extraUblFields = new HashSet<XName> { cbc + "PricingCurrencyCode", cbc + "PaymentCurrencyCode", cbc + "PaymentAlternativeCurrencyCode",
            cbc + "AccountingCostCode", cac + "TaxExchangeRate", cac + "PricingExchangeRate", cac + "PaymentExchangeRate", cac + "PaymentAlternativeExchangeRate" };
        var extraUblPresent = !cii && root.Elements().Any(element => extraUblFields.Contains(element.Name));
        var extraUblFacts = referenceContext?.AdditionalUblHeaderFieldsByInvoice is { } suppliedUbl
            ? new Dictionary<string, bool>(suppliedUbl, StringComparer.Ordinal) : null;
        if (extraUblFacts is not null && (cii || !multi || extraUblFacts.Count != viewIds.Count ||
            extraUblFacts.Keys.Any(key => !viewIds.Contains(key)) || !extraUblPresent))
            throw new InvalidDataException("Additional UBL header allocations do not match the captured multi-seller invoice.");
        if (multi && extraUblPresent && extraUblFacts is null)
            throw new InvalidDataException("Additional UBL header fields require source-bound allocation for every group.");
        var extraUblPartyFields = new HashSet<XName> { cbc + "ProfileExecutionID", cac + "StatementDocumentReference", cac + "BuyerCustomerParty",
            cac + "SellerSupplierParty", cac + "DeliveryTerms" };
        var extraUblPartyPresent = !cii && root.Elements().Any(element => extraUblPartyFields.Contains(element.Name));
        var extraUblPartyFacts = referenceContext?.AdditionalUblPartyFieldsByInvoice is { } suppliedUblParty
            ? new Dictionary<string, bool>(suppliedUblParty, StringComparer.Ordinal) : null;
        if (extraUblPartyFacts is not null && (cii || !multi || extraUblPartyFacts.Count != viewIds.Count ||
            extraUblPartyFacts.Keys.Any(key => !viewIds.Contains(key)) || !extraUblPartyPresent))
            throw new InvalidDataException("Additional UBL party allocations do not match the captured multi-seller invoice.");
        if (multi && extraUblPartyPresent && extraUblPartyFacts is null)
            throw new InvalidDataException("Additional UBL party fields require source-bound allocation for every group.");
        var ublPeriodsPresent = !cii && root.Elements(cac + "InvoicePeriod").Any();
        var ublPeriodFacts = referenceContext?.UblInvoicePeriodsByInvoice is { } suppliedUblPeriods
            ? new Dictionary<string, bool>(suppliedUblPeriods, StringComparer.Ordinal) : null;
        if (ublPeriodFacts is not null && (cii || !multi || ublPeriodFacts.Count != viewIds.Count ||
            ublPeriodFacts.Keys.Any(key => !viewIds.Contains(key)) || !ublPeriodsPresent))
            throw new InvalidDataException("UBL invoice period allocations do not match the captured multi-seller invoice.");
        if (multi && ublPeriodsPresent && ublPeriodFacts is null)
            throw new InvalidDataException("UBL invoice periods require source-bound allocation for every group.");
        var ciiPeriodPresent = cii && root.Elements(ciiNs + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement")
            .Elements(ram + "BillingSpecifiedPeriod").Any();
        var ciiPeriodFacts = referenceContext?.CiiBillingPeriodByInvoice is { } suppliedCiiPeriod
            ? new Dictionary<string, bool>(suppliedCiiPeriod, StringComparer.Ordinal) : null;
        if (ciiPeriodFacts is not null && (!cii || !multi || ciiPeriodFacts.Count != viewIds.Count ||
            ciiPeriodFacts.Keys.Any(key => !viewIds.Contains(key)) || !ciiPeriodPresent))
            throw new InvalidDataException("CII billing period allocations do not match the captured multi-seller invoice.");
        if (multi && ciiPeriodPresent && ciiPeriodFacts is null)
            throw new InvalidDataException("The CII billing period requires source-bound allocation for every group.");
        var allocation = ReadPrincipalAdjustments(root, views, cii);
        var output = new List<FrenchGroupedUnitInvoice15>(views.Count);
        foreach (var view in views)
        {
            var principal = allocation is not null && allocation.InvoiceId == view.InvoiceId;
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
                    LineNote: line.Notes.FirstOrDefault()?.Content, PeriodStart: line.BillingPeriodStart, PeriodEnd: line.BillingPeriodEnd)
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
                Totals = new InvoiceTotals(view.NetAmount,
                    principal ? checked(view.NetAmount - allocation!.Allowances + allocation.Charges) : view.NetAmount,
                    view.VatAmount, view.GrossAmount, principal ? allocation!.Allowances : null, principal ? allocation!.Charges : null,
                    view.UnitInvoicePrepaidAmount, null, view.UnitInvoicePayableAmount),
                Note = notes.FirstOrDefault()?.Content, NoteSubjectCode = notes.FirstOrDefault()?.SubjectCode,
                AdditionalNotes = notes.Skip(1).Select(note => note.Content).ToArray(), AdditionalNoteSubjectCodes = notes.Skip(1).Select(note => note.SubjectCode).ToArray()
            };
            var xml = InvoiceXml.Write(document);
            var selectedSource = selectionsByInvoice[view.InvoiceId];
            var sharedSource = snapshot;
            var lineSource = selectedSource.Xml;
            inverseLineFacts.TryGetValue(view.InvoiceId, out var lineFacts);
            bool? headerFact = inverseHeaderFacts.TryGetValue(view.InvoiceId, out var includeHeader) ? includeHeader : null;
            bool? paymentFact = inversePaymentFacts.TryGetValue(view.InvoiceId, out var includePayment) ? includePayment : null;
            if (fineFacts.TryGetValue(view.InvoiceId, out var fieldFacts))
            {
                var selected = FrenchGroupedInverseFieldSelection15.Select(snapshot, selectedSource.Xml, cii, fieldFacts, limits);
                sharedSource = selected.SharedSource;
                lineSource = selected.LineSource;
                lineFacts = selected.LineDecisions;
                headerFact = true;
                paymentFact = true;
            }
            if (groupLineFacts.TryGetValue(view.InvoiceId, out var groupFacts))
                lineSource = FrenchGroupedInverseFieldSelection15.Select(snapshot, selectedSource.Xml, cii, groupFacts, limits, lineOnly: true).LineSource;
            xml = RestoreInvariantHeaderFields(xml, snapshot, cii, limits);
            xml = RestoreGroupParties(xml, snapshot, view, multi, cii, limits);
            xml = RestoreSharedHeaderReferences(xml, sharedSource, view, multi, cii, limits, headerFact);
            if (!cii)
                xml = RestoreUblHeaderPeriods(xml, sharedSource, multi ? ublPeriodFacts?.GetValueOrDefault(view.InvoiceId) == true :
                    SourceInvoiceId(root, false) == view.InvoiceId || headerFact == true, limits);
            if (cii && (!multi || extraFacts?.GetValueOrDefault(view.InvoiceId) == true))
                xml = RestoreAdditionalCiiAgreementFields(xml, sharedSource, view, multi, headerFact, limits);
            if (referenceAllocation.SelectedByInvoice.TryGetValue(view.InvoiceId, out var selectedReferences) && selectedReferences.Count != 0)
                xml = RestoreApplicableHeaderReference(xml, snapshot, cii, limits, selectedReferences);
            xml = RestoreSelectedLineFields(xml, lineSource, !multi && view.InvoiceId != SourceInvoiceId(root, cii), cii, limits, lineFacts);
            xml = RestoreSelectedTaxBreakdowns(xml, selectedSource.Xml, view, !multi && view.InvoiceId != SourceInvoiceId(root, cii), cii, limits);
            xml = RestoreSellerTaxRepresentative(xml, snapshot, cii, view.Seller, limits);
            xml = RestoreSharedPaymentFields(xml, sharedSource, view, multi, cii, limits, paymentFact);
            if (cii)
                xml = RestoreCiiHeaderPeriod(xml, sharedSource, multi ? ciiPeriodFacts?.GetValueOrDefault(view.InvoiceId) == true :
                    SourceInvoiceId(root, true) == view.InvoiceId || paymentFact == true, limits);
            if (!cii && (!multi || extraUblFacts?.GetValueOrDefault(view.InvoiceId) == true))
                xml = RestoreAdditionalUblHeaderFields(xml, sharedSource, view, multi, headerFact, limits);
            if (!cii && (!multi || extraUblPartyFacts?.GetValueOrDefault(view.InvoiceId) == true))
                xml = RestoreAdditionalUblPartyFields(xml, sharedSource, view, multi, headerFact, limits);
            if (cii && (!multi || extraSettlementFacts?.GetValueOrDefault(view.InvoiceId) == true))
                xml = RestoreAdditionalCiiSettlementFields(xml, sharedSource, view, multi, paymentFact, limits);
            if (principal) xml = RestorePrincipalAdjustments(xml, allocation!.Elements, cii, limits);
            if (xml.Length > limits.MaxBytes) throw new InvalidDataException("The selected unit invoice exceeds its output limit.");
            if (schema is not null)
            {
                var result = schema.CheckInvoice(xml, limits);
                if (!result.Complete || !result.SchemaConformant) throw new InvalidDataException("The selected schema rejected a unit invoice.");
            }
            output.Add(new(view.InvoiceId, sourceHash, xml) { SelectedSchemaChecked = schema is not null, SchemaDescriptorSha256 = schema?.DescriptorSha256,
                GroupGrossEvidenceSha256 = view.GroupGrossEvidenceSha256 });
        }
        return output.AsReadOnly();
    }

    private static string SourceInvoiceId(XElement root, bool cii)
    {
        XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var ids = cii ? root.Elements(rsm + "ExchangedDocument").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "ID").Take(2).ToArray();
        if (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value)) throw new InvalidDataException("The source invoice identity is ambiguous.");
        return ids[0].Value;
    }

    // Copy a source header prior reference only when caller-authenticated applicability is explicit.
    private static byte[] RestoreApplicableHeaderReference(byte[] generated, byte[] source, bool cii, XmlInputLimits limits, IReadOnlyList<int> selectedReferences)
    {
        XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        var original = FrenchBoundedXml.Load(source);
        var target = FrenchBoundedXml.Load(generated);
        var sourceContainer = cii ? original.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement").Single() : original;
        var targetContainer = cii ? target.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement").Single() : target;
        var name = cii ? ram + "InvoiceReferencedDocument" : cac + "BillingReference";
        var references = sourceContainer.Elements(name).Take(10001).ToArray();
        if (references.Length is 0 or > 10000 || selectedReferences.Any(index => index < 0 || index >= references.Length))
            throw new InvalidDataException("Applicable header prior references are missing or exceed the limit.");
        if (cii)
        {
            var following = new HashSet<string>(StringComparer.Ordinal) { "ProFormaInvoiceReferencedDocument", "LetterOfCreditReferencedDocument", "FactoringAgreementReferencedDocument", "FactoringListReferencedDocument", "PayableSpecifiedTradeAccountingAccount", "ReceivableSpecifiedTradeAccountingAccount", "PurchaseSpecifiedTradeAccountingAccount", "SalesSpecifiedTradeAccountingAccount", "SpecifiedTradeSettlementFinancialCard", "SpecifiedAdvancePayment", "UltimatePayeeTradeParty" };
            var next = targetContainer.Elements().FirstOrDefault(element => element.Name.Namespace == ram && following.Contains(element.Name.LocalName));
            foreach (var index in selectedReferences) if (next is null) targetContainer.Add(new XElement(references[index])); else next.AddBeforeSelf(new XElement(references[index]));
        }
        else
        {
            var following = new HashSet<string>(StringComparer.Ordinal) { "DespatchDocumentReference", "ReceiptDocumentReference", "OriginatorDocumentReference", "ContractDocumentReference", "AdditionalDocumentReference", "ProjectReference", "Signature", "AccountingSupplierParty", "AccountingCustomerParty", "PayeeParty", "TaxRepresentativeParty", "Delivery", "PaymentMeans", "TaxTotal", "LegalMonetaryTotal", "InvoiceLine", "CreditNoteLine" };
            var next = target.Elements().FirstOrDefault(element => element.Name.Namespace == cac && following.Contains(element.Name.LocalName));
            if (next is null) throw new InvalidDataException("No unambiguous UBL reference insertion point exists.");
            foreach (var index in selectedReferences) next.AddBeforeSelf(new XElement(references[index]));
        }
        return FrenchReporting15DocumentBuilder.SerializeBounded(target, limits);
    }

    // Invoice date, source profile, test marker and currencies are invariant across source groups.
    private static byte[] RestoreInvariantHeaderFields(byte[] generated, byte[] source, bool cii, XmlInputLimits limits)
    {
        XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var original = FrenchBoundedXml.Load(source);
        var target = FrenchBoundedXml.Load(generated);
        void ReplaceOne(XElement from, XElement to, XName name)
        {
            var old = from.Elements(name).Take(2).ToArray();
            var current = to.Elements(name).Take(2).ToArray();
            if (old.Length > 1 || current.Length > 1 || (old.Length == 1 && current.Length == 0))
                throw new InvalidDataException("A shared source header field cannot be preserved unambiguously.");
            if (old.Length == 1) current[0].ReplaceWith(new XElement(old[0]));
            else if (current.Length == 1) current[0].Remove();
        }
        if (cii)
        {
            var sourceContext = original.Elements(rsm + "ExchangedDocumentContext").Single();
            var targetContext = target.Elements(rsm + "ExchangedDocumentContext").Single();
            ReplaceOne(sourceContext, targetContext, ram + "GuidelineSpecifiedDocumentContextParameter");
            var tests = sourceContext.Elements(ram + "TestIndicator").Take(2).ToArray();
            if (tests.Length > 1) throw new InvalidDataException("The source test indicator is ambiguous.");
            targetContext.Elements(ram + "TestIndicator").Remove();
            if (tests.Length == 1) targetContext.AddFirst(new XElement(tests[0]));
            ReplaceOne(original.Elements(rsm + "ExchangedDocument").Single(), target.Elements(rsm + "ExchangedDocument").Single(), ram + "IssueDateTime");
        }
        else
        {
            foreach (var name in new[] { cbc + "CustomizationID", cbc + "IssueDate", cbc + "DocumentCurrencyCode", cbc + "TaxCurrencyCode" })
                ReplaceOne(original, target, name);
            // Issue time belongs to the captured issue date and is shared by all derived units.
            var issueTimes = original.Elements(cbc + "IssueTime").Take(2).ToArray();
            if (issueTimes.Length > 1 || issueTimes.Any(field => field.HasElements))
                throw new InvalidDataException("The source issue time is ambiguous.");
            target.Elements(cbc + "IssueTime").Remove();
            if (issueTimes.Length == 1)
            {
                var issueDate = target.Elements(cbc + "IssueDate").SingleOrDefault()
                    ?? throw new InvalidDataException("The generated invoice issue date is missing.");
                issueDate.AddAfterSelf(new XElement(issueTimes[0]));
            }
            var taxDates = original.Elements(cbc + "TaxPointDate").Take(2).ToArray();
            if (taxDates.Length > 1 || taxDates.Any(field => field.HasElements))
                throw new InvalidDataException("The source tax point date is ambiguous.");
            target.Elements(cbc + "TaxPointDate").Remove();
            if (taxDates.Length == 1)
            {
                var currency = target.Elements(cbc + "DocumentCurrencyCode").SingleOrDefault()
                    ?? throw new InvalidDataException("The generated invoice currency is missing.");
                currency.AddBeforeSelf(new XElement(taxDates[0]));
            }
        }
        return FrenchReporting15DocumentBuilder.SerializeBounded(target, limits);
    }

    // Copy shared header references for multi-seller and the non-inverted bidirectional unit.
    private static byte[] RestoreSharedHeaderReferences(byte[] generated, byte[] source, FrenchReportingView15 view, bool multi, bool cii, XmlInputLimits limits,
        bool? inverseApply)
    {
        XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var original = FrenchBoundedXml.Load(source);
        var sourceIds = cii ? original.Elements(rsm + "ExchangedDocument").Elements(ram + "ID").Take(2).ToArray() : original.Elements(cbc + "ID").Take(2).ToArray();
        if (sourceIds.Length != 1 || sourceIds[0].HasElements || string.IsNullOrWhiteSpace(sourceIds[0].Value)) throw new InvalidDataException("The source invoice identity is ambiguous.");
        var inverse = !multi && sourceIds[0].Value != view.InvoiceId;
        if (inverse)
        {
            bool hasFields;
            if (cii)
            {
                var transaction = original.Elements(rsm + "SupplyChainTradeTransaction").Single();
                var agreement = transaction.Elements(ram + "ApplicableHeaderTradeAgreement").Single();
                var names = new HashSet<XName> { ram + "BuyerReference", ram + "SellerOrderReferencedDocument", ram + "BuyerOrderReferencedDocument", ram + "ContractReferencedDocument", ram + "AdditionalReferencedDocument", ram + "SpecifiedProcuringProject", ram + "SalesAgentTradeParty", ram + "BuyerTaxRepresentativeTradeParty", ram + "ProductEndUserTradeParty", ram + "ApplicableTradeDeliveryTerms", ram + "QuotationReferencedDocument", ram + "BuyerAgentTradeParty", ram + "UltimateCustomerOrderReferencedDocument" };
                var document = original.Elements(rsm + "ExchangedDocument").Single();
                hasFields = document.Elements().Any(element => element.Name == ram + "IncludedNote" || element.Name == ram + "CopyIndicator") ||
                    agreement.Elements().Any(element => names.Contains(element.Name)) ||
                    transaction.Elements(ram + "ApplicableHeaderTradeDelivery").Any(element => element.HasElements || element.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration));
            }
            else
            {
                var names = new HashSet<XName> { cbc + "Note", cbc + "AccountingCost", cbc + "BuyerReference", cbc + "CopyIndicator", cac + "InvoicePeriod", cbc + "ProfileExecutionID", cac + "StatementDocumentReference", cac + "BuyerCustomerParty", cac + "SellerSupplierParty", cac + "DeliveryTerms", cbc + "PricingCurrencyCode", cbc + "PaymentCurrencyCode", cbc + "PaymentAlternativeCurrencyCode", cbc + "AccountingCostCode", cac + "TaxExchangeRate", cac + "PricingExchangeRate", cac + "PaymentExchangeRate", cac + "PaymentAlternativeExchangeRate", cac + "Delivery", cac + "OrderReference", cac + "DespatchDocumentReference", cac + "ReceiptDocumentReference", cac + "OriginatorDocumentReference", cac + "ContractDocumentReference", cac + "AdditionalDocumentReference", cac + "ProjectReference" };
                hasFields = original.Elements().Any(element => names.Contains(element.Name));
            }
            if (hasFields && inverseApply is null) throw new InvalidDataException("Inverse header fields require source-bound allocation.");
            if (inverseApply != true)
            {
                var excluded = FrenchBoundedXml.Load(generated);
                if (cii)
                {
                    var transaction = excluded.Elements(rsm + "SupplyChainTradeTransaction").Single();
                    excluded.Elements(rsm + "ExchangedDocument").Elements().Where(element => element.Name == ram + "IncludedNote" || element.Name == ram + "CopyIndicator").Remove();
                    transaction.Elements(ram + "ApplicableHeaderTradeAgreement").Elements(ram + "ContractReferencedDocument").Remove();
                    var delivery = transaction.Elements(ram + "ApplicableHeaderTradeDelivery").SingleOrDefault();
                    delivery?.RemoveNodes();
                }
                else
                {
                    excluded.Elements(cac + "ContractDocumentReference").Remove();
                    excluded.Elements(cac + "Delivery").Remove();
                    excluded.Elements().Where(element => element.Name == cbc + "Note" || element.Name == cbc + "CopyIndicator").Remove();
                }
                return FrenchReporting15DocumentBuilder.SerializeBounded(excluded, limits);
            }
        }
        var target = FrenchBoundedXml.Load(generated);
        // Header note mapping for a unit invoice preserves the captured source;
        // flow 1 note transformations apply later, when the unit is extracted.
        var noteParentSource = cii ? original.Elements(rsm + "ExchangedDocument").Single() : original;
        var noteParentTarget = cii ? target.Elements(rsm + "ExchangedDocument").Single() : target;
        var noteName = cii ? ram + "IncludedNote" : cbc + "Note";
        var originalNotes = noteParentSource.Elements(noteName).ToArray();
        var mappedNotes = noteParentTarget.Elements(noteName).ToArray();
        if (originalNotes.Length != 0 && mappedNotes.Length == 0) throw new InvalidDataException("Source notes cannot be placed unambiguously.");
        foreach (var note in originalNotes) mappedNotes[0].AddBeforeSelf(new XElement(note));
        foreach (var note in mappedNotes) note.Remove();
        if (cii)
        {
            var sourceContext = original.Elements(rsm + "ExchangedDocumentContext").Single();
            var targetContext = target.Elements(rsm + "ExchangedDocumentContext").Single();
            var tests = sourceContext.Elements(ram + "TestIndicator").Take(2).ToArray();
            var copies = noteParentSource.Elements(ram + "CopyIndicator").Take(2).ToArray();
            if (tests.Length > 1 || copies.Length > 1) throw new InvalidDataException("A source document indicator is ambiguous.");
            targetContext.Elements(ram + "TestIndicator").Remove();
            if (tests.Length == 1) targetContext.AddFirst(new XElement(tests[0]));
            noteParentTarget.Elements(ram + "CopyIndicator").Remove();
            if (copies.Length == 1)
            {
                var before = noteParentTarget.Element(ram + "IncludedNote");
                if (before is null) noteParentTarget.Add(new XElement(copies[0])); else before.AddBeforeSelf(new XElement(copies[0]));
            }
            var sourceDeliveries = original.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeDelivery").Take(2).ToArray();
            var targetTransactions = target.Elements(rsm + "SupplyChainTradeTransaction").Take(2).ToArray();
            if (sourceDeliveries.Length > 1 || targetTransactions.Length != 1) throw new InvalidDataException("The shared header delivery is ambiguous.");
            if (sourceDeliveries.Length == 1)
            {
                var targetDelivery = targetTransactions[0].Elements(ram + "ApplicableHeaderTradeDelivery").Take(2).ToArray();
                if (targetDelivery.Length != 1) throw new InvalidDataException("The generated header delivery is ambiguous.");
                targetDelivery[0].ReplaceWith(new XElement(sourceDeliveries[0]));
            }
            var from = original.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeAgreement").Single();
            var to = target.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeAgreement").Single();
            var buyerReference = from.Elements(ram + "BuyerReference").Take(2).ToArray();
            if (buyerReference.Length > 1) throw new InvalidDataException("The source buyer reference is ambiguous.");
            to.Elements(ram + "BuyerReference").Remove();
            if (buyerReference.Length == 1) to.AddFirst(new XElement(buyerReference[0]));
            var names = new HashSet<XName> { ram + "SellerOrderReferencedDocument", ram + "BuyerOrderReferencedDocument", ram + "ContractReferencedDocument", ram + "AdditionalReferencedDocument", ram + "SpecifiedProcuringProject" };
            var references = from.Elements().Where(e => names.Contains(e.Name)).ToArray();
            to.Elements().Where(e => names.Contains(e.Name)).Remove();
            foreach (var reference in references) to.Add(new XElement(reference));
        }
        else
        {
            // BT-19 is shared for these non-inverted units.
            foreach (var name in new[] { cbc + "AccountingCost" })
            {
                var fields = original.Elements(name).Take(2).ToArray();
                if (fields.Length > 1 || fields.Any(field => field.HasElements)) throw new InvalidDataException("A shared source header field is ambiguous.");
                target.Elements(name).Remove();
                if (fields.Length == 0) continue;
                var following = new HashSet<XName> { cbc + "BuyerReference" };
                var next = target.Elements().FirstOrDefault(element => following.Contains(element.Name) || element.Name.Namespace == cac);
                if (next is null) target.Add(new XElement(fields[0])); else next.AddBeforeSelf(new XElement(fields[0]));
            }
            var copies = original.Elements(cbc + "CopyIndicator").Take(2).ToArray();
            if (copies.Length > 1) throw new InvalidDataException("The source copy indicator is ambiguous.");
            target.Elements(cbc + "CopyIndicator").Remove();
            if (copies.Length == 1) target.Elements(cbc + "ID").Single().AddAfterSelf(new XElement(copies[0]));
            var sourceDeliveries = original.Elements(cac + "Delivery").Take(2).ToArray();
            if (sourceDeliveries.Length > 1) throw new InvalidDataException("The shared header delivery is ambiguous.");
            if (sourceDeliveries.Length == 0) target.Elements(cac + "Delivery").Remove();
            if (sourceDeliveries.Length == 1)
            {
                var targetDeliveries = target.Elements(cac + "Delivery").Take(2).ToArray();
                if (targetDeliveries.Length > 1) throw new InvalidDataException("The generated header delivery is ambiguous.");
                if (targetDeliveries.Length == 1) targetDeliveries[0].ReplaceWith(new XElement(sourceDeliveries[0]));
                else
                {
                    var before = target.Elements().FirstOrDefault(e => e.Name == cac + "PaymentMeans" || e.Name == cac + "PaymentTerms" || e.Name == cac + "AllowanceCharge" || e.Name == cac + "TaxTotal" || e.Name == cac + "LegalMonetaryTotal" || e.Name == cac + "InvoiceLine" || e.Name == cac + "CreditNoteLine");
                    if (before is null) target.Add(new XElement(sourceDeliveries[0])); else before.AddBeforeSelf(new XElement(sourceDeliveries[0]));
                }
            }
            var buyerReference = original.Elements(cbc + "BuyerReference").Take(2).ToArray();
            if (buyerReference.Length > 1) throw new InvalidDataException("The source buyer reference is ambiguous.");
            target.Elements(cbc + "BuyerReference").Remove();
            if (buyerReference.Length == 1)
            {
                var before = target.Elements().FirstOrDefault(e => e.Name.Namespace == cac);
                if (before is null) target.Add(new XElement(buyerReference[0])); else before.AddBeforeSelf(new XElement(buyerReference[0]));
            }
            var names = new HashSet<XName> { cac + "OrderReference", cac + "DespatchDocumentReference", cac + "ReceiptDocumentReference", cac + "OriginatorDocumentReference", cac + "ContractDocumentReference", cac + "AdditionalDocumentReference", cac + "ProjectReference" };
            var references = original.Elements().Where(e => names.Contains(e.Name)).ToArray();
            target.Elements().Where(e => names.Contains(e.Name)).Remove();
            var anchor = target.Elements(cac + "AccountingSupplierParty").Single();
            foreach (var reference in references)
            {
                var before = reference.Name == cac + "OrderReference" ? target.Elements(cac + "BillingReference").FirstOrDefault() ?? anchor : anchor;
                before.AddBeforeSelf(new XElement(reference));
            }
        }
        return FrenchReporting15DocumentBuilder.SerializeBounded(target, limits);
    }

    // These optional EXTENDED agreement fields are copied only for an allocated group.
    private static byte[] RestoreAdditionalCiiAgreementFields(byte[] generated, byte[] source, FrenchReportingView15 view,
        bool multi, bool? inverseApply, XmlInputLimits limits)
    {
        XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        var original = FrenchBoundedXml.Load(source);
        var target = FrenchBoundedXml.Load(generated);
        var inverse = !multi && SourceInvoiceId(original, true) != view.InvoiceId;
        if (inverse && inverseApply != true) return generated;
        var from = original.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeAgreement").Single();
        var to = target.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeAgreement").Single();
        var order = new[] { "BuyerReference", "SellerTradeParty", "BuyerTradeParty", "SalesAgentTradeParty", "BuyerTaxRepresentativeTradeParty",
            "SellerTaxRepresentativeTradeParty", "ProductEndUserTradeParty", "ApplicableTradeDeliveryTerms", "SellerOrderReferencedDocument",
            "BuyerOrderReferencedDocument", "QuotationReferencedDocument", "ContractReferencedDocument", "AdditionalReferencedDocument",
            "BuyerAgentTradeParty", "SpecifiedProcuringProject", "UltimateCustomerOrderReferencedDocument" };
        var names = new HashSet<XName> { ram + "SalesAgentTradeParty", ram + "BuyerTaxRepresentativeTradeParty", ram + "ProductEndUserTradeParty",
            ram + "ApplicableTradeDeliveryTerms", ram + "QuotationReferencedDocument", ram + "BuyerAgentTradeParty", ram + "UltimateCustomerOrderReferencedDocument" };
        foreach (var name in names)
        {
            var fields = from.Elements(name).ToArray();
            if (name != ram + "UltimateCustomerOrderReferencedDocument" && fields.Length > 1)
                throw new InvalidDataException("An additional CII agreement field is ambiguous.");
            to.Elements(name).Remove();
            var index = Array.IndexOf(order, name.LocalName);
            var before = to.Elements().FirstOrDefault(element => element.Name.Namespace == ram && Array.IndexOf(order, element.Name.LocalName) > index);
            foreach (var field in fields) if (before is null) to.Add(new XElement(field)); else before.AddBeforeSelf(new XElement(field));
        }
        return FrenchReporting15DocumentBuilder.SerializeBounded(target, limits);
    }

    // Preserve source party data rather than rebuilding the selected identity subset.
    private static byte[] RestoreGroupParties(byte[] generated, byte[] source, FrenchReportingView15 view, bool multi, bool cii, XmlInputLimits limits)
    {
        XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var original = FrenchBoundedXml.Load(source);
        var target = FrenchBoundedXml.Load(generated);
        var sourceAgreement = cii ? original.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeAgreement").Single() : null;
        var targetAgreement = cii ? target.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeAgreement").Single() : null;
        var sourceSeller = cii ? sourceAgreement!.Elements(ram + "SellerTradeParty").Single() : original.Elements(cac + "AccountingSupplierParty").Elements(cac + "Party").Single();
        var sourceBuyer = cii ? sourceAgreement!.Elements(ram + "BuyerTradeParty").Single() : original.Elements(cac + "AccountingCustomerParty").Elements(cac + "Party").Single();
        var sourceIds = cii ? original.Elements(rsm + "ExchangedDocument").Elements(ram + "ID").Take(2).ToArray() : original.Elements(cbc + "ID").Take(2).ToArray();
        if (sourceIds.Length != 1 || sourceIds[0].HasElements || string.IsNullOrWhiteSpace(sourceIds[0].Value)) throw new InvalidDataException("The source invoice identity is ambiguous.");
        var inverse = !multi && sourceIds[0].Value != view.InvoiceId;
        XElement seller;
        XElement buyer = inverse ? sourceSeller : sourceBuyer;
        if (multi)
        {
            var mapped = French15ExtendedReader.Read(source).Lines;
            var raw = cii ? original.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "IncludedSupplyChainTradeLineItem").ToArray() :
                original.Elements(original.Name.LocalName == "Invoice" ? cac + "InvoiceLine" : cac + "CreditNoteLine").ToArray();
            if (mapped.Count != raw.Length) throw new InvalidDataException("The source group lines are ambiguous.");
            var matches = Enumerable.Range(0, raw.Length).Where(i => mapped[i].LineSubtype == "GROUP" && string.IsNullOrWhiteSpace(mapped[i].ParentLineId) &&
                mapped[i].AflReferenceIds.Count == 1 && mapped[i].AflReferenceIds[0] == view.InvoiceId).Take(2).ToArray();
            if (matches.Length != 1) throw new InvalidDataException("The unit seller cannot be bound to one source group.");
            var parties = cii ? raw[matches[0]].Elements(ram + "SpecifiedLineTradeAgreement").Elements(ram + "ItemSellerTradeParty").Take(2).ToArray() :
                raw[matches[0]].Elements(cac + "Item").Elements(cac + "ManufacturerParty").Take(2).ToArray();
            if (parties.Length != 1) throw new InvalidDataException("The group seller party is ambiguous.");
            seller = parties[0];
        }
        else seller = inverse ? sourceBuyer : sourceSeller;
        if (cii)
        {
            targetAgreement!.Elements(ram + "SellerTradeParty").Single().ReplaceWith(new XElement(ram + "SellerTradeParty", seller.Attributes(), seller.Nodes()));
            targetAgreement.Elements(ram + "BuyerTradeParty").Single().ReplaceWith(new XElement(ram + "BuyerTradeParty", buyer.Attributes(), buyer.Nodes()));
        }
        else
        {
            var sellerWrapper = target.Elements(cac + "AccountingSupplierParty").Single();
            var buyerWrapper = target.Elements(cac + "AccountingCustomerParty").Single();
            sellerWrapper.Elements(cac + "Party").Single().ReplaceWith(new XElement(cac + "Party", seller.Attributes(), seller.Nodes()));
            buyerWrapper.Elements(cac + "Party").Single().ReplaceWith(new XElement(cac + "Party", buyer.Attributes(), buyer.Nodes()));
        }
        return FrenchReporting15DocumentBuilder.SerializeBounded(target, limits);
    }

    private sealed record PrincipalAdjustments(string InvoiceId, decimal Allowances, decimal Charges, XElement[] Elements);

    private static PrincipalAdjustments? ReadPrincipalAdjustments(XElement source, IReadOnlyList<FrenchReportingView15> views, bool cii)
    {
        XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var transaction = cii ? source.Elements(rsm + "SupplyChainTradeTransaction").Single() : null;
        var settlement = cii ? transaction!.Elements(ram + "ApplicableHeaderTradeSettlement").Single() : null;
        var adjustments = cii ? settlement!.Elements(ram + "SpecifiedTradeAllowanceCharge").Take(10001).ToArray() : source.Elements(cac + "AllowanceCharge").Take(10001).ToArray();
        if (adjustments.Length == 0) return null;
        if (adjustments.Length > 10000) throw new InvalidDataException("Too many document adjustments.");
        var ids = cii ? source.Elements(rsm + "ExchangedDocument").Elements(ram + "ID").Take(2).ToArray() : source.Elements(cbc + "ID").Take(2).ToArray();
        var sellers = cii ? transaction!.Elements(ram + "ApplicableHeaderTradeAgreement").Elements(ram + "SellerTradeParty").Elements(ram + "SpecifiedLegalOrganization").Elements(ram + "ID").Take(2).ToArray() :
            source.Elements(cac + "AccountingSupplierParty").Elements(cac + "Party").Elements(cac + "PartyLegalEntity").Elements(cbc + "CompanyID").Take(2).ToArray();
        if (ids.Length != 1 || sellers.Length != 1 || ids[0].HasElements || sellers[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value) || string.IsNullOrWhiteSpace(sellers[0].Value))
            throw new InvalidDataException("The principal invoice or seller identity is ambiguous.");
        var principal = views.Where(view => view.InvoiceId == ids[0].Value && view.Seller.Id == sellers[0].Value && view.Seller.IdScheme == (string?)sellers[0].Attribute("schemeID")).Take(2).ToArray();
        if (principal.Length != 1) throw new InvalidDataException("The document adjustments cannot be bound to one principal seller invoice.");
        decimal allowances = 0, charges = 0;
        foreach (var adjustment in adjustments)
        {
            var flags = cii ? adjustment.Elements(ram + "ChargeIndicator").Elements(udt + "Indicator").Take(2).ToArray() : adjustment.Elements(cbc + "ChargeIndicator").Take(2).ToArray();
            var amounts = adjustment.Elements(cii ? ram + "ActualAmount" : cbc + "Amount").Take(2).ToArray();
            if (flags.Length != 1 || flags[0].HasElements || flags[0].Value.Trim() is not ("true" or "false" or "1" or "0") ||
                amounts.Length != 1 || amounts[0].HasElements || !decimal.TryParse(amounts[0].Value, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
                    System.Globalization.CultureInfo.InvariantCulture, out var value) ||
                ((string?)amounts[0].Attribute("currencyID") is string currency && currency != principal[0].InvoiceCurrency))
                throw new InvalidDataException("A principal invoice adjustment is ambiguous or has another currency.");
            if (flags[0].Value.Trim() is "true" or "1") charges = checked(charges + value); else allowances = checked(allowances + value);
        }
        return new(principal[0].InvoiceId, allowances, charges, adjustments);
    }

    private static byte[] RestorePrincipalAdjustments(byte[] generated, XElement[] adjustments, bool cii, XmlInputLimits limits)
    {
        XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        var target = FrenchBoundedXml.Load(generated);
        var parent = cii ? target.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement").Single() : target;
        var before = cii ? parent.Elements().FirstOrDefault(e => e.Name == ram + "SpecifiedTradePaymentTerms" || e.Name == ram + "SpecifiedTradeSettlementHeaderMonetarySummation") :
            parent.Elements().FirstOrDefault(e => e.Name == cac + "TaxTotal" || e.Name == cac + "LegalMonetaryTotal" || e.Name == cac + "InvoiceLine" || e.Name == cac + "CreditNoteLine");
        foreach (var adjustment in adjustments)
            if (before is null) parent.Add(new XElement(adjustment)); else before.AddBeforeSelf(new XElement(adjustment));
        return FrenchReporting15DocumentBuilder.SerializeBounded(target, limits);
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
            var preceding = targetAgreement.Elements().LastOrDefault(element => element.Name == ram + "SalesAgentTradeParty" || element.Name == ram + "BuyerTaxRepresentativeTradeParty") ?? buyer;
            preceding.AddAfterSelf(new XElement(representatives[0]));
        }
        else
        {
            var before = target.Elements().FirstOrDefault(e => e.Name == cac + "Delivery" || e.Name == cac + "PaymentMeans" || e.Name == cac + "PaymentTerms" || e.Name == cac + "AllowanceCharge" || e.Name == cac + "TaxTotal" || e.Name == cac + "LegalMonetaryTotal" || e.Name == cac + "InvoiceLine" || e.Name == cac + "CreditNoteLine");
            if (before is null) target.Add(new XElement(representatives[0])); else before.AddBeforeSelf(new XElement(representatives[0]));
        }
        return FrenchReporting15DocumentBuilder.SerializeBounded(target, limits);
    }

    private static byte[] RestoreUblHeaderPeriods(byte[] generated, byte[] source, bool applies, XmlInputLimits limits)
    {
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        var original = FrenchBoundedXml.Load(source);
        var target = FrenchBoundedXml.Load(generated);
        target.Elements(cac + "InvoicePeriod").Remove();
        if (applies)
        {
            var before = target.Elements().FirstOrDefault(element => element.Name.Namespace == cac);
            foreach (var period in original.Elements(cac + "InvoicePeriod"))
                if (before is null) target.Add(new XElement(period)); else before.AddBeforeSelf(new XElement(period));
        }
        return FrenchReporting15DocumentBuilder.SerializeBounded(target, limits);
    }

    private static byte[] RestoreCiiHeaderPeriod(byte[] generated, byte[] source, bool applies, XmlInputLimits limits)
    {
        XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        var original = FrenchBoundedXml.Load(source);
        var target = FrenchBoundedXml.Load(generated);
        var from = original.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement").Single();
        var to = target.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement").Single();
        var periods = from.Elements(ram + "BillingSpecifiedPeriod").Take(2).ToArray();
        if (periods.Length > 1) throw new InvalidDataException("The source CII billing period is ambiguous.");
        to.Elements(ram + "BillingSpecifiedPeriod").Remove();
        if (applies && periods.Length == 1)
        {
            var before = to.Elements().FirstOrDefault(element => element.Name == ram + "SpecifiedTradeAllowanceCharge" ||
                element.Name == ram + "SpecifiedLogisticsServiceCharge" || element.Name == ram + "SpecifiedTradePaymentTerms" ||
                element.Name == ram + "SpecifiedTradeSettlementHeaderMonetarySummation" || element.Name == ram + "SpecifiedFinancialAdjustment" ||
                element.Name == ram + "InvoiceReferencedDocument" || element.Name == ram + "ReceivableSpecifiedTradeAccountingAccount" || element.Name == ram + "SpecifiedAdvancePayment");
            if (before is null) to.Add(new XElement(periods[0])); else before.AddBeforeSelf(new XElement(periods[0]));
        }
        return FrenchReporting15DocumentBuilder.SerializeBounded(target, limits);
    }

    // These optional UBL aggregates apply only where the caller allocated their original roles.
    private static byte[] RestoreAdditionalUblPartyFields(byte[] generated, byte[] source, FrenchReportingView15 view,
        bool multi, bool? inverseApply, XmlInputLimits limits)
    {
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        var original = FrenchBoundedXml.Load(source);
        if (!multi && SourceInvoiceId(original, false) != view.InvoiceId && inverseApply != true) return generated;
        var target = FrenchBoundedXml.Load(generated);
        var credit = target.Name.LocalName == "CreditNote";
        var names = new[] { cbc + "ProfileExecutionID", cac + "StatementDocumentReference", cac + "BuyerCustomerParty", cac + "SellerSupplierParty", cac + "DeliveryTerms" };
        foreach (var name in names)
        {
            var fields = original.Elements(name).ToArray();
            var repeated = name == cac + "StatementDocumentReference" || (credit && name == cac + "DeliveryTerms");
            if ((!repeated && fields.Length > 1) || (name == cbc + "ProfileExecutionID" && fields.Any(field => field.HasElements)))
                throw new InvalidDataException("An additional UBL party field is ambiguous.");
            target.Elements(name).Remove();
            var following = name == cbc + "ProfileExecutionID" ? new HashSet<XName> { cbc + "ID" } :
                name == cac + "StatementDocumentReference" ? (credit
                    ? new HashSet<XName> { cac + "OriginatorDocumentReference", cac + "Signature", cac + "AccountingSupplierParty" }
                    : new HashSet<XName> { cac + "OriginatorDocumentReference", cac + "ContractDocumentReference", cac + "AdditionalDocumentReference", cac + "ProjectReference", cac + "Signature", cac + "AccountingSupplierParty" }) :
                name == cac + "BuyerCustomerParty" ? new HashSet<XName> { cac + "SellerSupplierParty", cac + "TaxRepresentativeParty", cac + "Delivery", cac + "DeliveryTerms", cac + "PaymentMeans", cac + "PaymentTerms", cac + "AllowanceCharge", cac + "TaxTotal", cac + "LegalMonetaryTotal" } :
                name == cac + "SellerSupplierParty" ? new HashSet<XName> { cac + "TaxRepresentativeParty", cac + "Delivery", cac + "DeliveryTerms", cac + "PaymentMeans", cac + "PaymentTerms", cac + "AllowanceCharge", cac + "TaxTotal", cac + "LegalMonetaryTotal" } :
                new HashSet<XName> { cac + "PaymentMeans", cac + "PaymentTerms", cac + "PrepaidPayment", cac + "AllowanceCharge", cac + "TaxExchangeRate", cac + "PricingExchangeRate", cac + "PaymentExchangeRate", cac + "PaymentAlternativeExchangeRate", cac + "TaxTotal", cac + "LegalMonetaryTotal" };
            var before = target.Elements().FirstOrDefault(element => following.Contains(element.Name));
            foreach (var field in fields) if (before is null) target.Add(new XElement(field)); else before.AddBeforeSelf(new XElement(field));
        }
        return FrenchReporting15DocumentBuilder.SerializeBounded(target, limits);
    }

    // UBL invoice and credit-note schemas place exchange rates on opposite sides of allowances.
    private static byte[] RestoreAdditionalUblHeaderFields(byte[] generated, byte[] source, FrenchReportingView15 view,
        bool multi, bool? inverseApply, XmlInputLimits limits)
    {
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        var original = FrenchBoundedXml.Load(source);
        if (!multi && SourceInvoiceId(original, false) != view.InvoiceId && inverseApply != true) return generated;
        var target = FrenchBoundedXml.Load(generated);
        var scalars = new[] { cbc + "PricingCurrencyCode", cbc + "PaymentCurrencyCode", cbc + "PaymentAlternativeCurrencyCode", cbc + "AccountingCostCode" };
        var rates = new[] { cac + "TaxExchangeRate", cac + "PricingExchangeRate", cac + "PaymentExchangeRate", cac + "PaymentAlternativeExchangeRate" };
        foreach (var name in scalars.Concat(rates))
        {
            var fields = original.Elements(name).Take(2).ToArray();
            if (fields.Length > 1 || (scalars.Contains(name) && fields.Any(field => field.HasElements)))
                throw new InvalidDataException("An additional UBL header field is ambiguous.");
            target.Elements(name).Remove();
        }
        var scalarAnchor = target.Elements().FirstOrDefault(element => element.Name == cbc + "AccountingCost" || element.Name == cbc + "LineCountNumeric" ||
            element.Name == cbc + "BuyerReference" || element.Name.Namespace == cac);
        foreach (var field in scalars.SelectMany(name => original.Elements(name)))
            if (scalarAnchor is null) target.Add(new XElement(field)); else scalarAnchor.AddBeforeSelf(new XElement(field));
        var credit = target.Name.LocalName == "CreditNote";
        var rateAnchor = target.Elements().FirstOrDefault(element => element.Name == cac + "TaxTotal" || element.Name == cac + "WithholdingTaxTotal" ||
            element.Name == cac + "LegalMonetaryTotal" || element.Name == cac + "InvoiceLine" || element.Name == cac + "CreditNoteLine" ||
            (credit && element.Name == cac + "AllowanceCharge"));
        foreach (var field in rates.SelectMany(name => original.Elements(name)))
            if (rateAnchor is null) target.Add(new XElement(field)); else rateAnchor.AddBeforeSelf(new XElement(field));
        return FrenchReporting15DocumentBuilder.SerializeBounded(target, limits);
    }

    // Copy allocated EXTENDED settlement fields without changing their nested data.
    private static byte[] RestoreAdditionalCiiSettlementFields(byte[] generated, byte[] source, FrenchReportingView15 view,
        bool multi, bool? inverseApply, XmlInputLimits limits)
    {
        XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        var original = FrenchBoundedXml.Load(source);
        if (!multi && SourceInvoiceId(original, true) != view.InvoiceId && inverseApply != true) return generated;
        var target = FrenchBoundedXml.Load(generated);
        var from = original.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement").Single();
        var to = target.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement").Single();
        var order = new[] { "CreditorReferenceID", "PaymentReference", "TaxCurrencyCode", "InvoiceCurrencyCode", "InvoiceIssuerReference",
            "InvoicerTradeParty", "InvoiceeTradeParty", "PayeeTradeParty", "PayerTradeParty", "TaxApplicableTradeCurrencyExchange",
            "SpecifiedTradeSettlementPaymentMeans", "ApplicableTradeTax", "BillingSpecifiedPeriod", "SpecifiedTradeAllowanceCharge",
            "SpecifiedLogisticsServiceCharge", "SpecifiedTradePaymentTerms", "SpecifiedTradeSettlementHeaderMonetarySummation",
            "SpecifiedFinancialAdjustment", "InvoiceReferencedDocument", "ReceivableSpecifiedTradeAccountingAccount", "SpecifiedAdvancePayment" };
        var names = new[] { "InvoiceIssuerReference", "InvoicerTradeParty", "InvoiceeTradeParty", "PayerTradeParty", "TaxApplicableTradeCurrencyExchange" };
        foreach (var name in names)
        {
            var fields = from.Elements(ram + name).Take(2).ToArray();
            if (fields.Length > 1) throw new InvalidDataException("An additional CII settlement field is ambiguous.");
            to.Elements(ram + name).Remove();
            var index = Array.IndexOf(order, name);
            var before = to.Elements().FirstOrDefault(element => element.Name.Namespace == ram && Array.IndexOf(order, element.Name.LocalName) > index);
            foreach (var field in fields) if (before is null) to.Add(new XElement(field)); else before.AddBeforeSelf(new XElement(field));
        }
        return FrenchReporting15DocumentBuilder.SerializeBounded(target, limits);
    }

    // Preserve intermediary payment and payee fields when the source roles are not inverted.
    private static byte[] RestoreSharedPaymentFields(byte[] generated, byte[] source, FrenchReportingView15 view, bool multi, bool cii, XmlInputLimits limits,
        bool? inverseApply)
    {
        XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var original = FrenchBoundedXml.Load(source);
        if (!multi && SourceInvoiceId(original, cii) != view.InvoiceId)
        {
            var names = cii
                ? new HashSet<XName> { ram + "CreditorReferenceID", ram + "PaymentReference", ram + "PayeeTradeParty", ram + "SpecifiedTradeSettlementPaymentMeans", ram + "SpecifiedTradePaymentTerms", ram + "InvoiceIssuerReference", ram + "InvoicerTradeParty", ram + "InvoiceeTradeParty", ram + "PayerTradeParty", ram + "TaxApplicableTradeCurrencyExchange", ram + "BillingSpecifiedPeriod" }
                : new HashSet<XName> { cbc + "DueDate", cac + "PayeeParty", cac + "PaymentMeans", cac + "PaymentTerms" };
            var from = cii ? original.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement").Single() : original;
            if (from.Elements().Any(element => names.Contains(element.Name)) && inverseApply is null)
                throw new InvalidDataException("Inverse payment fields require source-bound allocation.");
            if (inverseApply != true)
            {
                var excluded = FrenchBoundedXml.Load(generated);
                var excludedContainer = cii ? excluded.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement").Single() : excluded;
                excludedContainer.Elements().Where(element => names.Contains(element.Name)).Remove();
                return FrenchReporting15DocumentBuilder.SerializeBounded(excluded, limits);
            }
        }
        var target = FrenchBoundedXml.Load(generated);
        if (cii)
        {
            var from = original.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement").Single();
            var to = target.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement").Single();
            foreach (var name in new[] { ram + "CreditorReferenceID", ram + "PaymentReference" })
            {
                var fields = from.Elements(name).Take(2).ToArray();
                if (fields.Length > 1 || fields.Any(field => field.HasElements)) throw new InvalidDataException("A shared payment reference is ambiguous.");
                to.Elements(name).Remove();
                if (fields.Length == 1)
                {
                    var before = name == ram + "CreditorReferenceID" ? to.Elements().FirstOrDefault() :
                        to.Elements().FirstOrDefault(element => element.Name != ram + "CreditorReferenceID");
                    if (before is null) to.Add(new XElement(fields[0])); else before.AddBeforeSelf(new XElement(fields[0]));
                }
            }
            var paymentNames = new HashSet<XName> { ram + "PayeeTradeParty", ram + "SpecifiedTradeSettlementPaymentMeans" };
            var payments = from.Elements().Where(element => paymentNames.Contains(element.Name)).ToArray();
            if (payments.Count(element => element.Name == ram + "PayeeTradeParty") > 1) throw new InvalidDataException("The source payee is ambiguous.");
            to.Elements().Where(element => paymentNames.Contains(element.Name)).Remove();
            var next = to.Elements().FirstOrDefault(element => element.Name == ram + "ApplicableTradeTax" || element.Name == ram + "BillingSpecifiedPeriod" || element.Name == ram + "SpecifiedTradeAllowanceCharge" || element.Name == ram + "SpecifiedTradePaymentTerms" || element.Name == ram + "SpecifiedTradeSettlementHeaderMonetarySummation");
            foreach (var payment in payments) if (next is null) to.Add(new XElement(payment)); else next.AddBeforeSelf(new XElement(payment));
            var terms = from.Elements(ram + "SpecifiedTradePaymentTerms").ToArray();
            to.Elements(ram + "SpecifiedTradePaymentTerms").Remove();
            if (terms.Length > 0)
            {
                var before = to.Element(ram + "SpecifiedTradeSettlementHeaderMonetarySummation");
                foreach (var term in terms)
                {
                    var copy = new XElement(term);
                    if (!multi && SourceInvoiceId(original, true) != view.InvoiceId)
                    {
                        foreach (var amount in copy.Descendants().Where(element => element.Name.LocalName.EndsWith("Amount", StringComparison.Ordinal)))
                        {
                            var supported = amount.Name == ram + "PartialPaymentAmount" || amount.Name == ram + "BasisAmount" ||
                                amount.Name == ram + "ActualPenaltyAmount" || amount.Name == ram + "ActualDiscountAmount";
                            if (!supported || amount.HasElements || !decimal.TryParse(amount.Value,
                                System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
                                System.Globalization.CultureInfo.InvariantCulture, out var value))
                                throw new InvalidDataException("An inverse payment term contains an unsupported or ambiguous amount.");
                            amount.Value = checked(-value).ToString(System.Globalization.CultureInfo.InvariantCulture);
                        }
                    }
                    if (before is null) to.Add(copy); else before.AddBeforeSelf(copy);
                }
            }
        }
        else
        {
            var dueDates = original.Elements(cbc + "DueDate").Take(2).ToArray();
            if (dueDates.Length > 1 || dueDates.Any(date => date.HasElements)) throw new InvalidDataException("The source payment due date is ambiguous.");
            target.Elements(cbc + "DueDate").Remove();
            if (dueDates.Length == 1)
            {
                var before = target.Elements().FirstOrDefault(element => element.Name == cbc + "InvoiceTypeCode" || element.Name == cbc + "CreditNoteTypeCode" ||
                    element.Name == cbc + "TaxPointDate" || element.Name == cbc + "DocumentCurrencyCode" || element.Name.Namespace == cac);
                if (before is null) target.Add(new XElement(dueDates[0])); else before.AddBeforeSelf(new XElement(dueDates[0]));
            }
            var payees = original.Elements(cac + "PayeeParty").Take(2).ToArray();
            if (payees.Length > 1) throw new InvalidDataException("The source payee is ambiguous.");
            target.Elements(cac + "PayeeParty").Remove();
            if (payees.Length == 1)
            {
                target.Elements(cac + "AccountingCustomerParty").Single().AddAfterSelf(new XElement(payees[0]));
            }
            foreach (var name in new[] { cac + "PaymentMeans", cac + "PaymentTerms" })
            {
                var fields = original.Elements(name).ToArray();
                target.Elements(name).Remove();
                if (fields.Length == 0) continue;
                var following = name == cac + "PaymentMeans"
                    ? new HashSet<XName> { cac + "PaymentTerms", cac + "AllowanceCharge", cac + "TaxTotal", cac + "LegalMonetaryTotal", cac + "InvoiceLine", cac + "CreditNoteLine" }
                    : new HashSet<XName> { cac + "AllowanceCharge", cac + "TaxTotal", cac + "LegalMonetaryTotal", cac + "InvoiceLine", cac + "CreditNoteLine" };
                var before = target.Elements().FirstOrDefault(element => following.Contains(element.Name));
                foreach (var field in fields)
                {
                    var copy = new XElement(field);
                    if (name == cac + "PaymentTerms" && !multi && SourceInvoiceId(original, false) != view.InvoiceId)
                        ReverseUblPaymentTerms(copy);
                    if (before is null) target.Add(copy); else before.AddBeforeSelf(copy);
                }
            }
        }
        return FrenchReporting15DocumentBuilder.SerializeBounded(target, limits);
    }

    // Preserve selected group VAT breakdown data omitted by the neutral model.
    private static byte[] RestoreSelectedTaxBreakdowns(byte[] generated, byte[] selectedSource, FrenchReportingView15 view, bool inverse, bool cii, XmlInputLimits limits)
    {
        XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var source = FrenchBoundedXml.Load(selectedSource);
        var target = FrenchBoundedXml.Load(generated);
        var originalTaxes = cii ? source.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement").Elements(ram + "ApplicableTradeTax").ToArray() :
            source.Elements(cac + "TaxTotal").Elements(cac + "TaxSubtotal").ToArray();
        if (originalTaxes.Length != view.TaxBreakdowns.Count) throw new InvalidDataException("The selected tax breakdowns cannot be bound to the unit invoice.");
        XElement targetContainer;
        XName taxName;
        if (cii)
        {
            targetContainer = target.Elements(rsm + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement").Single();
            taxName = ram + "ApplicableTradeTax";
        }
        else
        {
            var totals = target.Elements(cac + "TaxTotal").Where(t => t.Elements(cac + "TaxSubtotal").Any()).Take(2).ToArray();
            if (totals.Length != 1) throw new InvalidDataException("The generated invoice tax total is ambiguous.");
            targetContainer = totals[0];
            taxName = cac + "TaxSubtotal";
        }
        var old = targetContainer.Elements(taxName).ToArray();
        if (old.Length != originalTaxes.Length || old.Length == 0) throw new InvalidDataException("The generated tax breakdowns are ambiguous.");
        var monetary = cii ? new HashSet<XName> { ram + "BasisAmount", ram + "CalculatedAmount", ram + "LineTotalBasisAmount", ram + "AllowanceChargeBasisAmount" } :
            new HashSet<XName> { cbc + "TaxableAmount", cbc + "TaxAmount", cbc + "TransactionCurrencyTaxAmount" };
        foreach (var original in originalTaxes)
        {
            var copy = new XElement(original);
            if (inverse)
                foreach (var amount in copy.Descendants().Where(e => monetary.Contains(e.Name)))
                {
                    if (amount.HasElements || !decimal.TryParse(amount.Value, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
                        System.Globalization.CultureInfo.InvariantCulture, out var value)) throw new InvalidDataException("An inverse tax amount is ambiguous.");
                    amount.Value = checked(-value).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }
            if (cii)
            {
                var codes = copy.Elements(ram + "DueDateTypeCode").Take(2).ToArray();
                if (codes.Length > 1 || codes.Any(e => e.HasElements)) throw new InvalidDataException("A tax due-date code is ambiguous.");
                foreach (var code in codes) code.Remove();
                if (view.VatDueDateCode is not null)
                {
                    var code = new XElement(ram + "DueDateTypeCode", view.VatDueDateCode);
                    var before = copy.Element(ram + "RateApplicablePercent");
                    if (before is null) copy.Add(code); else before.AddBeforeSelf(code);
                }
            }
            old[0].AddBeforeSelf(copy);
        }
        foreach (var tax in old) tax.Remove();
        return FrenchReporting15DocumentBuilder.SerializeBounded(target, limits);
    }

    // Restore fields that the syntax-neutral invoice model cannot represent.
    private static byte[] RestoreSelectedLineFields(byte[] generated, byte[] selectedSource, bool inverse, bool cii, XmlInputLimits limits,
        IReadOnlyDictionary<string, bool>? inverseLineFacts)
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
            FrenchGroupedInverseFieldSelection15.RequireSupportedLine(original, cii);
            foreach (var attribute in original.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration))
            {
                var existing = line.Attribute(attribute.Name);
                if (existing is not null && existing.Value != attribute.Value) throw new InvalidDataException("A selected line attribute conflicts with the generated line.");
                if (existing is null) line.SetAttributeValue(attribute.Name, attribute.Value);
            }
            RestorePriceAndAdjustments(original, line, cii, inverse);
            if (cii)
            {
                var sourceProduct = original.Elements(ram + "SpecifiedTradeProduct").Take(2).ToArray();
                var targetProduct = line.Elements(ram + "SpecifiedTradeProduct").Take(2).ToArray();
                if (sourceProduct.Length != 1 || targetProduct.Length != 1) throw new InvalidDataException("A selected product is ambiguous.");
                var product = new XElement(sourceProduct[0]);
                if (inverse)
                {
                    var seller = product.Elements(ram + "SellerAssignedID").Take(2).ToArray();
                    var buyer = product.Elements(ram + "BuyerAssignedID").Take(2).ToArray();
                    if (seller.Length > 1 || buyer.Length > 1) throw new InvalidDataException("Product identifiers are ambiguous.");
                    var newSeller = buyer.Select(x => new XElement(ram + "SellerAssignedID", x.Attributes(), x.Nodes())).ToArray();
                    var newBuyer = seller.Select(x => new XElement(ram + "BuyerAssignedID", x.Attributes(), x.Nodes())).ToArray();
                    foreach (var item in seller.Concat(buyer)) item.Remove();
                    var next = product.Elements().FirstOrDefault(e => e.Name != ram + "GlobalID");
                    foreach (var item in newSeller.Concat(newBuyer)) if (next is null) product.Add(item); else next.AddBeforeSelf(item);
                }
                targetProduct[0].ReplaceWith(product);
                var originalDocument = original.Elements(ram + "AssociatedDocumentLineDocument").Single();
                var generatedDocument = line.Elements(ram + "AssociatedDocumentLineDocument").Single();
                var document = new XElement(originalDocument);
                document.Elements(ram + "ParentLineID").Remove();
                document.Elements(ram + "LineStatusReasonCode").Remove();
                generatedDocument.ReplaceWith(document);
                var originalDelivery = original.Elements(ram + "SpecifiedLineTradeDelivery").Take(2).ToArray();
                var generatedDelivery = line.Elements(ram + "SpecifiedLineTradeDelivery").Take(2).ToArray();
                if (originalDelivery.Length > 1 || generatedDelivery.Length != 1)
                    throw new InvalidDataException("A source line delivery is ambiguous.");
                if (originalDelivery.Length == 1)
                {
                    var copy = new XElement(originalDelivery[0]);
                    var deliveryPartyFields = new HashSet<XName> { ram + "ShipToTradeParty", ram + "UltimateShipToTradeParty", ram + "DespatchAdviceReferencedDocument", ram + "ReceivingAdviceReferencedDocument", ram + "DeliveryNoteReferencedDocument" };
                    if (inverse && copy.Elements().Any(element => deliveryPartyFields.Contains(element.Name)))
                    {
                        if (inverseLineFacts is null || !inverseLineFacts.TryGetValue(Id(original), out var includeDelivery))
                            throw new InvalidDataException("The inverse line's delivery parties and references require source-bound allocation.");
                        if (!includeDelivery) copy.Elements().Where(element => deliveryPartyFields.Contains(element.Name)).Remove();
                    }
                    generatedDelivery[0].ReplaceWith(copy);
                }
                var originalSettlement = original.Elements(ram + "SpecifiedLineTradeSettlement").SingleOrDefault();
                var generatedSettlement = line.Elements(ram + "SpecifiedLineTradeSettlement").Single();
                var sourceTotals = originalSettlement?.Elements(ram + "SpecifiedTradeSettlementLineMonetarySummation").Take(2).ToArray() ?? [];
                var generatedTotals = generatedSettlement.Elements(ram + "SpecifiedTradeSettlementLineMonetarySummation").Take(2).ToArray();
                if (sourceTotals.Length != 1 || generatedTotals.Length != 1) throw new InvalidDataException("A selected line monetary summation is ambiguous.");
                var totalCopy = new XElement(sourceTotals[0]);
                if (inverse)
                    foreach (var amount in totalCopy.Descendants().Where(e => e.Name.Namespace == ram && e.Name.LocalName.EndsWith("Amount", StringComparison.Ordinal)))
                    {
                        if (amount.HasElements || !decimal.TryParse(amount.Value, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
                            System.Globalization.CultureInfo.InvariantCulture, out var value)) throw new InvalidDataException("An inverse line total is ambiguous.");
                        amount.Value = checked(-value).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    }
                generatedTotals[0].ReplaceWith(totalCopy);
                var periods = originalSettlement?.Elements(ram + "BillingSpecifiedPeriod").Take(2).ToArray() ?? [];
                if (periods.Length > 1) throw new InvalidDataException("A selected line billing period is ambiguous.");
                if (periods.Length == 1)
                {
                    var existing = generatedSettlement.Elements(ram + "BillingSpecifiedPeriod").Take(2).ToArray();
                    if (existing.Length > 1) throw new InvalidDataException("The generated line billing period is ambiguous.");
                    if (existing.Length == 1) existing[0].ReplaceWith(new XElement(periods[0]));
                    else
                    {
                        var next = generatedSettlement.Elements().FirstOrDefault(e => e.Name == ram + "SpecifiedTradeAllowanceCharge" || e.Name == ram + "SpecifiedTradeSettlementLineMonetarySummation");
                        if (next is null) generatedSettlement.Add(new XElement(periods[0])); else next.AddBeforeSelf(new XElement(periods[0]));
                    }
                }
                var referenceAnchor = generatedSettlement.Element(ram + "SpecifiedTradeSettlementLineMonetarySummation")
                    ?? throw new InvalidDataException("The generated line monetary summation is missing.");
                foreach (var reference in originalSettlement?.Elements(ram + "InvoiceReferencedDocument") ?? [])
                {
                    var copy = new XElement(reference);
                    referenceAnchor.AddAfterSelf(copy);
                    referenceAnchor = copy;
                }
                foreach (var reference in originalSettlement?.Elements(ram + "AdditionalReferencedDocument") ?? [])
                {
                    var types = reference.Elements(ram + "TypeCode").Take(2).ToArray();
                    var schemes = reference.Elements(ram + "ReferenceTypeCode").Take(2).ToArray();
                    if (types.Length > 1 || schemes.Length > 1 || types.Any(e => e.HasElements) || schemes.Any(e => e.HasElements))
                        throw new InvalidDataException("A line reference classification is ambiguous.");
                    if (types.SingleOrDefault()?.Value == "130" && schemes.SingleOrDefault()?.Value is "AFL" or "AVV")
                    {
                        if (reference.Elements().Any(e => e.Name != ram + "IssuerAssignedID" && e.Name != ram + "TypeCode" && e.Name != ram + "ReferenceTypeCode"))
                            throw new InvalidDataException("A group reference contains fields that cannot be discarded.");
                        continue;
                    }
                    generatedSettlement.Add(new XElement(reference));
                }
                var fromAgreement = original.Elements(ram + "SpecifiedLineTradeAgreement").Single();
                var partyReferenceNames = new HashSet<XName> { ram + "BuyerReference", ram + "BuyerRequisitionerTradeParty", ram + "ApplicableTradeDeliveryTerms",
                    ram + "SellerOrderReferencedDocument", ram + "BuyerOrderReferencedDocument", ram + "QuotationReferencedDocument", ram + "ContractReferencedDocument",
                    ram + "DemandForecastReferencedDocument", ram + "PromotionalDealReferencedDocument", ram + "AdditionalReferencedDocument" };
                var accountNames = new HashSet<XName> { ram + "PayableSpecifiedTradeAccountingAccount", ram + "ReceivableSpecifiedTradeAccountingAccount",
                    ram + "PurchaseSpecifiedTradeAccountingAccount", ram + "SalesSpecifiedTradeAccountingAccount", ram + "SpecifiedTradeSettlementFinancialCard" };
                var hasPartyFields = fromAgreement.Elements().Any(e => partyReferenceNames.Contains(e.Name) || e.Name == ram + "UltimateCustomerOrderReferencedDocument") ||
                    (originalSettlement?.Elements().Any(e => accountNames.Contains(e.Name)) ?? false);
                var copyPartyFields = !inverse;
                if (inverse && hasPartyFields && (inverseLineFacts is null || !inverseLineFacts.TryGetValue(Id(original), out copyPartyFields)))
                    throw new InvalidDataException("The inverse line's party-specific fields require source-bound allocation.");
                if (copyPartyFields)
                {
                    var toAgreement = line.Elements(ram + "SpecifiedLineTradeAgreement").Single();
                    var references = fromAgreement.Elements().Where(e => partyReferenceNames.Contains(e.Name)).ToArray();
                    var anchor = toAgreement.Elements().FirstOrDefault();
                    foreach (var reference in references) if (anchor is null) toAgreement.Add(new XElement(reference)); else anchor.AddBeforeSelf(new XElement(reference));
                    // EXTENDED places ultimate-customer references after prices and item seller.
                    foreach (var reference in fromAgreement.Elements(ram + "UltimateCustomerOrderReferencedDocument"))
                    {
                        var before = toAgreement.Element(ram + "EffectiveNetProductTradePrice");
                        if (before is null) toAgreement.Add(new XElement(reference)); else before.AddBeforeSelf(new XElement(reference));
                    }
                    foreach (var account in originalSettlement?.Elements().Where(e => accountNames.Contains(e.Name)) ?? []) generatedSettlement.Add(new XElement(account));
                }
            }
            else
            {
                var sourceItem = original.Elements(cac + "Item").Take(2).ToArray();
                var targetItem = line.Elements(cac + "Item").Take(2).ToArray();
                if (sourceItem.Length != 1 || targetItem.Length != 1) throw new InvalidDataException("A selected product is ambiguous.");
                var product = new XElement(sourceItem[0]);
                if (inverse)
                {
                    var seller = product.Elements(cac + "SellersItemIdentification").Take(2).ToArray();
                    var buyer = product.Elements(cac + "BuyersItemIdentification").Take(2).ToArray();
                    if (seller.Length > 1 || buyer.Length > 1) throw new InvalidDataException("Product identifiers are ambiguous.");
                    var newBuyer = seller.Select(x => new XElement(cac + "BuyersItemIdentification", x.Attributes(), x.Nodes())).ToArray();
                    var newSeller = buyer.Select(x => new XElement(cac + "SellersItemIdentification", x.Attributes(), x.Nodes())).ToArray();
                    foreach (var item in seller.Concat(buyer)) item.Remove();
                    var following = new HashSet<XName> { cac + "StandardItemIdentification", cac + "ManufacturersItemIdentification", cac + "OriginCountry", cac + "CommodityClassification", cac + "ClassifiedTaxCategory", cac + "AdditionalItemProperty" };
                    var next = product.Elements().FirstOrDefault(e => following.Contains(e.Name));
                    foreach (var item in newBuyer.Concat(newSeller)) if (next is null) product.Add(item); else next.AddBeforeSelf(item);
                }
                targetItem[0].ReplaceWith(product);
                var quantityName = target.Name.LocalName == "Invoice" ? cbc + "InvoicedQuantity" : cbc + "CreditedQuantity";
                var sourceQuantities = original.Elements(quantityName).Take(2).ToArray();
                var generatedQuantities = line.Elements(quantityName).Take(2).ToArray();
                if (sourceQuantities.Length > 1 || generatedQuantities.Length > 1) throw new InvalidDataException("A selected line quantity is ambiguous.");
                if (sourceQuantities.Length == 1)
                {
                    if (generatedQuantities.Length != 1) throw new InvalidDataException("The generated line quantity is missing.");
                    generatedQuantities[0].ReplaceWith(new XElement(sourceQuantities[0]));
                }
                var sourceAmounts = original.Elements(cbc + "LineExtensionAmount").Take(2).ToArray();
                var generatedAmounts = line.Elements(cbc + "LineExtensionAmount").Take(2).ToArray();
                if (sourceAmounts.Length != 1 || generatedAmounts.Length != 1 || sourceAmounts[0].HasElements) throw new InvalidDataException("A selected line total is ambiguous.");
                var lineAmount = new XElement(sourceAmounts[0]);
                if (inverse)
                {
                    if (!decimal.TryParse(lineAmount.Value, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
                        System.Globalization.CultureInfo.InvariantCulture, out var value)) throw new InvalidDataException("An inverse line total is ambiguous.");
                    lineAmount.Value = checked(-value).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }
                generatedAmounts[0].ReplaceWith(lineAmount);
                // These line facts follow the selected detail into either unit invoice.
                // Place each before the next UBL field, retaining its attributes.
                foreach (var (name, following) in new[]
                {
                    (cbc + "TaxPointDate", new[] { cbc + "AccountingCostCode", cbc + "AccountingCost", cbc + "PaymentPurposeCode", cbc + "FreeOfChargeIndicator" }),
                    (cbc + "FreeOfChargeIndicator", Array.Empty<XName>())
                })
                {
                    var fields = original.Elements(name).Take(2).ToArray();
                    var existing = line.Elements(name).Take(2).ToArray();
                    if (fields.Length > 1 || existing.Length > 1 || fields.Any(field => field.HasElements))
                        throw new InvalidDataException("A selected line field is ambiguous.");
                    foreach (var field in existing) field.Remove();
                    if (fields.Length == 0) continue;
                    var next = line.Elements().FirstOrDefault(element => following.Contains(element.Name) || element.Name.Namespace == cac);
                    if (next is null) line.Add(new XElement(fields[0])); else next.AddBeforeSelf(new XElement(fields[0]));
                }
                // UBL allows repeated periods. Preserve each captured aggregate after the
                // grouped reader has established that its modeled dates are unambiguous.
                var periods = original.Elements(cac + "InvoicePeriod").ToArray();
                line.Elements(cac + "InvoicePeriod").Remove();
                var periodAnchor = line.Elements().FirstOrDefault(element => element.Name.Namespace == cac);
                foreach (var period in periods)
                    if (periodAnchor is null) line.Add(new XElement(period)); else periodAnchor.AddBeforeSelf(new XElement(period));
                line.Elements(cbc + "Note").Remove();
                var id = line.Elements(cbc + "ID").Single();
                foreach (var note in original.Elements(cbc + "Note").Reverse()) id.AddAfterSelf(new XElement(note));
                var partyScalarNames = new HashSet<XName> { cbc + "AccountingCostCode", cbc + "AccountingCost", cbc + "PaymentPurposeCode" };
                var additionalPartyNames = new HashSet<XName> { cbc + "UUID", cac + "PricingReference", cac + "OriginatorParty", cac + "PaymentTerms", cac + "DeliveryTerms", cac + "ItemPriceExtension" };
                var partyReferenceNames = new HashSet<XName> { cac + "OrderLineReference", cac + "DespatchLineReference", cac + "ReceiptLineReference" };
                if (target.Name.LocalName == "CreditNote") partyReferenceNames.Add(cac + "DiscrepancyResponse");
                var hasPartyFields = original.Elements().Any(element => partyScalarNames.Contains(element.Name) || partyReferenceNames.Contains(element.Name) || additionalPartyNames.Contains(element.Name) || element.Name == cac + "Delivery");
                var copyPartyFields = !inverse;
                if (inverse && hasPartyFields && (inverseLineFacts is null || !inverseLineFacts.TryGetValue(Id(original), out copyPartyFields)))
                    throw new InvalidDataException("The inverse line's party-specific fields require source-bound allocation.");
                if (copyPartyFields)
                {
                    foreach (var (name, following) in new[]
                    {
                        (cbc + "AccountingCostCode", new[] { cbc + "AccountingCost", cbc + "PaymentPurposeCode", cbc + "FreeOfChargeIndicator" }),
                        (cbc + "AccountingCost", new[] { cbc + "PaymentPurposeCode", cbc + "FreeOfChargeIndicator" }),
                        (cbc + "PaymentPurposeCode", new[] { cbc + "FreeOfChargeIndicator" })
                    })
                    {
                        var fields = original.Elements(name).Take(2).ToArray();
                        if (fields.Length > 1 || fields.Any(e => e.HasElements)) throw new InvalidDataException("A selected line field is ambiguous.");
                        line.Elements(name).Remove();
                        if (fields.Length == 0) continue;
                        var next = line.Elements().FirstOrDefault(element => following.Contains(element.Name) || element.Name.Namespace == cac);
                        if (next is null) line.Add(new XElement(fields[0])); else next.AddBeforeSelf(new XElement(fields[0]));
                    }
                    var references = original.Elements().Where(element => partyReferenceNames.Contains(element.Name)).ToArray();
                    var firstReference = line.Elements().FirstOrDefault(e => e.Name == cac + "BillingReference" || e.Name == cac + "DocumentReference" || e.Name == cac + "Delivery" || e.Name == cac + "AllowanceCharge" || e.Name == cac + "Item" || e.Name == cac + "Price");
                    foreach (var reference in references) if (firstReference is null) line.Add(new XElement(reference)); else firstReference.AddBeforeSelf(new XElement(reference));
                }
                var anchors = new HashSet<XName> { cac + "DocumentReference", cac + "Delivery", cac + "AllowanceCharge", cac + "Item", cac + "Price" };
                var before = line.Elements().FirstOrDefault(element => anchors.Contains(element.Name));
                foreach (var billing in original.Elements(cac + "BillingReference"))
                {
                    var refs = billing.Elements(cac + "InvoiceDocumentReference").Take(2).ToArray();
                    if (refs.Length != 1) throw new InvalidDataException("A source line billing reference is ambiguous.");
                    if (billing.Elements(cac + "BillingReferenceLine").Any() || refs[0].Elements(cbc + "DocumentStatusCode").Any())
                    {
                        if (billing.Elements().Any(e => e.Name != cac + "InvoiceDocumentReference" && e.Name != cac + "BillingReferenceLine") ||
                            refs[0].Elements().Any(e => e.Name != cbc + "ID" && e.Name != cbc + "DocumentStatusCode"))
                            throw new InvalidDataException("A group billing reference contains fields that cannot be discarded.");
                        continue;
                    }
                    if (before is null) line.Add(new XElement(billing)); else before.AddBeforeSelf(new XElement(billing));
                }
                foreach (var reference in original.Elements(cac + "DocumentReference"))
                {
                    var ids = reference.Elements(cbc + "ID").Take(2).ToArray();
                    var types = reference.Elements(cbc + "DocumentTypeCode").Take(2).ToArray();
                    if (ids.Length > 1 || types.Length > 1 || ids.Any(e => e.HasElements) || types.Any(e => e.HasElements))
                        throw new InvalidDataException("A line document reference is ambiguous.");
                    var scheme = ids.SingleOrDefault()?.Attribute("schemeID")?.Value;
                    if (types.SingleOrDefault()?.Value == "130" && scheme is "AFL" or "AVV")
                    {
                        if (reference.Elements().Any(e => e.Name != cbc + "ID" && e.Name != cbc + "DocumentTypeCode"))
                            throw new InvalidDataException("A group reference contains fields that cannot be discarded.");
                        continue;
                    }
                    var next = line.Elements().FirstOrDefault(e => e.Name == cac + "Delivery" || e.Name == cac + "AllowanceCharge" || e.Name == cac + "Item" || e.Name == cac + "Price");
                    if (next is null) line.Add(new XElement(reference)); else next.AddBeforeSelf(new XElement(reference));
                }
                var deliveries = original.Elements(cac + "Delivery").Take(2).ToArray();
                if (deliveries.Length > 1) throw new InvalidDataException("A source line delivery is ambiguous.");
                if (deliveries.Length == 1 && (!inverse || copyPartyFields))
                {
                    var next = line.Elements().FirstOrDefault(element => element.Name == cac + "AllowanceCharge" || element.Name == cac + "Item" || element.Name == cac + "Price");
                    if (next is null) line.Add(new XElement(deliveries[0])); else next.AddBeforeSelf(new XElement(deliveries[0]));
                }
                if (copyPartyFields)
                    RestoreAdditionalUblLineFields(original, line, inverse, target.Name.LocalName == "CreditNote");
            }
        }
        return FrenchReporting15DocumentBuilder.SerializeBounded(target, limits);
    }

    private static void RestoreAdditionalUblLineFields(XElement source, XElement target, bool inverse, bool credit)
    {
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        var names = new[] { cbc + "UUID", cac + "PricingReference", cac + "OriginatorParty", cac + "PaymentTerms", cac + "DeliveryTerms", cac + "ItemPriceExtension" };
        foreach (var name in names)
        {
            var fields = source.Elements(name).ToArray();
            var repeated = name == cac + "PaymentTerms" || (credit && name == cac + "DeliveryTerms");
            if ((!repeated && fields.Length > 1) || (name == cbc + "UUID" && fields.Any(field => field.HasElements)))
                throw new InvalidDataException("An additional UBL line field is ambiguous.");
            target.Elements(name).Remove();
            var following = name == cbc + "UUID" ? new HashSet<XName> { cbc + "Note", cbc + "InvoicedQuantity", cbc + "CreditedQuantity", cbc + "LineExtensionAmount" } :
                name == cac + "PricingReference" ? new HashSet<XName> { cac + "OriginatorParty", cac + "Delivery", cac + "PaymentTerms", cac + "AllowanceCharge", cac + "TaxTotal", cac + "WithholdingTaxTotal", cac + "Item", cac + "Price" } :
                name == cac + "OriginatorParty" ? new HashSet<XName> { cac + "Delivery", cac + "PaymentTerms", cac + "AllowanceCharge", cac + "TaxTotal", cac + "WithholdingTaxTotal", cac + "Item", cac + "Price" } :
                name == cac + "PaymentTerms" ? new HashSet<XName> { cac + "AllowanceCharge", cac + "TaxTotal", cac + "WithholdingTaxTotal", cac + "Item", cac + "Price" } :
                name == cac + "DeliveryTerms" ? new HashSet<XName> { cac + "SubInvoiceLine", cac + "SubCreditNoteLine", cac + "ItemPriceExtension" } : [];
            var before = target.Elements().FirstOrDefault(element => following.Contains(element.Name));
            foreach (var field in fields)
            {
                var copy = new XElement(field);
                if (inverse && (name == cac + "PricingReference" || name == cac + "ItemPriceExtension")) ReverseUblPriceReferenceAmounts(copy);
                if (inverse && name == cac + "PaymentTerms") ReverseUblPaymentTerms(copy);
                if (before is null) target.Add(copy); else before.AddBeforeSelf(copy);
            }
        }
    }

    private static void ReverseUblPaymentTerms(XElement terms)
    {
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        foreach (var amount in terms.Descendants().Where(element => element.Name.LocalName.EndsWith("Amount", StringComparison.Ordinal)))
        {
            var supported = amount.Parent == terms && (amount.Name == cbc + "Amount" || amount.Name == cbc + "SettlementDiscountAmount" || amount.Name == cbc + "PenaltyAmount");
            if (!supported || amount.HasElements || !decimal.TryParse(amount.Value,
                System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
                System.Globalization.CultureInfo.InvariantCulture, out var value))
                throw new InvalidDataException("An inverse UBL payment term contains an unsupported or ambiguous amount.");
            amount.Value = checked(-value).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    // Reverse known monetary leaves only; preserve quantities, rates and all non-monetary metadata.
    private static void ReverseUblPriceReferenceAmounts(XElement copy)
    {
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        foreach (var element in copy.Descendants().Where(element => element.Name.LocalName.EndsWith("Amount", StringComparison.Ordinal)))
        {
            var parent = element.Parent?.Name;
            var supported = element.Name.Namespace == cbc &&
                ((element.Name == cbc + "PriceAmount" && (parent == cac + "Price" || parent == cac + "AlternativeConditionPrice")) ||
                 (element.Name == cbc + "Amount" && (parent == cac + "AllowanceCharge" || parent == cac + "ItemPriceExtension")) ||
                 ((element.Name == cbc + "BaseAmount" || element.Name == cbc + "PerUnitAmount") && parent == cac + "AllowanceCharge") ||
                 ((element.Name == cbc + "TaxAmount" || element.Name == cbc + "TaxableAmount" || element.Name == cbc + "TransactionCurrencyTaxAmount" || element.Name == cbc + "RoundingAmount") &&
                    (parent == cac + "TaxTotal" || parent == cac + "TaxSubtotal")));
            if (!supported || element.HasElements || !decimal.TryParse(element.Value,
                System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
                System.Globalization.CultureInfo.InvariantCulture, out var value))
                throw new InvalidDataException("An inverse price reference contains an unsupported or ambiguous monetary amount.");
            element.Value = checked(-value).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    // Preserve source price and adjustment metadata; reverse monetary fields for an inverse sale.
    private static void RestorePriceAndAdjustments(XElement source, XElement target, bool cii, bool inverse)
    {
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        void Reverse(XElement copy, HashSet<XName> amountNames)
        {
            if (!inverse) return;
            foreach (var amount in copy.DescendantsAndSelf().Where(element => amountNames.Contains(element.Name)))
            {
                if (amount.HasElements || !decimal.TryParse(amount.Value, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
                    System.Globalization.CultureInfo.InvariantCulture, out var value))
                    throw new InvalidDataException("An inverse amount cannot be reversed unambiguously.");
                amount.Value = checked(-value).ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        if (cii)
        {
            var fromAgreement = source.Elements(ram + "SpecifiedLineTradeAgreement").Single();
            var toAgreement = target.Elements(ram + "SpecifiedLineTradeAgreement").Single();
            var priceNames = new HashSet<XName> { ram + "GrossPriceProductTradePrice", ram + "NetPriceProductTradePrice" };
            var prices = fromAgreement.Elements().Where(e => priceNames.Contains(e.Name)).Select(e => new XElement(e)).ToArray();
            if (prices.Length == 0) throw new InvalidDataException("A selected line price is missing.");
            foreach (var price in prices) Reverse(price, new HashSet<XName> { ram + "ChargeAmount", ram + "ActualAmount", ram + "BasisAmount", ram + "GrandTotalAmount", ram + "CalculatedAmount" });
            var existing = toAgreement.Elements().Where(e => priceNames.Contains(e.Name)).ToArray();
            var anchor = existing.FirstOrDefault();
            foreach (var price in prices) if (anchor is null) toAgreement.Add(price); else anchor.AddBeforeSelf(price);
            foreach (var item in existing) item.Remove();
            var effectivePrices = fromAgreement.Elements(ram + "EffectiveNetProductTradePrice").Take(2).ToArray();
            if (effectivePrices.Length > 1) throw new InvalidDataException("A selected effective net price is ambiguous.");
            toAgreement.Elements(ram + "EffectiveNetProductTradePrice").Remove();
            foreach (var effectivePrice in effectivePrices)
            {
                var copy = new XElement(effectivePrice);
                Reverse(copy, new HashSet<XName> { ram + "ChargeAmount", ram + "ActualAmount", ram + "BasisAmount", ram + "GrandTotalAmount", ram + "CalculatedAmount" });
                toAgreement.Add(copy);
            }
            var fromSettlement = source.Elements(ram + "SpecifiedLineTradeSettlement").Single();
            var toSettlement = target.Elements(ram + "SpecifiedLineTradeSettlement").Single();
            var taxes = fromSettlement.Elements(ram + "ApplicableTradeTax").Select(e => new XElement(e)).ToArray();
            foreach (var tax in taxes) Reverse(tax, new HashSet<XName> { ram + "BasisAmount", ram + "CalculatedAmount", ram + "GrandTotalAmount" });
            var generatedTaxes = toSettlement.Elements(ram + "ApplicableTradeTax").ToArray();
            var taxAnchor = generatedTaxes.FirstOrDefault() ?? toSettlement.Elements().FirstOrDefault();
            foreach (var tax in taxes) if (taxAnchor is null) toSettlement.Add(tax); else taxAnchor.AddBeforeSelf(tax);
            foreach (var generatedTax in generatedTaxes) generatedTax.Remove();
            var adjustments = fromSettlement.Elements(ram + "SpecifiedTradeAllowanceCharge").Select(e => new XElement(e)).ToArray();
            foreach (var adjustment in adjustments) Reverse(adjustment, new HashSet<XName> { ram + "ActualAmount", ram + "BasisAmount", ram + "GrandTotalAmount", ram + "CalculatedAmount" });
            toSettlement.Elements(ram + "SpecifiedTradeAllowanceCharge").Remove();
            var before = toSettlement.Element(ram + "SpecifiedTradeSettlementLineMonetarySummation");
            foreach (var adjustment in adjustments) if (before is null) toSettlement.Add(adjustment); else before.AddBeforeSelf(adjustment);
        }
        else
        {
            var prices = source.Elements(cac + "Price").Take(2).ToArray();
            var targetPrice = target.Elements(cac + "Price").Take(2).ToArray();
            if (prices.Length != 1 || targetPrice.Length != 1) throw new InvalidDataException("A selected UBL price is ambiguous.");
            var price = new XElement(prices[0]);
            Reverse(price, new HashSet<XName> { cbc + "PriceAmount", cbc + "Amount", cbc + "BaseAmount", cbc + "TaxAmount" });
            targetPrice[0].ReplaceWith(price);
            var adjustments = source.Elements(cac + "AllowanceCharge").Select(e => new XElement(e)).ToArray();
            foreach (var adjustment in adjustments) Reverse(adjustment, new HashSet<XName> { cbc + "Amount", cbc + "BaseAmount", cbc + "TaxAmount" });
            target.Elements(cac + "AllowanceCharge").Remove();
            var before = target.Elements(cac + "Item").Single();
            foreach (var adjustment in adjustments) before.AddBeforeSelf(adjustment);
            var taxNames = new HashSet<XName> { cac + "TaxTotal", cac + "WithholdingTaxTotal" };
            var lineTaxes = source.Elements().Where(e => taxNames.Contains(e.Name)).Select(e => new XElement(e)).ToArray();
            foreach (var tax in lineTaxes) Reverse(tax, new HashSet<XName> { cbc + "TaxAmount", cbc + "TaxableAmount", cbc + "TransactionCurrencyTaxAmount", cbc + "RoundingAmount" });
            target.Elements().Where(e => taxNames.Contains(e.Name)).Remove();
            foreach (var tax in lineTaxes) before.AddBeforeSelf(tax);
        }
    }

    private static InvoiceParty Party(FrenchReportingParty15 party) => new(party.Name, party.Endpoint, party.EndpointScheme, party.VatId,
        party.Country, party.Street, null, party.City, party.PostCode, null, party.Id, party.IdScheme);
}
