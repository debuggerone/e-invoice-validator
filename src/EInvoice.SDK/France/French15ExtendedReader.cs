// Reads selected AFNOR 1.5 EXTENDED invoice fields without rounding XML amounts.

using System.Xml.Linq;

namespace EInvoice.SDK.France;

/// <summary>One price or settlement adjustment; amounts retain their original XML lexical representation.</summary>
public sealed record French15Adjustment(string? ChargeIndicator, string? Amount, string? Reason,
    string? ReasonCode, string? ReasonCodeList, IReadOnlyList<string> TaxInclusiveAmounts);

/// <summary>One unrounded XML amount and its optional declared currency.</summary>
public sealed record French15LexicalAmount(string Value, string? Currency);

/// <summary>One unrounded XML quantity and its optional unit code.</summary>
public sealed record French15LexicalQuantity(string Value, string? UnitCode);

/// <summary>One mapped effective net-price group, including repeated values for independent validation.</summary>
public sealed record French15EffectivePrice(IReadOnlyList<French15LexicalAmount> Amounts, IReadOnlyList<French15LexicalQuantity> Bases);

/// <summary>A prior-invoice reference and its optional original date text and format code.</summary>
public sealed record French15PriorInvoiceReference(string? Id, string? IssueDate, string? DateFormat);

/// <summary>Selected AFNOR 1.5 line extensions. A missing value is not invented during parsing.</summary>
public sealed record French15ExtendedLine(string? LineId, IReadOnlyList<string> TaxInclusiveNetPrices, IReadOnlyList<string> TaxInclusiveGrossPrices,
    IReadOnlyList<French15Adjustment> PriceAdjustments, IReadOnlyList<French15Adjustment> SettlementAdjustments,
    IReadOnlyList<string> ProductCharacteristicLists)
{
    public string? LineSubtype { get; init; }
    public string? ParentLineId { get; init; }
    /// <summary>AFL object-reference values; their business meaning depends on the invoice framework.</summary>
    public IReadOnlyList<string> AflReferenceIds { get; init; } = [];
    public IReadOnlyList<string> SellerVatIds { get; init; } = [];
    public IReadOnlyList<French15LexicalAmount> LineTaxAmounts { get; init; } = [];
    public IReadOnlyList<French15LexicalAmount> LineGrossAmounts { get; init; } = [];
    public IReadOnlyList<French15PriorInvoiceReference> PriorInvoiceReferences { get; init; } = [];
    /// <summary>Mapped Factur-X effective net-price groups; values retain their lexical representation.</summary>
    public IReadOnlyList<French15EffectivePrice> EffectiveNetPrices { get; init; } = [];
}

/// <summary>Selected AFNOR 1.5 document and line extensions; not a complete invoice model or validation result.</summary>
public sealed record French15ExtendedInvoice(IReadOnlyList<French15Adjustment> DocumentAdjustments,
    IReadOnlyList<string> TaxInclusiveTaxBases, IReadOnlyList<French15ExtendedLine> Lines);

