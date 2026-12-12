using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchRoutingAmbiguityCases
{
    internal static void Run(Action<bool, string> check)
    {
        const string prefix = """
            <Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2">
            """;
        const string twoAddresses = "<cbc:EndpointID>A</cbc:EndpointID><cbc:EndpointID>B</cbc:EndpointID>";
        static byte[] Invoice(string supplier, string customer) => Encoding.UTF8.GetBytes(prefix +
            "<cac:AccountingSupplierParty><cac:Party>" + supplier + "</cac:Party></cac:AccountingSupplierParty>" +
            "<cac:AccountingCustomerParty><cac:Party>" + customer + "</cac:Party></cac:AccountingCustomerParty></Invoice>");

        var sellerAmbiguous = FrenchInvoice15RoutingSupplement.CheckLifecycleAddresses(Invoice(twoAddresses, ""), true);
        check(!sellerAmbiguous.Complete && sellerAmbiguous.Issues.Any(i => i.Rule == "BR-FR-12" && i.Severity == "error") &&
              !sellerAmbiguous.Issues.Any(i => i.Rule == "BR-FR-13" && i.Severity == "error"),
              "An ambiguous seller address preserves the independent missing buyer address error");
        var buyerAmbiguous = FrenchInvoice15RoutingSupplement.CheckLifecycleAddresses(Invoice("", twoAddresses), true);
        check(!buyerAmbiguous.Complete && buyerAmbiguous.Issues.Any(i => i.Rule == "BR-FR-13" && i.Severity == "error") &&
              !buyerAmbiguous.Issues.Any(i => i.Rule == "BR-FR-12" && i.Severity == "error"),
              "An ambiguous buyer address preserves the independent missing seller address error");
    }
}
