using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Published 1.4 invoice net-total reconciliation.</summary>
public static class FrenchInvoice14NetTotal
{
    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            if (!isCii && root.Name != XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") && root.Name != XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2")) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            const string en = "urn:cen.eu:en16931:2017";
            const string ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
            const string fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
            const string basicWl = "urn:factur-x.eu:1p0:basicwl";
            var profile = profiles[0].Value;
            if (profile is not (en or ctc) && !(isCii && profile is (fx or basicWl))) return Incomplete();
            var extended = profile is ctc or fx;
            XElement[] totals, currencies, lines, adjustments, logistics;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (tx.Length != 1 || settlements.Length != 1) return Incomplete();
                totals = settlements.Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Take(2).ToArray();
                currencies = settlements.Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
                lines = tx[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
                adjustments = settlements.Elements(ram + "SpecifiedTradeAllowanceCharge").Take(10001).ToArray();
                logistics = settlements.Elements(ram + "SpecifiedLogisticsServiceCharge").Take(10001).ToArray();
            }
            else
            {
                totals = root.Elements(cac + "LegalMonetaryTotal").Take(2).ToArray();
                currencies = root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray();
                lines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
                adjustments = root.Elements(cac + "AllowanceCharge").Take(10001).ToArray();
                logistics = [];
            }
            if (totals.Length != 1 || currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value) || lines.Length > 10000 || adjustments.Length > 10000 || logistics.Length > 10000) return Incomplete();
            var currency = currencies[0].Value;
            decimal? Read(IEnumerable<XElement> candidates, bool optional = false)
            {
                var values = candidates.Take(2).ToArray();
                if (values.Length == 0 && optional) return 0m;
                if (values.Length != 1 || values[0].HasElements ||
                    ((string?)values[0].Attribute("currencyID") is string declared && declared != currency)) return null;
                var text = values[0].Value.Trim(' ', '\t', '\r', '\n');
                if (!FrenchCdar15Supplement.ValidAmount(text)) return null;
                return FrenchReportingExactDecimal.Parse(text);
            }
            var net = Read(totals[0].Elements(isCii ? ram + "TaxBasisTotalAmount" : cbc + "TaxExclusiveAmount"));
            if (net is null) return Incomplete();
            if (!extended)
            {
                var line = Read(totals[0].Elements(isCii ? ram + "LineTotalAmount" : cbc + "LineExtensionAmount"));
                var allowance = Read(totals[0].Elements(isCii ? ram + "AllowanceTotalAmount" : cbc + "AllowanceTotalAmount"), true);
                var charge = Read(totals[0].Elements(isCii ? ram + "ChargeTotalAmount" : cbc + "ChargeTotalAmount"), true);
                if (line is null || allowance is null || charge is null) return Incomplete();
                return Compare(net.Value, checked(line.Value - allowance.Value + charge.Value), 0m, "BR-CO-13");
            }
            string? invoiceId = null;
            if (!isCii)
            {
                var ids = root.Elements(cbc + "ID").Take(2).ToArray();
                if (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value)) return Incomplete();
                invoiceId = ids[0].Value;
            }
            decimal lineSum = 0, allowanceSum = 0, chargeSum = 0;
            var lineCount = 0; var allowanceCount = 0; var chargeCount = 0;
            var maxUblMagnitude = 0d;
            void Track(decimal amount) { if (!isCii) maxUblMagnitude = Math.Max(maxUblMagnitude, (double)Math.Abs(amount)); }
            foreach (var line in lines)
            {
                bool include;
                if (isCii)
                {
                    var documents = line.Elements(ram + "AssociatedDocumentLineDocument").Take(2).ToArray();
                    var statuses = documents.Elements(ram + "LineStatusReasonCode").Take(2).ToArray();
                    if (documents.Length > 1 || statuses.Length > 1 || statuses.Any(status => status.HasElements)) return Incomplete();
                    include = statuses.Length == 0 || statuses[0].Value == "DETAIL";
                }
                else
                {
                    var references = line.Elements(cac + "BillingReference").Take(10001).ToArray();
                    if (references.Length > 10000) return Incomplete();
                    var matching = new List<XElement>();
                    foreach (var reference in references)
                    {
                        var ids = reference.Elements(cac + "InvoiceDocumentReference").Elements(cbc + "ID").Take(2).ToArray();
                        if (ids.Length > 1 || ids.Any(id => id.HasElements)) return Incomplete();
                        if (ids.Length == 1 && ids[0].Value == invoiceId) matching.Add(reference);
                    }
                    if (matching.Count > 1) return Incomplete();
                    var statuses = matching.SelectMany(reference => reference.Elements(cac + "InvoiceDocumentReference").Elements(cbc + "DocumentStatusCode")).Take(2).ToArray();
                    if (statuses.Length > 1 || statuses.Any(status => status.HasElements)) return Incomplete();
                    include = matching.Count == 0 || (statuses.Length == 1 && statuses[0].Value == "DETAIL");
                }
                if (!include) continue;
                var amount = Read(isCii ? line.Elements(ram + "SpecifiedLineTradeSettlement").Elements(ram + "SpecifiedTradeSettlementLineMonetarySummation").Elements(ram + "LineTotalAmount") : line.Elements(cbc + "LineExtensionAmount"));
                if (amount is null) return Incomplete();
                Track(amount.Value);
                lineSum = checked(lineSum + amount.Value); lineCount++;
            }
            foreach (var adjustment in adjustments)
            {
                var indicators = isCii ? adjustment.Elements(ram + "ChargeIndicator").Elements(udt + "Indicator").Take(2).ToArray() : adjustment.Elements(cbc + "ChargeIndicator").Take(2).ToArray();
                if (indicators.Length != 1 || indicators[0].HasElements) return Incomplete();
                var flag = indicators[0].Value;
                // CII source compares literal strings; UBL casts the untyped
                // indicator to boolean and therefore also accepts 0 and 1.
                if (!isCii) flag = flag.Trim(' ', '\t', '\r', '\n');
                if (isCii && flag is not ("false" or "true")) continue;
                if (!isCii && flag is not ("false" or "true" or "0" or "1")) return Incomplete();
                var amount = Read(adjustment.Elements(isCii ? ram + "ActualAmount" : cbc + "Amount"));
                if (amount is null) return Incomplete();
                Track(amount.Value);
                if (flag is "true" or "1") { chargeSum = checked(chargeSum + amount.Value); chargeCount++; }
                else { allowanceSum = checked(allowanceSum + amount.Value); allowanceCount++; }
            }
            foreach (var item in logistics)
            {
                var amount = Read(item.Elements(ram + "AppliedAmount"));
                if (amount is null) return Incomplete();
                chargeSum = checked(chargeSum + amount.Value); chargeCount++;
            }
            // UBL source sums untyped amounts as doubles. Restrict its magnitude
            // to a range where the published rounding tolerance is stable.
            var itemCount = lineCount + allowanceCount + chargeCount;
            var floatingBound = (double)itemCount * itemCount * maxUblMagnitude * 2.2204460492503131e-16;
            if (!isCii && (floatingBound >= 0.001d || Math.Abs(lineSum) > 1_000_000_000_000m || Math.Abs(allowanceSum) > 1_000_000_000_000m || Math.Abs(chargeSum) > 1_000_000_000_000m)) return Incomplete();
            var tolerance = checked((lineCount + allowanceCount + chargeCount) * 0.01m);
            return Compare(net.Value, checked(lineSum - allowanceSum + chargeSum), tolerance, profile == fx ? "BR-FXEXT-CO-13" : "BR-FREXT-CO-13");
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Compare(decimal actual, decimal expected, decimal tolerance, string rule) =>
        Math.Abs(checked(actual - expected)) <= tolerance ? new(true, []) :
            new(true, [new Issue("france-invoice-1.4", "error", "The invoice net total does not reconcile with its applicable components.", rule)]);
    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.4", "information", "The invoice net total could not be reconciled unambiguously.")]);
}
