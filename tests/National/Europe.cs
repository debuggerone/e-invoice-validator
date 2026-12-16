// Public schema evidence, synthetic ERP inputs and routing boundary cases. No network calls.
using System.Text;
using System.Xml.Linq;
using EInvoice.Countries.Austria;
using EInvoice.Countries.Belgium;
using EInvoice.Countries.Denmark;
using EInvoice.Countries.Netherlands;
using EInvoice.Countries.Norway;
using EInvoice.Countries.Switzerland;
using EInvoice.Erp;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

internal static class Europe
{
    internal static async Task Run(string directory, Action<bool,string> check)
    {
        void Save(string name,InvoiceDocument document) =>
            File.WriteAllBytes(Path.Combine(directory,name+".json"),InvoiceJson.Write(new("1",document)));
        var seller = new InvoiceParty("Synthetic Seller",VatId:"ATU12345678",CountryCode:"AT",
            Street:"Musterstrasse",City:"Wien",PostalCode:"1010",PartyLocalId:"4711");
        var buyer = seller with { Name="Synthetic Buyer", VatId="ATU87654321", PartyLocalId=null };
        var invoice = new InvoiceDocument
        {
            Syntax=InvoiceSyntax.UblInvoice, TypeCode="380", Id="EX-2026-001", IssueDate=new(2026,12,10),
            DueDate=new(2027,1,10), CurrencyCode="EUR", Seller=seller, Buyer=buyer,
            PurchaseOrderReference="4500000001", Lines=[new("1","Consulting",2,"C62",50,100,"S",20,"VAT")],
            TaxSubtotals=[new("S",20,100,20,"VAT")], Totals=new(100,100,20,120,null,null,null,null,120)
        };
        await InternationalRoutes.Run(invoice, Save, check);
        await EuropeanRoutes.Run(invoice, Save, check);
        var at = new EbInterface(directory);
        Save("austria",invoice);
        var original = at.Write(invoice);
        check(at.Read(original).Document?.Seller?.PartyLocalId == "4711","Austrian supplier and order mapping");
        var credit = invoice with { TypeCode="381", Syntax=InvoiceSyntax.UblCreditNote, ReferencedInvoiceId="EX-1" };
        check(at.Read(at.Write(credit)).Document?.ReferencedInvoiceId == "EX-1","Austrian credit memo");
        var damaged = at.ReadNative(original);
        damaged.Root!.Element(XName.Get("PayableAmount",at.Id))!.Value = "999";
        check(at.Validate(NationalXml.Serialize(damaged)).Contains("AT-PAYABLE"),"Austrian invalid payable");
        var schema = new NationalXml(directory, ("ebinterface61.xsd","8c736ca0953c5b0128210bc75dfa1b8b96e9743e856b5d339eaf825c137fab7c"));
        schema.Validate(NationalXml.Parse(File.ReadAllBytes(Path.Combine(directory,"at-example.xml"))));
        check(true,"AUSTRIAPRO official example syntax");

        var swiss = invoice with
        {
            Seller=seller with { CountryCode="CH", City="Bern", PostalCode="3000", VatId=null },
            Buyer=buyer with { CountryCode="CH", City="Zug", PostalCode="6300", VatId=null },
            CurrencyCode="CHF", Payment=new("30","CH4431999123000889012",null),
            PaymentReference="210000000003139471430009017"
        };
        Save("switzerland",swiss);
        var bill = SwissQr.FromInvoice(swiss);
        var payload = SwissQr.Encode(bill);
        check(SwissQr.Read(payload).Amount == 120 && SwissQr.Read(payload).Reference == swiss.PaymentReference,"Swiss QRR round trip");
        foreach (var language in new[]{"de","fr","it","rm","en"})
            check(SwissQr.Render(bill,language).AsSpan().StartsWith("%PDF-"u8),"Swiss PDF " + language);
        foreach (var bad in new[]{swiss with { CurrencyCode="EUR" },swiss with { PaymentReference="210000000003139471430009018" }})
        {
            try { SwissQr.FromInvoice(bad); throw new Exception("Invalid reference accepted."); }
            catch (InvalidDataException) { check(true,"Swiss reference rejection"); }
        }
        var euro = swiss with { CurrencyCode="EUR",Payment=new("30","CH9300762011623852957",null), PaymentReference="Invoice 12" };
        check(SwissQr.Read(SwissQr.Encode(SwissQr.FromInvoice(euro))).Currency == "EUR","Swiss EUR IBAN");
        var scenarios = new (string Name, PeppolCountry Path, string Scheme, string Seller, string Buyer, string Vat)[]
        {
            ("netherlands",new DutchBilling(),"0106","12345678","87654321","NL123456789B01"),
            ("belgium",new BelgianBilling(),"0208","0123456749","0123456848","BE0123456749"),
            ("norway",new NorwegianBilling(),"0192","812345672","912345688","NO812345672MVA"),
            ("denmark",new DanishBilling(),"0184","12345678","87654321","DK12345678")
        };
        foreach (var (name,path,scheme,id,recipient,vat) in scenarios)
        {
            InvoiceParty Entity(string number) => new("Synthetic "+number,number,scheme,number==id ? vat : null,
                path.Country,"Example Street 1",City:"Example",PostalCode:"1234",CompanyId:number,CompanyScheme:scheme);
            var model = invoice with { Seller=Entity(id),Buyer=Entity(recipient),
                Payment=new("58","NL91ABNA0417164300",null) };
            if (name == "norway")
                model = model with { Seller=model.Seller! with { TaxRegistrationScheme="TAX",TaxRegistrationId="Foretaksregisteret" } };
            Save(name,model);
            if (name == "denmark")
            {
                var order = model with
                {
                    Seller=model.Seller! with { CompanyScheme=null,CompanyId=null,PostalCode="2100" },
                    Buyer=model.Buyer! with { CompanyScheme=null,CompanyId=null,PostalCode="2300" },
                    Payment=new("42","1234567890","1234"),BuyerReference="12345", CurrencyCode="DKK",
                    TaxSubtotals=[new("S",25,100,25,"VAT")],Totals=new(100,100,25,125,null,null,null,null,125),
                    Lines=[new("1","Consulting",2,"EA",50,100,"S",25,"VAT")]
                };
                Save("oioubl",order);
                Save("oioubl-credit",order with { TypeCode="381", Syntax=InvoiceSyntax.UblCreditNote,
                    ReferencedInvoiceId="EX-1",Note="Correction",Payment=null,DueDate=null });
            }
            if (name == "netherlands")
            {
                Save("nlcius",NlCius.Prepare(model));
                Save("nlcius-cii",NlCius.Prepare(model with { DeliveryDate=model.IssueDate },true));
                Save("nlcius-credit",NlCius.Prepare(model with { TypeCode="381",ReferencedInvoiceId="EX-1",DueDate=null,Payment=null }));
            }
            Save(name+"-credit",model with { TypeCode="381",Syntax=InvoiceSyntax.UblCreditNote,
                ReferencedInvoiceId="EX-1",DueDate=null,Payment=null });
            check(path.Participant(model.Seller,true)==scheme+":"+id && !path.SupportsEndpoint(scheme,id+"0"),name+" endpoint");
            var rejected = await path.ExecuteAsync("from-json",InvoiceJson.Write(new("1",model)),
                (_,_) => Task.FromResult(new Result([],false)));
            check(rejected.Output == null && !rejected.Validation.Complete,name+" incomplete validation blocks output");
        }
        check(!new BelgianBilling().SupportsEndpoint("0208","0123456748") &&
            !new NorwegianBilling().SupportsEndpoint("0192","812345673"),"Belgian and Norwegian check digits");
        check(new DutchBilling().SupportsEndpoint("0190","00000001003214345000") &&
            new DanishBilling().SupportsEndpoint("0088","5790001966195"),"OIN and GLN routing");
    }
}
