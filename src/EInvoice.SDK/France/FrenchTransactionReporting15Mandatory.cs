// Checks the dated mandatory invoice fields in French transaction reporting.
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

public static partial class FrenchTransactionReporting15Validator
{
    /// <summary>Checks selected G6.08 mandatory invoice-report fields using the supplied control date.</summary>
    public static FrenchReporting15Result CheckMandatoryFields(byte[] xml, DateOnly controlDate)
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
            if (controlDate < new DateOnly(2026, 9, 1)) return new(true, []);
            var examined = 0;
            XElement? One(XElement parent, string name, bool scalar)
            {
                if (++examined > 100000 || issues.Count >= 998) { complete = false; return null; }
                var values = parent.Elements(name).Take(2).ToArray();
                if (values.Length > 1 || scalar && values.Any(v => v.HasElements)) { complete = false; return null; }
                if (values.Length == 0 || scalar && string.IsNullOrWhiteSpace(values[0].Value))
                {
                    issues.Add(new Issue("france-reporting-1.5", "error", "A mandatory reporting field is missing: " + name + ".", "FR-PPF-G6-08"));
                    return null;
                }
                return values[0];
            }
            foreach (var invoice in invoices)
            {
                foreach (var name in new[] { "ID", "IssueDate", "TypeCode", "CurrencyCode" }) One(invoice, name, true);
                var process = One(invoice, "BusinessProcess", false);
                if (process is not null) { One(process, "ID", true); One(process, "TypeID", true); }
                var seller = One(invoice, "Seller", false);
                var address = seller is null ? null : One(seller, "PostalAddress", false);
                if (address is not null) One(address, "CountryId", true);
                var monetary = One(invoice, "MonetaryTotal", false);
                if (monetary is not null) One(monetary, "TaxAmount", true);
                var subtotals = invoice.Elements("TaxSubTotal").Take(10001).ToArray();
                if (subtotals.Length > 10000) { complete = false; break; }
                if (subtotals.Length == 0)
                    issues.Add(new Issue("france-reporting-1.5", "error", "A mandatory tax breakdown is missing.", "FR-PPF-G6-08"));
                foreach (var subtotal in subtotals)
                {
                    One(subtotal, "TaxableAmount", true);
                    One(subtotal, "TaxAmount", true);
                    var category = One(subtotal, "TaxCategory", false);
                    if (category is not null) One(category, "Percent", true);
                    if (!complete || issues.Count >= 998) break;
                }
                if (!complete || issues.Count >= 998) { complete = false; break; }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Mandatory reporting fields could not be assessed unambiguously."));
        return new(complete, issues.AsReadOnly());
    }
}
