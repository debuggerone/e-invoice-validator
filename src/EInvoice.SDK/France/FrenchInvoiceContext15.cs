// Checks French invoice rules that require caller-provided external context.

using EInvoice.Validation;
using System.Globalization;
using System.Xml.Linq;

namespace EInvoice.SDK.France;

/// <summary>Outcome of selected contextual checks; it is not complete invoice validation.</summary>
public sealed record FrenchInvoiceContext15Result(bool Complete, IReadOnlyList<Issue> Issues);

/// <summary>Caller-supplied invoice and duplicate-check context.</summary>
public sealed record FrenchInvoiceContext15Evidence(DateOnly? InvoiceDate, DateOnly? ValidationDate, bool? IsDuplicate)
{
    /// <summary>Caller-authenticated duplicate lookup result for the exact invoice and identity.</summary>
    public FrenchInvoice15DuplicateEvidence? DuplicateEvidence { get; init; }
    /// <summary>Caller-verified minor-unit precision for the invoice currency, bound to its currency code.</summary>
    public FrenchInvoice15CurrencyPrecision? CurrencyPrecision { get; init; }
    /// <summary>Optional caller-authenticated currency minor-unit table.</summary>
    public FrenchInvoice15CurrencyPrecisionTable? CurrencyPrecisionTable { get; init; }
    /// <summary>Caller-supplied calculation method and VAT treatment keyed by invoice line identifier.</summary>
    public IReadOnlyDictionary<string, FrenchInvoice15VatInclusiveLine>? VatInclusiveLines { get; init; }
    /// <summary>Caller classification of price-change lines, bound to the exact invoice bytes.</summary>
    public FrenchInvoice15PriceChangeEvidence? PriceChangeLines { get; init; }
    /// <summary>Caller-reviewed line adjustment reason/code agreement, bound to the exact invoice bytes.</summary>
    public FrenchInvoice15AdjustmentMeaningEvidence? AdjustmentMeanings { get; init; }
    /// <summary>Caller-supplied effective-price facts, bound to the exact invoice bytes.</summary>
    public FrenchInvoice15EffectivePriceEvidence? EffectivePrices { get; init; }
    /// <summary>Caller-authenticated VAT treatment of typed price groups, bound to the exact invoice.</summary>
    public FrenchInvoice15TypedPriceVatEvidence? TypedPriceVat { get; init; }
    /// <summary>Caller-authenticated VAT-inclusive breakdown applicability and calculation methods.</summary>
    public FrenchInvoice15VatBreakdownEvidence? VatBreakdowns { get; init; }
    /// <summary>Caller-authenticated VAT-inclusive document adjustment method and treatment.</summary>
    public FrenchInvoice15VatInclusiveAdjustmentEvidence? VatInclusiveAdjustments { get; init; }
    /// <summary>Authenticated UBL accounting VAT total classification bound to the invoice.</summary>
    public FrenchAccountingVat15Evidence? AccountingVat { get; init; }
    /// <summary>Caller-authenticated VAT group classifications bound to the invoice.</summary>
    public FrenchVatCategory15Evidence? VatCategory { get; init; }
    /// <summary>SHA-256 of the invoice for the authenticated CII card-date facts below.</summary>
    public string? CardDateInputSha256 { get; init; }
    /// <summary>UN/CEFACT date-only format codes keyed by zero-based CII card-date position.</summary>
    public IReadOnlyDictionary<int, string>? CardDateFormats { get; init; }
    /// <summary>Optional authenticated full calendar years for the corresponding CII card dates.</summary>
    public IReadOnlyDictionary<int, int>? CardDateYears { get; init; }
    /// <summary>Caller-authenticated note meanings bound to the exact invoice bytes.</summary>
    public FrenchNoteMeaning15Evidence? NoteMeanings { get; init; }
    /// <summary>Caller-authenticated mandatory-note content reviews bound to the source invoice.</summary>
    public FrenchInvoice15NoteContentEvidence? RequiredNoteContent { get; init; }
    /// <summary>Caller-authenticated seller directory status bound to the invoice and SIREN.</summary>
    public FrenchInvoice15DirectoryEvidence? SellerDirectory { get; init; }
    /// <summary>Caller-authenticated buyer directory status bound to the invoice and SIREN.</summary>
    public FrenchInvoice15DirectoryEvidence? BuyerDirectory { get; init; }
    /// <summary>Caller-authenticated VAT-inclusive invoice total calculation context.</summary>
    public FrenchInvoice15VatInclusiveTotalEvidence? VatInclusiveTotal { get; init; }
}

