// Checks selected mandatory flow 10.1 structures from the supplied field table.
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

public static partial class FrenchTransactionReporting15Validator
{
    /// <summary>Checks selected mandatory invoice structures independently of schema validation.</summary>
    /// <remarks>The diagnostic identifier is local, not an AFNOR business-rule number.</remarks>
    public static FrenchReporting15Result CheckInvoiceStructure(byte[] xml)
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
            void Missing(string field) => issues.Add(new Issue("france-reporting-1.5", "error", "Required flow 10.1 structure is missing: " + field + ".", "FR-REPORTING-10-1-CARDINALITY"));
            XElement? One(XElement parent, string name, bool scalar = false)
            {
                if (++examined > 100000 || issues.Count >= 998) { complete = false; return null; }
                var nodes = parent.Elements(name).Take(2).ToArray();
                if (nodes.Length > 1 || nodes.Any(n => scalar && n.HasElements)) { complete = false; return null; }
                if (nodes.Length == 0 || scalar && string.IsNullOrWhiteSpace(nodes[0].Value)) { Missing(parent.Name.LocalName + "/" + name); return null; }
                return nodes[0];
            }
            void Attribute(XElement? element, string name)
            {
                if (element is not null && string.IsNullOrWhiteSpace((string?)element.Attribute(name))) Missing(element.Name.LocalName + "/@" + name);
            }
            foreach (var invoice in invoices)
            {
                foreach (var partyName in new[] { "Seller", "Buyer" })
                {
                    var party = One(invoice, partyName);
                    if (party is null) continue;
                    Attribute(One(party, "CompanyId", true), "schemeId");
                    var address = One(party, "PostalAddress");
                    if (address is not null) One(address, "CountryId", true);
                }
                var totals = One(invoice, "MonetaryTotal");
                if (totals is not null)
                {
                    One(totals, "TaxExclusiveAmount", true);
                    Attribute(One(totals, "TaxAmount", true), "CurrencyCode");
                }
                var subtotals = invoice.Elements("TaxSubTotal").Take(10001).ToArray();
                if (subtotals.Length == 0) Missing("Invoice/TaxSubTotal");
                if (subtotals.Length > 10000) { complete = false; break; }
                foreach (var subtotal in subtotals)
                {
                    var category = One(subtotal, "TaxCategory");
                    if (category is not null) One(category, "Code", true);
                    if (examined > 100000 || issues.Count >= 998) break;
                }
                foreach (var line in invoice.Elements("Line"))
                {
                    Attribute(One(line, "BilledQuantity", true), "UnitCode");
                    var price = One(line, "Price");
                    if (price is not null) { One(price, "PriceAmount", true); One(price, "AllowanceChargeBaseAmount", true); }
                    var product = One(line, "Product");
                    if (product is not null) One(product, "Name", true);
                    if (examined > 100000 || issues.Count >= 998) break;
                }
                if (examined > 100000 || issues.Count >= 998) { complete = false; break; }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Some flow 10.1 structures could not be assessed unambiguously."));
        return new(complete, issues.AsReadOnly());
    }
}
