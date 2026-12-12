// Builds selected reporting documents from grouped French invoices and authenticated allocation context.
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated header allocation for one derived invoice.</summary>
public sealed record FrenchGroupedInvoiceAllocation15(bool HeaderAllocationComplete,
    IReadOnlyList<FrenchReportingAdjustment15> DocumentAdjustments, FrenchReportingTaxRepresentative15? SellerTaxRepresentative = null);

/// <summary>Caller-authenticated reporting identifier schemes for one group.</summary>
public sealed record FrenchGroupedReportingPartySchemes15(string? SellerIdScheme = null, string? BuyerIdScheme = null);

/// <summary>Reporting envelopes and source-bound facts for the exact grouped invoice bytes.</summary>
public sealed record FrenchGroupedInvoiceReporting15Context(string SourceSha256,
    IReadOnlyDictionary<string, FrenchReporting15Envelope> EnvelopesByInvoice,
    IReadOnlyDictionary<string, string>? UblGroupGrossAmounts = null,
    IReadOnlyDictionary<string, FrenchGroupedInvoiceAllocation15>? AllocationsByInvoice = null,
    IReadOnlyDictionary<string, string>? VatExemptionDescriptions = null)
{
    /// <summary>Optional source-bound reporting schemes keyed by group invoice identifier.</summary>
    public IReadOnlyDictionary<string, FrenchGroupedReportingPartySchemes15>? PartySchemesByInvoice { get; init; }
    /// <summary>Authenticated VAT-on-debits facts keyed by derived invoice ID and bound to the grouped source.</summary>
    public IReadOnlyDictionary<string, FrenchInvoice15Flow1VatContext>? VatOnDebitsByInvoice { get; init; }
    /// <summary>Authenticated applicability of captured header invoice references to each group, bound to the source bytes.</summary>
    public FrenchGroupedHeaderReferenceContext15? HeaderReferences { get; init; }
    /// <summary>Authenticated applicability of captured header delivery data to each group, bound to the source hash.</summary>
    public IReadOnlyDictionary<string, bool>? HeaderDeliveryByInvoice { get; init; }
    /// <summary>Authenticated applicability of captured header billing periods to each group, bound to the source hash.</summary>
    public IReadOnlyDictionary<string, bool>? HeaderBillingPeriodByInvoice { get; init; }
    /// <summary>Per-occurrence applicability of captured header notes for each group, bound to the source hash.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<int, bool>>? HeaderNoteOccurrencesByInvoice { get; init; }
    /// <summary>Authenticated applicability of a captured header payment due date to each group, bound to the source hash.</summary>
    public IReadOnlyDictionary<string, bool>? HeaderDueDateByInvoice { get; init; }
    /// <summary>Caller-supplied assessment dates for source and target schema applicability.</summary>
    public DateOnly? SourceSchemaAssessmentDate { get; init; }
    public DateOnly? TargetSchemaAssessmentDate { get; init; }
}

/// <summary>Selected-field flow 10.1 document for one source invoice group.</summary>
public sealed record FrenchGroupedInvoiceFlow10Document(string InvoiceId, string SourceSha256, FrenchReporting15Document Document);

/// <summary>One selected-field output per invoice group, or an incomplete outcome without output.</summary>
public sealed record FrenchGroupedInvoiceReporting15Result(bool Complete, IReadOnlyList<FrenchGroupedInvoiceFlow10Document> Documents, IReadOnlyList<Issue> Issues)
{
    public bool SourceSchemaChecked { get; init; }
    public string? SourceSchemaDescriptorSha256 { get; init; }
    public bool FullCoverageEstablished => false;
}