/// <summary>Duplicate lookup result bound to the source bytes and the invoice number, year and seller SIREN.</summary>
public sealed record FrenchInvoice15DuplicateEvidence(string InputSha256, FrenchInvoiceIdentity Identity, bool IsDuplicate);

/// <summary>Input- and currency-bound facts for the invoice total calculation method.</summary>
public sealed record FrenchInvoice15VatInclusiveTotalEvidence(string InputSha256, string CurrencyCode, bool? UsesVatInclusiveTotalMethod)
{
    /// <summary>UBL-only externally established inclusive line amounts keyed by the exact unique line ID.</summary>
    public IReadOnlyDictionary<string, string>? UblLineAmounts { get; init; }
    /// <summary>UBL-only externally established inclusive document adjustments keyed by zero-based position.</summary>
    public IReadOnlyDictionary<int, string>? UblAdjustmentAmounts { get; init; }
    /// <summary>UBL-only externally established inclusive VAT breakdown totals keyed by zero-based subtotal position.</summary>
    public IReadOnlyDictionary<int, string>? UblBreakdownAmounts { get; init; }
    /// <summary>Caller-established inclusive totals for ambiguous CII logistics charges, keyed by zero-based position.</summary>
    public IReadOnlyDictionary<int, string>? CiiLogisticsAmounts { get; init; }
    /// <summary>Caller-authenticated completeness of assignment of all invoice amounts to VAT breakdowns.</summary>
    public bool? AllAmountsAssignedToVatBreakdowns { get; init; }
    /// <summary>Caller-authenticated exactly-once assignment of every contributing amount.</summary>
    public bool? EveryContributorAssignedExactlyOnce { get; init; }
}

/// <summary>VAT-inclusive calculation method and VAT treatment for one document adjustment.</summary>
public sealed record FrenchInvoice15VatInclusiveAdjustmentFact(bool UsesVatInclusiveMethod, bool? VatCharged)
{
    /// <summary>External amount for UBL 2.1, where the source annex assigns no inclusive-amount mapping.</summary>
    public string? UblInclusiveAmount { get; init; }
}

/// <summary>Input- and currency-bound facts keyed by zero-based document adjustment position.</summary>
public sealed record FrenchInvoice15VatInclusiveAdjustmentEvidence(string InputSha256, string CurrencyCode,
    IReadOnlyDictionary<int, FrenchInvoice15VatInclusiveAdjustmentFact> Adjustments);

/// <summary>Whether a VAT breakdown is part of an inclusive calculation and its caller-authenticated method.</summary>
public sealed record FrenchInvoice15VatBreakdownFact(bool? PartOfVatInclusiveCalculation, string? Method)
{
    /// <summary>UBL-only externally established VAT-inclusive subtotal.</summary>
    public string? UblInclusiveAmount { get; init; }
}

/// <summary>VAT breakdown facts keyed by zero-based header tax position and bound to the exact invoice bytes.</summary>
public sealed record FrenchInvoice15VatBreakdownEvidence(string InputSha256, IReadOnlyDictionary<int, FrenchInvoice15VatBreakdownFact> Breakdowns)
{
    /// <summary>Invoice currency for externally supplied UBL inclusive amounts.</summary>
    public string? CurrencyCode { get; init; }
}

/// <summary>VAT rate and category established for an exact typed price group.</summary>
public sealed record FrenchInvoice15TypedPriceVatTreatment(string Rate, string CategoryCode);

/// <summary>VAT treatments keyed by typed price code separately for net and gross groups.</summary>
public sealed record FrenchInvoice15TypedPriceVatLine(IReadOnlyDictionary<string, FrenchInvoice15TypedPriceVatTreatment>? NetPrices,
    IReadOnlyDictionary<string, FrenchInvoice15TypedPriceVatTreatment>? GrossPrices);

/// <summary>Caller-authenticated typed-price VAT facts bound to invoice bytes, currency and line ID.</summary>
public sealed record FrenchInvoice15TypedPriceVatEvidence(string InputSha256, string CurrencyCode,
    IReadOnlyDictionary<string, FrenchInvoice15TypedPriceVatLine> Lines);

/// <summary>Whether a line has an effective price and, when present, its externally established value and basis.</summary>
public sealed record FrenchInvoice15EffectivePriceLine(bool Present, string? Price, string? BaseQuantity, string? BaseUnitCode);

