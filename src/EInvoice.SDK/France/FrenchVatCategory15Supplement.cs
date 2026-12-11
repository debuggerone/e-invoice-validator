// Checks the French VAT category restriction in mapped tax fields.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks BR-FR-15 for tax entries explicitly identified as VAT.</summary>
public static class FrenchVatCategory15Supplement
{
    private static readonly HashSet<string> Categories = new(StringComparer.Ordinal) { "S", "E", "AE", "K", "G", "O", "Z" };

    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            IEnumerable<XElement> taxes;
            XName category;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                var transaction = root.Element(cii + "SupplyChainTradeTransaction");
                var settlement = transaction?.Element(ram + "ApplicableHeaderTradeSettlement");
                var header = (settlement?.Elements(ram + "ApplicableTradeTax") ?? [])
                    .Concat((settlement?.Elements(ram + "SpecifiedTradeAllowanceCharge") ?? []).SelectMany(a => a.Elements(ram + "CategoryTradeTax")));
                var lineSettlements = (transaction?.Elements(ram + "IncludedSupplyChainTradeLineItem") ?? [])
                    .SelectMany(l => l.Elements(ram + "SpecifiedLineTradeSettlement"));
                var lines = lineSettlements.SelectMany(s => s.Elements(ram + "ApplicableTradeTax"))
                    .Concat(lineSettlements.SelectMany(s => s.Elements(ram + "SpecifiedTradeAllowanceCharge")).SelectMany(a => a.Elements(ram + "CategoryTradeTax")));
                taxes = header.Concat(lines);
                category = ram + "CategoryCode";
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                var header = root.Elements(cac + "TaxTotal").SelectMany(t => t.Elements(cac + "TaxSubtotal")).SelectMany(t => t.Elements(cac + "TaxCategory"))
                    .Concat(root.Elements(cac + "AllowanceCharge").SelectMany(a => a.Elements(cac + "TaxCategory")));
                var invoiceLines = root.Elements().Where(e => e.Name == cac + "InvoiceLine" || e.Name == cac + "CreditNoteLine");
                var lines = invoiceLines.SelectMany(l => l.Elements(cac + "Item")).SelectMany(i => i.Elements(cac + "ClassifiedTaxCategory"))
                    .Concat(invoiceLines.SelectMany(l => l.Elements(cac + "AllowanceCharge")).SelectMany(a => a.Elements(cac + "TaxCategory")));
                taxes = header.Concat(lines);
                category = cbc + "ID";
            }
            else throw new InvalidDataException("Unsupported invoice syntax.");
            var issues = new List<Issue>();
            var complete = true;
            foreach (var tax in taxes)
            {
                var schemes = root.Name == cii + "CrossIndustryInvoice"
                    ? tax.Elements(ram + "TypeCode").Take(2).ToArray()
                    : tax.Elements(cac + "TaxScheme").SelectMany(s => s.Elements(cbc + "ID")).Take(2).ToArray();
                if (schemes.Length != 1 || schemes[0].HasElements || string.IsNullOrWhiteSpace(schemes[0].Value))
                {
                    complete = false;
                    continue;
                }
                if (schemes[0].Value != "VAT") continue;
                var values = tax.Elements(category).Take(2).ToArray();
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
            if (!complete && issues.Count < 1000)
                issues.Add(new Issue("france-invoice-1.5", "information", "At least one tax scheme or VAT category is missing or ambiguous."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-invoice-1.5", "error", "VAT categories could not be checked.")]);
        }
    }
}
