// Checks the French 1.5 amount representation for mapped EN 16931 invoice amounts.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Outcome of the named amount checks, not a complete invoice validation result.</summary>
public sealed record FrenchInvoice15AmountResult(bool Complete, IReadOnlyList<Issue> Issues);

/// <summary>Checks BR-FR-DEC-01 for mapped EN 16931 invoice amounts in CII or UBL.</summary>
public static class FrenchInvoice15AmountSupplement
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly string[] UblTotals = ["LineExtensionAmount", "AllowanceTotalAmount", "ChargeTotalAmount", "TaxExclusiveAmount", "TaxInclusiveAmount", "PrepaidAmount", "PayableRoundingAmount", "PayableAmount"];
    private static readonly string[] CiiTotals = ["LineTotalAmount", "AllowanceTotalAmount", "ChargeTotalAmount", "TaxBasisTotalAmount", "TaxTotalAmount", "GrandTotalAmount", "TotalPrepaidAmount", "RoundingAmount", "DuePayableAmount"];

    public static FrenchInvoice15AmountResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) return Incomplete();
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            IEnumerable<XElement> amounts;
            if (root.Name == Cii + "CrossIndustryInvoice") amounts = CiiAmounts(root);
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2")) amounts = UblAmounts(root);
            else return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            foreach (var amount in amounts.Distinct())
            {
                if (amount.HasElements) { complete = false; continue; }
                if (FrenchCdar15Supplement.ValidAmount(amount.Value)) continue;
                if (issues.Count >= 1000) return new(false, issues.AsReadOnly());
                var line = (IXmlLineInfo)amount;
                issues.Add(new Issue("france-invoice-1.5", "error", "The amount exceeds the permitted length or decimal precision.", "BR-FR-DEC-01")
                {
                    Line = line.HasLineInfo() ? line.LineNumber : null,
                    Column = line.HasLineInfo() ? line.LinePosition : null
                });
            }
            var process = root.Name == Cii + "CrossIndustryInvoice"
                ? (string?)root.Element(Cii + "ExchangedDocumentContext")?.Element(Ram + "BusinessProcessSpecifiedDocumentContextParameter")?.Element(Ram + "ID")
                : (string?)root.Element(Cbc + "ProfileID");
            var allowNegativePriceCharge = process is "S9" or "M9" or "B9";
            bool CheckValues(IEnumerable<XElement> values, string rule, int fractionDigits, bool allowNegative, int positions)
            {
                foreach (var value in values.Distinct())
                {
                    if (value.HasElements) { complete = false; continue; }
                    if (FrenchCdar15Supplement.ValidAmount(value.Value, fractionDigits, allowNegative, positions)) continue;
                    if (issues.Count >= 1000) return false;
                    var line = (IXmlLineInfo)value;
                    issues.Add(new Issue("france-invoice-1.5", "error", "The value exceeds the permitted length, precision or sign.", rule)
                    {
                        Line = line.HasLineInfo() ? line.LineNumber : null,
                        Column = line.HasLineInfo() ? line.LinePosition : null
                    });
                }
                return true;
            }
            if (!CheckValues(Quantities(root), "BR-FR-DEC-02", 4, true, 19) ||
                !CheckValues(UnitPrices(root), "BR-FR-DEC-03", 6, allowNegativePriceCharge, 19) ||
                !CheckValues(VatRates(root), "BR-FR-DEC-04", 2, false, 4))
                return new(false, issues.AsReadOnly());
            if (!complete && issues.Count < 1000)
                issues.Add(new Issue("france-invoice-1.5", "information", "A mapped decimal field has ambiguous mixed content."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static IEnumerable<XElement> UblAmounts(XElement root)
    {
        static bool IsVatOrUnknown(XElement subtotal) => (string?)subtotal.Element(Cac + "TaxCategory")?.Element(Cac + "TaxScheme")?.Element(Cbc + "ID") is null or "VAT";
        static bool HasVatOrUnknown(XElement tax)
        {
            var subtotals = tax.Elements(Cac + "TaxSubtotal").ToArray();
            return subtotals.Length == 0 || subtotals.Any(IsVatOrUnknown);
        }
        foreach (var allowance in root.Elements(Cac + "AllowanceCharge"))
            foreach (var amount in allowance.Elements().Where(e => e.Name == Cbc + "Amount" || e.Name == Cbc + "BaseAmount")) yield return amount;
        foreach (var total in root.Elements(Cac + "LegalMonetaryTotal"))
            foreach (var amount in total.Elements().Where(e => e.Name.Namespace == Cbc && UblTotals.Contains(e.Name.LocalName, StringComparer.Ordinal))) yield return amount;
        foreach (var tax in root.Elements(Cac + "TaxTotal"))
        {
            if (HasVatOrUnknown(tax))
                foreach (var amount in tax.Elements(Cbc + "TaxAmount")) yield return amount;
            foreach (var subtotal in tax.Elements(Cac + "TaxSubtotal"))
            {
                if (!IsVatOrUnknown(subtotal)) continue;
                foreach (var amount in subtotal.Elements().Where(e => e.Name == Cbc + "TaxableAmount" || e.Name == Cbc + "TaxAmount")) yield return amount;
            }
        }
        foreach (var line in root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine"))
        {
            foreach (var amount in line.Elements(Cbc + "LineExtensionAmount")) yield return amount;
            foreach (var amount in line.Elements(Cac + "TaxTotal").Where(HasVatOrUnknown).SelectMany(t => t.Elements(Cbc + "TaxAmount"))) yield return amount;
            foreach (var allowance in line.Elements(Cac + "AllowanceCharge"))
                foreach (var amount in allowance.Elements().Where(e => e.Name == Cbc + "Amount" || e.Name == Cbc + "BaseAmount")) yield return amount;
        }
    }

    private static IEnumerable<XElement> CiiAmounts(XElement root)
    {
        foreach (var transaction in root.Elements(Cii + "SupplyChainTradeTransaction"))
        {
            foreach (var settlement in transaction.Elements(Ram + "ApplicableHeaderTradeSettlement"))
            {
                foreach (var total in settlement.Elements(Ram + "SpecifiedTradeSettlementHeaderMonetarySummation"))
                    foreach (var amount in total.Elements().Where(e => e.Name.Namespace == Ram && CiiTotals.Contains(e.Name.LocalName, StringComparer.Ordinal))) yield return amount;
                foreach (var allowance in settlement.Elements(Ram + "SpecifiedTradeAllowanceCharge"))
                {
                    foreach (var amount in allowance.Elements().Where(e => e.Name == Ram + "ActualAmount" || e.Name == Ram + "BasisAmount")) yield return amount;
                    foreach (var amount in allowance.Elements(Ram + "CategoryTradeTax").SelectMany(t => t.Elements(Ram + "GrandTotalAmount"))) yield return amount;
                }
                foreach (var tax in settlement.Elements(Ram + "ApplicableTradeTax"))
                {
                    if ((string?)tax.Element(Ram + "TypeCode") is not (null or "VAT")) continue;
                    foreach (var amount in tax.Elements().Where(e => e.Name == Ram + "BasisAmount" || e.Name == Ram + "CalculatedAmount" || e.Name == Ram + "GrandTotalAmount")) yield return amount;
                }
            }
            foreach (var line in transaction.Elements(Ram + "IncludedSupplyChainTradeLineItem"))
                foreach (var settlement in line.Elements(Ram + "SpecifiedLineTradeSettlement"))
                {
                    foreach (var total in settlement.Elements(Ram + "SpecifiedTradeSettlementLineMonetarySummation"))
                        foreach (var amount in total.Elements().Where(e => e.Name == Ram + "LineTotalAmount" || e.Name == Ram + "TaxTotalAmount" || e.Name == Ram + "GrandTotalAmount")) yield return amount;
                    foreach (var allowance in settlement.Elements(Ram + "SpecifiedTradeAllowanceCharge"))
                    {
                        foreach (var amount in allowance.Elements().Where(e => e.Name == Ram + "ActualAmount" || e.Name == Ram + "BasisAmount")) yield return amount;
                        foreach (var amount in allowance.Elements(Ram + "CategoryTradeTax").SelectMany(t => t.Elements(Ram + "GrandTotalAmount"))) yield return amount;
                    }
                }
        }
    }

    private static IEnumerable<XElement> Quantities(XElement root)
    {
        if (root.Name == Cii + "CrossIndustryInvoice")
        {
            var lines = root.Elements(Cii + "SupplyChainTradeTransaction").SelectMany(t => t.Elements(Ram + "IncludedSupplyChainTradeLineItem"));
            return lines.SelectMany(l => l.Elements(Ram + "SpecifiedLineTradeDelivery")).SelectMany(d => d.Elements(Ram + "BilledQuantity"))
                .Concat(lines.SelectMany(l => l.Elements(Ram + "SpecifiedLineTradeAgreement")).SelectMany(a => a.Elements(Ram + "NetPriceProductTradePrice")).SelectMany(p => p.Elements(Ram + "BasisQuantity")));
        }
        var ublLines = root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine");
        return ublLines.SelectMany(l => l.Elements().Where(e => e.Name == Cbc + "InvoicedQuantity" || e.Name == Cbc + "CreditedQuantity"))
            .Concat(ublLines.SelectMany(l => l.Elements(Cac + "Price")).SelectMany(p => p.Elements(Cbc + "BaseQuantity")));
    }

    private static IEnumerable<XElement> UnitPrices(XElement root)
    {
        if (root.Name == Cii + "CrossIndustryInvoice")
        {
            var transaction = root.Element(Cii + "SupplyChainTradeTransaction");
            foreach (var agreement in (transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? []).SelectMany(l => l.Elements(Ram + "SpecifiedLineTradeAgreement")))
            {
                foreach (var price in agreement.Elements().Where(e => e.Name == Ram + "GrossPriceProductTradePrice" || e.Name == Ram + "NetPriceProductTradePrice"))
                {
                    foreach (var amount in price.Elements(Ram + "ChargeAmount")) yield return amount;
                    foreach (var amount in price.Elements(Ram + "IncludedTradeTax").SelectMany(t => t.Elements(Ram + "GrandTotalAmount"))) yield return amount;
                    foreach (var amount in price.Elements(Ram + "AppliedTradeAllowanceCharge").SelectMany(c => c.Elements(Ram + "ActualAmount"))) yield return amount;
                    foreach (var amount in price.Elements(Ram + "AppliedTradeAllowanceCharge").SelectMany(c => c.Elements(Ram + "CategoryTradeTax")).SelectMany(t => t.Elements(Ram + "GrandTotalAmount"))) yield return amount;
                }
            }
        }
        else
        {
            foreach (var price in root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine").SelectMany(l => l.Elements(Cac + "Price")))
            {
                foreach (var amount in price.Elements(Cbc + "PriceAmount")) yield return amount;
                foreach (var amount in price.Elements(Cac + "AllowanceCharge").SelectMany(c => c.Elements().Where(e => e.Name == Cbc + "Amount" || e.Name == Cbc + "BaseAmount"))) yield return amount;
            }
        }
    }

    private static IEnumerable<XElement> VatRates(XElement root)
    {
        if (root.Name == Cii + "CrossIndustryInvoice")
        {
            var tx = root.Element(Cii + "SupplyChainTradeTransaction");
            var header = tx?.Element(Ram + "ApplicableHeaderTradeSettlement");
            var taxes = (header?.Elements(Ram + "ApplicableTradeTax") ?? [])
                .Concat((header?.Elements(Ram + "SpecifiedTradeAllowanceCharge") ?? []).SelectMany(a => a.Elements(Ram + "CategoryTradeTax")))
                .Concat((tx?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? []).SelectMany(l => l.Elements(Ram + "SpecifiedLineTradeSettlement")).SelectMany(s => s.Elements(Ram + "ApplicableTradeTax")));
            return taxes.Where(t => (string?)t.Element(Ram + "TypeCode") is null or "VAT")
                .SelectMany(t => t.Elements(Ram + "RateApplicablePercent"));
        }
        var categories = root.Elements(Cac + "TaxTotal").SelectMany(t => t.Elements(Cac + "TaxSubtotal")).SelectMany(t => t.Elements(Cac + "TaxCategory"))
            .Concat(root.Elements(Cac + "AllowanceCharge").SelectMany(a => a.Elements(Cac + "TaxCategory")))
            .Concat(root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine").SelectMany(l => l.Elements(Cac + "Item")).SelectMany(i => i.Elements(Cac + "ClassifiedTaxCategory")));
        return categories.Where(t => (string?)t.Element(Cac + "TaxScheme")?.Element(Cbc + "ID") is null or "VAT")
            .SelectMany(t => t.Elements(Cbc + "Percent"));
    }

    private static FrenchInvoice15AmountResult Incomplete() => new(false, [new Issue("france-invoice-1.5", "error", "The invoice amount checks could not be completed.")]);
}