/// <summary>Converts selected multi-seller or bidirectional source fields into flow 10.1 documents.</summary>
public static class FrenchGroupedInvoiceReporting15
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    public static FrenchGroupedInvoiceReporting15Result Create(byte[] xml, FrenchGroupedInvoiceReporting15Context? context,
        FrenchExchangeSchemaValidator? sourceSchema = null, FrenchExchangeSchemaValidator? targetSchema = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (context is null) return Incomplete("Source-bound group reporting context is required.");
        if (xml.Length > new XmlInputLimits().MaxBytes) return Incomplete("The invoice exceeds the input limit.");
        var snapshot = (byte[])xml.Clone();
        try
        {
            var hash = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
            if (!string.Equals(context.SourceSha256, hash, StringComparison.OrdinalIgnoreCase)) return Incomplete("The reporting context does not identify the exact source invoice.");
            if (sourceSchema is not null)
            {
                var check = sourceSchema.CheckInvoice(snapshot, new XmlInputLimits(), context.SourceSchemaAssessmentDate);
                if (!check.Complete || !check.SchemaConformant)
                    return new(false, [], check.Issues) { SourceSchemaChecked = check.Complete, SourceSchemaDescriptorSha256 = sourceSchema.DescriptorSha256 };
            }
            var root = FrenchBoundedXml.Load(snapshot);
            var cii = root.Name == Cii + "CrossIndustryInvoice";
            var ubl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!cii && !ubl) return Incomplete("A UBL or CII invoice is required.");
            var processFields = cii ? root.Elements(Cii + "ExchangedDocumentContext").Elements(Ram + "BusinessProcessSpecifiedDocumentContextParameter").Elements(Ram + "ID").Take(2).ToArray()
                : root.Elements(Cbc + "ProfileID").Take(2).ToArray();
            if (processFields.Length != 1 || processFields[0].HasElements) return Incomplete("The grouped invoice process is missing or ambiguous.");
            var process = processFields[0].Value;
            EnsureMappedHeaderPeriods(root, cii);
            EnsureMappedHeaderDelivery(root, cii);
            var taxIssues = CheckMappedTaxBreakdowns(root, cii);
            if (taxIssues.Count != 0)
                return new(false, [], taxIssues) { SourceSchemaChecked = sourceSchema is not null, SourceSchemaDescriptorSha256 = sourceSchema?.DescriptorSha256 };
            if (cii && context.UblGroupGrossAmounts is not null)
                return Incomplete("UBL group gross evidence cannot be used with a CII source invoice.");
            var multi = process is "S8" or "B8" or "M8";
            if (!multi && process is not ("S9" or "B9" or "M9"))
                return Incomplete("A multi-seller or bidirectional invoice process is required.");
            {
                // Reject unsupported selected delivery content before the grouped
                // reader projects it into the narrower reporting view.
                XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
                var rawLines = cii ? root.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "IncludedSupplyChainTradeLineItem").ToArray() :
                    root.Elements(root.Name.LocalName == "Invoice" ? cac + "InvoiceLine" : cac + "CreditNoteLine").ToArray();
                var extendedLines = French15ExtendedReader.Read(snapshot).Lines;
                if (rawLines.Length != extendedLines.Count) return Incomplete("The grouped invoice lines are ambiguous.");
                for (var index = 0; index < rawLines.Length; index++)
                {
                    if (extendedLines[index].LineSubtype != "DETAIL") continue;
                    if (!cii) EnsureMappedUblDetailFields(rawLines[index]);
                    if (cii)
                    {
                        var deliveries = rawLines[index].Elements(Ram + "SpecifiedLineTradeDelivery").Take(2).ToArray();
                        if (deliveries.Length > 1 || deliveries.Any(delivery => delivery.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
                            delivery.Elements().Any(field => field.Name != Ram + "BilledQuantity" && field.Name != Ram + "ShipToTradeParty")))
                            return Incomplete("A selected CII line delivery contains fields that cannot be projected into the report.");
                    }
                    _ = FrenchOrdinaryInvoiceReporting15.LineDelivery(rawLines[index], cii);
                    EnsureMappedAdjustmentFields(rawLines[index], cii);
                    EnsureMappedLineNotes(rawLines[index], cii);
                    EnsureMappedProductFields(rawLines[index], cii);
                    EnsureMappedLinePeriods(rawLines[index], cii);
                    EnsureMappedLineNumberMetadata(rawLines[index], cii);
                    EnsureMappedLinePrices(rawLines[index], cii);
                }
            }
            IReadOnlyList<FrenchReportingView15> views = cii
                ? multi ? FrenchBidirectional15CiiReader.ReadMultiSeller(snapshot) : ReadBidirectionalCii(snapshot)
                : FrenchBidirectional15UblReader.ReadForUnit(snapshot, context.UblGroupGrossAmounts, multi, new XmlInputLimits());
            // Explicit allocation may place source header adjustments on another group;
            // without a gross amount for every group, that allocation is not derivable.
            if (ubl && (context.UblGroupGrossAmounts?.Count ?? 0) < views.Count &&
                root.Elements(XName.Get("AllowanceCharge", "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2")).Any())
                return Incomplete("Header adjustments require explicit UBL group gross amounts for reporting.");
            var allocatedViews = FrenchGroupedReportingHeaderReferences15.Apply(root, hash, views, context.HeaderReferences);
            return Build(hash, allocatedViews, context, sourceSchema, targetSchema, cii ? "CII" : "UBL");
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or FormatException or OverflowException or ArgumentException or InvalidOperationException)
        {
            return Incomplete("The grouped invoice could not be mapped: " + ex.Message);
        }
    }

    // Only fields consumed by the grouped reader or its source classification
    // may pass into the narrower flow 10.1 projection.
    private static void EnsureMappedUblDetailFields(XElement line)
    {
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        var mapped = new HashSet<XName> { Cbc + "ID", Cbc + "Note", Cbc + "InvoicedQuantity", Cbc + "CreditedQuantity", Cbc + "LineExtensionAmount",
            cac + "InvoicePeriod", cac + "BillingReference", cac + "DocumentReference", cac + "Delivery", cac + "AllowanceCharge", cac + "Item", cac + "Price" };
        if (line.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
            line.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
            throw new InvalidDataException("A grouped UBL detail line contains unsupported attributes or mixed content.");
        var unmapped = line.Elements().FirstOrDefault(field => !mapped.Contains(field.Name));
        if (unmapped is not null)
            throw new InvalidDataException("A grouped UBL detail field cannot be projected into the report: " + unmapped.Name.LocalName + ".");
        foreach (var reference in line.Elements(cac + "DocumentReference"))
        {
            var ids = reference.Elements(Cbc + "ID").Take(2).ToArray();
            var types = reference.Elements(Cbc + "DocumentTypeCode").Take(2).ToArray();
            if (reference.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
                reference.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)) ||
                reference.Elements().Any(field => field.Name != Cbc + "ID" && field.Name != Cbc + "DocumentTypeCode") ||
                ids.Length != 1 || ids[0].HasElements || (string?)ids[0].Attribute("schemeID") is not ("AFL" or "AVV") ||
                ids[0].Attributes().Any(attribute => !attribute.IsNamespaceDeclaration && attribute.Name != "schemeID") ||
                types.Length != 1 || types[0].HasElements || types[0].Value != "130" ||
                types[0].Attributes().Any(attribute => !attribute.IsNamespaceDeclaration))
                throw new InvalidDataException("A grouped UBL detail document reference cannot be projected into the report.");
        }
    }

    private static IReadOnlyList<Issue> CheckMappedTaxBreakdowns(XElement root, bool cii)
    {
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        var currencyFields = cii
            ? root.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "ApplicableHeaderTradeSettlement").Elements(Ram + "InvoiceCurrencyCode").Take(2).ToArray()
            : root.Elements(Cbc + "DocumentCurrencyCode").Take(2).ToArray();
        if (currencyFields.Length != 1 || currencyFields[0].HasElements || string.IsNullOrWhiteSpace(currencyFields[0].Value))
            throw new InvalidDataException("The grouped invoice currency is ambiguous.");
        var taxes = cii ? root.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "ApplicableHeaderTradeSettlement").Elements(Ram + "ApplicableTradeTax") :
            root.Elements(cac + "TaxTotal").Elements(cac + "TaxSubtotal");
        var issues = new List<Issue>();
        var index = 0;
        foreach (var tax in taxes)
        {
            index++;
            try
            {
            var allowed = cii ? new HashSet<XName> { Ram + "CalculatedAmount", Ram + "TypeCode", Ram + "ExemptionReason", Ram + "BasisAmount", Ram + "CategoryCode", Ram + "ExemptionReasonCode", Ram + "DueDateTypeCode", Ram + "RateApplicablePercent" } :
                new HashSet<XName> { Cbc + "TaxableAmount", Cbc + "TaxAmount", cac + "TaxCategory" };
            if (tax.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) || tax.Elements().Any(field => !allowed.Contains(field.Name)) ||
                tax.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                throw new InvalidDataException("A grouped tax breakdown contains fields that cannot be projected into the report.");
            // The target has one value per breakdown field. Repeated source
            // fields cannot be reduced to the reader's selected scalar safely.
            if (tax.Elements().GroupBy(field => field.Name).Any(fields => fields.Skip(1).Any()))
                throw new InvalidDataException("A grouped tax breakdown repeats a field that cannot be projected losslessly.");
            var types = cii ? tax.Elements(Ram + "TypeCode").Take(2).ToArray() :
                tax.Elements(cac + "TaxCategory").Elements(cac + "TaxScheme").Elements(Cbc + "ID").Take(2).ToArray();
            if (types.Length != 1 || types[0].HasElements || types[0].Value != "VAT")
                throw new InvalidDataException("A grouped tax breakdown is not unambiguously identified as VAT.");
            if (cii)
            {
                foreach (var field in tax.Elements().Where(field => field.Name != Ram + "BasisAmount" && field.Name != Ram + "CalculatedAmount"))
                    if (field.HasElements || field.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration))
                        throw new InvalidDataException("A grouped VAT breakdown contains unsupported scalar metadata.");
            }
            else
            {
                var categories = tax.Elements(cac + "TaxCategory").Take(2).ToArray();
                if (categories.Length != 1 || categories[0].Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
                    categories[0].Elements().Any(field => field.Name != Cbc + "ID" && field.Name != Cbc + "Percent" &&
                        field.Name != Cbc + "TaxExemptionReason" && field.Name != Cbc + "TaxExemptionReasonCode" && field.Name != cac + "TaxScheme") ||
                    categories[0].Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                    throw new InvalidDataException("A grouped VAT category contains unsupported fields.");
                if (categories[0].Elements().GroupBy(field => field.Name).Any(fields => fields.Skip(1).Any()))
                    throw new InvalidDataException("A grouped VAT category repeats a field that cannot be projected losslessly.");
                foreach (var field in categories[0].Elements().Where(field => field.Name != cac + "TaxScheme"))
                    if (field.HasElements || field.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration))
                        throw new InvalidDataException("A grouped VAT category contains unsupported scalar metadata.");
                var schemes = categories[0].Elements(cac + "TaxScheme").Take(2).ToArray();
                if (schemes.Length != 1 || schemes[0].Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
                    schemes[0].Elements().Any(field => field.Name != Cbc + "ID") ||
                    schemes[0].Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)) ||
                    types[0].Attributes().Any(attribute => !attribute.IsNamespaceDeclaration))
                    throw new InvalidDataException("A grouped VAT tax scheme contains unsupported fields.");
            }
            var amounts = tax.Elements().Where(field => field.Name == Ram + "BasisAmount" || field.Name == Ram + "CalculatedAmount" ||
                field.Name == Cbc + "TaxableAmount" || field.Name == Cbc + "TaxAmount");
            foreach (var amount in amounts)
                if (amount.HasElements || amount.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration && attribute.Name != "currencyID") ||
                    (amount.Attribute("currencyID") is { } amountCurrency && amountCurrency.Value != currencyFields[0].Value))
                    throw new InvalidDataException("A grouped VAT breakdown amount has unsupported metadata or a conflicting currency.");
            }
            catch (InvalidDataException ex)
            {
                // Diagnose other source breakdowns independently, but never project
                // a partial invoice after any breakdown fails the lossless check.
                issues.Add(new Issue("france-invoice-reporting-1.5", "information", $"VAT breakdown {index}: {ex.Message}"));
                if (issues.Count == 998)
                {
                    issues.Add(new Issue("france-invoice-reporting-1.5", "information", "Further VAT breakdown diagnostics were omitted."));
                    break;
                }
            }
        }
        return issues.AsReadOnly();
    }

    private static void EnsureMappedHeaderDelivery(XElement root, bool cii)
    {
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        var deliveries = cii ? root.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "ApplicableHeaderTradeDelivery").Take(2).ToArray() :
            root.Elements(cac + "Delivery").Take(2).ToArray();
        if (deliveries.Length > 1) throw new InvalidDataException("The grouped header delivery is ambiguous.");
        if (deliveries.Length == 0) return;
        var delivery = deliveries[0];
        var allowed = cii ? new HashSet<XName> { Ram + "ShipToTradeParty", Ram + "ActualDeliverySupplyChainEvent" } :
            new HashSet<XName> { Cbc + "ActualDeliveryDate", cac + "DeliveryLocation", cac + "DeliveryParty" };
        if (delivery.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
            delivery.Elements().Any(field => !allowed.Contains(field.Name)) ||
            delivery.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
            throw new InvalidDataException("The grouped header delivery contains fields that cannot be projected into the report.");
        // Reuse the ordinary line projection checks for party and address metadata;
        // the header's delivery date is handled separately by the grouped reader.
        var line = new XElement(cii ? Ram + "IncludedSupplyChainTradeLineItem" : cac + "InvoiceLine");
        var detailDelivery = new XElement(cii ? Ram + "SpecifiedLineTradeDelivery" : cac + "Delivery");
        var partyFields = cii ? delivery.Elements(Ram + "ShipToTradeParty") :
            delivery.Elements().Where(field => field.Name == cac + "DeliveryLocation" || field.Name == cac + "DeliveryParty");
        foreach (var field in partyFields) detailDelivery.Add(new XElement(field));
        line.Add(detailDelivery);
        _ = FrenchOrdinaryInvoiceReporting15.LineDelivery(line, cii);
        var events = delivery.Elements(cii ? Ram + "ActualDeliverySupplyChainEvent" : Cbc + "ActualDeliveryDate").Take(2).ToArray();
        if (events.Length > 1) throw new InvalidDataException("The grouped header delivery date is ambiguous.");
        if (cii && events.Any(item => item.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
            item.Elements().Any(field => field.Name != Ram + "OccurrenceDateTime") ||
            item.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value))))
            throw new InvalidDataException("The grouped header delivery event contains fields that cannot be projected into the report.");
        if (!cii && events.Any(item => item.HasElements || item.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration)))
            throw new InvalidDataException("The grouped header delivery date contains unsupported metadata.");
    }

    private static void EnsureMappedLinePrices(XElement line, bool cii)
    {
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        var agreement = cii ? line.Elements(Ram + "SpecifiedLineTradeAgreement").Single() : null;
        if (agreement?.Elements(Ram + "EffectiveNetProductTradePrice").Any() == true)
            throw new InvalidDataException("A selected grouped line effective price cannot be projected into the report.");
        var prices = cii ? agreement!.Elements().Where(element => element.Name == Ram + "GrossPriceProductTradePrice" || element.Name == Ram + "NetPriceProductTradePrice") : line.Elements(cac + "Price");
        foreach (var price in prices)
        {
            // The target price contains no place to retain a CII price type.
            if (cii && price.Elements(Ram + "TypeCode").Any())
                throw new InvalidDataException("Typed CII line prices have no lossless representation in flow 10.1.");
            var allowed = cii ? new HashSet<XName> { Ram + "ChargeAmount", Ram + "BasisQuantity", Ram + "AppliedTradeAllowanceCharge" } :
                new HashSet<XName> { Cbc + "PriceAmount", Cbc + "BaseQuantity", cac + "AllowanceCharge" };
            if (price.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
                price.Elements().Any(field => !allowed.Contains(field.Name)) ||
                price.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                throw new InvalidDataException("A selected grouped line price contains fields that cannot be projected into the report.");
            if (cii && price.Name == Ram + "NetPriceProductTradePrice" && price.Elements(Ram + "AppliedTradeAllowanceCharge").Any())
                throw new InvalidDataException("A selected grouped net price adjustment cannot be projected into the report.");
        }
    }

    private static void EnsureMappedLineNumberMetadata(XElement line, bool cii)
    {
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        var root = line.Ancestors().Last();
        var currencyFields = cii
            ? root.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "ApplicableHeaderTradeSettlement").Elements(Ram + "InvoiceCurrencyCode").Take(2).ToArray()
            : root.Elements(Cbc + "DocumentCurrencyCode").Take(2).ToArray();
        if (currencyFields.Length != 1 || currencyFields[0].HasElements || string.IsNullOrWhiteSpace(currencyFields[0].Value))
            throw new InvalidDataException("The grouped invoice currency is ambiguous.");
        var currency = currencyFields[0].Value;
        var amounts = cii
            ? line.Elements(Ram + "SpecifiedLineTradeAgreement").Elements().Where(element => element.Name == Ram + "GrossPriceProductTradePrice" || element.Name == Ram + "NetPriceProductTradePrice").Elements(Ram + "ChargeAmount")
                .Concat(line.Elements(Ram + "SpecifiedLineTradeSettlement").Elements(Ram + "SpecifiedTradeSettlementLineMonetarySummation").Elements(Ram + "LineTotalAmount"))
            : line.Elements(Cbc + "LineExtensionAmount").Concat(line.Elements(cac + "Price").Elements(Cbc + "PriceAmount"));
        foreach (var amount in amounts)
            if (amount.HasElements || amount.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration && attribute.Name != "currencyID") ||
                (amount.Attribute("currencyID") is { } amountCurrency && amountCurrency.Value != currency))
                throw new InvalidDataException("A selected grouped line amount has unsupported metadata or a conflicting currency.");
        var quantities = cii
            ? line.Elements(Ram + "SpecifiedLineTradeDelivery").Elements(Ram + "BilledQuantity")
                .Concat(line.Elements(Ram + "SpecifiedLineTradeAgreement").Elements().Where(element => element.Name == Ram + "GrossPriceProductTradePrice" || element.Name == Ram + "NetPriceProductTradePrice").Elements(Ram + "BasisQuantity"))
            : line.Elements().Where(element => element.Name == Cbc + "InvoicedQuantity" || element.Name == Cbc + "CreditedQuantity")
                .Concat(line.Elements(cac + "Price").Elements(Cbc + "BaseQuantity"));
        foreach (var quantity in quantities)
            if (quantity.HasElements || quantity.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration && attribute.Name != "unitCode"))
                throw new InvalidDataException("A selected grouped quantity or price basis has metadata that cannot be projected into the report.");
    }

    private static void EnsureMappedHeaderPeriods(XElement root, bool cii)
    {
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        var periods = cii ? root.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "ApplicableHeaderTradeSettlement").Elements(Ram + "BillingSpecifiedPeriod") : root.Elements(cac + "InvoicePeriod");
        EnsureMappedPeriods(periods, cii);
    }

    private static void EnsureMappedLinePeriods(XElement line, bool cii)
    {
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        var periods = cii ? line.Elements(Ram + "SpecifiedLineTradeSettlement").Elements(Ram + "BillingSpecifiedPeriod") : line.Elements(cac + "InvoicePeriod");
        EnsureMappedPeriods(periods, cii);
    }

    private static void EnsureMappedPeriods(IEnumerable<XElement> periods, bool cii)
    {
        var allowed = cii ? new HashSet<XName> { Ram + "StartDateTime", Ram + "EndDateTime" } : new HashSet<XName> { Cbc + "StartDate", Cbc + "EndDate" };
        foreach (var period in periods)
        {
            if (period.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
                period.Elements().Any(field => !allowed.Contains(field.Name)) ||
                period.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                throw new InvalidDataException("A grouped invoice period contains fields that cannot be projected into the report.");
            foreach (var field in period.Elements())
                if (field.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) || (!cii && field.HasElements))
                    throw new InvalidDataException("A grouped invoice period contains unsupported date metadata.");
        }
    }

    private static void EnsureMappedProductFields(XElement line, bool cii)
    {
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        var products = line.Elements(cii ? Ram + "SpecifiedTradeProduct" : cac + "Item").Take(2).ToArray();
        if (products.Length != 1) throw new InvalidDataException("A selected grouped line product is ambiguous.");
        var allowed = cii ? new HashSet<XName> { Ram + "Name", Ram + "Description", Ram + "SellerAssignedID", Ram + "BuyerAssignedID", Ram + "GlobalID" } :
            new HashSet<XName> { Cbc + "Name", Cbc + "Description", cac + "SellersItemIdentification", cac + "BuyersItemIdentification", cac + "StandardItemIdentification", cac + "ClassifiedTaxCategory", cac + "ManufacturerParty" };
        var product = products[0];
        if (product.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
            product.Elements().Any(field => !allowed.Contains(field.Name)) ||
            product.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
            throw new InvalidDataException("A selected grouped line product contains fields that cannot be projected into the report.");
    }

    private static void EnsureMappedLineNotes(XElement line, bool cii)
    {
        var notes = cii ? line.Elements(Ram + "AssociatedDocumentLineDocument").Elements(Ram + "IncludedNote") : line.Elements(Cbc + "Note");
        foreach (var note in notes)
        {
            if (note.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration))
                throw new InvalidDataException("A selected grouped line note has attributes that cannot be projected into the report.");
            if (!cii)
            {
                if (note.HasElements) throw new InvalidDataException("A selected grouped line note contains unsupported content.");
                continue;
            }
            if (note.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)) ||
                note.Elements().Any(element => element.Name != Ram + "Content" && element.Name != Ram + "SubjectCode") ||
                note.Elements().GroupBy(element => element.Name).Any(group => group.Count() > 1) ||
                note.Elements().Any(element => element.HasElements || element.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration)))
                throw new InvalidDataException("A selected grouped line note contains fields that cannot be projected into the report.");
        }
    }

    // Reporting retains adjustment indicators and amounts, and UBL price bases
    // used as gross price. Other component metadata has no mapped destination.
    private static void EnsureMappedAdjustmentFields(XElement line, bool cii)
    {
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        var priceAdjustments = cii
            ? line.Elements(Ram + "SpecifiedLineTradeAgreement").Elements(Ram + "GrossPriceProductTradePrice").Elements(Ram + "AppliedTradeAllowanceCharge")
            : line.Elements(cac + "Price").Elements(cac + "AllowanceCharge");
        var lineAdjustments = cii
            ? line.Elements(Ram + "SpecifiedLineTradeSettlement").Elements(Ram + "SpecifiedTradeAllowanceCharge")
            : line.Elements(cac + "AllowanceCharge");
        var root = line.Ancestors().Last();
        var currencyFields = cii
            ? root.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "ApplicableHeaderTradeSettlement").Elements(Ram + "InvoiceCurrencyCode").Take(2).ToArray()
            : root.Elements(Cbc + "DocumentCurrencyCode").Take(2).ToArray();
        if (currencyFields.Length != 1 || currencyFields[0].HasElements || string.IsNullOrWhiteSpace(currencyFields[0].Value))
            throw new InvalidDataException("The grouped invoice currency is ambiguous.");
        var currency = currencyFields[0].Value;
        void Check(IEnumerable<XElement> adjustments, bool price)
        {
            var allowed = cii ? new HashSet<XName> { Ram + "ChargeIndicator", Ram + "ActualAmount" } :
                price ? new HashSet<XName> { Cbc + "ChargeIndicator", Cbc + "Amount", Cbc + "BaseAmount" } :
                new HashSet<XName> { Cbc + "ChargeIndicator", Cbc + "Amount" };
            foreach (var adjustment in adjustments)
            {
                if (adjustment.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
                    adjustment.Elements().Any(field => !allowed.Contains(field.Name)) ||
                    adjustment.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                    throw new InvalidDataException("A selected grouped line adjustment contains fields that cannot be projected into the report.");
                var indicators = adjustment.Elements(cii ? Ram + "ChargeIndicator" : Cbc + "ChargeIndicator").Take(2).ToArray();
                if (indicators.Length != 1 || indicators[0].Attributes().Any(attribute => !attribute.IsNamespaceDeclaration))
                    throw new InvalidDataException("A selected grouped line adjustment has an ambiguous or unsupported indicator.");
                if (cii)
                {
                    XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
                    var indicator = indicators[0];
                    var values = indicator.Elements(udt + "Indicator").Take(2).ToArray();
                    if (values.Length != 1 || indicator.Elements().Any(field => field.Name != udt + "Indicator") ||
                        indicator.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)) || values[0].HasElements ||
                        values[0].Attributes().Any(attribute => !attribute.IsNamespaceDeclaration))
                        throw new InvalidDataException("A selected grouped line adjustment has unsupported indicator content.");
                }
                else if (indicators[0].HasElements)
                    throw new InvalidDataException("A selected grouped line adjustment has unsupported indicator content.");
                foreach (var amount in adjustment.Elements().Where(field => field.Name == Ram + "ActualAmount" || field.Name == Cbc + "Amount" || field.Name == Cbc + "BaseAmount"))
                    if (amount.HasElements || amount.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration && attribute.Name != "currencyID") ||
                        (amount.Attribute("currencyID") is { } amountCurrency && amountCurrency.Value != currency))
                        throw new InvalidDataException("A selected grouped line adjustment has an unsupported or conflicting amount currency.");
            }
        }
        Check(priceAdjustments, true);
        Check(lineAdjustments, false);
    }

    private static IReadOnlyList<FrenchReportingView15> ReadBidirectionalCii(byte[] source)
    {
        var pair = FrenchBidirectional15CiiReader.Read(source);
        return [pair.SelfBilled, pair.Inverse];
    }

    /// <summary>Builds from caller-authenticated, source-bound group views; the caller must authenticate their content.</summary>
    public static FrenchGroupedInvoiceReporting15Result CreateFromViews(byte[] xml, IReadOnlyList<FrenchReportingView15> views,
        FrenchGroupedInvoiceReporting15Context? context, FrenchExchangeSchemaValidator? sourceSchema = null, FrenchExchangeSchemaValidator? targetSchema = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(views);
        if (context is null || xml.Length > new XmlInputLimits().MaxBytes) return Incomplete("Source-bound group reporting context is required within input limits.");
        var snapshot = (byte[])xml.Clone();
        try
        {
            var hash = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
            if (!string.Equals(context.SourceSha256, hash, StringComparison.OrdinalIgnoreCase)) return Incomplete("The reporting context does not identify the exact source invoice.");
            var root = FrenchBoundedXml.Load(snapshot);
            var cii = root.Name == Cii + "CrossIndustryInvoice";
            var ubl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!cii && !ubl) return Incomplete("A UBL or CII invoice is required.");
            var processFields = cii
                ? root.Elements(Cii + "ExchangedDocumentContext").Elements(Ram + "BusinessProcessSpecifiedDocumentContextParameter").Elements(Ram + "ID").Take(2).ToArray()
                : root.Elements(Cbc + "ProfileID").Take(2).ToArray();
            if (processFields.Length != 1 || processFields[0].HasElements || processFields[0].Value is not ("S8" or "B8" or "M8" or "S9" or "B9" or "M9"))
                return Incomplete("The source does not identify a unique grouped invoice process.");
            if (sourceSchema is not null)
            {
                var check = sourceSchema.CheckInvoice(snapshot, new XmlInputLimits(), context.SourceSchemaAssessmentDate);
                if (!check.Complete || !check.SchemaConformant)
                    return new(false, [], check.Issues) { SourceSchemaChecked = check.Complete, SourceSchemaDescriptorSha256 = sourceSchema.DescriptorSha256 };
            }
            var allocatedViews = FrenchGroupedReportingHeaderReferences15.Apply(root, hash, views, context.HeaderReferences);
            return Build(hash, allocatedViews, context, sourceSchema, targetSchema, cii ? "CII" : "UBL");
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or FormatException or OverflowException or ArgumentException or InvalidOperationException)
        {
            return Incomplete("The grouped invoice could not be mapped: " + ex.Message);
        }
    }

    private static FrenchGroupedInvoiceReporting15Result Build(string hash, IReadOnlyList<FrenchReportingView15> views,
        FrenchGroupedInvoiceReporting15Context context, FrenchExchangeSchemaValidator? sourceSchema, FrenchExchangeSchemaValidator? targetSchema,
        string sourceSyntax)
    {
        if (views.Count is 0 or > 10000 || context.EnvelopesByInvoice is null || context.EnvelopesByInvoice.Count != views.Count ||
            views.Any(v => v is null || string.IsNullOrWhiteSpace(v.InvoiceId) || !string.Equals(v.SourceSha256, hash, StringComparison.OrdinalIgnoreCase)) ||
            views.Select(v => v.InvoiceId).Distinct(StringComparer.Ordinal).Count() != views.Count)
            return Incomplete("Every invoice group must be uniquely bound to the exact source and its own envelope.");
        if (context.AllocationsByInvoice is not null && context.AllocationsByInvoice.Keys.Any(key => !views.Any(v => v.InvoiceId == key)))
            return Incomplete("An allocation refers to an unknown invoice group.");
        if (context.PartySchemesByInvoice is not null && (context.PartySchemesByInvoice.Count > 10000 ||
            context.PartySchemesByInvoice.Any(item => item.Value is null || !views.Any(v => v.InvoiceId == item.Key))))
            return Incomplete("A party scheme refers to an unknown invoice group.");
        if (context.VatOnDebitsByInvoice is not null &&
            (context.VatOnDebitsByInvoice.Count != views.Count || context.VatOnDebitsByInvoice.Keys.Any(key => !views.Any(v => v.InvoiceId == key))))
            return Incomplete("VAT-on-debits facts must identify every derived invoice group exactly once.");
        var hasDelivery = views.Any(view => view.Delivery is not null);
        var deliveryFacts = context.HeaderDeliveryByInvoice is null ? null : new Dictionary<string, bool>(context.HeaderDeliveryByInvoice, StringComparer.Ordinal);
        if (hasDelivery && (deliveryFacts is null || deliveryFacts.Count != views.Count ||
            views.Any(view => !deliveryFacts.ContainsKey(view.InvoiceId) || (deliveryFacts[view.InvoiceId] && view.Delivery is null))))
            return Incomplete("Source-bound header delivery applicability is required for every invoice group.");
        if (!hasDelivery && deliveryFacts is not null)
            return Incomplete("Header delivery allocation was supplied without delivery data.");
        var hasPeriod = views.Any(view => view.BillingPeriodStart is not null || view.BillingPeriodEnd is not null);
        var periodFacts = context.HeaderBillingPeriodByInvoice is null ? null : new Dictionary<string, bool>(context.HeaderBillingPeriodByInvoice, StringComparer.Ordinal);
        if (hasPeriod && (periodFacts is null || periodFacts.Count != views.Count ||
            views.Any(view => !periodFacts.ContainsKey(view.InvoiceId) || (periodFacts[view.InvoiceId] && view.BillingPeriodStart is null && view.BillingPeriodEnd is null))))
            return Incomplete("Source-bound header billing period applicability is required for every invoice group.");
        if (!hasPeriod && periodFacts is not null)
            return Incomplete("Header billing period allocation was supplied without a period.");
        var hasDueDate = views.Any(view => view.DueDate is not null);
        var dueDateFacts = context.HeaderDueDateByInvoice is null ? null : new Dictionary<string, bool>(context.HeaderDueDateByInvoice, StringComparer.Ordinal);
        if (hasDueDate && (dueDateFacts is null || dueDateFacts.Count != views.Count ||
            views.Any(view => !dueDateFacts.ContainsKey(view.InvoiceId) || (dueDateFacts[view.InvoiceId] && view.DueDate is null))))
            return Incomplete("Source-bound payment due-date applicability is required for every invoice group.");
        if (!hasDueDate && dueDateFacts is not null)
            return Incomplete("Payment due-date allocation was supplied without a due date.");
        if (views.Any(view => view.Notes is null || view.Notes.Count > 10000))
            return Incomplete("The source-bound header notes are missing or exceed the limit.");
        var noteFacts = new Dictionary<string, IReadOnlyDictionary<int, bool>>(StringComparer.Ordinal);
        var suppliedNotes = context.HeaderNoteOccurrencesByInvoice;
        var hasNotes = views.Any(view => view.Notes.Count != 0);
        if (hasNotes && (suppliedNotes is null || suppliedNotes.Count != views.Count))
            return Incomplete("Source-bound header note decisions are required for every invoice group.");
        if (!hasNotes && suppliedNotes is not null)
            return Incomplete("Header note allocation was supplied without source notes.");
        long noteCount = 0;
        if (suppliedNotes is not null)
        {
            foreach (var view in views)
            {
                if (!suppliedNotes.TryGetValue(view.InvoiceId, out var supplied) || supplied is null || supplied.Count != view.Notes.Count ||
                    (noteCount += supplied.Count) > 100000 || supplied.Keys.Any(index => index < 0 || index >= view.Notes.Count))
                    return Incomplete("Header note occurrence decisions are incomplete or do not match the source-bound views.");
                noteFacts.Add(view.InvoiceId, new Dictionary<int, bool>(supplied));
            }
        }
        var documents = new List<FrenchGroupedInvoiceFlow10Document>();
        var transmissionIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var view in views)
        {
            if (!context.EnvelopesByInvoice.TryGetValue(view.InvoiceId, out var envelope) || envelope is null || !transmissionIds.Add(envelope.TransmissionId))
                return Incomplete("Each invoice group requires a distinct reporting envelope.");
            FrenchGroupedInvoiceAllocation15? allocation = null;
            context.AllocationsByInvoice?.TryGetValue(view.InvoiceId, out allocation);
            if (view.HasUnallocatedSourceHeaderData && (allocation is null || !allocation.HeaderAllocationComplete))
                return Incomplete("Header adjustments or tax representative data need authenticated allocation for every group.");
            if (allocation is not null && (!allocation.HeaderAllocationComplete || allocation.DocumentAdjustments is null))
                return Incomplete("Group header allocation is incomplete.");
            if (!view.HasUnallocatedSourceHeaderData && allocation is not null &&
                (allocation.DocumentAdjustments.Count != 0 || allocation.SellerTaxRepresentative is not null))
                return Incomplete("An allocation was supplied without corresponding unallocated source header data.");
            FrenchGroupedReportingPartySchemes15? schemes = null;
            context.PartySchemesByInvoice?.TryGetValue(view.InvoiceId, out schemes);
            var vatDueCode = view.VatDueDateCode;
            if (context.VatOnDebitsByInvoice is not null)
            {
                if (view.SourceSyntax != sourceSyntax) return Incomplete("The group's VAT context does not match the captured source syntax.");
                if (!context.VatOnDebitsByInvoice.TryGetValue(view.InvoiceId, out var vatFacts) || vatFacts is null ||
                    !string.Equals(vatFacts.InputSha256, hash, StringComparison.OrdinalIgnoreCase) ||
                    (vatFacts.IsServiceSupply != false && vatFacts.SellerOptedVatOnDebits != false &&
                        (vatFacts.IsServiceSupply is null || vatFacts.SellerOptedVatOnDebits is null)))
                    return Incomplete("A group's VAT-on-debits facts are unknown or not bound to the source invoice.");
                if (vatFacts.IsServiceSupply == true && vatFacts.SellerOptedVatOnDebits == true)
                {
                    if (view.SourceSyntax == "CII" && vatDueCode is (null or "5" or "29")) vatDueCode = "5";
                    else if (view.SourceSyntax == "UBL" && vatDueCode is (null or "3" or "35")) vatDueCode = "3";
                    else return Incomplete("A group's VAT due-date code conflicts with its authenticated VAT-on-debits facts or source syntax.");
                }
            }
            var adjustments = allocation?.DocumentAdjustments ?? view.DocumentAdjustments;
            if (adjustments is null || adjustments.Count > 10000 || adjustments.Any(adjustment => adjustment is null))
                return Incomplete("Group document adjustments are missing or ambiguous.");
            var taxExclusive = view.NetAmount;
            foreach (var adjustment in adjustments)
                taxExclusive = adjustment.IsCharge ? checked(taxExclusive + adjustment.Amount) : checked(taxExclusive - adjustment.Amount);
            var selected = view with
            {
                Seller = SelectReportingParty(view.Seller, schemes?.SellerIdScheme),
                Buyer = SelectReportingParty(view.Buyer, schemes?.BuyerIdScheme),
                ProfileId = "urn.cpro.gouv.fr:1p0:ereporting", HasUnallocatedSourceHeaderData = false, VatDueDateCode = vatDueCode,
                NetAmount = taxExclusive, DocumentAdjustments = adjustments,
                Delivery = deliveryFacts is not null && deliveryFacts[view.InvoiceId] ? view.Delivery : null,
                BillingPeriodStart = periodFacts is not null && periodFacts[view.InvoiceId] ? view.BillingPeriodStart : null,
                BillingPeriodEnd = periodFacts is not null && periodFacts[view.InvoiceId] ? view.BillingPeriodEnd : null,
                DueDate = dueDateFacts is not null && dueDateFacts[view.InvoiceId] ? view.DueDate : null,
                Notes = suppliedNotes is null ? [] : Array.AsReadOnly(view.Notes.Where((note, index) => noteFacts[view.InvoiceId][index]).ToArray()),
                SellerTaxRepresentative = allocation?.SellerTaxRepresentative ?? view.SellerTaxRepresentative,
                VatExemptionDescriptions = context.VatExemptionDescriptions
            };
            var document = FrenchReporting15DocumentBuilder.Create(envelope, [selected]);
            if (targetSchema is not null)
            {
                var check = targetSchema.CheckReporting(document.Xml, new XmlInputLimits(), context.TargetSchemaAssessmentDate);
                if (!check.Complete || !check.SchemaConformant)
                    return new(false, [], check.Issues) { SourceSchemaChecked = sourceSchema is not null, SourceSchemaDescriptorSha256 = sourceSchema?.DescriptorSha256 };
                document = document with { SelectedSchemaChecked = true, SchemaDescriptorSha256 = targetSchema.DescriptorSha256 };
            }
            documents.Add(new(view.InvoiceId, hash, document));
        }
        var issues = new List<Issue>
        {
            new("france-invoice-reporting-1.5", "information", "Selected grouped source fields were mapped; full source and reporting coverage is not established.")
        };
        if (views.SelectMany(view => view.Details).Any(detail => !string.IsNullOrWhiteSpace(detail.ItemDescription) ||
            !string.IsNullOrWhiteSpace(detail.SellerItemId) || !string.IsNullOrWhiteSpace(detail.BuyerItemId) ||
            !string.IsNullOrWhiteSpace(detail.StandardItemId) || !string.IsNullOrWhiteSpace(detail.StandardItemScheme)))
            issues.Add(new Issue("france-invoice-reporting-1.5", "information", "Source item details and identifiers have no mapped flow 10.1 product fields; source preservation is incomplete."));
        if (views.SelectMany(view => new[] { view.Seller, view.Buyer }).Any(party =>
            !string.IsNullOrWhiteSpace(party.Street) || !string.IsNullOrWhiteSpace(party.City) || !string.IsNullOrWhiteSpace(party.PostCode) ||
            !string.IsNullOrWhiteSpace(party.Endpoint) || !string.IsNullOrWhiteSpace(party.EndpointScheme)))
            issues.Add(new Issue("france-invoice-reporting-1.5", "information", "Source party address and endpoint details have no mapped flow 10.1 party fields; source preservation is incomplete."));
        return new(true, documents.AsReadOnly(), issues.AsReadOnly())
        { SourceSchemaChecked = sourceSchema is not null, SourceSchemaDescriptorSha256 = sourceSchema?.DescriptorSha256 };
    }

    private static FrenchReportingParty15 SelectReportingParty(FrenchReportingParty15 party, string? suppliedScheme)
    {
        var scheme = suppliedScheme ?? party.IdScheme;
        if (party.SourceLegalIdentifierMissing && scheme is ("0002" or "0228" or "0229"))
            throw new InvalidDataException("The selected reporting scheme requires a source legal identifier.");
        if (party.IdScheme is not null && suppliedScheme is ("0002" or "0228" or "0229") && party.IdScheme != suppliedScheme)
            throw new InvalidDataException("A supplied party scheme conflicts with the source legal identifier.");
        var id = FrenchReporting15Mapping.MapReportingPartyIdentifier(scheme, party.Id, party.VatId, party.Country, party.PostCode, party.Name);
        return party with { Id = id, IdScheme = scheme };
    }

    private static FrenchGroupedInvoiceReporting15Result Incomplete(string message) =>
        new(false, [], [new Issue("france-invoice-reporting-1.5", "information", message)]);
}
