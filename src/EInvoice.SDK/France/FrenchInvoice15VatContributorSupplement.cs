using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks VAT-inclusive contributor presence and authenticated breakdown assignment.</summary>
public static class FrenchInvoice15VatContributorSupplement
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
            if (evidence is null && isUbl) return Incomplete();
            if (evidence is not null && !string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase)) return Incomplete();
            XElement[] currencies, lines, adjustments, logistics;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Length == 1 ? tx[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray() : [];
                if (tx.Length != 1 || settlements.Length != 1) return Incomplete();
                currencies = settlements[0].Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
                lines = tx[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
                adjustments = settlements[0].Elements(ram + "SpecifiedTradeAllowanceCharge").Take(10001).ToArray();
                logistics = profile == Fx ? settlements[0].Elements(ram + "SpecifiedLogisticsServiceCharge").Take(10001).ToArray() : [];
            }
            else
            {
                currencies = root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray();
                lines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
                adjustments = root.Elements(cac + "AllowanceCharge").Take(10001).ToArray();
                logistics = [];
            }
            if (currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value) || (evidence is not null && currencies[0].Value != evidence.CurrencyCode)) return Incomplete();
            evidence ??= new FrenchInvoice15VatInclusiveTotalEvidence(string.Empty, currencies[0].Value, null);
            if (evidence.UsesVatInclusiveTotalMethod == false) return new(true, []);
            if (lines.Length > 10000 || adjustments.Length > 10000 || logistics.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            var rule = profile == Fx ? "BR-FXEXT-25" : "BR-FREXT-25";
            void Missing(string description)
            {
                if (evidence.UsesVatInclusiveTotalMethod is null) { complete = false; return; }
                if (issues.Count < 1000) issues.Add(new Issue("france-invoice-1.5", "information", description, rule));
                else complete = false;
            }
            void CheckSourceAmount(IEnumerable<XElement> candidates, string description)
            {
                var amounts = candidates.Take(2).ToArray();
                if (amounts.Length == 0) Missing(description);
                else if (amounts.Length != 1 || !FrenchInvoice15VatInclusiveSupplement.Number(amounts[0], 2, evidence.CurrencyCode, out _)) complete = false;
            }
            var mappedLines = isUbl ? French15ExtendedReader.Read(xml).Lines : [];
            if (isUbl && mappedLines.Count != lines.Length) return Incomplete();
            var seenLines = new HashSet<string>(StringComparer.Ordinal);
            var detailLines = new List<XElement>();
            var subtypesKnown = true;
            for (var i = 0; i < lines.Length; i++)
            {
                var docs = isCii ? lines[i].Elements(ram + "AssociatedDocumentLineDocument").Take(2).ToArray() : [];
                var statuses = isCii ? docs.Elements(ram + "LineStatusReasonCode").Take(2).ToArray() : [];
                if (docs.Length > 1 || statuses.Length > 1 || statuses.Any(x => x.HasElements)) { complete = false; subtypesKnown = false; continue; }
                var subtype = isCii ? statuses.SingleOrDefault()?.Value : mappedLines[i].LineSubtype;
                if (subtype is not (null or "DETAIL" or "GROUP" or "INFORMATION")) { complete = false; subtypesKnown = false; continue; }
                if (subtype is "GROUP" or "INFORMATION") continue;
                detailLines.Add(lines[i]);
                if (isCii)
                {
                    var settlements = lines[i].Elements(ram + "SpecifiedLineTradeSettlement").Take(2).ToArray();
                    var sums = settlements.Length == 1 ? settlements[0].Elements(ram + "SpecifiedTradeSettlementLineMonetarySummation").Take(2).ToArray() : [];
                    if (settlements.Length > 1 || sums.Length > 1) { complete = false; continue; }
                    CheckSourceAmount(sums.Elements(ram + "GrandTotalAmount"), "A contributing invoice line is missing its VAT-inclusive amount.");
                }
                else
                {
                    var id = mappedLines[i].LineId;
                    if (string.IsNullOrWhiteSpace(id) || !seenLines.Add(id) || evidence.UblLineAmounts is null || !evidence.UblLineAmounts.TryGetValue(id, out var value) || !FrenchInvoice15VatInclusiveSupplement.Number(value, 2, out _)) complete = false;
                }
            }
            for (var i = 0; i < adjustments.Length; i++)
            {
                if (!isCii)
                {
                    if (evidence.UblAdjustmentAmounts is null || !evidence.UblAdjustmentAmounts.TryGetValue(i, out var value) || !FrenchInvoice15VatInclusiveSupplement.Number(value, 2, out _)) complete = false;
                    continue;
                }
                var groups = adjustments[i].Elements(ram + "CategoryTradeTax").Take(10001).ToArray();
                if (groups.Length > 10000) { complete = false; continue; }
                CheckSourceAmount(groups.Elements(ram + "GrandTotalAmount"), "A contributing document adjustment is missing its VAT-inclusive amount.");
            }
            foreach (var charge in logistics)
            {
                var taxes = charge.Elements(ram + "AppliedTradeTax").Take(10001).ToArray();
                if (taxes.Length > 10000) { complete = false; continue; }
                CheckSourceAmount(taxes.Elements(ram + "GrandTotalAmount"), "A contributing logistics charge is missing its VAT-inclusive amount.");
            }
            if (isUbl && ((evidence.UblLineAmounts?.Keys.Any(id => !seenLines.Contains(id)) ?? false) ||
                (evidence.UblAdjustmentAmounts?.Keys.Any(index => index < 0 || index >= adjustments.Length) ?? false))) complete = false;
            var sourceAssignment = subtypesKnown && FrenchInvoice15VatAssignment.IsUnambiguous(root, isCii, evidence.CurrencyCode, detailLines, adjustments, logistics);
            if (sourceAssignment && evidence.EveryContributorAssignedExactlyOnce == false) complete = false;
            else if (evidence.EveryContributorAssignedExactlyOnce == false) Missing("Contributing amounts are not each assigned exactly once to a relevant VAT breakdown.");
            else if (!sourceAssignment && evidence.EveryContributorAssignedExactlyOnce is null) complete = false;
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "Contributor presence or VAT breakdown assignment could not be fully assessed."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException or InvalidOperationException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.5", "information", "VAT-inclusive contributor validation requires input-bound calculation evidence and unambiguous amounts.")]);
}
