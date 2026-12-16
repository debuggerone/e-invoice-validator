// Synthetic bank data derived independently from SWIFT 103 field widths.
// Each short number has a recalculated checksum, so checksum-only validation fails this suite.
using EInvoice.Erp;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

internal static class InternationalRoutes
{
    private static readonly Dictionary<string, (string Account, string Short)> Vectors = new()
    {
        ["HN"] = ("HN26TEST12345678901234567890", "HN85TEST1234567890123456789"),
        ["MN"] = ("MN181234567890123456", "MN89123456789012345"),
        ["DJ"] = ("DJ9012345678901234567890123", "DJ361234567890123456789012"),
        ["MR"] = ("MR8212345678901234567890123", "MR281234567890123456789012"),
        ["SD"] = ("SD5012345678901234", "SD071234567890123"),
        ["BI"] = ("BI1412345678901234567890123", "BI571234567890123456789012"),
        ["LY"] = ("LY37123456789012345678901", "LY1712345678901234567890"),
        ["SO"] = ("SO861234567890123456789", "SO72123456789012345678"),
        ["ST"] = ("ST86123456789012345678901", "ST6612345678901234567890"),
        ["TL"] = ("TL861234567890123456789", "TL72123456789012345678"),
        ["YE"] = ("YE14TEST1234X0X0X0X0X0X0X0X0X0", "YE48TEST1234X0X0X0X0X0X0X0X0X"),
        ["BH"] = ("BH40TESTA09XA09XA09XA0", "BH76ESTA09XA09XA09XA0"),
        ["BR"] = ("BR40A09XA09X012340123456789AA", "BR0709XA09X012340123456789AA"),
        ["CR"] = ("CR54012301234567890123", "CR5412301234567890123"),
        ["DO"] = ("DO33A09X01234567890123456789", "DO1009X01234567890123456789"),
        ["EG"] = ("EG040123012301234567890123456", "EG04123012301234567890123456"),
        ["GT"] = ("GT52A09XA09XA09XA09XA09XA09X", "GT8909XA09XA09XA09XA09XA09X"),
        ["IL"] = ("IL470120120123456789012", "IL47120120123456789012"),
        ["IQ"] = ("IQ33TEST012012345678901", "IQ02EST012012345678901"),
        ["JO"] = ("JO64TEST0123A09XA09XA09XA09XA0", "JO82EST0123A09XA09XA09XA09XA0"),
        ["KW"] = ("KW33TESTA09XA09XA09XA09XA09XA0", "KW87ESTA09XA09XA09XA09XA09XA0"),
        ["LB"] = ("LB430123A09XA09XA09XA09XA09X", "LB43123A09XA09XA09XA09XA09X"),
        ["LC"] = ("LC24TESTA09XA09XA09XA09XA09XA09X", "LC92ESTA09XA09XA09XA09XA09XA09X"),
        ["MU"] = ("MU51TEST0101012345678901012TES", "MU84EST0101012345678901012TES"),
        ["NI"] = ("NI89TEST01234567890123456789", "NI15EST01234567890123456789"),
        ["PK"] = ("PK80TESTA09XA09XA09XA09X", "PK93ESTA09XA09XA09XA09X"),
        ["QA"] = ("QA20TESTA09XA09XA09XA09XA09XA", "QA06ESTA09XA09XA09XA09XA09XA"),
        ["SA"] = ("SA5501A09XA09XA09XA09XA0", "SA551A09XA09XA09XA09XA0"),
        ["SC"] = ("SC18TEST01010123456789012345TES", "SC57EST01010123456789012345TES"),
        ["SV"] = ("SV05TEST01234567890123456789", "SV28EST01234567890123456789"),
        ["TN"] = ("TN2101012012345678901201", "TN211012012345678901201"),
    };

    internal static async Task Run(InvoiceDocument template, Action<string, InvoiceDocument> save, Action<bool,string> check)
    {
        check(InternationalBilling.Routes.Count == 108 && InternationalBilling.Routes.Values.Count(r => r.HasIbanStructure) == Vectors.Count, "All international routes have independent vectors");
        foreach (var (name, route) in InternationalBilling.Routes)
        {
            if (route.LocalCurrency is { } currency)
            {
                var sample = template with { CurrencyCode = currency, Totals = template.Totals! with { PayableAmount = 120.25m } };
                bool wholeUnits = currency is "XOF" or "XAF" or "BIF" or "UGX" or "RWF" or "CLP" or "KRW" or "VND" or "PYG" or "GNF" or "DJF";
                check(route.InspectMarket(sample).Any(i => i.Rule == "SETTLEMENT-FRACTION") == wholeUnits &&
                    !route.InspectMarket(sample with { CurrencyCode = "EUR" }).Any() &&
                    !route.InspectMarket(sample with { Totals = template.Totals }).Any(), name + " settlement preserves invoice precision");
            }
            if (!route.HasIbanStructure)
            {
                MarketCases.Prepare(name, route, template, save, check);
                continue;
            }
            var (account, shortAccount) = Vectors[route.Country];
            var corrupt = account[..2] + "00" + account[4..];
            check(route.IsValidIban(account) && !route.IsValidIban(shortAccount) &&
                !route.IsValidIban(corrupt) && !route.IsValidIban(account.ToLowerInvariant()),
                name + " bank format and check digits");
            check(route.SupportsEndpoint("9918", account) && !route.SupportsEndpoint("9918", corrupt) &&
                !route.SupportsEndpoint("9918", Vectors[route.Country == "BH" ? "BR" : "BH"].Account) &&
                route.SupportsEndpoint("0199", "5493001KJTIIGC8Y1R12") &&
                !route.SupportsEndpoint("0199", "5493001KJTIIGC8Y1R13") &&
                route.SupportsEndpoint("0060", "123456789") && !route.SupportsEndpoint("0060", "12345678") &&
                route.SupportsEndpoint("0088", "5790001966195") && !route.SupportsEndpoint("0088", "5790001966196"),
                name + " explicit international participant addresses");

            var local = new InvoiceParty("Synthetic Exporter", account, "9918", route.Country + "123456789",
                route.Country, "Export Road 1", City:"Example", PostalCode:"12345", CompanyId:"EX123456");
            var partner = new InvoiceParty("Synthetic Importer", "0123456749", "0208", "BE0123456749",
                "BE", "Example Street 2", City:"Example", PostalCode:"1000", CompanyId:"0123456749", CompanyScheme:"0208");
            var invoice = template with { Seller = local, Buyer = partner, Payment = new("30",account,null) };
            save(name, invoice with { CurrencyCode = route.LocalCurrency ?? template.CurrencyCode });
            save(name + "-credit", invoice with
            {
                Seller = partner, Buyer = local with { EndpointId = "5790001966195", EndpointScheme = "0088" },
                TypeCode = "381", Syntax = InvoiceSyntax.UblCreditNote,
                ReferencedInvoiceId = "EX-1", DueDate = null, Payment = null
            });

            var invalid = invoice with { Payment = new("30", corrupt, null) };
            try
            {
                await route.ExecuteAsync("from-json", InvoiceJson.Write(new("1", invalid)),
                    (_, _) => throw new Exception("Invalid account reached the rule engine"));
                throw new Exception("Invalid payment accepted for " + name);
            }
            catch (InvalidDataException ex) when (ex.Message.Contains("IBAN", StringComparison.Ordinal))
            {
                check(true, name + " invalid payment blocked before validation");
            }
        }
    }
}
