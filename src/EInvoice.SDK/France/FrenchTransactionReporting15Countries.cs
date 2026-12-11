// Checks the country codes in French transaction reporting against a trusted list.
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

public static partial class FrenchTransactionReporting15Validator
{
    /// <summary>Checks reported seller, buyer and delivery countries against a trusted ISO 3166 alpha-2 list.</summary>
    public static FrenchReporting15Result CheckCountries(byte[] xml, French15CodeLists? codeLists)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length != 1) throw new InvalidDataException();
            var invoices = reports[0].Elements("Invoice").Take(10001).ToArray();
            if (invoices.Length > 10000) throw new InvalidDataException();
            var examined = 0;
            foreach (var invoice in invoices)
            {
                var addresses = invoice.Elements("Seller").Concat(invoice.Elements("Buyer")).SelectMany(p => p.Elements("PostalAddress"))
                    .Concat(invoice.Elements("Delivery").Elements("Location"))
                    .Concat(invoice.Elements("Line").Elements("Delivery").Elements("Location"));
                foreach (var address in addresses)
                {
                    if (++examined > 100000) throw new InvalidDataException();
                    var countries = address.Elements("CountryId").Take(2).ToArray();
                    if (countries.Length > 1 || countries.Any(c => c.HasElements)) { complete = false; continue; }
                    if (countries.Length == 0) continue; // Required-field checks are separate.
                    var value = countries[0].Value;
                    if (string.IsNullOrWhiteSpace(value))
                        issues.Add(new Issue("france-reporting-1.5", "error", "A present country code must not be empty.", "FR-PPF-G2-01"));
                    else if (codeLists?.HasList("country") != true) complete = false;
                    else if (!codeLists.Contains("country", value))
                        issues.Add(new Issue("france-reporting-1.5", "error", "The country code is not in the trusted ISO 3166 alpha-2 list.", "FR-PPF-G2-01"));
                    if (issues.Count >= 998) { complete = false; break; }
                }
                if (issues.Count >= 998) break;
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Country codes could not be assessed with the supplied data and trusted list."));
        return new(complete, issues.AsReadOnly());
    }
}
