// Checks French reporting currencies using an independently trusted code-list descriptor.
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

public static partial class FrenchTransactionReporting15Validator
{
    /// <summary>Checks reported invoice and aggregate transaction currencies against a caller-trusted ISO 4217 list.</summary>
    public static FrenchReporting15Result CheckCurrencies(byte[] xml, French15CodeLists? codeLists)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        var complete = codeLists?.HasList("currency") == true;
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length != 1) throw new InvalidDataException();
            var groups = reports[0].Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
            if (groups.Length is 0 or > 10000) throw new InvalidDataException();
            foreach (var group in groups)
            {
                var name = group.Name == XName.Get("Invoice") ? "CurrencyCode" : "TransactionsCurrency";
                var currencies = group.Elements(name).Take(2).ToArray();
                if (currencies.Length > 1 || currencies.Any(c => c.HasElements)) { complete = false; continue; }
                if (currencies.Length == 0 || string.IsNullOrWhiteSpace(currencies[0].Value))
                    issues.Add(new Issue("france-reporting-1.5", "error", "The reporting currency is required.", "FR-PPF-G1-10"));
                else if (codeLists?.HasList("currency") == true && !codeLists.Contains("currency", currencies[0].Value))
                    issues.Add(new Issue("france-reporting-1.5", "error", "The reporting currency is not in the trusted currency list.", "FR-PPF-G1-10"));
                if (issues.Count >= 998) { complete = false; break; }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "A trusted currency list or unambiguous reporting currency is unavailable."));
        return new(complete, issues.AsReadOnly());
    }
}
