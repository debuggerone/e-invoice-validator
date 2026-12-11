using System.Numerics;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks VAT-inclusive contributor sums by VAT breakdown.</summary>
public static class FrenchInvoice15VatAllocationSupplement
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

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
            var isUbl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!isCii && !isUbl) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            var profile = profiles[0].Value;
            if (profile == En || (isCii && profile == Basic)) return new(true, []);
            if (profile != Ctc && !(isCii && profile == Fx)) return Incomplete();
            if (evidence is null && isUbl) return Incomplete();
            if (evidence is not null && !string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase)) return Incomplete();
            XElement[] currencies, lines, adjustments, logistics, breakdowns;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Length == 1 ? tx[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray() : [];
                if (tx.Length != 1 || settlements.Length != 1) return Incomplete();
                currencies = settlements[0].Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
                lines = tx[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
                adjustments = settlements[0].Elements(ram + "SpecifiedTradeAllowanceCharge").Take(10001).ToArray();
                logistics = profile == Fx ? settlements[0].Elements(ram + "SpecifiedLogisticsServiceCharge").Take(10001).ToArray() : [];
                breakdowns = settlements[0].Elements(ram + "ApplicableTradeTax").Take(10001).ToArray();
            }
            else
            {
                currencies = root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray();
                lines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
                adjustments = root.Elements(cac + "AllowanceCharge").Take(10001).ToArray();
                logistics = [];
                if (currencies.Length != 1 || !FrenchInvoice15UblVatTotal.TrySelect(root.Elements(cac + "TaxTotal").Take(10001).ToArray(), currencies[0].Value, out var selected) || selected?.Parent is null) return Incomplete();
                breakdowns = selected.Parent.Elements(cac + "TaxSubtotal").Elements(cac + "TaxCategory").Take(10001).ToArray();
            }
            if (currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value) || (evidence is not null && currencies[0].Value != evidence.CurrencyCode)) return Incomplete();
            evidence ??= new FrenchInvoice15VatInclusiveTotalEvidence(string.Empty, currencies[0].Value, null);
            if (evidence.UsesVatInclusiveTotalMethod == false) return new(true, []);
            if (lines.Length > 10000 || adjustments.Length > 10000 || logistics.Length > 10000 || breakdowns.Length is 0 or > 10000 ||
                breakdowns.Any(tax => !FrenchInvoice15VatAssignment.TryIsVatTax(tax, isCii, out _))) return Incomplete();
            var sourcePositions = breakdowns.Select((tax, index) => (tax, index)).ToDictionary(x => x.tax, x => x.index);
            breakdowns = breakdowns.Where(tax => FrenchInvoice15VatAssignment.TryIsVatTax(tax, isCii, out var isVat) && isVat).ToArray();
            if (breakdowns.Length == 0) return Incomplete();
            var vatPositions = breakdowns.Select(tax => sourcePositions[tax]).ToHashSet();
            var mappedLines = isUbl ? French15ExtendedReader.Read(xml).Lines : [];
            if (isUbl && mappedLines.Count != lines.Length) return Incomplete();
            var detail = new List<XElement>();
            for (var i = 0; i < lines.Length; i++)
            {
                var docs = isCii ? lines[i].Elements(ram + "AssociatedDocumentLineDocument").Take(2).ToArray() : [];
                var statuses = isCii ? docs.Elements(ram + "LineStatusReasonCode").Take(2).ToArray() : [];
                if (docs.Length > 1 || statuses.Length > 1 || statuses.Any(x => x.HasElements)) return Incomplete();
                var subtype = isCii ? statuses.SingleOrDefault()?.Value : mappedLines[i].LineSubtype;
                if (subtype is not (null or "DETAIL" or "GROUP" or "INFORMATION")) return Incomplete();
                if (subtype is not ("GROUP" or "INFORMATION")) detail.Add(lines[i]);
            }
            if (!FrenchInvoice15VatAssignment.TryAssign(root, isCii, evidence.CurrencyCode, detail, adjustments, logistics, out var assignment)) return Incomplete();
            if (isCii && evidence.UblBreakdownAmounts is not null) return Incomplete();
            if (isUbl && ((evidence.UblBreakdownAmounts?.Count > 10000) || (evidence.UblBreakdownAmounts?.Keys.Any(i => !vatPositions.Contains(i)) ?? false))) return Incomplete();
            var sums = breakdowns.ToDictionary(x => x, _ => BigInteger.Zero);
            var unknown = new HashSet<XElement>();
            void Add(XElement contributor, bool valid, BigInteger value)
            {
                var target = assignment[contributor];
                if (!valid) unknown.Add(target);
                else sums[target] += value;
            }
            bool Read(IEnumerable<XElement> candidates, out BigInteger amount)
            {
                amount = 0;
                var values = candidates.Take(2).ToArray();
                return values.Length == 1 && FrenchInvoice15VatInclusiveSupplement.Number(values[0], 2, evidence.CurrencyCode, out amount);
            }
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (!assignment.ContainsKey(line)) continue;
                BigInteger amount = 0;
                bool valid;
                if (isCii) valid = Read(line.Elements(ram + "SpecifiedLineTradeSettlement").Elements(ram + "SpecifiedTradeSettlementLineMonetarySummation").Elements(ram + "GrandTotalAmount"), out amount);
                else
                {
                    var id = mappedLines[i].LineId;
                    valid = !string.IsNullOrWhiteSpace(id) && ids.Add(id) && evidence.UblLineAmounts is not null && evidence.UblLineAmounts.TryGetValue(id, out var supplied) && FrenchInvoice15VatInclusiveSupplement.Number(supplied, 2, out amount);
                }
                Add(line, valid, amount);
            }
            for (var i = 0; i < adjustments.Length; i++)
            {
                var a = adjustments[i];
                var indicators = isCii ? a.Elements(ram + "ChargeIndicator").Take(2).ToArray() : [];
                var flags = isCii ? indicators.Length == 1 ? indicators[0].Elements(udt + "Indicator").Take(2).ToArray() : [] : a.Elements(cbc + "ChargeIndicator").Take(2).ToArray();
                BigInteger amount = 0;
                var validFlag = flags.Length == 1 && !flags[0].HasElements && flags[0].Value.Trim() is "true" or "false" or "1" or "0";
                var valid = isCii ? Read(a.Elements(ram + "CategoryTradeTax").Elements(ram + "GrandTotalAmount"), out amount) : evidence.UblAdjustmentAmounts is not null && evidence.UblAdjustmentAmounts.TryGetValue(i, out var supplied) && FrenchInvoice15VatInclusiveSupplement.Number(supplied, 2, out amount);
                Add(a, validFlag && valid, validFlag && flags[0].Value.Trim() is "false" or "0" ? -amount : amount);
            }
            foreach (var charge in logistics)
            {
                var valid = Read(charge.Elements(ram + "AppliedTradeTax").Elements(ram + "GrandTotalAmount"), out var amount);
                Add(charge, valid, amount);
            }
            var issues = new List<Issue>();
            var complete = true;
            for (var i = 0; i < breakdowns.Length; i++)
            {
                var tax = breakdowns[i];
                BigInteger amount = 0;
                var valid = isCii ? Read(tax.Elements(ram + "GrandTotalAmount"), out amount) : evidence.UblBreakdownAmounts is not null && evidence.UblBreakdownAmounts.TryGetValue(sourcePositions[tax], out var supplied) && FrenchInvoice15VatInclusiveSupplement.Number(supplied, 2, out amount);
                if (!valid || unknown.Contains(tax)) { complete = false; continue; }
                if (sums[tax] != amount)
                {
                    if (evidence.UsesVatInclusiveTotalMethod is null) complete = false;
                    else issues.Add(new Issue("france-invoice-1.5", "information", "A VAT-inclusive breakdown differs from the sum of its assigned inclusive contributors.", profile == Fx ? "BR-FXEXT-21" : "BR-FREXT-21"));
                }
                if (issues.Count >= 1000) { complete = false; break; }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "Some VAT-inclusive breakdown sums require unambiguous amounts."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException or InvalidOperationException or ArgumentException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.5", "information", "VAT-inclusive breakdown sums require input-bound method evidence and unambiguous contributor assignments.")]);
}
