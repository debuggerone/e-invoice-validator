// Complements presence-only FNFE 1.4 assertions with nonempty required values.
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

internal static class FrenchReporting14Exemptions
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
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            if (reports.Length == 0) return new(true, []);
            if (reports.Length != 1) throw new InvalidDataException();
            var invoices = reports[0].Elements("Invoice").Take(10001).ToArray();
            if (invoices.Length > 10000) throw new InvalidDataException();
            foreach (var invoice in invoices)
            {
                var exempt = false;
                foreach (var subtotal in invoice.Elements("TaxSubTotal"))
                {
                    if (++examined > 10000 || issues.Count >= 998) { complete = false; break; }
                    var categories = subtotal.Elements("TaxCategory").Take(2).ToArray();
                    var codes = categories.Elements("Code").Take(2).ToArray();
                    if (categories.Length != 1 || codes.Length != 1 || codes[0].HasElements || codes[0].Attributes().Any(a => !a.IsNamespaceDeclaration))
                    { complete = false; continue; }
                    if (codes[0].Value != "E") continue;
                    exempt = true;
                    var reasons = categories[0].Elements("TaxExemptionReason").Take(2).ToArray();
                    var reasonCodes = categories[0].Elements("TaxExemptionReasonCode").Take(2).ToArray();
                    if (reasons.Length > 1 || reasonCodes.Length > 1 || reasons.Concat(reasonCodes).Any(x => x.HasElements || x.Attributes().Any(a => !a.IsNamespaceDeclaration)))
                    { complete = false; continue; }
                    if (reasons.Length == 0 || reasonCodes.Length == 0 || string.IsNullOrWhiteSpace(reasons[0].Value) || string.IsNullOrWhiteSpace(reasonCodes[0].Value))
                        issues.Add(new Issue("france-reporting-1.4", "error", "An exempt tax breakdown requires a nonempty exemption reason and code.", "FR-PPF-G1-40"));
                }
                if (exempt)
                {
                    var sellers = invoice.Elements("Seller").Take(2).ToArray();
                    var representatives = invoice.Elements("SellerTaxRepresentative").Take(2).ToArray();
                    var sellerIds = sellers.Elements("TaxRegistrationId").Take(2).ToArray();
                    var representativeIds = representatives.Elements("TaxRegistrationId").Take(2).ToArray();
                    if (sellers.Length > 1 || representatives.Length > 1 || sellerIds.Length > 1 || representativeIds.Length > 1 ||
                        sellerIds.Any(id => id.HasElements || id.Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != XName.Get("qualifyingId"))) ||
                        representativeIds.Any(id => id.HasElements || id.Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != XName.Get("schemeId")))) complete = false;
                    else if (!sellerIds.Concat(representativeIds).Any(id => !string.IsNullOrWhiteSpace(id.Value)))
                        issues.Add(new Issue("france-reporting-1.4", "error", "An exempt tax breakdown requires a nonempty seller or tax representative VAT identifier.", "FR-PPF-G1-102"));
                }
                if (examined > 10000 || issues.Count >= 998) { complete = false; break; }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.4", "information", "Exemption details could not be assessed unambiguously."));
        return new(complete, issues.AsReadOnly());
    }
}
