// Extracts mapped bidirectional CII data for structured French reporting views.

using System.Globalization;
using System.Security.Cryptography;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Extracts the supported bidirectional CII fields and builds structured reporting views.</summary>
/// <remarks>The returned views are intermediate data, not serialized or validated reporting flows.</remarks>
public static class FrenchBidirectional15CiiReader
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";
    private static readonly XNamespace Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";

    public static (FrenchReportingView15 SelfBilled, FrenchReportingView15 Inverse) Read(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException("XML input exceeds the byte limit.");
        var snapshot = (byte[])xml.Clone();
        try
        {
            var views = ReadCore(snapshot, false);
            return (views[0], views[1]);
        }
        catch (Exception ex) when (ex is InvalidOperationException or OverflowException)
        {
            throw new InvalidDataException("Bidirectional CII data is incomplete or ambiguous.", ex);
        }
    }

    /// <summary>Reads bidirectional CII views with explicit XML input limits.</summary>
    public static (FrenchReportingView15 SelfBilled, FrenchReportingView15 Inverse) Read(byte[] xml, XmlInputLimits inputLimits)
    {
        using var limitScope = FrenchBoundedXml.UseLimits(inputLimits);
        return Read(xml);
    }

    /// <summary>Extracts intermediate views for an S8/B8/M8 multi-seller CII invoice.</summary>
    public static IReadOnlyList<FrenchReportingView15> ReadMultiSeller(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException("XML input exceeds the byte limit.");
        try { return ReadCore((byte[])xml.Clone(), true); }
        catch (Exception ex) when (ex is InvalidOperationException or OverflowException)
        {
            throw new InvalidDataException("Multi-seller CII data is incomplete or ambiguous.", ex);
        }
    }

    /// <summary>Reads multi-seller CII views with explicit XML input limits.</summary>
    public static IReadOnlyList<FrenchReportingView15> ReadMultiSeller(byte[] xml, XmlInputLimits inputLimits)
    {
        using var limitScope = FrenchBoundedXml.UseLimits(inputLimits);
        return ReadMultiSeller(xml);
    }

    internal static IReadOnlyList<FrenchReportingView15> ReadForUnit(byte[] xml, bool multiSeller, XmlInputLimits inputLimits)
    {
        using var limitScope = FrenchBoundedXml.UseLimits(inputLimits);
        if (xml.Length > inputLimits.MaxBytes) throw new InvalidDataException("XML input exceeds the byte limit.");
        try { return ReadCore((byte[])xml.Clone(), multiSeller, deriveMissingGross: true, preserveUnitXml: true); }
        catch (Exception ex) when (ex is InvalidOperationException or OverflowException) { throw new InvalidDataException("Grouped CII data is incomplete or ambiguous.", ex); }
    }

    private static IReadOnlyList<FrenchReportingView15> ReadCore(byte[] xml, bool multiSeller, bool deriveMissingGross = false, bool preserveUnitXml = false)
    {
        var root = FrenchBoundedXml.Load(xml);
        if (root.Name != Cii + "CrossIndustryInvoice") throw new InvalidDataException("A CII invoice is required.");
        var document = One(root, Cii + "ExchangedDocument");
        var context = One(root, Cii + "ExchangedDocumentContext");
        var transaction = One(root, Cii + "SupplyChainTradeTransaction");
        var agreement = One(transaction, Ram + "ApplicableHeaderTradeAgreement");
        var settlement = One(transaction, Ram + "ApplicableHeaderTradeSettlement");
        var seller = Party(One(agreement, Ram + "SellerTradeParty"));
        var buyer = Party(One(agreement, Ram + "BuyerTradeParty"), allowMissingLegalId: multiSeller);
        var invoiceId = Text(document, Ram + "ID");
        var notes = FrenchReporting15Mapping.MapNotes(document.Elements(Ram + "IncludedNote")
            .Select(note => new FrenchReportingNote(Optional(note, Ram + "SubjectCode"), Text(note, Ram + "Content"))), includeOtherNotes: true);
        var dateText = DateFields([One(document, Ram + "IssueDateTime")], Udt).Single();
        var issueDate = ReadCiiDate(dateText);
        var type = Text(document, Ram + "TypeCode");
        var process = Text(One(context, Ram + "BusinessProcessSpecifiedDocumentContextParameter"), Ram + "ID");
        var profile = context.Elements(Ram + "GuidelineSpecifiedDocumentContextParameter").SelectMany(x => x.Elements(Ram + "ID")).Select(x => x.Value).SingleOrDefault();
        var invoiceCurrency = Text(settlement, Ram + "InvoiceCurrencyCode");
        var accountingCurrency = Optional(settlement, Ram + "TaxCurrencyCode");
        var contractReferences = agreement.Elements(Ram + "ContractReferencedDocument")
            .SelectMany(reference => reference.Elements(Ram + "IssuerAssignedID")).Take(2).ToArray();
        if (contractReferences.Length > 1 || contractReferences.Any(id => id.HasElements))
            throw new InvalidDataException("Ambiguous CII contract reference.");
        var contractReference = contractReferences.SingleOrDefault()?.Value;
        DateOnly? PeriodDate(XElement parent, XName name)
        {
            var fields = DateFields(parent.Elements(Ram + "BillingSpecifiedPeriod").Elements(name), Udt);
            if (fields.Length > 1) throw new InvalidDataException("Ambiguous CII billing period date.");
            return fields.Length == 0 ? null : ReadCiiDate(fields[0]);
        }
        var billingPeriodStart = PeriodDate(settlement, Ram + "StartDateTime");
        var billingPeriodEnd = PeriodDate(settlement, Ram + "EndDateTime");
        // The unit writer restores delivery XML after allocation. Projecting it to a
        // single location first would reject legitimate repeated identifiers.
        var deliveryNode = preserveUnitXml ? null : transaction.Elements(Ram + "ApplicableHeaderTradeDelivery").SingleOrDefault();
        FrenchReportingDelivery15? delivery = null;
        if (deliveryNode is not null)
        {
            var shipTo = deliveryNode.Elements(Ram + "ShipToTradeParty").SingleOrDefault();
            var address = shipTo?.Elements(Ram + "PostalTradeAddress").SingleOrDefault();
            var location = shipTo?.Elements(Ram + "GlobalID").SingleOrDefault();
            var date = DateFields(deliveryNode.Elements(Ram + "ActualDeliverySupplyChainEvent").Elements(Ram + "OccurrenceDateTime"), Udt).SingleOrDefault();
            DateOnly? actualDate = date is null ? null : ReadCiiDate(date);
            delivery = new(shipTo is null ? null : Optional(shipTo, Ram + "Name"), location?.Value, (string?)location?.Attribute("schemeID"), actualDate,
                address is null ? null : Optional(address, Ram + "LineOne"), address is null ? null : Optional(address, Ram + "LineTwo"),
                address is null ? null : Optional(address, Ram + "CityName"), address is null ? null : Optional(address, Ram + "PostcodeCode"), address is null ? null : Optional(address, Ram + "CountryID"))
                { CountrySubdivision = address is null ? null : Optional(address, Ram + "CountrySubDivisionName"),
                  ThirdAddressLine = address is null ? null : Optional(address, Ram + "LineThree") };
            if (delivery.IsEmpty) delivery = null;
        }
        // Each installment can have its own due date. The unit writer restores
        // the selected terms verbatim, so it needs no synthetic common date.
        var dueDates = settlement.Elements(Ram + "SpecifiedTradePaymentTerms")
            .Select(term => DateFields(term.Elements(Ram + "DueDateDateTime"), Udt).SingleOrDefault())
            .OfType<XElement>().Select(ReadCiiDate).ToArray();
        DateOnly? dueDate = dueDates.Length == 0 || (preserveUnitXml && dueDates.Length > 1) ? null : dueDates.Single();
        var groups = new List<FrenchReportingGroup15>();
        var details = new List<FrenchReportingDetail15>();
        var groupSellers = new Dictionary<string, FrenchReportingParty15>(StringComparer.Ordinal);
        foreach (var line in transaction.Elements(Ram + "IncludedSupplyChainTradeLineItem"))
        {
            var lineDocument = One(line, Ram + "AssociatedDocumentLineDocument");
            var subtype = Optional(lineDocument, Ram + "LineStatusReasonCode");
            if (subtype == "INFORMATION") continue;
            if (subtype is not ("GROUP" or "DETAIL")) throw new InvalidDataException("A grouped invoice line requires a supported explicit subtype (BR-FR-MV-01).");
            var lineAgreement = One(line, Ram + "SpecifiedLineTradeAgreement");
            var lineSettlement = One(line, Ram + "SpecifiedLineTradeSettlement");
            var lineSeller = Text(One(One(lineAgreement, Ram + "ItemSellerTradeParty"), Ram + "SpecifiedLegalOrganization"), Ram + "ID");
            var refs = lineSettlement.Elements(Ram + "AdditionalReferencedDocument").ToArray();
            string Reference(string code)
            {
                var matching = refs.Where(r => Optional(r, Ram + "TypeCode") == "130" && Optional(r, Ram + "ReferenceTypeCode") == code).Take(2).ToArray();
                if (matching.Length != 1) throw new InvalidDataException("Missing or ambiguous CII invoiced-object reference.");
                return Text(matching[0], Ram + "IssuerAssignedID");
            }
            var lineInvoiceId = Reference("AFL");
            var monetary = One(lineSettlement, Ram + "SpecifiedTradeSettlementLineMonetarySummation");
            var net = Number(Text(monetary, Ram + "LineTotalAmount"));
            if (subtype == "GROUP")
            {
                if (multiSeller)
                {
                    var groupSeller = Party(One(lineAgreement, Ram + "ItemSellerTradeParty"));
                    if (groupSellers.TryGetValue(lineSeller, out var existingSeller) && existingSeller != groupSeller)
                        throw new InvalidDataException("Conflicting seller details across invoice groups.");
                    groupSellers[lineSeller] = groupSeller;
                }
                if (lineDocument.Element(Ram + "ParentLineID") is not null) throw new InvalidDataException("GROUP line cannot have a parent.");
                var totals = monetary.Elements(Ram + "TaxTotalAmount").ToArray();
                if (totals.Any(total => total.HasElements)) throw new InvalidDataException("A group tax amount is ambiguous.");
                var invoiceTax = totals.Where(x => (string?)x.Attribute("currencyID") == invoiceCurrency).ToArray();
                if (deriveMissingGross && accountingCurrency is null && totals.Length == 1 && totals[0].Attribute("currencyID") is null)
                    invoiceTax = totals;
                else if (deriveMissingGross && totals.Any(total => total.Attribute("currencyID") is null))
                    throw new InvalidDataException("A group tax amount has an ambiguous currency.");
                var vat = Number(invoiceTax.Single().Value);
                XElement[] accountingTotals = accountingCurrency is null ? [] : totals.Where(x => (string?)x.Attribute("currencyID") == accountingCurrency).Take(2).ToArray();
                if (accountingTotals.Length > 1 || (accountingCurrency is not null && accountingTotals.Length == 0 && !multiSeller))
                    throw new InvalidDataException("The group accounting-currency VAT amount is missing or ambiguous.");
                // MVMAP-01/02 replace BT-111 only when the group supplies EXT-FR-FE-182.
                if (multiSeller && accountingCurrency is not null && accountingTotals.Length == 0)
                {
                    var headerTotals = settlement.Elements(Ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Elements(Ram + "TaxTotalAmount")
                        .Where(amount => (string?)amount.Attribute("currencyID") == accountingCurrency).Take(2).ToArray();
                    if (headerTotals.Length > 1 || headerTotals.Any(amount => amount.HasElements))
                        throw new InvalidDataException("The invoice accounting-currency VAT amount is ambiguous.");
                    accountingTotals = headerTotals;
                }
                decimal? accounting = accountingTotals.Length == 0 ? null : Number(accountingTotals[0].Value);
                var previous = lineSettlement.Elements(Ram + "InvoiceReferencedDocument").SingleOrDefault();
                var previousDate = previous?.Element(Ram + "FormattedIssueDateTime")?.Element(Qdt + "DateTimeString");
                if (previousDate is not null && ((string?)previousDate.Attribute("format") != "102" || !DateOnly.TryParseExact(previousDate.Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)))
                    throw new InvalidDataException("Invalid previous invoice date.");
                var grossFields = monetary.Elements(Ram + "GrandTotalAmount").Take(2).ToArray();
                if (grossFields.Length > 1 || grossFields.Any(field => field.HasElements || ((string?)field.Attribute("currencyID") is string declared && declared != invoiceCurrency)))
                    throw new InvalidDataException("The group gross amount is ambiguous or has another currency.");
                decimal gross;
                if (grossFields.Length == 1) gross = Number(grossFields[0].Value);
                else
                {
                    if (!deriveMissingGross) throw new InvalidDataException("A group gross amount is required.");
                    gross = FrenchGroupedGross15.Derive(net, vat, lineInvoiceId == invoiceId, lineSeller, seller.Id, invoiceCurrency,
                        settlement.Elements(Ram + "SpecifiedTradeAllowanceCharge"), true);
                }
                groups.Add(new(lineSeller, lineInvoiceId, Reference("AVV"),
                    lineSettlement.Elements(Ram + "ApplicableTradeTax").Select(t => Optional(t, Ram + "DueDateTypeCode")).Where(x => x is not null).Distinct(StringComparer.Ordinal).SingleOrDefault(),
                    vat, accounting, net, gross, previous is null ? null : Optional(previous, Ram + "IssuerAssignedID"),
                    previousDate is null ? null : DateOnly.ParseExact(previousDate.Value, "yyyyMMdd", CultureInfo.InvariantCulture))
                { LineId = Text(lineDocument, Ram + "LineID") });
            }
            else
            {
                var netPrices = lineAgreement.Elements(Ram + "NetPriceProductTradePrice").ToArray();
                var grossPrices = lineAgreement.Elements(Ram + "GrossPriceProductTradePrice").ToArray();
                if (deriveMissingGross && netPrices.Concat(grossPrices).Any(p => p.Elements(Ram + "TypeCode").Take(2).Count() > 1 ||
                    p.Elements(Ram + "TypeCode").Any(t => t.HasElements || string.IsNullOrWhiteSpace(t.Value))))
                    throw new InvalidDataException("A typed price classification is ambiguous.");
                var priceElement = deriveMissingGross ? netPrices.Where(p => !p.Elements(Ram + "TypeCode").Any()).Single() : One(lineAgreement, Ram + "NetPriceProductTradePrice");
                var grossPriceElement = deriveMissingGross ? grossPrices.Where(p => !p.Elements(Ram + "TypeCode").Any()).SingleOrDefault() : grossPrices.SingleOrDefault();
                var price = Number(Text(priceElement, Ram + "ChargeAmount"));
                var priceBase = priceElement.Elements(Ram + "BasisQuantity").SingleOrDefault();
                var charges = new List<decimal>();
                var allowances = new List<decimal>();
                foreach (var adjustment in (grossPriceElement?.Elements(Ram + "AppliedTradeAllowanceCharge") ?? []))
                {
                    var indicator = Text(One(adjustment, Ram + "ChargeIndicator"), XName.Get("Indicator", "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100"));
                    var value = Number(Text(adjustment, Ram + "ActualAmount"));
                    if (indicator is "true" or "1") charges.Add(value);
                    else if (indicator is "false" or "0") allowances.Add(value);
                    else throw new InvalidDataException("Invalid adjustment indicator.");
                }
                var grossPrice = grossPriceElement is null ? null : Optional(grossPriceElement, Ram + "ChargeAmount");
                var grossBase = grossPriceElement?.Elements(Ram + "BasisQuantity").SingleOrDefault();
                var quantity = One(One(line, Ram + "SpecifiedLineTradeDelivery"), Ram + "BilledQuantity");
                var lineTax = lineSettlement.Elements(Ram + "ApplicableTradeTax").Where(t => Optional(t, Ram + "TypeCode") == "VAT").SingleOrDefault();
                var lineRate = lineTax is null ? null : Optional(lineTax, Ram + "RateApplicablePercent");
                var product = One(line, Ram + "SpecifiedTradeProduct");
                var standardItem = product.Elements(Ram + "GlobalID").SingleOrDefault();
                var lineCharges = new List<decimal>();
                var lineAllowances = new List<decimal>();
                var lineDeliverySource = preserveUnitXml ? null : One(line, Ram + "SpecifiedLineTradeDelivery");
                var shipTo = lineDeliverySource?.Elements(Ram + "ShipToTradeParty").SingleOrDefault();
                var lineAddress = shipTo?.Elements(Ram + "PostalTradeAddress").SingleOrDefault();
                var lineLocation = shipTo?.Elements(Ram + "GlobalID").SingleOrDefault();
                var lineDate = lineDeliverySource is null ? null : DateFields(lineDeliverySource.Elements(Ram + "ActualDeliverySupplyChainEvent").Elements(Ram + "OccurrenceDateTime"), Udt).SingleOrDefault();
                var lineDelivery = shipTo is null && lineDate is null ? null : new FrenchReportingDelivery15(shipTo is null ? null : Optional(shipTo, Ram + "Name"), lineLocation?.Value, (string?)lineLocation?.Attribute("schemeID"), lineDate is null ? null : ReadCiiDate(lineDate),
                    lineAddress is null ? null : Optional(lineAddress, Ram + "LineOne"), lineAddress is null ? null : Optional(lineAddress, Ram + "LineTwo"),
                    lineAddress is null ? null : Optional(lineAddress, Ram + "CityName"), lineAddress is null ? null : Optional(lineAddress, Ram + "PostcodeCode"),
                    lineAddress is null ? null : Optional(lineAddress, Ram + "CountryID"))
                    { CountrySubdivision = lineAddress is null ? null : Optional(lineAddress, Ram + "CountrySubDivisionName"),
                      ThirdAddressLine = lineAddress is null ? null : Optional(lineAddress, Ram + "LineThree") };
                foreach (var adjustment in lineSettlement.Elements(Ram + "SpecifiedTradeAllowanceCharge"))
                {
                    var indicator = Text(One(adjustment, Ram + "ChargeIndicator"), Udt + "Indicator");
                    var value = Number(Text(adjustment, Ram + "ActualAmount"));
                    if (indicator is "true" or "1") lineCharges.Add(value);
                    else if (indicator is "false" or "0") lineAllowances.Add(value);
                    else throw new InvalidDataException("Invalid line adjustment indicator.");
                }
                var previousReferences = lineSettlement.Elements(Ram + "InvoiceReferencedDocument").Take(10001).ToArray();
                if (previousReferences.Length > 10000) throw new InvalidDataException("Too many CII detail-line prior invoice references.");
                foreach (var reference in previousReferences)
                {
                    var identifiers = reference.Elements(Ram + "IssuerAssignedID").Take(2).ToArray();
                    var dates = reference.Elements(Ram + "FormattedIssueDateTime").Elements(Qdt + "DateTimeString").Take(2).ToArray();
                    if (identifiers.Length > 1 || identifiers.Any(id => id.HasElements) || dates.Length > 1 || dates.Any(d => d.HasElements || (string?)d.Attribute("format") != "102" ||
                        !DateOnly.TryParseExact(d.Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)))
                        throw new InvalidDataException("Invalid CII detail-line prior invoice reference.");
                }
                var previous = previousReferences.FirstOrDefault();
                var previousDates = previous?.Elements(Ram + "FormattedIssueDateTime").Elements(Qdt + "DateTimeString").Take(2).ToArray() ?? [];
                details.Add(new(Text(lineDocument, Ram + "LineID"), lineSeller, lineInvoiceId, price, net, charges.AsReadOnly(), allowances.AsReadOnly())
                {
                    Notes = Array.AsReadOnly(lineDocument.Elements(Ram + "IncludedNote")
                        .Select(note => new FrenchReportingNote(Optional(note, Ram + "SubjectCode"), Text(note, Ram + "Content"))).ToArray()),
                    Quantity = Number(quantity.Value), QuantityUnit = (string?)quantity.Attribute("unitCode"),
                    PriceBaseQuantity = priceBase is null ? null : Number(priceBase.Value), PriceBaseUnit = (string?)priceBase?.Attribute("unitCode"),
                    GrossUnitPrice = grossPrice is null ? null : Number(grossPrice),
                    GrossPriceBaseQuantity = grossPriceElement is null ? null : grossBase is null ? 1m : Number(grossBase.Value),
                    GrossPriceBaseUnit = (string?)grossBase?.Attribute("unitCode"),
                    ParentId = Optional(lineDocument, Ram + "ParentLineID"),
                    PreviousInvoiceId = previous is null ? null : Optional(previous, Ram + "IssuerAssignedID"),
                    PreviousInvoiceDate = previousDates.Length == 0 ? null : DateOnly.ParseExact(previousDates[0].Value, "yyyyMMdd", CultureInfo.InvariantCulture),
                    AdditionalPreviousInvoiceReferences = Array.AsReadOnly(previousReferences.Skip(1).Select(reference =>
                    {
                        var date = reference.Elements(Ram + "FormattedIssueDateTime").Elements(Qdt + "DateTimeString").SingleOrDefault();
                        return new FrenchReportingPriorInvoice15(Optional(reference, Ram + "IssuerAssignedID"), date is null ? null : DateOnly.ParseExact(date.Value, "yyyyMMdd", CultureInfo.InvariantCulture));
                    }).ToArray()),
                    Description = Optional(product, Ram + "Name"), ItemDescription = Optional(product, Ram + "Description"),
                    SellerItemId = Optional(product, Ram + "SellerAssignedID"), BuyerItemId = Optional(product, Ram + "BuyerAssignedID"),
                    StandardItemId = standardItem?.Value, StandardItemScheme = (string?)standardItem?.Attribute("schemeID"),
                    VatCategory = lineTax is null ? null : Optional(lineTax, Ram + "CategoryCode"),
                    VatRate = lineRate is null ? null : Number(lineRate),
                    VatExemptionCode = lineTax is null ? null : Optional(lineTax, Ram + "ExemptionReasonCode"),
                    BillingPeriodStart = PeriodDate(lineSettlement, Ram + "StartDateTime"),
                    BillingPeriodEnd = PeriodDate(lineSettlement, Ram + "EndDateTime"),
                    Delivery = lineDelivery is { IsEmpty: false } ? lineDelivery : null,
                    LineCharges = lineCharges.AsReadOnly(), LineAllowances = lineAllowances.AsReadOnly()
                });
            }
        }
        var taxes = settlement.Elements(Ram + "ApplicableTradeTax").Select(t => new FrenchReportingTax15(
            Text(t, Ram + "ExemptionReason"), Number(Text(t, Ram + "BasisAmount")), Number(Text(t, Ram + "CalculatedAmount")))
        {
            CategoryCode = Optional(t, Ram + "CategoryCode"),
            Rate = Optional(t, Ram + "RateApplicablePercent") is string rate ? Number(rate) : null,
            ExemptionCode = Optional(t, Ram + "ExemptionReasonCode")
        }).ToArray();
        IReadOnlyList<FrenchReportingView15> views;
        if (multiSeller) views = FrenchMultiSeller15Mapping.Split(process, type, buyer, groupSellers, groups, details, taxes);
        else
        {
            // BDMAP-01 falls back to the invoice BT-8 when a group omits EXT-FR-FE-180.
            if (groups.Any(group => group.VatDueDateCode is null))
            {
                var fields = settlement.Elements(Ram + "ApplicableTradeTax").Elements(Ram + "DueDateTypeCode").ToArray();
                if (fields.Any(field => field.HasElements || string.IsNullOrWhiteSpace(field.Value)))
                    throw new InvalidDataException("The invoice VAT due-date code is invalid.");
                var values = fields.Select(field => field.Value).Distinct(StringComparer.Ordinal).Take(2).ToArray();
                if (values.Length > 1) throw new InvalidDataException("The invoice VAT due-date code is ambiguous.");
                if (values.Length == 1)
                    groups = groups.Select(group => group.VatDueDateCode is null ? group with { VatDueDateCode = values[0] } : group).ToList();
            }
            var (self, inverse) = FrenchBidirectional15Mapping.Split(invoiceId, type, process, seller, buyer, groups, details, taxes);
            views = [self, inverse];
        }
        // Header-level data cannot be attributed safely to individual seller groups here.
        var unallocatedHeader = settlement.Elements(Ram + "SpecifiedTradeAllowanceCharge").Any() ||
            agreement.Elements(Ram + "SellerTaxRepresentativeTradeParty").Any();
        var sourceHash = Convert.ToHexString(SHA256.HashData(xml)).ToLowerInvariant();
        return Array.AsReadOnly(views.Select(view => view with { IssueDate = issueDate, DueDate = dueDate, InvoiceCurrency = invoiceCurrency, AccountingCurrency = accountingCurrency, ProfileId = profile, Notes = notes, Delivery = delivery, ContractReference = contractReference, BillingPeriodStart = billingPeriodStart, BillingPeriodEnd = billingPeriodEnd, SourceSha256 = sourceHash, SourceSyntax = "CII", HasUnallocatedSourceHeaderData = unallocatedHeader }).ToArray());
    }

    private static XElement[] DateFields(IEnumerable<XElement> wrappers, XNamespace dateNamespace)
    {
        var fields = new List<XElement>();
        foreach (var wrapper in wrappers)
        {
            var children = wrapper.Elements().ToArray();
            if (children.Length != 1 || children[0].Name != dateNamespace + "DateTimeString" && children[0].Name != dateNamespace + "DateTime")
                throw new InvalidDataException("A CII date field is missing or ambiguous.");
            fields.Add(children[0]);
        }
        return fields.ToArray();
    }

    private static DateOnly ReadCiiDate(XElement field) =>
        FrenchInvoice15DateSupplement.TryReadCiiDateTime(field, out var date) ? date : throw new InvalidDataException("Invalid CII date.");

    private static XElement One(XElement parent, XName name) => parent.Elements(name).Single();
    private static string Text(XElement parent, XName name) => One(parent, name).Value;
    private static string? Optional(XElement parent, XName name) => parent.Elements(name).SingleOrDefault()?.Value;
    private static FrenchReportingParty15 Party(XElement party, bool allowMissingLegalId = false)
    {
        var organizations = party.Elements(Ram + "SpecifiedLegalOrganization").Take(2).ToArray();
        if (organizations.Length > 1) throw new InvalidDataException("A party legal organization is ambiguous.");
        var identifiers = organizations.SingleOrDefault()?.Elements(Ram + "ID").Take(2).ToArray() ?? [];
        if (identifiers.Length > 1 || identifiers.Any(id => id.HasElements || string.IsNullOrWhiteSpace(id.Value)))
            throw new InvalidDataException("A party legal identifier is ambiguous.");
        var id = identifiers.SingleOrDefault();
        var address = party.Elements(Ram + "PostalTradeAddress").SingleOrDefault();
        var endpoint = party.Elements(Ram + "URIUniversalCommunication").SelectMany(x => x.Elements(Ram + "URIID")).SingleOrDefault();
        if (id is null && allowMissingLegalId)
        {
            foreach (var registration in party.Elements(Ram + "SpecifiedTaxRegistration"))
            {
                var taxIds = registration.Elements(Ram + "ID").Take(2).ToArray();
                if (taxIds.Length != 1 || taxIds[0].HasElements || string.IsNullOrWhiteSpace(taxIds[0].Value) ||
                    string.IsNullOrWhiteSpace((string?)taxIds[0].Attribute("schemeID")))
                    throw new InvalidDataException("A buyer tax identifier or its scheme is ambiguous.");
            }
        }
        var vat = party.Elements(Ram + "SpecifiedTaxRegistration").SelectMany(x => x.Elements(Ram + "ID"))
            .Where(x => (string?)x.Attribute("schemeID") == "VA").SingleOrDefault();
        if (id is null && (!allowMissingLegalId || (vat is not null && (vat.HasElements || string.IsNullOrWhiteSpace(vat.Value)))))
            throw new InvalidDataException("A party identifier is missing or ambiguous.");
        return new(id?.Value ?? vat?.Value ?? "", Text(party, Ram + "Name"))
        {
            SourceLegalIdentifierMissing = id is null,
            IdScheme = (string?)id?.Attribute("schemeID"),
            Street = address is null ? null : Optional(address, Ram + "LineOne"),
            City = address is null ? null : Optional(address, Ram + "CityName"),
            PostCode = address is null ? null : Optional(address, Ram + "PostcodeCode"),
            Country = address is null ? null : Optional(address, Ram + "CountryID"),
            VatId = vat?.Value, Endpoint = endpoint?.Value, EndpointScheme = (string?)endpoint?.Attribute("schemeID")
        };
    }
    internal static decimal Number(string value)
    {
        var digits = value.Count(char.IsAsciiDigit);
        var dot = value.IndexOf('.');
        if (digits == 0 || digits > 19 || (dot >= 0 && value.Length - dot - 1 > 6) ||
            !decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var result))
            throw new InvalidDataException("Amount is not exactly representable in the supported French format.");
        return result;
    }
}
