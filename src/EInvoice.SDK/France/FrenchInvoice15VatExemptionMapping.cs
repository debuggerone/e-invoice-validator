// Reads invoice VAT breakdowns and maps selected exemption fields for flow 1.
using System.Globalization;
using System.Xml.Linq;

namespace EInvoice.SDK.France;

/// <summary>Source invoice VAT breakdown extraction and selected flow 1 exemption mappings.</summary>
/// <remarks>Mapping the selected fields does not produce or validate a complete flow 1 extract.</remarks>
public static class FrenchInvoice15VatExemptionMapping
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    internal const string CreditOnlyCode = "VATEX-FR-CNWVAT";
    internal const string FranchiseCode = "VATEX-FR-FRANCHISE";

    internal static bool TryCode(XElement tax, XName name, out XElement? code)
    {
        var fields = tax.Elements(name).Take(2).ToArray();
        code = fields.Length == 1 && !fields[0].HasElements ? fields[0] : null;
        return fields.Length == 0 || code is not null;
    }

    internal static bool TryMappedVat(XElement tax, bool isCii, out bool isVat)
    {
        if (tax.Elements(isCii ? Ram + "TypeCode" : Cac + "TaxScheme").Any())
            return FrenchInvoice15VatAssignment.TryIsVatTax(tax, isCii, out isVat);
        isVat = true;
        return true;
    }

    internal static (bool? Text, bool? Code) ReasonPresence(XElement[] reasons, XElement[] codes, bool requireBoth)
    {
        static bool? Present(XElement[] fields) => fields.Length switch
        {
            0 => false,
            1 when !fields[0].HasElements => !string.IsNullOrWhiteSpace(fields[0].Value),
            _ => null
        };

        var text = Present(reasons);
        var code = Present(codes);
        if (text == true && (requireBoth || code != true))
        {
            var value = reasons[0].Value;
            var end = value.StartsWith('#') ? value.IndexOf('#', 1) : -1;
            if (end > 1 && value.AsSpan(end + 1).Trim().IsEmpty) text = null;
        }
        return (text, code);
    }

    /// <summary>Reads ordinary invoice VAT breakdowns for use in a caller-constructed flow 10.1 view.</summary>
    public static IReadOnlyList<FrenchReportingTax15> ReadBreakdowns(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var root = FrenchBoundedXml.Load(xml);
        var (taxes, cii) = TaxBreakdowns(root);
        var currencyParent = cii ? Required(Required(root, Cii + "SupplyChainTradeTransaction"), Ram + "ApplicableHeaderTradeSettlement") : root;
        var currency = RequiredText(currencyParent, cii ? Ram + "InvoiceCurrencyCode" : Cbc + "DocumentCurrencyCode");
        var result = new List<FrenchReportingTax15>();
        foreach (var tax in taxes)
        {
            var category = cii ? tax : Required(tax, Cac + "TaxCategory");
            if (!IsVat(category, cii)) continue;
            var reason = Optional(category, cii ? Ram + "ExemptionReason" : Cbc + "TaxExemptionReason") ?? "";
            var code = Optional(category, cii ? Ram + "ExemptionReasonCode" : Cbc + "TaxExemptionReasonCode");
            var id = RequiredText(category, cii ? Ram + "CategoryCode" : Cbc + "ID");
            var rate = Optional(category, cii ? Ram + "RateApplicablePercent" : Cbc + "Percent");
            var basis = RequiredText(tax, cii ? Ram + "BasisAmount" : Cbc + "TaxableAmount");
            var amount = RequiredText(tax, cii ? Ram + "CalculatedAmount" : Cbc + "TaxAmount");
            foreach (var field in new[] { Required(tax, cii ? Ram + "BasisAmount" : Cbc + "TaxableAmount"), Required(tax, cii ? Ram + "CalculatedAmount" : Cbc + "TaxAmount") })
            {
                var sourceCurrency = (string?)field.Attribute("currencyID");
                if (sourceCurrency is not null && (string.IsNullOrWhiteSpace(sourceCurrency) || !string.Equals(sourceCurrency, currency, StringComparison.Ordinal)))
                    throw new InvalidDataException("A VAT breakdown amount currency does not match the invoice currency.");
            }
            result.Add(new FrenchReportingTax15(reason, Decimal(basis), Decimal(amount))
            {
                CategoryCode = id, ExemptionCode = code, Rate = rate is null ? null : Decimal(rate)
            });
        }
        if (result.Count == 0) throw new InvalidDataException("No VAT breakdowns were found.");
        return result.AsReadOnly();
    }

    /// <summary>Applies MAP-25 and MAP-27, and the franchise category mapping, to a same-syntax flow 1 candidate.</summary>
    /// <param name="xml">The source UBL or CII invoice.</param>
    /// <param name="verifiedDescriptions">Caller-authenticated VATEX descriptions indexed by their exact codes.</param>
    public static XElement MapFlow1(byte[] xml, IReadOnlyDictionary<string, string>? verifiedDescriptions) =>
        MapFlow1Core(xml, verifiedDescriptions, null);

    internal static XElement MapGroupedFlow1(byte[] xml, IReadOnlyDictionary<string, string>? verifiedDescriptions, string invoiceId) =>
        MapFlow1Core(xml, verifiedDescriptions, invoiceId);

    private static XElement MapFlow1Core(byte[] xml, IReadOnlyDictionary<string, string>? verifiedDescriptions, string? groupInvoiceId)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var root = FrenchBoundedXml.Load(xml);
        var (taxes, cii) = TaxBreakdowns(root);
        foreach (var tax in taxes)
        {
            var category = cii ? tax : Required(tax, Cac + "TaxCategory");
            if (!IsVat(category, cii)) continue;
            var categoryName = cii ? Ram + "CategoryCode" : Cbc + "ID";
            var reasonName = cii ? Ram + "ExemptionReason" : Cbc + "TaxExemptionReason";
            var codeName = cii ? Ram + "ExemptionReasonCode" : Cbc + "TaxExemptionReasonCode";
            var reason = Optional(category, reasonName);
            var code = Optional(category, codeName);
            string? groupPrefix = null;
            if (groupInvoiceId is not null)
            {
                groupPrefix = "#" + groupInvoiceId + "#";
                if (reason is null || !reason.StartsWith(groupPrefix, StringComparison.Ordinal))
                    throw new InvalidDataException("A flow 1 VAT breakdown is not bound to its source group.");
                reason = reason[groupPrefix.Length..];
                if (string.IsNullOrWhiteSpace(reason)) reason = null;
            }
            var mapped = FrenchReporting15Mapping.MapVatExemption(RequiredText(category, categoryName), code, reason, verifiedDescriptions);
            Required(category, categoryName).Value = mapped.Category;
            var reasonFollowing = cii
                ? new[] { Ram + "BasisAmount", Ram + "LineTotalBasisAmount", Ram + "AllowanceChargeBasisAmount", Ram + "CategoryCode", Ram + "ExemptionReasonCode", Ram + "TaxPointDate", Ram + "DueDateTypeCode", Ram + "RateApplicablePercent" }
                : new[] { Cac + "TaxScheme" };
            var codeFollowing = cii
                ? new[] { Ram + "TaxPointDate", Ram + "DueDateTypeCode", Ram + "RateApplicablePercent" }
                : new[] { Cbc + "TaxExemptionReason", Cac + "TaxScheme" };
            Set(category, reasonName, mapped.Reason is null ? null : FrenchReporting15Mapping.TruncateReportingText((groupPrefix ?? "") + mapped.Reason), reasonFollowing);
            Set(category, codeName, mapped.Code, codeFollowing);
        }
        return root;
    }

    private static (IReadOnlyList<XElement> Taxes, bool Cii) TaxBreakdowns(XElement root)
    {
        IEnumerable<XElement> taxes;
        bool cii;
        if (root.Name == Cii + "CrossIndustryInvoice")
        {
            cii = true;
            taxes = Required(Required(root, Cii + "SupplyChainTradeTransaction"), Ram + "ApplicableHeaderTradeSettlement").Elements(Ram + "ApplicableTradeTax");
        }
        else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
            root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
        {
            cii = false;
            taxes = root.Elements(Cac + "TaxTotal").SelectMany(total => total.Elements(Cac + "TaxSubtotal"));
        }
        else throw new InvalidDataException("Unsupported invoice syntax.");
        var values = taxes.Take(10_001).ToArray();
        if (values.Length > 10_000) throw new InvalidDataException("Too many VAT breakdowns.");
        return (values, cii);
    }

    private static bool IsVat(XElement category, bool cii)
    {
        var scheme = cii ? RequiredText(category, Ram + "TypeCode") : RequiredText(Required(category, Cac + "TaxScheme"), Cbc + "ID");
        return scheme == "VAT";
    }

    private static XElement Required(XElement parent, XName name) => One(parent, name) ?? throw new InvalidDataException("A required VAT breakdown field is missing.");
    private static string RequiredText(XElement parent, XName name) => Optional(parent, name) is string value && !string.IsNullOrWhiteSpace(value)
        ? value : throw new InvalidDataException("A required VAT breakdown field is missing.");
    private static string? Optional(XElement parent, XName name)
    {
        var element = One(parent, name);
        if (element?.HasElements == true) throw new InvalidDataException("Mixed VAT field content.");
        return element?.Value;
    }
    private static XElement? One(XElement parent, XName name)
    {
        var matches = parent.Elements(name).Take(2).ToArray();
        if (matches.Length > 1) throw new InvalidDataException("Ambiguous VAT breakdown field.");
        return matches.SingleOrDefault();
    }
    private static decimal Decimal(string value) => decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
        ? number : throw new InvalidDataException("Invalid VAT breakdown amount.");
    private static void Set(XElement parent, XName name, string? value, XName[] following)
    {
        var element = One(parent, name);
        if (string.IsNullOrWhiteSpace(value)) { element?.Remove(); return; }
        if (element is not null) { element.Value = value; return; }
        element = new XElement(name, value);
        var next = parent.Elements().FirstOrDefault(e => following.Contains(e.Name));
        if (next is null) parent.Add(element); else next.AddBeforeSelf(element);
    }
}
