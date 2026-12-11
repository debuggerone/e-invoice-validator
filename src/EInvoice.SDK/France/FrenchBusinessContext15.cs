// Checks French business rules that need information outside invoice XML.

using EInvoice.Validation;
using System.Xml.Linq;

namespace EInvoice.SDK.France;

/// <summary>Caller-supplied delivery, deposit and line-seller facts for selected contextual rules.</summary>
public sealed record FrenchBusinessContext15Evidence(
    DateOnly ValidationDate,
    string? InvoiceType,
    bool? IsGoodsSupply,
    bool? DeliveryAddressDiffers,
    string? DeliveryAddressLine1,
    string? DeliveryCity,
    string? DeliveryPostalCode,
    string? DeliveryCountry,
    bool? DepositDateKnownAndDifferent,
    bool HasPaymentDueDate,
    bool? DeliveryDateKnownAndDifferent,
    bool HasDeliveryDateOrPeriod,
    IReadOnlyList<FrenchBusinessLineSeller15> LineSellers)
{
    /// <summary>Authenticated association of the single taxable entity and its representative, bound to the invoice.</summary>
    public FrenchSingleTaxableEntity15Association? SingleTaxableEntityAssociation { get; init; }
    /// <summary>Whether the transaction includes services, established independently of the XML.</summary>
    public bool? IsServiceSupply { get; init; }
    /// <summary>Whether the seller has opted for VAT on debits, established independently of the XML.</summary>
    public bool? SellerOptedVatOnDebits { get; init; }
    /// <summary>Invoice line whose delivery address is being assessed; null selects the header address.</summary>
    public string? DeliveryLineId { get; init; }
    /// <summary>Independently established advance-payment date, when known.</summary>
    public DateOnly? DepositPaymentDate { get; init; }
    /// <summary>Independently authenticated payment knowledge bound to the invoice bytes.</summary>
    public FrenchDepositPayment15Evidence? DepositPaymentEvidence { get; init; }
    /// <summary>Source-bound, independently authenticated date of payment for an already-paid invoice.</summary>
    public FrenchPaidPayment15Evidence? PaidPaymentEvidence { get; init; }
    /// <summary>Independently authenticated delivery facts, each bound to the exact source bytes.</summary>
    public IReadOnlyList<FrenchDeliveryAddress15Evidence>? DeliveryAddresses { get; init; }
    /// <summary>Source-bound, independently authenticated delivery and billing-period facts.</summary>
    public FrenchDeliveryDates15Evidence? DeliveryDates { get; init; }
}

/// <summary>External seller status for one group line of a multi-seller or bidirectional invoice.</summary>
public sealed record FrenchBusinessLineSeller15(string? BillingProcess, bool IsGroupWithoutParent, bool? SellerHasVatNumber, bool HasLineVatNumber)
{
    /// <summary>Optional document line identifier to bind the external evidence to a specific group.</summary>
    public string? LineId { get; init; }
}

/// <summary>Outcome of selected business-context checks, not a platform acceptance decision.</summary>
public sealed record FrenchBusinessContext15Result(bool Complete, IReadOnlyList<Issue> Issues);

/// <summary>Checks selected rules whose triggering facts are not determinable from XML alone.</summary>
public static class FrenchBusinessContext15
{
    private static readonly HashSet<string> Deposits = new(StringComparer.Ordinal) { "386", "500", "503" };
    private static readonly HashSet<string> MultiSellerProcesses = new(StringComparer.Ordinal) { "S8", "B8", "M8", "S9", "B9", "M9" };

    /// <summary>Binds ordered group-seller evidence to the exact invoice fields; external VAT status remains caller supplied.</summary>
    public static FrenchBusinessContext15Evidence BindInvoice(byte[] xml, FrenchBusinessContext15Evidence evidence) => BindInvoiceCore(xml, evidence, false);

    internal static FrenchBusinessContext15Evidence BindInvoiceWithoutDelivery(byte[] xml, FrenchBusinessContext15Evidence evidence) => BindInvoiceCore(xml, evidence, true);

