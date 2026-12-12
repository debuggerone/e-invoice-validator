// Checks the French VAT category restriction in mapped tax fields.

using System.Xml;
using System.Xml.Linq;
using System.Security.Cryptography;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated VAT classification of mapped tax groups, indexed in checker order and bound to the invoice bytes.</summary>
public sealed record FrenchVatCategory15Evidence(string InputSha256, IReadOnlyDictionary<int, bool> IsVatByTaxGroup);

/// <summary>Checks BR-FR-15 for tax entries explicitly identified as VAT.</summary>
public static class FrenchVatCategory15Supplement
{
    private static readonly HashSet<string> Categories = new(StringComparer.Ordinal) { "S", "E", "AE", "K", "G", "O", "Z" };

    public static FrenchInvoice15BusinessResult Check(byte[] xml) => CheckWithEvidence(xml, null);

    /// <summary>Uses input-bound, independently authenticated VAT classifications when an extended profile's tax type is ambiguous.</summary>
    public static FrenchInvoice15BusinessResult CheckWithEvidence(byte[] xml, FrenchVatCategory15Evidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException();
            var snapshot = (byte[])xml.Clone();
            var root = FrenchBoundedXml.Load(snapshot);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            IEnumerable<XElement> taxes;
            var coreVatFields = new HashSet<XElement>();
            var structureAmbiguous = false;
            XName category;
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            XElement[] profiles;
            if (isCii)
            {
                var contexts = root.Elements(cii + "ExchangedDocumentContext").Take(2).ToArray();
                var guidelines = contexts.Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Take(2).ToArray();
                profiles = contexts.Length == 1 && guidelines.Length == 1
                    ? guidelines[0].Elements(ram + "ID").Take(2).ToArray()
                    : [];
            }
            else profiles = root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            var coreOnlyProfile = profiles.Length == 1 && !profiles[0].HasElements &&
                (profiles[0].Value == "urn:cen.eu:en16931:2017" ||
                 (isCii && profiles[0].Value is ("urn:factur-x.eu:1p0:basicwl" or "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic")));
            var extendedProfile = profiles.Length == 1 && !profiles[0].HasElements &&
                (profiles[0].Value == "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr" ||
                 (isCii && profiles[0].Value == "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"));
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(10001).ToArray();
                if (transactions.Length > 10000) throw new InvalidDataException();
                var settlements = transactions.Elements(ram + "ApplicableHeaderTradeSettlement").Take(10001).ToArray();
                if (settlements.Length > 10000) throw new InvalidDataException();
                structureAmbiguous = transactions.Length > 1 ||
                    transactions.Any(t => t.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).Count() > 1 ||
                        t.Elements(ram + "IncludedSupplyChainTradeLineItem").Any(l => l.Elements(ram + "SpecifiedLineTradeSettlement").Take(2).Count() > 1));
                var header = settlements.Elements(ram + "ApplicableTradeTax")
                    .Concat(settlements.Elements(ram + "SpecifiedTradeAllowanceCharge").SelectMany(a => a.Elements(ram + "CategoryTradeTax")));
                var lineSettlements = transactions.Elements(ram + "IncludedSupplyChainTradeLineItem")
                    .SelectMany(l => l.Elements(ram + "SpecifiedLineTradeSettlement"));
                var lines = lineSettlements.SelectMany(s => s.Elements(ram + "ApplicableTradeTax"))
                    .Concat(lineSettlements.SelectMany(s => s.Elements(ram + "SpecifiedTradeAllowanceCharge")).SelectMany(a => a.Elements(ram + "CategoryTradeTax")));
                taxes = header.Concat(lines).ToArray();
                coreVatFields.UnionWith(header);
                coreVatFields.UnionWith(lineSettlements.SelectMany(s => s.Elements(ram + "ApplicableTradeTax")));
                category = ram + "CategoryCode";
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                var header = root.Elements(cac + "TaxTotal").SelectMany(t => t.Elements(cac + "TaxSubtotal")).SelectMany(t => t.Elements(cac + "TaxCategory"))
                    .Concat(root.Elements(cac + "AllowanceCharge").SelectMany(a => a.Elements(cac + "TaxCategory")));
                var invoiceLines = root.Elements().Where(e => e.Name == cac + "InvoiceLine" || e.Name == cac + "CreditNoteLine");
                var lines = invoiceLines.SelectMany(l => l.Elements(cac + "Item")).SelectMany(i => i.Elements(cac + "ClassifiedTaxCategory"))
                    .Concat(invoiceLines.SelectMany(l => l.Elements(cac + "AllowanceCharge")).SelectMany(a => a.Elements(cac + "TaxCategory")));
                taxes = header.Concat(lines).ToArray();
                coreVatFields.UnionWith(header);
                coreVatFields.UnionWith(invoiceLines.SelectMany(l => l.Elements(cac + "Item")).SelectMany(i => i.Elements(cac + "ClassifiedTaxCategory")));
                category = cbc + "ID";
            }
            else throw new InvalidDataException("Unsupported invoice syntax.");
            var issues = new List<Issue>();
            var complete = !structureAmbiguous;
            var taxGroups = taxes.Take(10001).ToArray();
            if (taxGroups.Length > 10000) throw new InvalidDataException();
            Dictionary<int, bool>? classifications = null;
            if (evidence is not null)
            {
                if (evidence.IsVatByTaxGroup is null || evidence.IsVatByTaxGroup.Count > 10000 ||
                    !string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(snapshot)), StringComparison.OrdinalIgnoreCase))
                    complete = false;
                else
                {
                    classifications = new Dictionary<int, bool>(evidence.IsVatByTaxGroup);
                    if (classifications.Keys.Any(i => i < 0 || i >= taxGroups.Length)) complete = false;
                }
            }
            var used = new HashSet<int>();
            for (var i = 0; i < taxGroups.Length; i++)
            {
                var tax = taxGroups[i];
                var schemes = root.Name == cii + "CrossIndustryInvoice"
                    ? tax.Elements(ram + "TypeCode").Take(10001).ToArray()
                    : tax.Elements(cac + "TaxScheme").SelectMany(s => s.Elements(cbc + "ID")).Take(10001).ToArray();
                if (schemes.Length > 10000) { complete = false; continue; }
                var unknownScheme = (!isCii && tax.Elements(cac + "TaxScheme").Take(2).Count() != 1) ||
                    schemes.Length != 1 || schemes[0].HasElements || string.IsNullOrWhiteSpace(schemes[0].Value);
                // The index addresses a concrete element even when another container is
                // duplicated. Keep that independently established finding while the
                // structural ambiguity still makes the overall result incomplete.
                if (unknownScheme && extendedProfile && classifications is not null && classifications.TryGetValue(i, out var isVat) &&
                    !schemes.Any(s => !s.HasElements && !string.IsNullOrWhiteSpace(s.Value) && (s.Value == "VAT") != isVat))
                {
                    used.Add(i);
                    if (!isVat) continue;
                    unknownScheme = false;
                }
                if (unknownScheme) complete = false;
                else if (!used.Contains(i) && schemes[0].Value != "VAT" && !(coreOnlyProfile && coreVatFields.Contains(tax))) continue;
                var values = tax.Elements(category).Take(2).ToArray();
                // A missing tax type is still incomplete. In a core-only profile,
                // a scalar category at the mapped VAT business-term path can
                // independently violate the category rule.
                if (unknownScheme && (!coreOnlyProfile || !coreVatFields.Contains(tax) || values.Length != 1 || values[0].HasElements || string.IsNullOrWhiteSpace(values[0].Value)))
                    continue;
                if (values.Length > 1 || values.Any(value => value.HasElements))
                {
                    complete = false;
                    continue;
                }
                if (values.Length != 1 || !Categories.Contains(values[0].Value))
                {
                    if (issues.Count >= 1000) return new(false, issues.AsReadOnly());
                    issues.Add(new Issue("france-invoice-1.5", "error", "VAT category is not permitted by the French profile.", "BR-FR-15"));
                }
            }
            if (classifications is not null && classifications.Keys.Any(i => !used.Contains(i))) complete = false;
            if (!complete && issues.Count < 1000)
                issues.Add(new Issue("france-invoice-1.5", "information", "A tax scheme, VAT category or supplied classification is missing or ambiguous."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-invoice-1.5", "error", "VAT categories could not be checked.")]);
        }
    }
}
