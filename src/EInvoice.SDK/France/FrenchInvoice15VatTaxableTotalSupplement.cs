using System.Numerics;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks BR-FREXT-24 and BR-FXEXT-24 when all amounts are assigned to VAT breakdowns.</summary>
public static class FrenchInvoice15VatTaxableTotalSupplement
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
            if (evidence is not null && !string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase)) return Incomplete();
            XElement[] currencies, totals, lines, adjustments, logistics, taxes;
            if (isCii)
            {
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = transactions.Length == 1 ? transactions[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray() : [];
                if (transactions.Length != 1 || settlements.Length != 1) return Incomplete();
                currencies = settlements[0].Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
                var sums = settlements[0].Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Take(2).ToArray();
                totals = sums.Length == 1 ? sums[0].Elements(ram + "TaxBasisTotalAmount").Take(2).ToArray() : [];
                taxes = settlements[0].Elements(ram + "ApplicableTradeTax").Take(10001).ToArray();
                lines = transactions[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
                adjustments = settlements[0].Elements(ram + "SpecifiedTradeAllowanceCharge").Take(10001).ToArray();
                logistics = profile == Fx ? settlements[0].Elements(ram + "SpecifiedLogisticsServiceCharge").Take(10001).ToArray() : [];
            }
            else
            {
                currencies = root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray();
                var sums = root.Elements(cac + "LegalMonetaryTotal").Take(2).ToArray();
                totals = sums.Length == 1 ? sums[0].Elements(cbc + "TaxExclusiveAmount").Take(2).ToArray() : [];
                var groups = root.Elements(cac + "TaxTotal").Take(10001).ToArray();
                if (currencies.Length != 1 || !FrenchInvoice15UblVatTotal.TrySelect(groups, currencies[0].Value, out var selected) || selected?.Parent is null) return Incomplete();
                taxes = selected.Parent.Elements(cac + "TaxSubtotal").Take(10001).ToArray();
                lines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
                adjustments = root.Elements(cac + "AllowanceCharge").Take(10001).ToArray();
                logistics = [];
            }
            if (currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value) || (evidence is not null && currencies[0].Value != evidence.CurrencyCode)) return Incomplete();
            evidence ??= new FrenchInvoice15VatInclusiveTotalEvidence(string.Empty, currencies[0].Value, null);
            if (evidence.UsesVatInclusiveTotalMethod == false) return new(true, []);
            if (lines.Length > 10000 || adjustments.Length > 10000 || logistics.Length > 10000 || taxes.Length is 0 or > 10000 || totals.Length != 1 || !FrenchInvoice15VatInclusiveSupplement.Number(totals[0], 2, evidence.CurrencyCode, out var net)) return Incomplete();
            BigInteger taxable = 0;
            var vatCount = 0;
            foreach (var tax in taxes)
            {
                var types = isCii ? tax.Elements(ram + "TypeCode").Take(2).ToArray() : tax.Elements(cac + "TaxCategory").Elements(cac + "TaxScheme").Elements(cbc + "ID").Take(2).ToArray();
                if (types.Length != 1 || types[0].HasElements || string.IsNullOrWhiteSpace(types[0].Value)) return Incomplete();
                if (types[0].Value != "VAT") continue;
                var basis = tax.Elements(isCii ? ram + "BasisAmount" : cbc + "TaxableAmount").Take(2).ToArray();
                if (basis.Length != 1 || !FrenchInvoice15VatInclusiveSupplement.Number(basis[0], 2, evidence.CurrencyCode, out var amount)) return Incomplete();
                taxable += amount;
                vatCount++;
            }
            if (vatCount == 0) return Incomplete();
            // Equality satisfies the rule regardless of method or assignment applicability.
            if (net == taxable && evidence.AllAmountsAssignedToVatBreakdowns != false) return new(true, []);
            if (evidence.UsesVatInclusiveTotalMethod is null) return Incomplete();
            var mappedLines = isUbl ? French15ExtendedReader.Read(xml).Lines : [];
            if (isUbl && mappedLines.Count != lines.Length) return Incomplete();
            var count = 0;
            var detailLines = new List<XElement>();
            bool CountAmount(IEnumerable<XElement> candidates)
            {
                var amounts = candidates.Take(2).ToArray();
                if (amounts.Length > 1 || (amounts.Length == 1 && !FrenchInvoice15VatInclusiveSupplement.Number(amounts[0], 2, evidence.CurrencyCode, out _))) return false;
                count += amounts.Length;
                return true;
            }
            for (var i = 0; i < lines.Length; i++)
            {
                var docs = isCii ? lines[i].Elements(ram + "AssociatedDocumentLineDocument").Take(2).ToArray() : [];
                if (docs.Length > 1) return Incomplete();
                var statuses = isCii ? docs.Elements(ram + "LineStatusReasonCode").Take(2).ToArray() : [];
                if (statuses.Length > 1 || statuses.Any(x => x.HasElements)) return Incomplete();
                var subtype = isCii ? statuses.SingleOrDefault()?.Value : mappedLines[i].LineSubtype;
                if (subtype is not (null or "DETAIL" or "GROUP" or "INFORMATION")) return Incomplete();
                if (subtype is "GROUP" or "INFORMATION") continue;
                detailLines.Add(lines[i]);
                if (isCii)
                {
                    var settlements = lines[i].Elements(ram + "SpecifiedLineTradeSettlement").Take(2).ToArray();
                    var sums = settlements.Length == 1 ? settlements[0].Elements(ram + "SpecifiedTradeSettlementLineMonetarySummation").Take(2).ToArray() : [];
                    if (settlements.Length > 1 || sums.Length > 1 || !CountAmount(sums.Elements(ram + "LineTotalAmount"))) return Incomplete();
                }
                else if (!CountAmount(lines[i].Elements(cbc + "LineExtensionAmount"))) return Incomplete();
            }
            foreach (var adjustment in adjustments)
                if (!CountAmount(adjustment.Elements(isCii ? ram + "ActualAmount" : cbc + "Amount"))) return Incomplete();
            foreach (var charge in logistics)
                if (!CountAmount(charge.Elements(ram + "AppliedAmount"))) return Incomplete();
            var sourceAssignment = FrenchInvoice15VatAssignment.IsUnambiguous(root, isCii, evidence.CurrencyCode, detailLines, adjustments, logistics);
            if (sourceAssignment && evidence.AllAmountsAssignedToVatBreakdowns == false) return Incomplete();
            if (!sourceAssignment && evidence.AllAmountsAssignedToVatBreakdowns != true) return Incomplete();
            if (BigInteger.Abs(net - taxable) <= (BigInteger)count * 10_000) return new(true, []);
            return new(true, [new Issue("france-invoice-1.5", "information", "The invoice net total differs from the sum of VAT taxable amounts beyond the contributor-count tolerance.", profile == Fx ? "BR-FXEXT-24" : "BR-FREXT-24")]);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException or InvalidOperationException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.5", "information", "The VAT-inclusive taxable total requires input-bound complete assignment evidence and unambiguous amounts.")]);
}