/// <summary>Caller-supplied effective-price facts keyed by line ID and invoice currency.</summary>
public sealed record FrenchInvoice15EffectivePriceEvidence(string InputSha256, string CurrencyCode, IReadOnlyDictionary<string, FrenchInvoice15EffectivePriceLine> Lines);

/// <summary>Reviewed agreement for line adjustments keyed by line ID and zero-based adjustment position.</summary>
public sealed record FrenchInvoice15AdjustmentMeaningEvidence(string InputSha256, IReadOnlyDictionary<string, IReadOnlyDictionary<int, bool>> Lines);

/// <summary>Identifies which line IDs invoice an old-to-new price difference.</summary>
public sealed record FrenchInvoice15PriceChangeEvidence(string InputSha256, IReadOnlyDictionary<string, bool> Lines)
{
    /// <summary>Caller-verified bases for price groups whose basis is absent from the invoice, keyed by line ID.</summary>
    public IReadOnlyDictionary<string, FrenchInvoice15PriceChangeBases>? MissingBases { get; init; }
}

/// <summary>A price base quantity and unit established outside the invoice.</summary>
public sealed record FrenchInvoice15ExternalPriceBase(string Quantity, string UnitCode);

/// <summary>External bases for the applied, new and old net and gross price groups.</summary>
public sealed record FrenchInvoice15PriceChangeBases(
    FrenchInvoice15ExternalPriceBase? NetApplied, FrenchInvoice15ExternalPriceBase? NetNew, FrenchInvoice15ExternalPriceBase? NetOld,
    FrenchInvoice15ExternalPriceBase? GrossApplied, FrenchInvoice15ExternalPriceBase? GrossNew, FrenchInvoice15ExternalPriceBase? GrossOld);

/// <summary>Currency precision supplied from a caller-trusted, applicable source.</summary>
public sealed record FrenchInvoice15CurrencyPrecision(string CurrencyCode, int MinorUnitDigits);

/// <summary>External evidence that a line uses VAT-inclusive pricing and whether VAT is charged.</summary>
public sealed record FrenchInvoice15VatInclusiveLine(bool UsesVatInclusiveMethod, bool? VatCharged)
{
    /// <summary>Optional external amounts for UBL 2.1, which has no assigned AFNOR mappings for these fields.</summary>
    public FrenchInvoice15UblInclusiveAmounts? UblAmounts { get; init; }
}

/// <summary>Caller-supplied UBL inclusive amounts bound to the exact invoice bytes and adjustment order.</summary>
public sealed record FrenchInvoice15UblInclusiveAmounts(string InputSha256, string CurrencyCode,
    string? LineAmount, string? UnitPrice, IReadOnlyList<string>? AdjustmentAmounts);

/// <summary>Fields used by the caller to look up an existing French invoice.</summary>
public sealed record FrenchInvoiceIdentity(string InvoiceNumber, int InvoiceYear, string SellerSiren);

