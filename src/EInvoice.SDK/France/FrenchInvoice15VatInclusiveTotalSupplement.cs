// Checks the VAT-inclusive invoice total using source-bound method evidence.
using System.Numerics;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks BR-FXEXT-23 and BR-FREXT-23 for a complete VAT-inclusive calculation.</summary>
public static class FrenchInvoice15VatInclusiveTotalSupplement
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string FacturX = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    public static FrenchInvoice15BusinessResult Check(byte[] xml, FrenchInvoice15VatInclusiveTotalEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) return Incomplete();
        xml = (byte[])xml.Clone();
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            var isUbl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!isCii && !isUbl) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray()
                : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            var profile = profiles[0].Value;
            if (profile == En || (isCii && profile == Basic)) return new(true, []);
            if (profile != Ctc && !(isCii && profile == FacturX)) return Incomplete();
            if (evidence is null && isUbl) return Incomplete();
            if (evidence is not null && !string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase)) return Incomplete();
            if (evidence?.UblLineAmounts?.Count > 10000 || evidence?.UblAdjustmentAmounts?.Count > 10000 || evidence?.CiiLogisticsAmounts?.Count > 10000) return Incomplete();
            if ((isCii && (evidence?.UblLineAmounts is not null || evidence?.UblAdjustmentAmounts is not null)) ||
                (isUbl && evidence?.CiiLogisticsAmounts is not null)) return Incomplete();
            XElement[] lines, adjustments, logistics, currencies, totals;
            if (isCii)
            {
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = transactions.Length == 1 ? transactions[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray() : [];
                if (transactions.Length != 1 || settlements.Length != 1) return Incomplete();
                lines = transactions[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
                adjustments = settlements[0].Elements(ram + "SpecifiedTradeAllowanceCharge").Take(10001).ToArray();
                logistics = profile == FacturX ? settlements[0].Elements(ram + "SpecifiedLogisticsServiceCharge").Take(10001).ToArray() : [];
                currencies = settlements[0].Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
                var monetary = settlements[0].Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Take(2).ToArray();
                totals = monetary.Length == 1 ? monetary[0].Elements(ram + "GrandTotalAmount").Take(2).ToArray() : [];
            }
            else
            {
                lines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
                adjustments = root.Elements(cac + "AllowanceCharge").Take(10001).ToArray();
                logistics = [];
                currencies = root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray();
                var monetary = root.Elements(cac + "LegalMonetaryTotal").Take(2).ToArray();
                totals = monetary.Length == 1 ? monetary[0].Elements(cbc + "TaxInclusiveAmount").Take(2).ToArray() : [];
            }
            if (currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value) || (evidence is not null && currencies[0].Value != evidence.CurrencyCode)) return Incomplete();
            evidence ??= new FrenchInvoice15VatInclusiveTotalEvidence(string.Empty, currencies[0].Value, null);
            if (evidence.UsesVatInclusiveTotalMethod == false)
                return evidence.UblLineAmounts is null && evidence.UblAdjustmentAmounts is null && evidence.CiiLogisticsAmounts is null ? new(true, []) : Incomplete();
            if (lines.Length > 10000 || adjustments.Length > 10000 || logistics.Length > 10000 ||
                totals.Length != 1 || !FrenchInvoice15VatInclusiveSupplement.Number(totals[0], 2, currencies[0].Value, out var total)) return Incomplete();
            var ublLines = isUbl ? French15ExtendedReader.Read(xml).Lines : [];
            if (isUbl && ublLines.Count != lines.Length) return Incomplete();
            if (isUbl)
            {
                var ids = ublLines.Select(line => line.LineId).Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id!).ToArray();
                if (ids.Distinct(StringComparer.Ordinal).Count() != ids.Length) return Incomplete();
            }
            var usedLines = new HashSet<string>(StringComparer.Ordinal);
            var usedAdjustments = new HashSet<int>();
            BigInteger sum = 0;
            var contributors = 0;
            for (var index = 0; index < lines.Length; index++)
            {
                string? subtype;
                if (isCii)
                {
                    var documents = lines[index].Elements(ram + "AssociatedDocumentLineDocument").Take(2).ToArray();
                    if (documents.Length > 1) return Incomplete();
                    var statuses = documents.Elements(ram + "LineStatusReasonCode").Take(2).ToArray();
                    if (statuses.Length > 1 || statuses.Any(x => x.HasElements || x.Value is not ("DETAIL" or "GROUP" or "INFORMATION"))) return Incomplete();
                    subtype = statuses.SingleOrDefault()?.Value;
                }
                else
                {
                    subtype = ublLines[index].LineSubtype;
                    if (subtype is not (null or "DETAIL" or "GROUP" or "INFORMATION")) return Incomplete();
                }
                if (subtype is "GROUP" or "INFORMATION") continue;
                BigInteger amount = 0;
                if (isCii)
                {
                    var settlements = lines[index].Elements(ram + "SpecifiedLineTradeSettlement").Take(2).ToArray();
                    var monetary = settlements.Length == 1 ? settlements[0].Elements(ram + "SpecifiedTradeSettlementLineMonetarySummation").Take(2).ToArray() : [];
                    var values = monetary.Length == 1 ? monetary[0].Elements(ram + "GrandTotalAmount").Take(2).ToArray() : [];
                    if (values.Length != 1 || !FrenchInvoice15VatInclusiveSupplement.Number(values[0], 2, evidence.CurrencyCode, out amount)) return Incomplete();
                }
                else
                {
                    var id = ublLines[index].LineId;
                    if (string.IsNullOrWhiteSpace(id) || !usedLines.Add(id) || evidence.UblLineAmounts is null ||
                        !evidence.UblLineAmounts.TryGetValue(id, out var supplied) || !FrenchInvoice15VatInclusiveSupplement.Number(supplied, 2, out amount)) return Incomplete();
                }
                sum += amount;
                contributors++;
            }
            for (var index = 0; index < adjustments.Length; index++)
            {
                var adjustment = adjustments[index];
                var indicators = isCii ? adjustment.Elements(ram + "ChargeIndicator").Take(2).ToArray() : [];
                var flags = isCii ? (indicators.Length == 1 ? indicators[0].Elements(udt + "Indicator").Take(2).ToArray() : []) : adjustment.Elements(cbc + "ChargeIndicator").Take(2).ToArray();
                if (flags.Length != 1 || flags[0].HasElements || flags[0].Value.Trim() is not ("true" or "false" or "1" or "0")) return Incomplete();
                BigInteger amount = 0;
                if (isCii)
                {
                    var groups = adjustment.Elements(ram + "CategoryTradeTax").Take(10001).ToArray();
                    if (groups.Length > 10000 || groups.Any(g => g.Elements(ram + "TypeCode").Take(2).ToArray() is not [var type] || type.HasElements || string.IsNullOrWhiteSpace(type.Value))) return Incomplete();
                    // The mapped amount belongs to the adjustment, including non-VAT charges.
                    // Multiple amount-bearing tax groups cannot establish one adjustment amount.
                    var groupsWithAmounts = groups.Where(g => g.Elements(ram + "GrandTotalAmount").Any()).Take(2).ToArray();
                    var values = groupsWithAmounts.Length == 1 ? groupsWithAmounts[0].Elements(ram + "GrandTotalAmount").Take(2).ToArray() : [];
                    if (values.Length != 1 || !FrenchInvoice15VatInclusiveSupplement.Number(values[0], 2, evidence.CurrencyCode, out amount)) return Incomplete();
                }
                else
                {
                    if (evidence.UblAdjustmentAmounts is null || !evidence.UblAdjustmentAmounts.TryGetValue(index, out var supplied) ||
                        !FrenchInvoice15VatInclusiveSupplement.Number(supplied, 2, out amount)) return Incomplete();
                    usedAdjustments.Add(index);
                }
                sum += flags[0].Value.Trim() is "true" or "1" ? amount : -amount;
                contributors++;
            }
            var usedLogistics = new HashSet<int>();
            for (var index = 0; index < logistics.Length; index++)
            {
                var charge = logistics[index];
                var taxes = charge.Elements(ram + "AppliedTradeTax").Take(10001).ToArray();
                if (taxes.Length > 10000 || taxes.Any(tax => tax.Elements(ram + "TypeCode").Take(2).ToArray() is not [var type] ||
                    type.HasElements || string.IsNullOrWhiteSpace(type.Value))) return Incomplete();
                var values = taxes.Length == 1 ? taxes[0].Elements(ram + "GrandTotalAmount").Take(2).ToArray() : [];
                var unambiguous = taxes.Length == 1 && values.Length == 1;
                BigInteger amount;
                if (unambiguous)
                {
                    if (!FrenchInvoice15VatInclusiveSupplement.Number(values[0], 2, evidence.CurrencyCode, out amount)) return Incomplete();
                }
                else
                {
                    if (evidence.CiiLogisticsAmounts is null || !evidence.CiiLogisticsAmounts.TryGetValue(index, out var supplied) ||
                        !FrenchInvoice15VatInclusiveSupplement.Number(supplied, 2, out amount)) return Incomplete();
                    usedLogistics.Add(index);
                }
                sum += amount;
                contributors++;
            }
            if (contributors == 0 || (evidence.CiiLogisticsAmounts?.Keys.Any(key => !usedLogistics.Contains(key)) ?? false) || (isUbl && ((evidence.UblLineAmounts?.Keys.Any(key => !usedLines.Contains(key)) ?? false) ||
                (evidence.UblAdjustmentAmounts?.Keys.Any(key => !usedAdjustments.Contains(key)) ?? false)))) return Incomplete();
            if (sum == total) return new(true, []);
            if (evidence.UsesVatInclusiveTotalMethod is null) return Incomplete();
            return new(true, [new Issue("france-invoice-1.5", "information", "The invoice VAT-inclusive total differs from its rounded contributing lines and document adjustments.", profile == FacturX ? "BR-FXEXT-23" : "BR-FREXT-23")]);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException or InvalidOperationException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "The VAT-inclusive invoice total requires input-bound method evidence and unambiguous contributing amounts.")]);
}
