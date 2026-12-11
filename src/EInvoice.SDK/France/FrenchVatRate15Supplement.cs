// Checks the revised French VAT-rate rule with the declared B2C international context.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Outcome of the revised VAT-rate rule only.</summary>
public sealed record FrenchVatRate15Result(bool Complete, IReadOnlyList<Issue> Issues);

/// <summary>Checks BR-FR-16 with an explicit B2C international processing context.</summary>
public static class FrenchVatRate15Supplement
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly HashSet<string> Rates = new(StringComparer.Ordinal)
    {
        "0", "0.0", "0.00", "10", "10.0", "10.00", "13", "13.0", "13.00", "20", "20.0", "20.00",
        "8.5", "8.50", "19.6", "19.60", "2.1", "2.10", "5.5", "5.50", "7", "7.0", "7.00",
        "20.6", "20.60", "1.05", "0.9", "0.90", "1.75", "9.2", "9.20", "9.6", "9.60"
    };

    public static FrenchVatRate15Result Check(byte[] xml, bool processedAsB2CInternational)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            bool note;
            IEnumerable<XElement> rates;
            if (root.Name == Cii + "CrossIndustryInvoice")
            {
                note = (root.Element(Cii + "ExchangedDocument")?.Elements(Ram + "IncludedNote") ?? [])
                    .Any(n => (string?)n.Element(Ram + "SubjectCode") == "BAR" && (string?)n.Element(Ram + "Content") == "B2CINT");
                var transaction = root.Element(Cii + "SupplyChainTradeTransaction");
                var settlement = transaction?.Element(Ram + "ApplicableHeaderTradeSettlement");
                var header = (settlement?.Elements(Ram + "ApplicableTradeTax") ?? [])
                    .Concat((settlement?.Elements(Ram + "SpecifiedTradeAllowanceCharge") ?? []).SelectMany(a => a.Elements(Ram + "CategoryTradeTax")));
                var lines = (transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? [])
                    .SelectMany(l => l.Elements(Ram + "SpecifiedLineTradeSettlement")).SelectMany(s => s.Elements(Ram + "ApplicableTradeTax"));
                rates = header.Concat(lines).Where(t => (string?)t.Element(Ram + "TypeCode") is null or "VAT")
                    .SelectMany(t => t.Elements(Ram + "RateApplicablePercent"));
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                note = root.Elements(Cbc + "Note").Any(n => n.Value == "#BAR#B2CINT");
                var header = root.Elements(Cac + "TaxTotal").SelectMany(t => t.Elements(Cac + "TaxSubtotal")).SelectMany(t => t.Elements(Cac + "TaxCategory"))
                    .Concat(root.Elements(Cac + "AllowanceCharge").SelectMany(a => a.Elements(Cac + "TaxCategory")));
                var lines = root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine")
                    .SelectMany(l => l.Elements(Cac + "Item")).SelectMany(i => i.Elements(Cac + "ClassifiedTaxCategory"));
                rates = header.Concat(lines).Where(t => (string?)t.Element(Cac + "TaxScheme")?.Element(Cbc + "ID") is null or "VAT")
                    .SelectMany(t => t.Elements(Cbc + "Percent"));
            }
            else return Incomplete();
            if (processedAsB2CInternational || note) return new(true, []);
            var issues = new List<Issue>();
            foreach (var rate in rates)
            {
                var text = rate.Value;
                if (Rates.Contains(text)) continue;
                if (issues.Count >= 1000) return new(false, issues.AsReadOnly());
                var line = (IXmlLineInfo)rate;
                issues.Add(new Issue("france-invoice-1.5", "error", "The VAT rate is not accepted for the declared French processing context.", "BR-FR-16")
                {
                    Line = line.HasLineInfo() ? line.LineNumber : null,
                    Column = line.HasLineInfo() ? line.LinePosition : null
                });
            }
            return new(true, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchVatRate15Result Incomplete() => new(false, [new Issue("france-invoice-1.5", "error", "The French VAT-rate check could not be completed.")]);
}