/// <summary>
/// Checks the invoice date and duplicate-invoice context. The caller must determine uniqueness
/// using invoice number, invoice year and the seller's SIREN and supply that result explicitly.
/// </summary>
public static class FrenchInvoiceContext15
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    /// <summary>Reads the unambiguous invoice document type, or null when it cannot be established.</summary>
    public static string? ReadDocumentType(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var root = FrenchBoundedXml.Load(xml);
        XElement? field;
        if (root.Name == Cii + "CrossIndustryInvoice")
            field = UniqueChild(UniqueChild(root, Cii + "ExchangedDocument"), Ram + "TypeCode");
        else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"))
            field = UniqueChild(root, Cbc + "InvoiceTypeCode");
        else if (root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            field = UniqueChild(root, Cbc + "CreditNoteTypeCode");
        else return null;
        return field is not null && !field.HasElements && !string.IsNullOrWhiteSpace(field.Value) ? field.Value : null;
    }

    /// <summary>Reads whether the invoice contains a mapped payment due date, or null for unsupported or ambiguous data.</summary>
    public static bool? HasPaymentDueDate(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var root = FrenchBoundedXml.Load(xml);
        IEnumerable<XElement> dates;
        if (root.Name == Cii + "CrossIndustryInvoice")
        {
            var transactions = root.Elements(Cii + "SupplyChainTradeTransaction").Take(2).ToArray();
            if (transactions.Length > 1) return null;
            var settlements = transactions.Elements(Ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
            if (settlements.Length > 1) return null;
            var wrappers = settlements.Elements(Ram + "SpecifiedTradePaymentTerms").Elements(Ram + "DueDateDateTime").Take(2).ToArray();
            if (wrappers.Length > 1) return null;
            if (wrappers.Length == 0) return false;
            dates = wrappers.Elements(Udt + "DateTimeString");
            // An empty date wrapper is malformed, not evidence that no date was supplied.
            if (!dates.Any()) return null;
        }
        else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                 root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
        {
            var mappedDates = FrenchUblDueDates.Read(root).Take(2).ToArray();
            if (mappedDates.Length == 0) return false;
            if (mappedDates.Length != 1 || mappedDates[0].HasElements || string.IsNullOrWhiteSpace(mappedDates[0].Value)) return null;
            return true;
        }
        else return null;
        var ciiDates = dates.Take(2).ToArray();
        if (ciiDates.Length == 0) return false;
        if (ciiDates.Length != 1 || ciiDates[0].HasElements || string.IsNullOrWhiteSpace(ciiDates[0].Value)) return null;
        return true;
    }

    /// <summary>Reads whether a mapped delivery date or invoice period is present.</summary>
    public static bool? HasDeliveryDateOrPeriod(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var root = FrenchBoundedXml.Load(xml);
        IEnumerable<XElement> dates;
        if (root.Name == Cii + "CrossIndustryInvoice")
        {
            var transactions = root.Elements(Cii + "SupplyChainTradeTransaction");
            var deliveries = transactions.Elements(Ram + "ApplicableHeaderTradeDelivery")
                .Concat(transactions.Elements(Ram + "IncludedSupplyChainTradeLineItem").Elements(Ram + "SpecifiedLineTradeDelivery"));
            var actual = deliveries.Elements(Ram + "ActualDeliverySupplyChainEvent").Elements(Ram + "OccurrenceDateTime").Elements(Udt + "DateTimeString");
            var periods = transactions.Elements(Ram + "ApplicableHeaderTradeSettlement").Elements(Ram + "BillingSpecifiedPeriod")
                .SelectMany(p => p.Elements().Where(e => e.Name == Ram + "StartDateTime" || e.Name == Ram + "EndDateTime")).Elements(Udt + "DateTimeString");
            dates = actual.Concat(periods);
        }
        else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                 root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
        {
            var levels = new[] { root }.Concat(root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine"));
            var actual = levels.SelectMany(l => l.Elements(Cac + "Delivery")).Elements(Cbc + "ActualDeliveryDate");
            var periods = root.Elements(Cac + "InvoicePeriod").SelectMany(p => p.Elements().Where(e => e.Name == Cbc + "StartDate" || e.Name == Cbc + "EndDate"));
            dates = actual.Concat(periods);
        }
        else return null;
        return dates.Any(date => !date.HasElements && !string.IsNullOrWhiteSpace(date.Value));
    }

    /// <summary>Reads the unambiguous issue date from the supplied invoice, or null when it cannot be established.</summary>
    public static DateOnly? ReadIssueDate(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var root = FrenchBoundedXml.Load(xml);
        XElement? field;
        if (root.Name == Cii + "CrossIndustryInvoice")
        {
            var document = UniqueChild(root, Cii + "ExchangedDocument");
            var wrapper = UniqueChild(document, Ram + "IssueDateTime");
            var fields = wrapper?.Elements().Where(e => e.Name == Udt + "DateTimeString" || e.Name == Udt + "DateTime").Take(2).ToArray() ?? [];
            return fields.Length == 1 && FrenchInvoice15DateSupplement.TryReadCiiDateTime(fields[0], out var ciiDate) ? ciiDate : null;
        }
        if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
            root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
        {
            field = UniqueChild(root, Cbc + "IssueDate");
            return field is not null && FrenchInvoice15DateSupplement.TryReadUblDate(field, out var ublDate) ? ublDate : null;
        }
        return null;
    }

    /// <summary>Returns null when the required fields or the explicit legal seller SIREN are unavailable.</summary>
    public static FrenchInvoiceIdentity? ReadIdentity(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var root = FrenchBoundedXml.Load(xml);
        string? number;
        DateOnly? issueDate;
        XElement? sellerParty;
        bool cii;
        if (root.Name == Cii + "CrossIndustryInvoice")
        {
            var document = UniqueChild(root, Cii + "ExchangedDocument");
            var numberElement = UniqueChild(document, Ram + "ID");
            if (numberElement?.HasElements == true) return null;
            number = (string?)numberElement;
            var dateWrapper = UniqueChild(document, Ram + "IssueDateTime");
            var dateFields = dateWrapper?.Elements().Where(e => e.Name == Udt + "DateTimeString" || e.Name == Udt + "DateTime").Take(2).ToArray() ?? [];
            issueDate = dateFields.Length == 1 && FrenchInvoice15DateSupplement.TryReadCiiDateTime(dateFields[0], out var ciiDate) ? ciiDate : null;
            var transaction = UniqueChild(root, Cii + "SupplyChainTradeTransaction");
            var agreement = UniqueChild(transaction, Ram + "ApplicableHeaderTradeAgreement");
            sellerParty = UniqueChild(agreement, Ram + "SellerTradeParty");
            cii = true;
        }
        else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
        {
            var numberElement = UniqueChild(root, Cbc + "ID");
            var dateElement = UniqueChild(root, Cbc + "IssueDate");
            if (numberElement?.HasElements == true || dateElement?.HasElements == true) return null;
            number = (string?)numberElement;
            issueDate = dateElement is not null && FrenchInvoice15DateSupplement.TryReadUblDate(dateElement, out var ublDate) ? ublDate : null;
            var supplier = UniqueChild(root, Cac + "AccountingSupplierParty");
            sellerParty = UniqueChild(supplier, Cac + "Party");
            cii = false;
        }
        else return null;
        var siren = SellerSiren(sellerParty, cii);
        if (string.IsNullOrWhiteSpace(number) || siren is null || issueDate is null) return null;
        return new(number, issueDate.Value.Year, siren);
    }

    /// <summary>Returns a duplicate result only when authenticated evidence matches the exact source and its lookup identity.</summary>
    public static bool? BindDuplicate(byte[] xml, FrenchInvoiceContext15Evidence context)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(context);
        var evidence = context.DuplicateEvidence;
        if (evidence is null || (context.IsDuplicate is not null && context.IsDuplicate != evidence.IsDuplicate)) return null;
        var identity = ReadIdentity(xml);
        return identity is not null && evidence.Identity == identity &&
            string.Equals(evidence.InputSha256, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase)
            ? evidence.IsDuplicate : null;
    }

    private static string? SellerSiren(XElement? party, bool cii)
    {
        if (party is null) return null;
        var legalName = cii ? Ram + "SpecifiedLegalOrganization" : Cac + "PartyLegalEntity";
        var legalIdName = cii ? Ram + "ID" : Cbc + "CompanyID";
        var legal = party.Elements(legalName).Take(2).ToArray();
        if (legal.Length != 1) return null;
        var legalIds = legal[0].Elements(legalIdName).Take(2).ToArray();
        if (legalIds.Length != 1 || legalIds[0].HasElements || (string?)legalIds[0].Attribute("schemeID") != "0002" ||
            legalIds[0].Value.Length != 9 || legalIds[0].Value.Any(c => c is < '0' or > '9')) return null;
        IEnumerable<XElement> identifiers = legalIds;
        identifiers = identifiers.Concat(cii
            ? party.Elements(Ram + "GlobalID")
            : party.Elements(Cac + "PartyIdentification").SelectMany(e => e.Elements(Cbc + "ID")));
        string? siren = null;
        foreach (var id in identifiers)
        {
            var scheme = (string?)id.Attribute("schemeID");
            if (scheme is not ("0002" or "0009")) continue;
            var value = id.Value;
            if (id.HasElements || value.Length != (scheme == "0002" ? 9 : 14) || value.Any(c => c is < '0' or > '9')) return null;
            var candidate = value[..9];
            if (siren is not null && siren != candidate) return null;
            siren = candidate;
        }
        return siren;
    }

    private static XElement? UniqueChild(XElement? parent, XName name)
    {
        if (parent is null) return null;
        var matches = parent.Elements(name).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public static FrenchInvoiceContext15Result Check(DateOnly? invoiceDate, DateOnly? validationDate, bool? isDuplicate)
    {
        var issues = new List<Issue>();
        if (invoiceDate is not null && validationDate is not null && invoiceDate.Value > validationDate.Value)
            issues.Add(new Issue("france-invoice-context-1.5", "error", "The invoice date is after the validation date.", "BR-FR-CO-01"));
        if (isDuplicate == true)
            issues.Add(new Issue("france-invoice-context-1.5", "error", "The caller identified a duplicate invoice.", "BR-FR-CO-02"));
        if (invoiceDate is null || validationDate is null || isDuplicate is null)
        {
            issues.Add(new Issue("france-invoice-context-1.5", "information", "Invoice date, validation date or duplicate evidence was not supplied."));
            return new(false, issues.AsReadOnly());
        }
        return new(true, issues.AsReadOnly());
    }
}
