// Synthetic compact identifiers exercise field routing. They are never used for delivery.
using EInvoice.Erp;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

internal static class MarketCases
{
    private static readonly Dictionary<string, string> Examples = new()
    {
        ["NG"] = "2522412345671", ["US"] = "123456789", ["TW"] = "04595257",
        ["CA"] = "123456789", ["MX"] = "ABC010101AA1", ["AR"] = "30123456789",
        ["CL"] = "12345678K", ["CO"] = "9012345678", ["PE"] = "20123456789",
        ["UY"] = "211234567890", ["EC"] = "1791234567001", ["ZA"] = "4123456789",
        ["KE"] = "P123456789Z", ["UG"] = "1234567890", ["TZ"] = "123456789",
        ["RW"] = "123456789", ["GH"] = "C0001234567", ["MA"] = "001234567890123",
        ["DZ"] = "001234567890123", ["ET"] = "0012345678", ["IN"] = "27ABCDE1234F1Z5",
        ["CN"] = "91310000MA12345678", ["KR"] = "1234567890", ["ID"] = "0123456789012345",
        ["TH"] = "0123456789012", ["VN"] = "0123456789", ["PH"] = "012345678",
        ["BD"] = "012345678901", ["LK"] = "012345678", ["NP"] = "123456789"
    };

    internal static void Prepare(string name, InternationalBilling route, InvoiceDocument template,
        Action<string, InvoiceDocument> save, Action<bool, string> check)
    {
        var local = new InvoiceParty("Synthetic Exporter", "5790001966195", "0088", route.Country + "123456789",
            route.Country, "Export Road 1", City: "Example", PostalCode: "12345");
        var partner = new InvoiceParty("Synthetic Importer", "0123456749", "0208", "BE0123456749",
            "BE", "Example Street 2", City: "Example", PostalCode: "1000", CompanyId: "0123456749", CompanyScheme: "0208");
        var seller = local;
        var buyer = local;
        if (Examples.TryGetValue(route.Country, out var value))
        {
            seller = route.WithBusinessIdentifier(local, value, true);
            buyer = route.WithBusinessIdentifier(local, value, false);
            check(route.ReadBusinessIdentifier(seller, true) == value && route.ReadBusinessIdentifier(buyer, false) == value &&
                !route.MatchesBusinessIdentifier(value + "!") && seller.EndpointId == local.EndpointId &&
                buyer.EndpointScheme == local.EndpointScheme, name + " separates business identifiers from endpoints");
            var occupied = local with { CompanyId = "other", TaxRegistrationId = "other" };
            try
            {
                route.WithBusinessIdentifier(occupied, value, true);
                throw new Exception("Replaced occupied field in " + name);
            }
            catch (InvalidDataException) { check(true, name + " rejects ambiguous identifier replacement"); }
            if (route.Country == "CA")
            {
                var conflict = template with { Seller = seller with { PartyLocalId = "987654321" } };
                check(route.InspectMarket(conflict).Single().Rule == "AMBIGUOUS-BUSINESS-ID", "Multiple plausible Canadian BNs remain visible");
            }
            if (route.Country == "NG")
                check(route.SupportsEndpoint("0244", value) && !route.SupportsEndpoint("0244", value[..12] + "0"), "NG organization checksum");
            if (route.Country == "US")
                check(route.SupportsEndpoint("9959", "12-3456789") && !route.SupportsEndpoint("0060", "12-3456789"), "US EIN differs from DUNS");
            if (route.Country == "TW")
                check(!route.SupportsEndpoint("9960", value) && !route.MatchesBusinessIdentifier("04595258"), "TW EAS and UBN checksum");
        }
        else
        {
            var fractional = template with { CurrencyCode = route.LocalCurrency, Totals = template.Totals! with { PayableAmount = 120.25m } };
            check(route.LocalCurrency is "XOF" or "XAF" && route.InspectMarket(fractional).Single().Rule == "SETTLEMENT-FRACTION" &&
                !route.InspectMarket(fractional with { CurrencyCode = "EUR" }).Any() &&
                !route.InspectMarket(fractional with { Totals = template.Totals }).Any(), name + " settlement preserves invoice precision");
        }
        save(name, template with { Seller = seller, Buyer = partner, CurrencyCode = route.LocalCurrency });
        save(name + "-credit", template with
        {
            Seller = partner, Buyer = buyer, TypeCode = "381", Syntax = InvoiceSyntax.UblCreditNote,
            ReferencedInvoiceId = "EX-1", DueDate = null, Payment = null
        });
    }
}
