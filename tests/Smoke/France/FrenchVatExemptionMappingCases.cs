using System.Text;
using System.Xml.Linq;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchVatExemptionMappingCases
{
    internal static void Run(Action<bool, string> check, FrenchReportingView15 view)
    {
        const string ubl = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode><cac:TaxTotal><cac:TaxSubtotal><cbc:TaxableAmount>20</cbc:TaxableAmount><cbc:TaxAmount>4</cbc:TaxAmount><cac:TaxCategory><cbc:ID>E</cbc:ID><cbc:Percent>20</cbc:Percent><cbc:TaxExemptionReasonCode>VATEX-TEST</cbc:TaxExemptionReasonCode><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal></Invoice>""";
        const string cii = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:InvoiceCurrencyCode>EUR</a:InvoiceCurrencyCode><a:ApplicableTradeTax><a:CalculatedAmount>4</a:CalculatedAmount><a:TypeCode>VAT</a:TypeCode><a:BasisAmount>20</a:BasisAmount><a:CategoryCode>E</a:CategoryCode><a:ExemptionReasonCode>VATEX-TEST</a:ExemptionReasonCode><a:RateApplicablePercent>20</a:RateApplicablePercent></a:ApplicableTradeTax></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var descriptions = new Dictionary<string, string>(StringComparer.Ordinal) { ["VATEX-TEST"] = "Verified exemption" };
        foreach (var source in new[] { ubl, cii })
        {
            var bytes = Encoding.UTF8.GetBytes(source);
            var mapped = FrenchInvoice15VatExemptionMapping.MapFlow1(bytes, descriptions);
            var reason = mapped.Descendants().Single(e => e.Name.LocalName is "TaxExemptionReason" or "ExemptionReason");
            check(reason.Value == "Verified exemption", "Flow 1 maps a code-only exemption from the trusted list");
            var taxes = FrenchInvoice15VatExemptionMapping.ReadBreakdowns(bytes);
            var fragment = FrenchReporting15InvoiceFragment.Create(view with { HasTaggedGroupTaxBreakdowns = false, TaxBreakdowns = taxes, VatExemptionDescriptions = descriptions });
            var target = fragment.Element("TaxSubTotal")!.Element("TaxCategory")!;
            check((string?)target.Element("TaxExemptionReason") == "Verified exemption" && (string?)target.Element("TaxExemptionReasonCode") == "VATEX-TEST",
                "Ordinary source VAT code flows into the 10.1 fragment using authenticated descriptions");
            var rejected = false;
            try { FrenchInvoice15VatExemptionMapping.MapFlow1(bytes, null); }
            catch (InvalidDataException) { rejected = true; }
            check(rejected, "A missing VATEX description does not produce a guessed exemption");
            rejected = false;
            try { FrenchReporting15InvoiceFragment.Create(view with { HasTaggedGroupTaxBreakdowns = false, TaxBreakdowns = taxes }); }
            catch (InvalidDataException) { rejected = true; }
            check(rejected, "The 10.1 fragment requires an authenticated description for a code-only exemption");
            var longText = FrenchInvoice15VatExemptionMapping.MapFlow1(bytes, new Dictionary<string, string> { ["VATEX-TEST"] = new string('x', 1025) });
            check(longText.Descendants().Single(e => e.Name.LocalName is "TaxExemptionReason" or "ExemptionReason").Value.Length == 1024,
                "Flow 1 truncates exemption text to 1024 characters");
            var reasonOnly = source.Replace(cii == source ? "<a:ExemptionReasonCode>VATEX-TEST</a:ExemptionReasonCode>" : "<cbc:TaxExemptionReasonCode>VATEX-TEST</cbc:TaxExemptionReasonCode>",
                cii == source ? "<a:ExemptionReason>Original reason</a:ExemptionReason>" : "<cbc:TaxExemptionReason>Original reason</cbc:TaxExemptionReason>");
            var reasonBytes = Encoding.UTF8.GetBytes(reasonOnly);
            var reasonMapped = FrenchInvoice15VatExemptionMapping.MapFlow1(reasonBytes, null);
            var reasonCode = reasonMapped.Descendants().Single(e => e.Name.LocalName is "TaxExemptionReasonCode" or "ExemptionReasonCode");
            var reasonFragment = FrenchReporting15InvoiceFragment.Create(view with { HasTaggedGroupTaxBreakdowns = false, TaxBreakdowns = FrenchInvoice15VatExemptionMapping.ReadBreakdowns(reasonBytes) });
            check(reasonCode.Value == "NR" && (string?)reasonFragment.Element("TaxSubTotal")?.Element("TaxCategory")?.Element("TaxExemptionReasonCode") == "NR",
                "Reason-only source exemptions receive NR in flow 1 and 10.1");
            var franchise = FrenchInvoice15VatExemptionMapping.MapFlow1(Encoding.UTF8.GetBytes(source.Replace("VATEX-TEST", "VATEX-FR-FRANCHISE")), null);
            check(franchise.Descendants().All(e => e.Name.LocalName is not ("TaxExemptionReasonCode" or "ExemptionReasonCode")) &&
                franchise.Descendants().Any(e => (e.Name.LocalName is "ID" or "CategoryCode") && e.Value == "Z"),
                "Franchise VAT exemption becomes category Z in flow 1");
            var ambiguous = source.Replace(cii == source ? "<a:ExemptionReasonCode>VATEX-TEST</a:ExemptionReasonCode>" : "<cbc:TaxExemptionReasonCode>VATEX-TEST</cbc:TaxExemptionReasonCode>",
                cii == source ? "<a:ExemptionReasonCode>VATEX-TEST</a:ExemptionReasonCode><a:ExemptionReasonCode>OTHER</a:ExemptionReasonCode>" : "<cbc:TaxExemptionReasonCode>VATEX-TEST</cbc:TaxExemptionReasonCode><cbc:TaxExemptionReasonCode>OTHER</cbc:TaxExemptionReasonCode>");
            rejected = false;
            try { FrenchInvoice15VatExemptionMapping.ReadBreakdowns(Encoding.UTF8.GetBytes(ambiguous)); }
            catch (InvalidDataException) { rejected = true; }
            check(rejected, "Duplicate source exemption codes are ambiguous");
        }
    }
}
