// Complements the FNFE 1.4 value-based VAT rate assertions with the annex position limit.
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

internal static class FrenchReporting14RatePositions
{
    internal static FrenchReporting15Result Check(byte[] xml, XmlInputLimits limits)
    {
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var reports = root.Elements().Where(e => e.Name == XName.Get("TransactionsReport") || e.Name == XName.Get("PaymentsReport")).Take(2).ToArray();
            if (reports.Length != 1) throw new InvalidDataException();
            var groups = reports[0].Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
            if (groups.Length is 0 or > 10000) throw new InvalidDataException();
            var count = 0;
            foreach (var group in groups)
            {
                IEnumerable<XElement> rates;
                if (reports[0].Name == XName.Get("PaymentsReport"))
                    rates = group.Elements("Payment").Elements("SubTotals").Elements("TaxPercent");
                else if (group.Name == XName.Get("Invoice"))
                    rates = group.Elements("AllowanceCharge").Elements("TaxPercent")
                        .Concat(group.Elements("TaxSubTotal").Elements("TaxCategory").Elements("Percent"));
                else rates = group.Elements("TaxSubtotal").Elements("TaxPercent");
                foreach (var rate in rates)
                {
                    if (++count > 10000 || issues.Count >= 998) { complete = false; break; }
                    if (rate.HasElements || rate.Attributes().Any(a => !a.IsNamespaceDeclaration)) { complete = false; continue; }
                    // The annex excludes the decimal separator from the five-position limit.
                    if (rate.Value.Count(c => c != '.') > 5)
                        issues.Add(new Issue("france-reporting-1.4", "error", "A VAT rate exceeds five positions excluding the decimal separator.", "FR-PPF-G1-24"));
                }
                if (count > 10000 || issues.Count >= 998) break;
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.4", "information", "VAT rate positions could not be assessed unambiguously.", "FR-PPF-G1-24"));
        return new(complete, issues.AsReadOnly());
    }
}