/// <summary>Reads currently mapped CII and UBL 2.1 fields; unassigned future UBL mappings are not inferred.</summary>
public static class French15ExtendedReader
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
    private static readonly XNamespace Qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    public static French15ExtendedInvoice Read(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var root = FrenchBoundedXml.Load(xml);
        if (root.Name == Cii + "CrossIndustryInvoice") return ReadCii(root);
        if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
            root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2")) return ReadUbl(root);
        throw new InvalidDataException("Expected a CII or UBL invoice document.");
    }

    private static French15ExtendedInvoice ReadCii(XElement root)
    {
        var transaction = root.Element(Cii + "SupplyChainTradeTransaction");
        var settlement = transaction?.Element(Ram + "ApplicableHeaderTradeSettlement");
        var adjustments = (settlement?.Elements(Ram + "SpecifiedTradeAllowanceCharge") ?? []).Select(CiiAdjustment).ToArray();
        var taxBases = (settlement?.Elements(Ram + "ApplicableTradeTax") ?? []).SelectMany(t => t.Elements(Ram + "GrandTotalAmount")).Select(x => x.Value).ToArray();
        var lines = (transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? []).Select(line =>
        {
            var agreement = line.Element(Ram + "SpecifiedLineTradeAgreement");
            var net = agreement?.Element(Ram + "NetPriceProductTradePrice");
            var gross = agreement?.Element(Ram + "GrossPriceProductTradePrice");
            var lineSettlement = line.Element(Ram + "SpecifiedLineTradeSettlement");
            var lineId = (string?)line.Element(Ram + "AssociatedDocumentLineDocument")?.Element(Ram + "LineID");
            var netGross = (net?.Elements(Ram + "IncludedTradeTax") ?? []).SelectMany(t => t.Elements(Ram + "GrandTotalAmount")).Select(x => x.Value).ToArray();
            var grossGross = (gross?.Elements(Ram + "IncludedTradeTax") ?? []).SelectMany(t => t.Elements(Ram + "GrandTotalAmount")).Select(x => x.Value).ToArray();
            var price = (gross?.Elements(Ram + "AppliedTradeAllowanceCharge") ?? []).Select(CiiAdjustment).ToArray();
            var charges = (lineSettlement?.Elements(Ram + "SpecifiedTradeAllowanceCharge") ?? []).Select(CiiAdjustment).ToArray();
            var lists = (line.Element(Ram + "SpecifiedTradeProduct")?.Elements(Ram + "ApplicableProductCharacteristic") ?? [])
                .Select(p => (string?)p.Element(Ram + "TypeCode")?.Attribute("listID"))
                .Where(x => x is not null).Select(x => x!).ToArray();
            var totals = lineSettlement?.Elements(Ram + "SpecifiedTradeSettlementLineMonetarySummation") ?? [];
            return new French15ExtendedLine(lineId, Array.AsReadOnly(netGross), Array.AsReadOnly(grossGross), Array.AsReadOnly(price), Array.AsReadOnly(charges), Array.AsReadOnly(lists))
            {
                EffectiveNetPrices = Array.AsReadOnly((agreement?.Elements(Ram + "EffectiveNetProductTradePrice") ?? []).Select(group =>
                    new French15EffectivePrice(
                        Array.AsReadOnly(group.Elements(Ram + "ChargeAmount").Select(e => new French15LexicalAmount(e.Value, (string?)e.Attribute("currencyID"))).ToArray()),
                        Array.AsReadOnly(group.Elements(Ram + "BasisQuantity").Select(e => new French15LexicalQuantity(e.Value, (string?)e.Attribute("unitCode"))).ToArray()))).ToArray()),
                LineSubtype = (string?)line.Element(Ram + "AssociatedDocumentLineDocument")?.Element(Ram + "LineStatusReasonCode"),
                ParentLineId = (string?)line.Element(Ram + "AssociatedDocumentLineDocument")?.Element(Ram + "ParentLineID"),
                AflReferenceIds = Array.AsReadOnly((lineSettlement?.Elements(Ram + "AdditionalReferencedDocument") ?? [])
                    .Where(d => (string?)d.Element(Ram + "TypeCode") == "130" && (string?)d.Element(Ram + "ReferenceTypeCode") == "AFL")
                    .Elements(Ram + "IssuerAssignedID").Select(e => e.Value).ToArray()),
                SellerVatIds = Array.AsReadOnly((agreement?.Elements(Ram + "ItemSellerTradeParty") ?? []).Elements(Ram + "SpecifiedTaxRegistration").Elements(Ram + "ID")
                    .Where(e => (string?)e.Attribute("schemeID") == "VA").Select(e => e.Value).ToArray()),
                LineTaxAmounts = Array.AsReadOnly(totals.Elements(Ram + "TaxTotalAmount").Select(e => new French15LexicalAmount(e.Value, (string?)e.Attribute("currencyID"))).ToArray()),
                LineGrossAmounts = Array.AsReadOnly(totals.Elements(Ram + "GrandTotalAmount").Select(e => new French15LexicalAmount(e.Value, (string?)e.Attribute("currencyID"))).ToArray()),
                PriorInvoiceReferences = Array.AsReadOnly((lineSettlement?.Elements(Ram + "InvoiceReferencedDocument") ?? []).Select(e =>
                    new French15PriorInvoiceReference((string?)e.Element(Ram + "IssuerAssignedID"),
                        (string?)e.Element(Ram + "FormattedIssueDateTime")?.Element(Qdt + "DateTimeString"),
                        (string?)e.Element(Ram + "FormattedIssueDateTime")?.Element(Qdt + "DateTimeString")?.Attribute("format"))).ToArray())
            };
        }).ToArray();
        return new(Array.AsReadOnly(adjustments), Array.AsReadOnly(taxBases), Array.AsReadOnly(lines));
    }

    private static French15Adjustment CiiAdjustment(XElement element) => new(
        (string?)element.Element(Ram + "ChargeIndicator")?.Element(Udt + "Indicator"),
        (string?)element.Element(Ram + "ActualAmount"),
        (string?)element.Element(Ram + "Reason"),
        (string?)element.Element(Ram + "ReasonCode"),
        (string?)element.Element(Ram + "ReasonCode")?.Attribute("listID"),
        Array.AsReadOnly(element.Elements(Ram + "CategoryTradeTax").SelectMany(t => t.Elements(Ram + "GrandTotalAmount")).Select(x => x.Value).ToArray()));

    private static French15ExtendedInvoice ReadUbl(XElement root)
    {
        var adjustments = root.Elements(Cac + "AllowanceCharge").Select(UblAdjustment).ToArray();
        var lines = root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine").Select(line =>
        {
            var price = (line.Element(Cac + "Price")?.Elements(Cac + "AllowanceCharge") ?? []).Select(UblAdjustment).ToArray();
            var charges = line.Elements(Cac + "AllowanceCharge").Select(UblAdjustment).ToArray();
            var lists = (line.Element(Cac + "Item")?.Elements(Cac + "AdditionalItemProperty") ?? [])
                .Select(p => (string?)p.Element(Cbc + "NameCode")?.Attribute("listID"))
                .Where(x => x is not null).Select(x => x!).ToArray();
            var documentId = (string?)root.Element(Cbc + "ID");
            if (string.IsNullOrWhiteSpace(documentId) && line.Elements(Cac + "BillingReference").Any())
                throw new InvalidDataException("An invoice identifier is required to distinguish line references.");
            bool IsGroupReference(XElement reference) => !string.IsNullOrWhiteSpace(documentId) &&
                (string?)reference.Element(Cac + "InvoiceDocumentReference")?.Element(Cbc + "ID") == documentId &&
                (reference.Element(Cac + "InvoiceDocumentReference")?.Element(Cbc + "DocumentStatusCode") is not null ||
                 reference.Element(Cac + "BillingReferenceLine")?.Element(Cbc + "ID") is not null);
            var references = line.Elements(Cac + "BillingReference").Where(IsGroupReference).Take(2).ToArray();
            if (references.Length > 1) throw new InvalidDataException("Ambiguous line group reference.");
            var reference = references.SingleOrDefault();
            return new French15ExtendedLine((string?)line.Element(Cbc + "ID"), Array.Empty<string>(), Array.Empty<string>(),
                Array.AsReadOnly(price), Array.AsReadOnly(charges), Array.AsReadOnly(lists))
            {
                LineSubtype = (string?)reference?.Element(Cac + "InvoiceDocumentReference")?.Element(Cbc + "DocumentStatusCode"),
                ParentLineId = (string?)reference?.Element(Cac + "BillingReferenceLine")?.Element(Cbc + "ID"),
                AflReferenceIds = Array.AsReadOnly(line.Elements(Cac + "DocumentReference").Where(reference => (string?)reference.Element(Cbc + "DocumentTypeCode") == "130").Elements(Cbc + "ID")
                    .Where(e => (string?)e.Attribute("schemeID") == "AFL").Select(e => e.Value).ToArray()),
                SellerVatIds = Array.AsReadOnly(line.Elements(Cac + "Item").Elements(Cac + "ManufacturerParty").Elements(Cac + "PartyTaxScheme")
                    .Where(e => (string?)e.Element(Cac + "TaxScheme")?.Element(Cbc + "ID") == "VAT")
                    .Elements(Cbc + "CompanyID").Select(e => e.Value).ToArray()),
                LineTaxAmounts = Array.AsReadOnly(line.Elements(Cac + "TaxTotal").Elements(Cbc + "TaxAmount")
                    .Select(e => new French15LexicalAmount(e.Value, (string?)e.Attribute("currencyID"))).ToArray()),
                PriorInvoiceReferences = Array.AsReadOnly(line.Elements(Cac + "BillingReference").Where(e => !IsGroupReference(e)).Elements(Cac + "InvoiceDocumentReference")
                    .Select(e => new French15PriorInvoiceReference((string?)e.Element(Cbc + "ID"), (string?)e.Element(Cbc + "IssueDate"), null)).ToArray())
            };
        }).ToArray();
        return new(Array.AsReadOnly(adjustments), Array.Empty<string>(), Array.AsReadOnly(lines));
    }

    private static French15Adjustment UblAdjustment(XElement element) => new(
        (string?)element.Element(Cbc + "ChargeIndicator"),
        (string?)element.Element(Cbc + "Amount"),
        (string?)element.Element(Cbc + "AllowanceChargeReason"),
        (string?)element.Element(Cbc + "AllowanceChargeReasonCode"),
        (string?)element.Element(Cbc + "AllowanceChargeReasonCode")?.Attribute("listID"),
        Array.Empty<string>());
}
