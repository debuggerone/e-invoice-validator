using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks that VAT categories used by contributors have the required VAT breakdowns.</summary>
public static class FrenchInvoice15VatPresenceSupplement
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
    private static readonly IReadOnlyDictionary<string, string> Categories = new Dictionary<string, string>(StringComparer.Ordinal)
    { ["S"] = "S", ["Z"] = "Z", ["E"] = "E", ["AE"] = "AE", ["K"] = "IC", ["G"] = "G", ["O"] = "O", ["L"] = "IG", ["M"] = "IP" };

    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) return Incomplete();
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
            if (isCii && profile == "urn:factur-x.eu:1p0:basicwl") return new(true, []);
            if (profile != En && profile != Ctc && !(isCii && profile is (Basic or Fx))) return Incomplete();
            var extended = profile is Ctc or Fx;
            XElement[] lines, adjustments, logistics, breakdowns;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Length == 1 ? tx[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray() : [];
                if (tx.Length != 1 || settlements.Length != 1) return Incomplete();
                lines = tx[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
                adjustments = settlements[0].Elements(ram + "SpecifiedTradeAllowanceCharge").Take(10001).ToArray();
                logistics = profile == Fx ? settlements[0].Elements(ram + "SpecifiedLogisticsServiceCharge").Take(10001).ToArray() : [];
                breakdowns = settlements[0].Elements(ram + "ApplicableTradeTax").Take(10001).ToArray();
            }
            else
            {
                lines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
                adjustments = root.Elements(cac + "AllowanceCharge").Take(10001).ToArray();
                logistics = [];
                var currencies = root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray();
                var totals = root.Elements(cac + "TaxTotal").Take(10001).ToArray();
                if (currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value) ||
                    !FrenchInvoice15UblVatTotal.TrySelect(totals, currencies[0].Value, out var selected)) return Incomplete();
                var subtotals = selected?.Parent is XElement total ? total.Elements(cac + "TaxSubtotal").Take(10001).ToArray() : [];
                if (subtotals.Length > 10000 || subtotals.Any(t => t.Elements(cac + "TaxCategory").Take(2).Count() != 1)) return Incomplete();
                breakdowns = subtotals.Elements(cac + "TaxCategory").ToArray();
            }
            if (lines.Length > 10000 || adjustments.Length > 10000 || logistics.Length > 10000 || breakdowns.Length > 10000) return Incomplete();
            var triggers = new HashSet<string>(StringComparer.Ordinal);
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var complete = true;
            var unknownBreakdown = false;
            void Read(IEnumerable<XElement> candidates, bool breakdown)
            {
                var taxes = candidates.Take(10001).ToArray();
                if (taxes.Length > 10000) { complete = false; if (breakdown) unknownBreakdown = true; return; }
                foreach (var tax in taxes)
                {
                    if (!FrenchInvoice15VatAssignment.TryIsVatTax(tax, isCii, out var isVat)) { complete = false; if (breakdown) unknownBreakdown = true; continue; }
                    if (!isVat) continue;
                    var categories = tax.Elements(isCii ? ram + "CategoryCode" : cbc + "ID").Take(2).ToArray();
                    if (categories.Length != 1 || categories[0].HasElements || string.IsNullOrWhiteSpace(categories[0].Value)) { complete = false; if (breakdown) unknownBreakdown = true; continue; }
                    var category = categories[0].Value;
                    if (!Categories.ContainsKey(category)) continue;
                    if (breakdown) counts[category] = counts.GetValueOrDefault(category) + 1;
                    else triggers.Add(category);
                }
            }
            Read(breakdowns, true);
            var mappedLines = isUbl && extended ? French15ExtendedReader.Read(xml).Lines : [];
            if (isUbl && extended && mappedLines.Count != lines.Length) return Incomplete();
            for (var i = 0; i < lines.Length; i++)
            {
                if (extended)
                {
                    var docs = isCii ? lines[i].Elements(ram + "AssociatedDocumentLineDocument").Take(2).ToArray() : [];
                    var statuses = isCii ? docs.Elements(ram + "LineStatusReasonCode").Take(2).ToArray() : [];
                    if (docs.Length > 1 || statuses.Length > 1 || statuses.Any(x => x.HasElements)) { complete = false; continue; }
                    var subtype = isCii ? statuses.SingleOrDefault()?.Value : mappedLines[i].LineSubtype;
                    if (subtype is not (null or "DETAIL" or "GROUP" or "INFORMATION")) { complete = false; continue; }
                    if (subtype is "GROUP" or "INFORMATION") continue;
                }
                var parents = lines[i].Elements(isCii ? ram + "SpecifiedLineTradeSettlement" : cac + "Item").Take(2).ToArray();
                if (parents.Length > 1) { complete = false; continue; }
                if (parents.Length == 1) Read(parents[0].Elements(isCii ? ram + "ApplicableTradeTax" : cac + "ClassifiedTaxCategory"), false);
            }
            foreach (var adjustment in adjustments) Read(adjustment.Elements(isCii ? ram + "CategoryTradeTax" : cac + "TaxCategory"), false);
            foreach (var charge in logistics) Read(charge.Elements(ram + "AppliedTradeTax"), false);
            var issues = new List<Issue>();
            foreach (var (category, suffix) in Categories)
            {
                if (!triggers.Contains(category)) continue;
                var count = counts.GetValueOrDefault(category);
                var exactlyOne = !extended && category is not ("S" or "L" or "M");
                if (count > 0 && (!exactlyOne || count == 1)) continue;
                if (unknownBreakdown && count == 0) { complete = false; continue; }
                var rule = (profile == Ctc ? "BR-FREXT-" : profile == Fx ? "BR-FXEXT-" : "BR-") + suffix + "-01";
                issues.Add(new Issue("france-invoice-1.5", "error", exactlyOne ? "A used VAT category requires exactly one matching breakdown." : "A used VAT category requires a matching breakdown.", rule));
            }
            if (unknownBreakdown && triggers.Any(category => !extended && category is not ("S" or "L" or "M") && counts.GetValueOrDefault(category) == 1)) complete = false;
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "Some contributor or breakdown VAT categories could not be established unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException or InvalidOperationException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.5", "information", "VAT category presence could not be assessed.")]);
}
