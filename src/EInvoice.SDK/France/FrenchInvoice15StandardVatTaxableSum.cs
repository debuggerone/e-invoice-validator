using System.Numerics;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks extended standard-rate taxable sums where supplied source variants agree.</summary>
public static class FrenchInvoice15StandardVatTaxableSum
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string BasicWl = "urn:factur-x.eu:1p0:basicwl";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) return Incomplete();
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
            if (profile == En || (isCii && profile is (Basic or BasicWl))) return new(true, []);
            if (profile != Ctc && !(isCii && profile == Fx)) return Incomplete();
            XElement[] currencies, lines, adjustments, logistics, breakdowns;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Length == 1 ? tx[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray() : [];
                if (tx.Length != 1 || settlements.Length != 1) return Incomplete();
                currencies = settlements[0].Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
                lines = tx[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
                adjustments = settlements[0].Elements(ram + "SpecifiedTradeAllowanceCharge").Take(10001).ToArray();
                logistics = settlements[0].Elements(ram + "SpecifiedLogisticsServiceCharge").Take(10001).ToArray();
                breakdowns = settlements[0].Elements(ram + "ApplicableTradeTax").Take(10001).ToArray();
            }
            else
            {
                currencies = root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray();
                lines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
                adjustments = root.Elements(cac + "AllowanceCharge").Take(10001).ToArray();
                logistics = [];
                if (currencies.Length != 1 || !FrenchInvoice15UblVatTotal.TrySelect(root.Elements(cac + "TaxTotal").Take(10001).ToArray(), currencies[0].Value, out var selected) || selected?.Parent is null) return Incomplete();
                breakdowns = selected.Parent.Elements(cac + "TaxSubtotal").Take(10001).ToArray();
            }
            if (currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value) || lines.Length > 10000 || adjustments.Length > 10000 || logistics.Length > 10000 || breakdowns.Length > 10000) return Incomplete();
            var currency = currencies[0].Value;
            var totalsByRate = new Dictionary<BigInteger, (BigInteger Sum, int Count)>();
            var totalsByReason = new Dictionary<(string? Code, string? Text), (BigInteger Sum, int Count)>();
            var reasonShapes = new HashSet<int>();
            var broad = (Sum: BigInteger.Zero, Count: 0);
            var reasonsComplete = true;
            var complete = true;
            void Count(IEnumerable<XElement> candidates, IEnumerable<XElement> amountFields, int sign = 1)
            {
                var taxes = candidates.Take(10001).ToArray();
                if (taxes.Length > 10000 || taxes.Any(tax => !FrenchInvoice15VatAssignment.TryIsVatTax(tax, isCii, out _))) { complete = false; return; }
                var vat = taxes.Where(tax => FrenchInvoice15VatAssignment.TryIsVatTax(tax, isCii, out var isVat) && isVat).Take(2).ToArray();
                if (vat.Length == 0) return;
                if (vat.Length > 1) { complete = false; return; }
                var cats = vat[0].Elements(isCii ? ram + "CategoryCode" : cbc + "ID").Take(2).ToArray();
                if (cats.Length != 1 || cats[0].HasElements || string.IsNullOrWhiteSpace(cats[0].Value)) { complete = false; return; }
                if (cats[0].Value != "S") return;
                var reasons = vat[0].Elements(isCii ? ram + "ExemptionReason" : cbc + "TaxExemptionReason").Take(2).ToArray();
                var reasonCodes = vat[0].Elements(isCii ? ram + "ExemptionReasonCode" : cbc + "TaxExemptionReasonCode").Take(2).ToArray();
                var percentages = vat[0].Elements(isCii ? ram + "RateApplicablePercent" : cbc + "Percent").Take(2).ToArray();
                var amounts = amountFields.Take(2).ToArray();
                BigInteger amount = 0;
                if (percentages.Length != 1 || !FrenchInvoice15VatInclusiveSupplement.Number(percentages[0], 6, null, out var rate) || rate < 0 || amounts.Length > 1 ||
                    (amounts.Length == 1 && !FrenchInvoice15VatInclusiveSupplement.Number(amounts[0], 2, currency, out amount))) { complete = false; return; }
                if (amounts.Length == 1)
                {
                    var signed = sign * amount;
                    var current = totalsByRate.GetValueOrDefault(rate);
                    totalsByRate[rate] = (current.Sum + signed, current.Count + 1);
                    broad = (broad.Sum + signed, broad.Count + 1);
                    if (reasons.Length > 1 || reasonCodes.Length > 1 || reasons.Any(x => x.HasElements || string.IsNullOrWhiteSpace(x.Value)) || reasonCodes.Any(x => x.HasElements || string.IsNullOrWhiteSpace(x.Value))) reasonsComplete = false;
                    else
                    {
                        var key = (reasonCodes.SingleOrDefault()?.Value, reasons.SingleOrDefault()?.Value);
                        reasonShapes.Add((key.Item1 is null ? 0 : 1) | (key.Item2 is null ? 0 : 2));
                        var reasonTotal = totalsByReason.GetValueOrDefault(key);
                        totalsByReason[key] = (reasonTotal.Sum + signed, reasonTotal.Count + 1);
                    }
                }
            }
            var mappedLines = isUbl ? French15ExtendedReader.Read(xml).Lines : [];
            if (isUbl && mappedLines.Count != lines.Length) return Incomplete();
            for (var i = 0; i < lines.Length; i++)
            {
                var docs = isCii ? lines[i].Elements(ram + "AssociatedDocumentLineDocument").Take(2).ToArray() : [];
                var statuses = isCii ? docs.Elements(ram + "LineStatusReasonCode").Take(2).ToArray() : [];
                if (docs.Length > 1 || statuses.Length > 1 || statuses.Any(x => x.HasElements)) { complete = false; continue; }
                var subtype = isCii ? statuses.SingleOrDefault()?.Value : mappedLines[i].LineSubtype;
                if (subtype is not (null or "DETAIL" or "GROUP" or "INFORMATION")) { complete = false; continue; }
                if (subtype is "GROUP" or "INFORMATION") continue;
                var parents = lines[i].Elements(isCii ? ram + "SpecifiedLineTradeSettlement" : cac + "Item").Take(2).ToArray();
                if (parents.Length != 1) { complete = false; continue; }
                if (isCii)
                {
                    var sums = parents[0].Elements(ram + "SpecifiedTradeSettlementLineMonetarySummation").Take(2).ToArray();
                    if (sums.Length > 1) { complete = false; continue; }
                    Count(parents[0].Elements(ram + "ApplicableTradeTax"), sums.Elements(ram + "LineTotalAmount"));
                }
                else Count(parents[0].Elements(cac + "ClassifiedTaxCategory"), lines[i].Elements(cbc + "LineExtensionAmount"));
            }
            foreach (var adjustment in adjustments)
            {
                var containers = isCii ? adjustment.Elements(ram + "ChargeIndicator").Take(2).ToArray() : [];
                var flags = isCii ? containers.Length == 1 ? containers[0].Elements(udt + "Indicator").Take(2).ToArray() : [] : adjustment.Elements(cbc + "ChargeIndicator").Take(2).ToArray();
                if (flags.Length != 1 || flags[0].HasElements || flags[0].Value.Trim() is not ("true" or "false" or "1" or "0")) { complete = false; continue; }
                Count(adjustment.Elements(isCii ? ram + "CategoryTradeTax" : cac + "TaxCategory"), adjustment.Elements(isCii ? ram + "ActualAmount" : cbc + "Amount"), flags[0].Value.Trim() is "true" or "1" ? 1 : -1);
            }
            foreach (var charge in logistics) Count(charge.Elements(ram + "AppliedTradeTax"), charge.Elements(ram + "AppliedAmount"));
            var countsComplete = complete;
            var issues = new List<Issue>();
            foreach (var breakdown in breakdowns)
            {
                var tax = isCii ? [breakdown] : breakdown.Elements(cac + "TaxCategory").Take(2).ToArray();
                if (tax.Length != 1 || !FrenchInvoice15VatAssignment.TryIsVatTax(tax[0], isCii, out var isVat)) { complete = false; continue; }
                if (!isVat) continue;
                var cats = tax[0].Elements(isCii ? ram + "CategoryCode" : cbc + "ID").Take(2).ToArray();
                if (cats.Length != 1 || cats[0].HasElements || string.IsNullOrWhiteSpace(cats[0].Value)) { complete = false; continue; }
                if (cats[0].Value != "S") continue;
                var percentages = tax[0].Elements(isCii ? ram + "RateApplicablePercent" : cbc + "Percent").Take(2).ToArray();
                var reasons = tax[0].Elements(isCii ? ram + "ExemptionReason" : cbc + "TaxExemptionReason").Take(2).ToArray();
                var reasonCodes = tax[0].Elements(isCii ? ram + "ExemptionReasonCode" : cbc + "TaxExemptionReasonCode").Take(2).ToArray();
                var basis = breakdown.Elements(isCii ? ram + "BasisAmount" : cbc + "TaxableAmount").Take(2).ToArray();
                if (percentages.Length != 1 || basis.Length != 1 ||
                    !FrenchInvoice15VatInclusiveSupplement.Number(percentages[0], 6, null, out var rate) || rate < 0 ||
                    !FrenchInvoice15VatInclusiveSupplement.Number(basis[0], 2, currency, out var taxable)) { complete = false; continue; }
                if (!countsComplete) { complete = false; continue; }
                static bool Pass(BigInteger value, (BigInteger Sum, int Count) total) => BigInteger.Abs(value - total.Sum) <= (BigInteger)total.Count * 10_000;
                var perRate = totalsByRate.GetValueOrDefault(rate);
                var ratePass = Pass(taxable, perRate);
                var broadPass = Pass(taxable, broad);
                bool? workbookPass = broadPass ? true : null;
                if (!broadPass && reasonsComplete && reasons.Length <= 1 && reasonCodes.Length <= 1 &&
                    !reasons.Any(x => x.HasElements || string.IsNullOrWhiteSpace(x.Value)) && !reasonCodes.Any(x => x.HasElements || string.IsNullOrWhiteSpace(x.Value)))
                {
                    var key = (Code: reasonCodes.SingleOrDefault()?.Value, Text: reasons.SingleOrDefault()?.Value);
                    // A missing component on only one side makes the source's "where applicable" matching ambiguous.
                    var shape = (key.Code is null ? 0 : 1) | (key.Text is null ? 0 : 2);
                    var ambiguousReasons = reasonShapes.Any(other => other != shape);
                    if (!ambiguousReasons) workbookPass = Pass(taxable, totalsByReason.GetValueOrDefault(key));
                }
                // The technical appendix also supplies a rate-specific variant; conflicting
                // outcomes do not establish which interpretation applies to this release.
                if (workbookPass is null || workbookPass != ratePass) { complete = false; continue; }
                if (workbookPass == true) continue;
                var position = (IXmlLineInfo)breakdown;
                issues.Add(new Issue("france-invoice-1.5", "error", "The standard-rate taxable basis differs from its contributing net amounts beyond the source tolerance.", profile == Fx ? "BR-FXEXT-S-08" : "BR-FREXT-S-08")
                {
                    Line = position.HasLineInfo() ? position.LineNumber : null,
                    Column = position.HasLineInfo() ? position.LinePosition : null
                });
                if (issues.Count >= 1000) { complete = false; break; }
            }
            if (!countsComplete) complete = false;
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "Some standard VAT breakdowns, source rates, reasons or contributor sums could not be established unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException or InvalidOperationException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.5", "information", "The standard-rate taxable sum needs a recognized profile and unambiguous amounts.")]);
}
