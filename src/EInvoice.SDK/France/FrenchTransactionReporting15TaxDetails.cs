// Checks selected flow 10.1 VAT category and exemption requirements.
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

public static partial class FrenchTransactionReporting15Validator
{
    internal static bool IsReportingVatCategory(string? code) => code is "S" or "E" or "AE" or "K" or "G" or "O" or "Z";

    /// <summary>Checks G2.31, G6.18, G6.19, G6.21 and G1.102 for individual invoice reports.</summary>
    public static FrenchReporting15Result CheckTaxDetails(byte[] xml)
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
                var exempt = false;
                foreach (var subtotal in invoice.Elements("TaxSubTotal"))
                {
                    if (++examined > 100000 || issues.Count >= 998) { complete = false; break; }
                    var categories = subtotal.Elements("TaxCategory").Take(2).ToArray();
                    if (categories.Length != 1) { complete = false; continue; }
                    if (!FrenchInvoice15VatExemptionMapping.TryCode(categories[0], "Code", out var category) || string.IsNullOrWhiteSpace(category?.Value))
                        complete = false;
                    else if (!IsReportingVatCategory(category.Value))
                        issues.Add(new Issue("france-reporting-1.5", "error", "The invoice VAT category is not permitted.", "FR-PPF-G2-31"));
                    else if (category.Value == "E") exempt = true;
                    if (!FrenchInvoice15VatExemptionMapping.TryCode(categories[0], "TaxExemptionReasonCode", out var reason)) complete = false;
                    else if (reason?.Value == FrenchInvoice15VatExemptionMapping.CreditOnlyCode)
                    {
                        var types = invoice.Elements("TypeCode").Take(2).ToArray();
                        if (types.Length != 1 || types[0].HasElements || string.IsNullOrWhiteSpace(types[0].Value)) complete = false;
                        else if (!ReportingCredits.Contains(types[0].Value))
                            issues.Add(new Issue("france-reporting-1.5", "error", "VATEX-FR-CNWVAT requires a credit invoice type.", "FR-PPF-G6-21"));
                    }
                }
                foreach (var adjustment in invoice.Elements("AllowanceCharge"))
                {
                    if (++examined > 100000 || issues.Count >= 998) { complete = false; break; }
                    var codes = adjustment.Elements("TaxCategoryCode").Take(2).ToArray();
                    var rates = adjustment.Elements("TaxPercent").Take(2).ToArray();
                    var indicator = (string?)adjustment.Attribute("ChargeIndicator");
                    if (codes.Length != 1 || codes[0].HasElements || string.IsNullOrWhiteSpace(codes[0].Value))
                    { complete = false; continue; }
                    if (!IsReportingVatCategory(codes[0].Value))
                        issues.Add(new Issue("france-reporting-1.5", "error", "The document adjustment VAT category is not permitted.", "FR-PPF-G2-31"));
                    if (rates.Length > 1 || rates.Any(x => x.HasElements) || indicator is not ("true" or "false" or "1" or "0"))
                    { complete = false; continue; }
                    if (indicator is "false" or "0" && codes[0].Value != "O" && (rates.Length == 0 || string.IsNullOrWhiteSpace(rates[0].Value)))
                        issues.Add(new Issue("france-reporting-1.5", "error", "A document allowance requires a VAT rate.", "FR-PPF-G6-18"));
                    if (indicator is "true" or "1" && codes[0].Value != "O" && (rates.Length == 0 || string.IsNullOrWhiteSpace(rates[0].Value)))
                        issues.Add(new Issue("france-reporting-1.5", "error", "A document charge requires a VAT rate.", "FR-PPF-G6-19"));
                }
                if (exempt)
                {
                    var sellers = invoice.Elements("Seller").Take(2).ToArray();
                    var representatives = invoice.Elements("SellerTaxRepresentative").Take(2).ToArray();
                    if (sellers.Length > 1 || representatives.Length > 1) { complete = false; continue; }
                    var sellerIds = sellers.Elements("TaxRegistrationId").Take(2).ToArray();
                    var representativeIds = representatives.Elements("TaxRegistrationId").Take(2).ToArray();
                    if (sellerIds.Length > 1 || representativeIds.Length > 1 || sellerIds.Concat(representativeIds).Any(x => x.HasElements))
                    { complete = false; continue; }
                    if (!sellerIds.Concat(representativeIds).Any(x => !string.IsNullOrWhiteSpace(x.Value)))
                        issues.Add(new Issue("france-reporting-1.5", "error", "An exempt breakdown requires a seller or tax representative VAT identifier.", "FR-PPF-G1-102"));
                }
                if (examined > 100000 || issues.Count >= 998) { complete = false; break; }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Reporting VAT details could not be assessed unambiguously."));
        return new(complete, issues.AsReadOnly());
    }
}
