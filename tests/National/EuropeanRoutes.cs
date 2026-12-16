// Exercise both document types on every registered route and export real-rule fixtures for CI.
using EInvoice.Erp;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

internal static class EuropeanRoutes
{
    internal static async Task Run(InvoiceDocument template, Action<string, InvoiceDocument> save, Action<bool,string> check)
    {
        (string Name, string Scheme, string Value)[] examples =
        [
            ("estonia", "0191", "10137025"), ("latvia", "0218", "40003012345"),
            ("lithuania", "0200", "111963319"), ("finland", "0216", "003701120389A"),
            ("sweden", "0007", "2120000787"), ("united-kingdom", "9932", "GB123456789"),
            ("greece", "9933", "123456783"), ("croatia", "9934", "69435151530"),
            ("slovenia", "9949", "SI12345678"), ("serbia", "9948", "RS123456789"),
            ("montenegro", "9941", "ME12345678"), ("bosnia-herzegovina", "9924", "BA123456789012"),
            ("north-macedonia", "9942", "MK1234567890123")
        ];
        foreach (var (name, scheme, value) in examples)
        {
            var route = EuropeanBilling.Routes[name];
            check(route.SupportsEndpoint(scheme, value) && !route.SupportsEndpoint(scheme, value + "!")
                && !route.SupportsEndpoint("9999", value), name + " participant scheme and syntax");
        }
        foreach (var (name, scheme, invalid) in new (string,string,string)[]
        {
            ("sweden","0007","2120000788"), ("greece","9933","123456784"),
            ("croatia","9934","69435151531"), ("finland","0216","003701120388"),
            ("lithuania","0200","111963318"), ("estonia","0191","20137025")
        })
            check(!EuropeanBilling.Routes[name].SupportsEndpoint(scheme, invalid), name + " invalid identifier");

        foreach (var (name, route) in EuropeanBilling.Routes)
        {
            check(route.SupportsEndpoint("0088", "5790001966195") &&
                !route.SupportsEndpoint("0088", "5790001966196"), name + " GLN checksum");
            var seller = new InvoiceParty("Synthetic Seller", "0123456749", "0208", "BE0123456749",
                "BE", "Example Street 1", City:"Example", PostalCode:"1000", CompanyId:"0123456749", CompanyScheme:"0208");
            var buyer = new InvoiceParty("Synthetic Buyer", "5790001966195", "0088", null,
                route.Country, "Example Street 2", City:"Example", PostalCode:"1234");
            var invoice = template with { Seller = seller, Buyer = buyer, Payment = new("58","NL91ABNA0417164300",null) };
            foreach (bool credit in new[] { false, true })
            {
                var document = credit ? invoice with { TypeCode="381", Syntax=InvoiceSyntax.UblCreditNote,
                    ReferencedInvoiceId="EX-1", DueDate=null, Payment=null } : invoice;
                save(name + (credit ? "-credit" : ""), document);
                var input = InvoiceJson.Write(new("1", document));
                var (_, result) = await route.ExecuteAsync("from-json", input, (_,_) => Task.FromResult(new Result([], true)));
                var xml = result?.Content ?? throw new Exception(name + " failed conversion");
                var parsed = InvoiceXml.Read(xml).Document;
                check(parsed?.Buyer?.CountryCode == route.Country && parsed.Syntax == document.Syntax &&
                    parsed.CustomizationId == PeppolCountry.Profile, name + " preserves buyer, syntax and profile");
                var (_, blocked) = await route.ExecuteAsync("validate", xml, (_,_) => Task.FromResult(new Result([], false)));
                check(blocked == null, name + " validation does not issue a document");
            }
        }
    }
}
