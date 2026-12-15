// Extracts mapped bidirectional UBL data using externally supplied group gross amounts.

using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Extracts supported bidirectional UBL fields into structured reporting views.</summary>
/// <remarks>Group gross amounts have no assigned UBL 2.1 field and must be supplied and authenticated by the caller.</remarks>
public static class FrenchBidirectional15UblReader
{
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    public static (FrenchReportingView15 SelfBilled, FrenchReportingView15 Inverse) Read(byte[] xml, IReadOnlyDictionary<string, string> groupGrossAmounts)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(groupGrossAmounts);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes || groupGrossAmounts.Count > 10_000) throw new InvalidDataException("Input exceeds the configured limit.");
        var snapshot = (byte[])xml.Clone();
        var grossSnapshot = new Dictionary<string, string>(groupGrossAmounts, StringComparer.Ordinal);
        try
        {
            var views = ReadCore(snapshot, grossSnapshot, false);
            return (views[0], views[1]);
        }
        catch (Exception ex) when (ex is InvalidOperationException or OverflowException)
        {
            throw new InvalidDataException("Bidirectional UBL data is incomplete or ambiguous.", ex);
        }
    }

    /// <summary>Reads bidirectional UBL views with explicit XML input limits.</summary>
    public static (FrenchReportingView15 SelfBilled, FrenchReportingView15 Inverse) Read(byte[] xml, IReadOnlyDictionary<string, string> groupGrossAmounts, XmlInputLimits inputLimits)
    {
        using var limitScope = FrenchBoundedXml.UseLimits(inputLimits);
        return Read(xml, groupGrossAmounts);
    }

    /// <summary>Extracts intermediate views for an S8/B8/M8 multi-seller UBL document.</summary>
    public static IReadOnlyList<FrenchReportingView15> ReadMultiSeller(byte[] xml, IReadOnlyDictionary<string, string> groupGrossAmounts)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(groupGrossAmounts);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes || groupGrossAmounts.Count > 10_000) throw new InvalidDataException("Input exceeds the configured limit.");
        try { return ReadCore((byte[])xml.Clone(), new Dictionary<string, string>(groupGrossAmounts, StringComparer.Ordinal), true); }
        catch (Exception ex) when (ex is InvalidOperationException or OverflowException)
        {
            throw new InvalidDataException("Multi-seller UBL data is incomplete or ambiguous.", ex);
        }
    }

    /// <summary>Reads multi-seller UBL views with explicit XML input limits.</summary>
    public static IReadOnlyList<FrenchReportingView15> ReadMultiSeller(byte[] xml, IReadOnlyDictionary<string, string> groupGrossAmounts, XmlInputLimits inputLimits)
    {
        using var limitScope = FrenchBoundedXml.UseLimits(inputLimits);
        return ReadMultiSeller(xml, groupGrossAmounts);
    }

    internal static IReadOnlyList<FrenchReportingView15> ReadForUnit(byte[] xml, IReadOnlyDictionary<string, string>? groupGrossAmounts, bool multiSeller, XmlInputLimits inputLimits, bool preserveUnitXml = false)
    {
        using var limitScope = FrenchBoundedXml.UseLimits(inputLimits);
        if (xml.Length > inputLimits.MaxBytes) throw new InvalidDataException("XML input exceeds the byte limit.");
        var gross = groupGrossAmounts is null ? new Dictionary<string, string>(StringComparer.Ordinal) : new Dictionary<string, string>(groupGrossAmounts, StringComparer.Ordinal);
        try { return ReadCore((byte[])xml.Clone(), gross, multiSeller, true, preserveUnitXml); }
        catch (Exception ex) when (ex is InvalidOperationException or OverflowException) { throw new InvalidDataException("Grouped UBL data is incomplete or ambiguous.", ex); }
    }

    private static IReadOnlyList<FrenchReportingView15> ReadCore(byte[] xml, IReadOnlyDictionary<string, string> groupGrossAmounts, bool multiSeller, bool deriveMissingGross = false, bool preserveUnitXml = false)
    {
        if (groupGrossAmounts.Count > 10_000) throw new InvalidDataException("Too many supplied group amounts.");
        var root = FrenchBoundedXml.Load(xml);
        if (root.Name != XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") &&
            root.Name != XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            throw new InvalidDataException("A UBL invoice or credit note is required.");
        var seller = Party(One(One(root, Cac + "AccountingSupplierParty"), Cac + "Party"));
        var buyer = Party(One(One(root, Cac + "AccountingCustomerParty"), Cac + "Party"), allowMissingLegalId: multiSeller);
        var invoiceId = Text(root, Cbc + "ID");
        var notes = FrenchReporting15Mapping.MapNotes(root.Elements(Cbc + "Note").Select(note =>
        {
            if (note.HasElements) throw new InvalidDataException("Mixed content in invoice note.");
            var value = note.Value;
            return value.Length >= 5 && value[0] == '#' && value[4] == '#'
                ? new FrenchReportingNote(value.Substring(1, 3), value[5..])
                : new FrenchReportingNote(null, value);
        }), includeOtherNotes: true);
        var issueDate = ReadUblDate(One(root, Cbc + "IssueDate"));
        var type = Text(root, Cbc + (root.Name.LocalName == "Invoice" ? "InvoiceTypeCode" : "CreditNoteTypeCode"));
        var process = Text(root, Cbc + "ProfileID");
        var profile = Optional(root, Cbc + "CustomizationID");
        var currency = Text(root, Cbc + "DocumentCurrencyCode");
        var accountingCurrency = Optional(root, Cbc + "TaxCurrencyCode");
        var contractReferences = root.Elements(Cac + "ContractDocumentReference")
            .SelectMany(reference => reference.Elements(Cbc + "ID")).Take(2).ToArray();
        if (contractReferences.Length > 1 || contractReferences.Any(id => id.HasElements))
            throw new InvalidDataException("Ambiguous UBL contract reference.");
        var contractReference = contractReferences.SingleOrDefault()?.Value;
        DateOnly? PeriodDate(XElement parent, XName name)
        {
            var fields = parent.Elements(Cac + "InvoicePeriod").Elements(name).ToArray();
            if (fields.Length > 1) throw new InvalidDataException("Ambiguous UBL billing period date.");
            if (fields.Length == 0) return null;
            return ReadUblDate(fields[0]);
        }
        var billingPeriodStart = PeriodDate(root, Cbc + "StartDate");
        var billingPeriodEnd = PeriodDate(root, Cbc + "EndDate");
        // A unit's delivery is restored from the selected XML, including repeated
        // deliveries and address lines that cannot fit in a single reporting view.
        XElement? ViewDelivery(XElement parent) => preserveUnitXml ? null : parent.Elements(Cac + "Delivery").SingleOrDefault();
        var deliveryNode = ViewDelivery(root);
        FrenchReportingDelivery15? delivery = null;
        if (deliveryNode is not null)
        {
            var deliveryParty = deliveryNode.Elements(Cac + "DeliveryParty").SingleOrDefault();
            var location = deliveryNode.Elements(Cac + "DeliveryLocation").SingleOrDefault();
            var locationId = location?.Elements(Cbc + "ID").SingleOrDefault();
            var address = location?.Elements(Cac + "Address").SingleOrDefault();
            var date = deliveryNode.Elements(Cbc + "ActualDeliveryDate").SingleOrDefault();
            DateOnly? actualDate = date is null ? null : ReadUblDate(date);
            delivery = new(deliveryParty?.Element(Cac + "PartyName") is XElement partyName ? Optional(partyName, Cbc + "Name") : null,
                locationId?.Value, (string?)locationId?.Attribute("schemeID"), actualDate,
                address is null ? null : Optional(address, Cbc + "StreetName"), address is null ? null : Optional(address, Cbc + "AdditionalStreetName"),
                address is null ? null : Optional(address, Cbc + "CityName"), address is null ? null : Optional(address, Cbc + "PostalZone"),
                address?.Element(Cac + "Country") is XElement country ? Optional(country, Cbc + "IdentificationCode") : null)
                { CountrySubdivision = address is null ? null : Optional(address, Cbc + "CountrySubentity"),
                  ThirdAddressLine = address?.Elements(Cac + "AddressLine").SingleOrDefault() is XElement thirdLine ? Optional(thirdLine, Cbc + "Line") : null };
            if (delivery.IsEmpty) delivery = null;
        }
        var dueElements = FrenchUblDueDates.Read(root).ToArray();
        var multipleMeans = preserveUnitXml && root.Name.LocalName == "CreditNote";
        if ((!multipleMeans && dueElements.Length > 1) || dueElements.Any(element => element.HasElements) ||
            (multipleMeans && root.Elements(Cac + "PaymentMeans").Any(means => means.Elements(Cbc + "PaymentDueDate").Skip(1).Any())))
            throw new InvalidDataException("Ambiguous UBL payment due date.");
        var dueDates = dueElements.Select(ReadUblDate).ToArray();
        DateOnly? dueDate = dueDates.Length == 1 ? dueDates[0] : null;
        var groups = new List<FrenchReportingGroup15>();
        var details = new List<FrenchReportingDetail15>();
        var groupSellers = new Dictionary<string, FrenchReportingParty15>(StringComparer.Ordinal);
        var usedGross = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in root.Elements(Cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")))
        {
            var lineId = Text(line, Cbc + "ID");
            var references = line.Elements(Cac + "BillingReference").SelectMany(r => r.Elements(Cac + "InvoiceDocumentReference")).ToArray();
            bool IsGroupReference(XElement reference) => Optional(reference, Cbc + "ID") == invoiceId &&
                (reference.Element(Cbc + "DocumentStatusCode") is not null ||
                 reference.Parent?.Element(Cac + "BillingReferenceLine")?.Element(Cbc + "ID") is not null);
            var parentIds = line.Elements(Cac + "BillingReference")
                .Where(r => (string?)r.Element(Cac + "InvoiceDocumentReference")?.Element(Cbc + "ID") == invoiceId)
                .SelectMany(r => r.Elements(Cac + "BillingReferenceLine")).SelectMany(r => r.Elements(Cbc + "ID")).Select(x => x.Value).Take(2).ToArray();
            if (parentIds.Length > 1) throw new InvalidDataException("Ambiguous UBL parent line reference.");
            var parentId = parentIds.SingleOrDefault();
            var groupReferences = references.Where(IsGroupReference).Take(2).ToArray();
            if (groupReferences.Length > 1) throw new InvalidDataException("Ambiguous UBL group reference.");
            var mainReference = groupReferences.SingleOrDefault();
            var subtype = mainReference is null ? null : Optional(mainReference, Cbc + "DocumentStatusCode");
            if (subtype == "INFORMATION") continue;
            if (subtype is not ("GROUP" or "DETAIL")) throw new InvalidDataException("A grouped invoice line requires a supported explicit subtype (BR-FR-MV-01).");
            var lineSeller = Text(One(One(One(line, Cac + "Item"), Cac + "ManufacturerParty"), Cac + "PartyLegalEntity"), Cbc + "CompanyID");
            var identifiers = line.Elements(Cac + "DocumentReference").Where(reference => Optional(reference, Cbc + "DocumentTypeCode") == "130")
                .SelectMany(x => x.Elements(Cbc + "ID")).ToArray();
            string Reference(string scheme)
            {
                var matching = identifiers.Where(x => (string?)x.Attribute("schemeID") == scheme).Take(2).ToArray();
                if (matching.Length != 1 || matching[0].HasElements || string.IsNullOrWhiteSpace(matching[0].Value))
                    throw new InvalidDataException("Missing or ambiguous UBL invoiced-object reference.");
                return matching[0].Value;
            }
            var lineInvoiceId = Reference("AFL");
            var net = Number(Text(line, Cbc + "LineExtensionAmount"));
            if (subtype == "GROUP")
            {
                if (multiSeller)
                {
                    var groupSeller = Party(One(One(line, Cac + "Item"), Cac + "ManufacturerParty"));
                    if (groupSellers.TryGetValue(lineSeller, out var existingSeller) && existingSeller != groupSeller)
                        throw new InvalidDataException("Conflicting seller details across invoice groups.");
                    groupSellers[lineSeller] = groupSeller;
                }
                if (parentId is not null)
                    throw new InvalidDataException("GROUP line cannot have a parent.");
                var hasSuppliedGross = groupGrossAmounts.TryGetValue(lineId, out var gross);
                if (hasSuppliedGross && !usedGross.Add(lineId)) throw new InvalidDataException("Duplicate GROUP line identifier.");
                var totals = line.Elements(Cac + "TaxTotal").SelectMany(x => x.Elements(Cbc + "TaxAmount")).ToArray();
                var vat = Number(totals.Where(x => (string?)x.Attribute("currencyID") == currency).Single().Value);
                XElement[] accountingTotals = accountingCurrency is null ? [] : totals.Where(x => (string?)x.Attribute("currencyID") == accountingCurrency).Take(2).ToArray();
                if (accountingTotals.Length > 1 || (accountingCurrency is not null && accountingTotals.Length == 0 && !multiSeller))
                    throw new InvalidDataException("The group accounting-currency VAT amount is missing or ambiguous.");
                // MVMAP-01/02 replace BT-111 only when the group supplies EXT-FR-FE-182.
                if (multiSeller && accountingCurrency is not null && accountingTotals.Length == 0)
                {
                    var headerTotals = root.Elements(Cac + "TaxTotal").Elements(Cbc + "TaxAmount")
                        .Where(amount => (string?)amount.Attribute("currencyID") == accountingCurrency).Take(2).ToArray();
                    if (headerTotals.Length > 1 || headerTotals.Any(amount => amount.HasElements))
                        throw new InvalidDataException("The invoice accounting-currency VAT amount is ambiguous.");
                    accountingTotals = headerTotals;
                }
                decimal? accounting = accountingTotals.Length == 0 ? null : Number(accountingTotals[0].Value);
                decimal grossAmount;
                if (hasSuppliedGross) grossAmount = Number(gross!);
                else
                {
                    if (!deriveMissingGross) throw new InvalidDataException("A group gross amount is required.");
                    grossAmount = FrenchGroupedGross15.Derive(net, vat, lineInvoiceId == invoiceId, lineSeller, seller.Id, currency,
                        root.Elements(Cac + "AllowanceCharge"), false);
                }
                var previousReferences = references.Where(r => !IsGroupReference(r)).Take(2).ToArray();
                if (previousReferences.Length > 1) throw new InvalidDataException("Ambiguous UBL prior invoice reference.");
                var previous = previousReferences.SingleOrDefault();
                var previousDate = previous?.Elements(Cbc + "IssueDate").SingleOrDefault();
                groups.Add(new(lineSeller, lineInvoiceId, Reference("AVV"),
                    line.Elements(Cac + "InvoicePeriod").SelectMany(p => p.Elements(Cbc + "DescriptionCode")).Select(x => x.Value).Distinct(StringComparer.Ordinal).SingleOrDefault(),
                    vat, accounting, net, grossAmount, previous is null ? null : Optional(previous, Cbc + "ID"),
                    previousDate is null ? null : ReadUblDate(previousDate)) { LineId = lineId });
            }
            else
            {
                var priceElement = One(line, Cac + "Price");
                var price = Number(Text(priceElement, Cbc + "PriceAmount"));
                var priceBase = priceElement.Elements(Cbc + "BaseQuantity").SingleOrDefault();
                var charges = new List<decimal>();
                var allowances = new List<decimal>();
                foreach (var adjustment in priceElement.Elements(Cac + "AllowanceCharge"))
                {
                    var indicator = Text(adjustment, Cbc + "ChargeIndicator");
                    var value = Number(Text(adjustment, Cbc + "Amount"));
                    if (indicator is "true" or "1") charges.Add(value);
                    else if (indicator is "false" or "0") allowances.Add(value);
                    else throw new InvalidDataException("Invalid adjustment indicator.");
                }
                var grossAmounts = priceElement.Elements(Cac + "AllowanceCharge").SelectMany(a => a.Elements(Cbc + "BaseAmount"))
                    .Select(x => Number(x.Value)).Distinct().Take(2).ToArray();
                if (grossAmounts.Length > 1 && !preserveUnitXml) throw new InvalidDataException("Ambiguous UBL gross unit price.");
                var quantity = One(line, Cbc + (root.Name.LocalName == "Invoice" ? "InvoicedQuantity" : "CreditedQuantity"));
                var product = One(line, Cac + "Item");
                var lineTax = product.Elements(Cac + "ClassifiedTaxCategory")
                    .Where(t => (string?)t.Element(Cac + "TaxScheme")?.Element(Cbc + "ID") == "VAT").SingleOrDefault();
                var lineRate = lineTax is null ? null : Optional(lineTax, Cbc + "Percent");
                var standardItem = product.Elements(Cac + "StandardItemIdentification").SelectMany(x => x.Elements(Cbc + "ID")).SingleOrDefault();
                var lineCharges = new List<decimal>();
                var lineAllowances = new List<decimal>();
                var lineDeliveryNode = ViewDelivery(line);
                var lineParty = lineDeliveryNode?.Elements(Cac + "DeliveryParty").SingleOrDefault();
                var lineLocation = lineDeliveryNode?.Element(Cac + "DeliveryLocation")?.Elements(Cbc + "ID").SingleOrDefault();
                var lineAddress = lineDeliveryNode?.Element(Cac + "DeliveryLocation")?.Elements(Cac + "Address").SingleOrDefault();
                var lineDate = lineDeliveryNode?.Elements(Cbc + "ActualDeliveryDate").SingleOrDefault();
                var lineDelivery = lineDeliveryNode is null ? null : new FrenchReportingDelivery15(
                    lineParty?.Element(Cac + "PartyName") is XElement linePartyName ? Optional(linePartyName, Cbc + "Name") : null,
                    lineLocation?.Value, (string?)lineLocation?.Attribute("schemeID"), lineDate is null ? null : ReadUblDate(lineDate), lineAddress is null ? null : Optional(lineAddress, Cbc + "StreetName"),
                    lineAddress is null ? null : Optional(lineAddress, Cbc + "AdditionalStreetName"),
                    lineAddress is null ? null : Optional(lineAddress, Cbc + "CityName"),
                    lineAddress is null ? null : Optional(lineAddress, Cbc + "PostalZone"),
                    lineAddress?.Element(Cac + "Country") is XElement lineCountry ? Optional(lineCountry, Cbc + "IdentificationCode") : null)
                    { CountrySubdivision = lineAddress is null ? null : Optional(lineAddress, Cbc + "CountrySubentity"),
                      ThirdAddressLine = lineAddress?.Elements(Cac + "AddressLine").SingleOrDefault() is XElement thirdLine ? Optional(thirdLine, Cbc + "Line") : null };
                foreach (var adjustment in line.Elements(Cac + "AllowanceCharge"))
                {
                    var indicator = Text(adjustment, Cbc + "ChargeIndicator");
                    var value = Number(Text(adjustment, Cbc + "Amount"));
                    if (indicator is "true" or "1") lineCharges.Add(value);
                    else if (indicator is "false" or "0") lineAllowances.Add(value);
                    else throw new InvalidDataException("Invalid line adjustment indicator.");
                }
                var previousReferences = references.Where(r => !IsGroupReference(r)).Take(10001).ToArray();
                if (previousReferences.Length > 10000) throw new InvalidDataException("Too many UBL detail-line prior invoice references.");
                foreach (var reference in previousReferences)
                {
                    var previousIdentifiers = reference.Elements(Cbc + "ID").Take(2).ToArray();
                    var dates = reference.Elements(Cbc + "IssueDate").Take(2).ToArray();
                    if (previousIdentifiers.Length > 1 || previousIdentifiers.Any(id => id.HasElements) || dates.Length > 1 || dates.Any(d => !FrenchInvoice15DateSupplement.TryReadUblDate(d, out _)))
                        throw new InvalidDataException("Invalid UBL detail-line prior invoice reference.");
                }
                var previous = previousReferences.FirstOrDefault();
                var previousDate = previous?.Elements(Cbc + "IssueDate").SingleOrDefault();
                details.Add(new(lineId, lineSeller, lineInvoiceId, price, net, charges.AsReadOnly(), allowances.AsReadOnly())
                {
                    Notes = Array.AsReadOnly(line.Elements(Cbc + "Note").Select(note =>
                    {
                        if (note.HasElements) throw new InvalidDataException("Mixed content in invoice line note.");
                        var value = note.Value;
                        return value.Length >= 5 && value[0] == '#' && value[4] == '#'
                            ? new FrenchReportingNote(value.Substring(1, 3), value[5..])
                            : new FrenchReportingNote(null, value);
                    }).ToArray()),
                    Quantity = Number(quantity.Value), QuantityUnit = (string?)quantity.Attribute("unitCode"),
                    PriceBaseQuantity = priceBase is null ? null : Number(priceBase.Value), PriceBaseUnit = (string?)priceBase?.Attribute("unitCode"),
                    // Multiple source adjustments can have distinct bases. The unit writer
                    // restores each signed amount from its own Price/AllowanceCharge.
                    GrossUnitPrice = grossAmounts.Length == 1 ? grossAmounts[0] : null,
                    // The single UBL price basis applies to the net price and its gross base.
                    GrossPriceBaseQuantity = grossAmounts.Length != 1 ? null : priceBase is null ? 1m : Number(priceBase.Value),
                    GrossPriceBaseUnit = grossAmounts.Length == 1 ? (string?)priceBase?.Attribute("unitCode") : null,
                    ParentId = parentId,
                    PreviousInvoiceId = previous is null ? null : Optional(previous, Cbc + "ID"),
                    PreviousInvoiceDate = previousDate is null ? null : ReadUblDate(previousDate),
                    AdditionalPreviousInvoiceReferences = Array.AsReadOnly(previousReferences.Skip(1).Select(reference =>
                    {
                        var date = reference.Elements(Cbc + "IssueDate").SingleOrDefault();
                        return new FrenchReportingPriorInvoice15(Optional(reference, Cbc + "ID"), date is null ? null : ReadUblDate(date));
                    }).ToArray()),
                    Description = Optional(product, Cbc + "Name"), ItemDescription = Optional(product, Cbc + "Description"),
                    SellerItemId = product.Element(Cac + "SellersItemIdentification") is XElement sellerItem ? Optional(sellerItem, Cbc + "ID") : null,
                    BuyerItemId = product.Element(Cac + "BuyersItemIdentification") is XElement buyerItem ? Optional(buyerItem, Cbc + "ID") : null,
                    StandardItemId = standardItem?.Value, StandardItemScheme = (string?)standardItem?.Attribute("schemeID"),
                    VatCategory = lineTax is null ? null : Optional(lineTax, Cbc + "ID"),
                    VatRate = lineRate is null ? null : Number(lineRate),
                    VatExemptionCode = lineTax is null ? null : Optional(lineTax, Cbc + "TaxExemptionReasonCode"),
                    BillingPeriodStart = PeriodDate(line, Cbc + "StartDate"),
                    BillingPeriodEnd = PeriodDate(line, Cbc + "EndDate"),
                    Delivery = lineDelivery is { IsEmpty: false } ? lineDelivery : null,
                    LineCharges = lineCharges.AsReadOnly(), LineAllowances = lineAllowances.AsReadOnly()
                });
            }
        }
        var taxes = root.Elements(Cac + "TaxTotal").SelectMany(t => t.Elements(Cac + "TaxSubtotal")).Select(t => new FrenchReportingTax15(
            Text(One(t, Cac + "TaxCategory"), Cbc + "TaxExemptionReason"), Number(Text(t, Cbc + "TaxableAmount")), Number(Text(t, Cbc + "TaxAmount")))
        {
            CategoryCode = Optional(One(t, Cac + "TaxCategory"), Cbc + "ID"),
            Rate = Optional(One(t, Cac + "TaxCategory"), Cbc + "Percent") is string rate ? Number(rate) : null,
            ExemptionCode = Optional(One(t, Cac + "TaxCategory"), Cbc + "TaxExemptionReasonCode")
        }).ToArray();
        if (groupGrossAmounts.Keys.Any(key => !usedGross.Contains(key))) throw new InvalidDataException("Unmatched externally supplied group gross amount.");
        IReadOnlyList<FrenchReportingView15> views;
        if (multiSeller) views = FrenchMultiSeller15Mapping.Split(process, type, buyer, groupSellers, groups, details, taxes);
        else
        {
            // BDMAP-01 falls back to the invoice BT-8 when a group omits EXT-FR-FE-180.
            if (groups.Any(group => group.VatDueDateCode is null))
            {
                var fields = root.Elements(Cac + "InvoicePeriod").Elements(Cbc + "DescriptionCode").ToArray();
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
        var unallocatedHeader = root.Elements(Cac + "AllowanceCharge").Any() || root.Elements(Cac + "TaxRepresentativeParty").Any();
        var sourceHash = Convert.ToHexString(SHA256.HashData(xml)).ToLowerInvariant();
        var orderedEvidence = groupGrossAmounts.OrderBy(item => item.Key, StringComparer.Ordinal).ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal);
        var evidenceHash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(orderedEvidence))).ToLowerInvariant();
        return Array.AsReadOnly(views.Select(view => view with { IssueDate = issueDate, DueDate = dueDate, InvoiceCurrency = currency, AccountingCurrency = accountingCurrency, ProfileId = profile, Notes = notes, Delivery = delivery, ContractReference = contractReference, BillingPeriodStart = billingPeriodStart, BillingPeriodEnd = billingPeriodEnd, SourceSha256 = sourceHash, SourceSyntax = "UBL", GroupGrossEvidenceSha256 = evidenceHash, HasUnallocatedSourceHeaderData = unallocatedHeader }).ToArray());
    }

    private static DateOnly ReadUblDate(XElement field) =>
        FrenchInvoice15DateSupplement.TryReadUblDate(field, out var date) ? date : throw new InvalidDataException("Invalid UBL date.");

    private static XElement One(XElement parent, XName name) => parent.Elements(name).Single();
    private static string Text(XElement parent, XName name) => One(parent, name).Value;
    private static string? Optional(XElement parent, XName name) => parent.Elements(name).SingleOrDefault()?.Value;
    private static decimal Number(string value) => FrenchBidirectional15CiiReader.Number(value);
    private static FrenchReportingParty15 Party(XElement party, bool allowMissingLegalId = false)
    {
        var legal = One(party, Cac + "PartyLegalEntity");
        var identifiers = legal.Elements(Cbc + "CompanyID").Take(2).ToArray();
        if (identifiers.Length > 1 || identifiers.Any(id => id.HasElements || string.IsNullOrWhiteSpace(id.Value)))
            throw new InvalidDataException("A party legal identifier is ambiguous.");
        var id = identifiers.SingleOrDefault();
        var address = party.Elements(Cac + "PostalAddress").SingleOrDefault();
        var endpoint = party.Elements(Cbc + "EndpointID").SingleOrDefault();
        if (id is null && allowMissingLegalId)
        {
            foreach (var registration in party.Elements(Cac + "PartyTaxScheme"))
            {
                var schemes = registration.Elements(Cac + "TaxScheme").Take(2).ToArray();
                var codes = schemes.Length == 1 ? schemes[0].Elements(Cbc + "ID").Take(2).ToArray() : [];
                if (codes.Length != 1 || codes[0].HasElements || string.IsNullOrWhiteSpace(codes[0].Value))
                    throw new InvalidDataException("A buyer tax scheme is ambiguous.");
                if (codes[0].Value == "VAT")
                {
                    var vatIds = registration.Elements(Cbc + "CompanyID").Take(2).ToArray();
                    if (vatIds.Length != 1 || vatIds[0].HasElements || string.IsNullOrWhiteSpace(vatIds[0].Value))
                        throw new InvalidDataException("The buyer VAT identifier is ambiguous.");
                }
            }
        }
        var vat = party.Elements(Cac + "PartyTaxScheme").Where(t => (string?)t.Element(Cac + "TaxScheme")?.Element(Cbc + "ID") == "VAT")
            .SelectMany(t => t.Elements(Cbc + "CompanyID")).SingleOrDefault();
        if (id is null && (!allowMissingLegalId || (vat is not null && (vat.HasElements || string.IsNullOrWhiteSpace(vat.Value)))))
            throw new InvalidDataException("A party identifier is missing or ambiguous.");
        return new(id?.Value ?? vat?.Value ?? "", Text(legal, Cbc + "RegistrationName"))
        {
            SourceLegalIdentifierMissing = id is null,
            IdScheme = (string?)id?.Attribute("schemeID"),
            Street = address is null ? null : Optional(address, Cbc + "StreetName"),
            City = address is null ? null : Optional(address, Cbc + "CityName"),
            PostCode = address is null ? null : Optional(address, Cbc + "PostalZone"),
            Country = address?.Element(Cac + "Country") is XElement country ? Optional(country, Cbc + "IdentificationCode") : null,
            VatId = vat?.Value, Endpoint = endpoint?.Value, EndpointScheme = (string?)endpoint?.Attribute("schemeID")
        };
    }
}
