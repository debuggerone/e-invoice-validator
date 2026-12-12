// Checks selected 1.4 semantic text lengths omitted by the executable package.
using System.Text;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

internal static class FrenchReporting14SemanticText
{
    internal static FrenchReporting15Result Check(byte[] xml, XmlInputLimits limits)
    {
        var issues = new List<Issue>();
        var complete = true;
        var examined = 0;
        try
        {
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var documents = root.Elements("ReportDocument").Take(2).ToArray();
            if (documents.Length != 1) throw new InvalidDataException();
            CheckFields(documents.Elements("Name"), "TT-2", 150);
            CheckFields(documents.Elements("Sender").Elements("URIUniversalCommunication").Elements("URIID"), "TT-11", 125, required: true);
            CheckFields(documents.Elements("Issuer").Elements("URIUniversalCommunication").Elements("URIID"), "TT-16", 125, required: true);
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length > 1) throw new InvalidDataException();
            if (reports.Length == 1)
            {
                var invoices = reports[0].Elements("Invoice").Take(10001).ToArray();
                if (invoices.Length > 10000) throw new InvalidDataException();
                foreach (var invoice in invoices)
                {
                    var lines = invoice.Elements("Line");
                    CheckFields(invoice.Elements("IncludedNote").Elements("Content"), "TT-27", 1024);
                    CheckFields(invoice.Elements("TaxSubTotal").Elements("TaxCategory").Elements("TaxExemptionReason"), "TT-58", 1024);
                    CheckFields(invoice.Elements("TaxSubTotal").Elements("TaxCategory").Elements("TaxExemptionReasonCode"), "TT-59", 30);
                    CheckFields(lines.Elements("Note").Elements("Comment"), "TT-61-1", 1024);
                    CheckFields(lines.Elements("Product").Elements("Name"), "TT-76", 255, required: true);
                    CheckFields(lines.Elements("Delivery").Elements("Name"), "TT-302", 100);
                    CheckLocation(invoice.Elements("Delivery").Elements("Location"), false);
                    CheckLocation(lines.Elements("Delivery").Elements("Location"), true);
                    if (examined > 10000 || issues.Count >= 998) { complete = false; break; }
                }
            }
            void CheckLocation(IEnumerable<XElement> locations, bool line)
            {
                CheckFields(locations.Elements("LineOne"), line ? "TT-303" : "TT-103", 255);
                if (!line)
                {
                    CheckFields(locations.Elements("LineTwo"), "TT-104", 255);
                    CheckFields(locations.Elements("LineThree"), "TT-105", 255);
                    CheckFields(locations.Elements("CountrySubentity"), "TT-108", 255);
                }
                CheckFields(locations.Elements("CityName"), line ? "TT-304" : "TT-106", 255);
                CheckFields(locations.Elements("PostalZone"), line ? "TT-305" : "TT-107", 10);
                if (line) CheckFields(locations.Elements("CountrySubentity"), "TT-306", 255);
            }
            void CheckFields(IEnumerable<XElement> fields, string id, int maximum, bool required = false)
            {
                foreach (var field in fields)
                {
                    if (++examined > 10000 || issues.Count >= 998) { complete = false; break; }
                    if (field.HasElements || field.Attributes().Any(a => !a.IsNamespaceDeclaration)) { complete = false; continue; }
                    if (field.Value.EnumerateRunes().Count() > maximum || required && string.IsNullOrWhiteSpace(field.Value))
                        issues.Add(new Issue("france-reporting-1.4", "error", $"Reporting field {id} exceeds its {maximum}-character limit or is required and empty.", "FR-REPORTING-14-" + id));
                }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.4", "information", "Some selected semantic text fields could not be assessed unambiguously."));
        return new(complete, issues.AsReadOnly());
    }
}
