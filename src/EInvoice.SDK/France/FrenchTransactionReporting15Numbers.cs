// Checks numeric representations in French invoice and aggregated transaction reports.
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

public static partial class FrenchTransactionReporting15Validator
{
    /// <summary>Checks selected reporting amount, quantity and unit-price formats.</summary>
    public static FrenchReporting15Result CheckNumbers(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        var complete = true;
        var conflictingPriceSign = false;
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length != 1) throw new InvalidDataException();
            var fields = new List<(XElement Element, int Scale, string Rule, bool NonNegative)>();
            void Add(IEnumerable<XElement> elements, int scale, string rule, bool nonNegative = false)
            {
                foreach (var element in elements)
                {
                    if (fields.Count >= 10000) { complete = false; break; }
                    fields.Add((element, scale, rule, nonNegative));
                }
            }
            foreach (var group in reports[0].Elements())
            {
                if (group.Name == XName.Get("Invoice"))
                {
                    Add(group.Elements("AllowanceCharge").Elements("Amount"), 2, "FR-PPF-G1-14");
                    Add(group.Elements("MonetaryTotal").Elements().Where(e => e.Name == XName.Get("TaxExclusiveAmount") || e.Name == XName.Get("TaxAmount")), 2, "FR-PPF-G1-14");
                    Add(group.Elements("TaxSubTotal").Elements().Where(e => e.Name == XName.Get("TaxableAmount") || e.Name == XName.Get("TaxAmount")), 2, "FR-PPF-G1-14");
                    var lines = group.Elements("Line");
                    Add(lines.Elements("BilledQuantity"), 4, "FR-PPF-G1-15");
                    Add(lines.Elements("AllowanceCharge").Elements("Amount"), 2, "FR-PPF-G1-14");
                    var prices = lines.Elements("Price");
                    Add(prices.Elements().Where(e => e.Name == XName.Get("PriceAmount") || e.Name == XName.Get("AllowanceChargeBaseAmount")), 6, "FR-PPF-G1-16", true);
                    // MAP-30 explicitly permits a negative combined adjustment in the transition.
                    Add(prices.Elements("AllowanceChargeAmount"), 6, "FR-PPF-G1-16");
                }
                else if (group.Name == XName.Get("Transactions"))
                {
                    Add(group.Elements().Where(e => e.Name == XName.Get("TaxExclusiveAmount") || e.Name == XName.Get("TaxTotal")), 2, "FR-PPF-G1-14");
                    Add(group.Elements("TaxSubtotal").Elements().Where(e => e.Name == XName.Get("TaxableAmount") || e.Name == XName.Get("TaxTotal")), 2, "FR-PPF-G1-14");
                }
                if (!complete) break;
            }
            foreach (var (element, scale, rule, nonNegative) in fields)
            {
                if (element.HasElements) { complete = false; continue; }
                if (!TryNumeric(element.Value, scale, out var value))
                    issues.Add(new Issue("france-reporting-1.5", "error", "A reporting number has an invalid format or precision.", rule));
                else if (nonNegative && value < 0)
                    // The supplied rule text prohibits negative unit prices while
                    // its correction column expressly allows them. Do not select
                    // either interpretation without resolving that contradiction.
                    // A signed decimal zero is not a negative numeric price.
                {
                    complete = false;
                    conflictingPriceSign = true;
                }
                if (issues.Count >= 998) { complete = false; break; }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (conflictingPriceSign)
            issues.Add(new Issue("france-reporting-1.5", "information", "The supplied requirements conflict on whether negative unit prices are allowed.", "FR-PPF-G1-16"));
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Some reporting numbers could not be fully assessed."));
        return new(complete, issues.AsReadOnly());
    }
}