    private static FrenchBusinessContext15Evidence BindInvoiceCore(byte[] xml, FrenchBusinessContext15Evidence evidence, bool skipDelivery)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(evidence.LineSellers);
        if (!skipDelivery && evidence.DeliveryLineId is not null && string.IsNullOrWhiteSpace(evidence.DeliveryLineId))
            throw new InvalidDataException("Invalid delivery line ID.");
        var root = FrenchBoundedXml.Load(xml);
        XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        static XElement? One(XElement? parent, XName name)
        {
            if (parent is null) return null;
            var elements = parent.Elements(name).Take(2).ToArray();
            if (elements.Length > 1) throw new InvalidDataException("Ambiguous group context field.");
            return elements.SingleOrDefault();
        }
        static string? Value(XElement? element)
        {
            if (element?.HasElements == true) throw new InvalidDataException("Mixed content in group context field.");
            return (string?)element;
        }
        string? process;
        string? deliveryStreet = null, deliveryCity = null, deliveryPostalCode = null, deliveryCountry = null;
        var groups = new List<(string? Id, bool HasVat)>();
        var lineIds = new HashSet<string>(StringComparer.Ordinal);
        if (root.Name == cii + "CrossIndustryInvoice")
        {
            process = Value(One(One(One(root, cii + "ExchangedDocumentContext"), ram + "BusinessProcessSpecifiedDocumentContextParameter"), ram + "ID"));
            var transaction = One(root, cii + "SupplyChainTradeTransaction");
            if (!skipDelivery)
            {
                XElement? delivery;
                if (evidence.DeliveryLineId is null) delivery = One(transaction, ram + "ApplicableHeaderTradeDelivery");
                else
                {
                    var matching = (transaction?.Elements(ram + "IncludedSupplyChainTradeLineItem") ?? [])
                        .Where(line => Value(One(One(line, ram + "AssociatedDocumentLineDocument"), ram + "LineID")) == evidence.DeliveryLineId).Take(2).ToArray();
                    if (matching.Length != 1) throw new InvalidDataException("Delivery line ID is missing or ambiguous.");
                    delivery = One(matching[0], ram + "SpecifiedLineTradeDelivery");
                }
                var address = One(One(delivery, ram + "ShipToTradeParty"), ram + "PostalTradeAddress");
                deliveryStreet = Value(One(address, ram + "LineOne"));
                deliveryCity = Value(One(address, ram + "CityName"));
                deliveryPostalCode = Value(One(address, ram + "PostcodeCode"));
                deliveryCountry = Value(One(address, ram + "CountryID"));
            }
            foreach (var line in (transaction?.Elements(ram + "IncludedSupplyChainTradeLineItem") ?? []).Where(_ => MultiSellerProcesses.Contains(process ?? "")))
            {
                var document = One(line, ram + "AssociatedDocumentLineDocument");
                var lineId = Value(One(document, ram + "LineID"));
                if (string.IsNullOrWhiteSpace(lineId) || !lineIds.Add(lineId)) throw new InvalidDataException("Missing or duplicate invoice line ID.");
                if (Value(One(document, ram + "LineStatusReasonCode")) != "GROUP" || !string.IsNullOrWhiteSpace(Value(One(document, ram + "ParentLineID")))) continue;
                groups.Add((lineId, line.Elements(ram + "SpecifiedLineTradeAgreement").Elements(ram + "ItemSellerTradeParty")
                    .Elements(ram + "SpecifiedTaxRegistration").Elements(ram + "ID").Any(id => (string?)id.Attribute("schemeID") == "VA" && !id.HasElements && !string.IsNullOrWhiteSpace(id.Value))));
            }
        }
        else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
        {
            if (!skipDelivery)
            {
                XElement? delivery;
                if (evidence.DeliveryLineId is null) delivery = One(root, cac + "Delivery");
                else
                {
                    var matching = root.Elements().Where(line => (line.Name == cac + "InvoiceLine" || line.Name == cac + "CreditNoteLine") &&
                        Value(One(line, cbc + "ID")) == evidence.DeliveryLineId).Take(2).ToArray();
                    if (matching.Length != 1) throw new InvalidDataException("Delivery line ID is missing or ambiguous.");
                    delivery = One(matching[0], cac + "Delivery");
                }
                var address = One(One(delivery, cac + "DeliveryLocation"), cac + "Address");
                deliveryStreet = Value(One(address, cbc + "StreetName"));
                deliveryCity = Value(One(address, cbc + "CityName"));
                deliveryPostalCode = Value(One(address, cbc + "PostalZone"));
                deliveryCountry = Value(One(One(address, cac + "Country"), cbc + "IdentificationCode"));
            }
            process = Value(One(root, cbc + "ProfileID"));
            var id = Value(One(root, cbc + "ID"));
            if (MultiSellerProcesses.Contains(process ?? "") && string.IsNullOrWhiteSpace(id)) throw new InvalidDataException("Missing invoice identifier for group references.");
            foreach (var line in root.Elements().Where(e => MultiSellerProcesses.Contains(process ?? "") && (e.Name == cac + "InvoiceLine" || e.Name == cac + "CreditNoteLine")))
            {
                var lineId = Value(One(line, cbc + "ID"));
                if (string.IsNullOrWhiteSpace(lineId) || !lineIds.Add(lineId)) throw new InvalidDataException("Missing or duplicate invoice line ID.");
                var references = line.Elements(cac + "BillingReference").Where(r => Value(One(One(r, cac + "InvoiceDocumentReference"), cbc + "ID")) == id &&
                    (One(One(r, cac + "InvoiceDocumentReference"), cbc + "DocumentStatusCode") is not null ||
                     One(One(r, cac + "BillingReferenceLine"), cbc + "ID") is not null)).Take(2).ToArray();
                if (references.Length > 1) throw new InvalidDataException("Ambiguous group reference.");
                var reference = references.SingleOrDefault();
                if (Value(One(One(reference, cac + "InvoiceDocumentReference"), cbc + "DocumentStatusCode")) != "GROUP" ||
                    !string.IsNullOrWhiteSpace(Value(One(One(reference, cac + "BillingReferenceLine"), cbc + "ID")))) continue;
                groups.Add((lineId, line.Elements(cac + "Item").Elements(cac + "ManufacturerParty").Elements(cac + "PartyTaxScheme")
                    .Where(scheme => (string?)scheme.Element(cac + "TaxScheme")?.Element(cbc + "ID") == "VAT")
                    .Elements(cbc + "CompanyID").Any(value => !value.HasElements && !string.IsNullOrWhiteSpace(value.Value))));
            }
        }
        else throw new InvalidDataException("Unsupported invoice syntax.");
        if (!MultiSellerProcesses.Contains(process ?? "")) groups.Clear();
        if (groups.Count > 10_000 || groups.Any(g => string.IsNullOrWhiteSpace(g.Id)) ||
            groups.Select(g => g.Id!).Distinct(StringComparer.Ordinal).Count() != groups.Count ||
            (evidence.LineSellers.Count != 0 && evidence.LineSellers.Count != groups.Count))
            throw new InvalidDataException("Group seller evidence does not match the invoice.");
        var bound = new List<FrenchBusinessLineSeller15>(groups.Count);
        for (var index = 0; index < groups.Count; index++)
        {
            var supplied = evidence.LineSellers.Count == 0 ? null : evidence.LineSellers[index];
            if (evidence.LineSellers.Count != 0 && supplied is null) throw new InvalidDataException("Missing group seller evidence.");
            if (supplied is not null && (!supplied.IsGroupWithoutParent || supplied.HasLineVatNumber != groups[index].HasVat ||
                (supplied.LineId is not null && supplied.LineId != groups[index].Id) ||
                (supplied.BillingProcess is not null && supplied.BillingProcess != process)))
                throw new InvalidDataException("Group seller evidence conflicts with the invoice.");
            bound.Add(new(process, true, supplied?.SellerHasVatNumber, groups[index].HasVat) { LineId = groups[index].Id });
        }
        static bool Conflicts(string? supplied, string? actual) => supplied is not null && !string.Equals(supplied, actual, StringComparison.Ordinal);
        if (!skipDelivery && (Conflicts(evidence.DeliveryAddressLine1, deliveryStreet) || Conflicts(evidence.DeliveryCity, deliveryCity) ||
            Conflicts(evidence.DeliveryPostalCode, deliveryPostalCode) || Conflicts(evidence.DeliveryCountry, deliveryCountry)))
            throw new InvalidDataException("Supplied delivery address does not match the invoice.");
        return evidence with { LineSellers = bound, DeliveryAddressLine1 = deliveryStreet, DeliveryCity = deliveryCity,
            DeliveryPostalCode = deliveryPostalCode, DeliveryCountry = deliveryCountry };
    }

    /// <summary>Checks source-bound multi-address evidence together with other independently supplied business context.</summary>
    public static FrenchBusinessContext15Result Check(byte[] xml, FrenchBusinessContext15Evidence evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(evidence);
        var delivery = FrenchDeliveryAddress15.Check(xml, evidence);
        var deliveryDates = FrenchDeliveryDate15.Check(xml, evidence);
        var deposit = evidence.DepositPaymentEvidence is null
            ? FrenchInvoice15DepositPaymentSupplement.Check(xml, evidence.DepositDateKnownAndDifferent, evidence.DepositPaymentDate)
            : FrenchInvoice15DepositPaymentSupplement.CheckWithEvidence(xml, evidence.DepositPaymentEvidence, evidence.DepositDateKnownAndDifferent, evidence.DepositPaymentDate);
        var paid = evidence.PaidPaymentEvidence is null ? null : FrenchInvoice15PaidProcessSupplement.CheckWithEvidence(xml, evidence.PaidPaymentEvidence);
        try
        {
            var other = CheckWithoutDelivery(BindInvoiceWithoutDelivery(xml, evidence));
            var combined = delivery.Issues.Concat(deliveryDates.Issues).Concat(deposit.Issues).Concat(paid?.Issues ?? []).Concat(other.Issues).ToArray();
            return new(delivery.Complete && deliveryDates.Complete && deposit.Complete && (paid?.Complete ?? true) && other.Complete, Array.AsReadOnly(combined));
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException)
        {
            return new(false, delivery.Issues.Concat(deliveryDates.Issues).Concat(deposit.Issues).Concat(paid?.Issues ?? []).Concat([new Issue("france-business-context-1.5", "information", "Other business context could not be bound unambiguously.")]).ToArray());
        }
    }

    public static FrenchBusinessContext15Result Check(FrenchBusinessContext15Evidence evidence) => CheckCore(evidence, false);

    internal static FrenchBusinessContext15Result CheckWithoutDelivery(FrenchBusinessContext15Evidence evidence) => CheckCore(evidence, true);

    private static FrenchBusinessContext15Result CheckCore(FrenchBusinessContext15Evidence evidence, bool skipDelivery)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(evidence.LineSellers);
        var issues = new List<Issue>();
        var complete = true;
        void Add(Issue issue)
        {
            if (issues.Count >= 1000) { complete = false; return; }
            issues.Add(issue);
        }
        void Error(string rule, string message) => Add(new Issue("france-business-context-1.5", "error", message, rule));
        void Missing(string rule) { complete = false; Add(new Issue("france-business-context-1.5", "information", "External business context was not supplied.", rule)); }
        if (!skipDelivery && evidence.ValidationDate >= new DateOnly(2027, 9, 1))
        {
            if (evidence.IsGoodsSupply is null) Missing("BR-FR-14");
            else if (evidence.IsGoodsSupply == true && evidence.DeliveryAddressDiffers is null) Missing("BR-FR-14");
            else if (evidence.IsGoodsSupply == true && evidence.DeliveryAddressDiffers == true &&
                     (string.IsNullOrWhiteSpace(evidence.DeliveryAddressLine1) || string.IsNullOrWhiteSpace(evidence.DeliveryCity) ||
                      string.IsNullOrWhiteSpace(evidence.DeliveryPostalCode) || string.IsNullOrWhiteSpace(evidence.DeliveryCountry)))
                Error("BR-FR-14", "A different goods-delivery address requires street, city, postal code and country.");
        }
        if (!skipDelivery)
        {
            if (string.IsNullOrWhiteSpace(evidence.InvoiceType)) Missing("BR-FR-CO-06");
            else if (Deposits.Contains(evidence.InvoiceType))
            {
                if (evidence.DepositDateKnownAndDifferent is null) Missing("BR-FR-CO-06");
                else if (evidence.DepositDateKnownAndDifferent == true && !evidence.HasPaymentDueDate)
                    Error("BR-FR-CO-06", "The known different deposit-payment date must be supplied.");
            }
        }
        if (!skipDelivery)
        {
            if (evidence.DeliveryDateKnownAndDifferent is null) Missing("BR-FR-CO-17");
            else if (evidence.DeliveryDateKnownAndDifferent == true && !evidence.HasDeliveryDateOrPeriod)
                Error("BR-FR-CO-17", "The known different delivery date or period must be supplied.");
        }
        if (evidence.LineSellers.Count > 10_000) throw new InvalidDataException("Too many contextual line sellers.");
        foreach (var line in evidence.LineSellers)
        {
            if (line is null) throw new InvalidDataException("Missing contextual line seller.");
            if (!line.IsGroupWithoutParent) continue;
            if (string.IsNullOrWhiteSpace(line.BillingProcess)) { Missing("BR-FR-MV-04"); continue; }
            if (!MultiSellerProcesses.Contains(line.BillingProcess)) continue;
            if (line.SellerHasVatNumber is null) Missing("BR-FR-MV-04");
            else if (line.SellerHasVatNumber == true && !line.HasLineVatNumber)
                Error("BR-FR-MV-04", "The group line requires the seller VAT identifier.");
        }
        return new(complete, issues.AsReadOnly());
    }
}
