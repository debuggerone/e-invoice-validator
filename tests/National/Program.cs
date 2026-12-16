// Official source examples, synthetic model round trips and isolated transport peers.
using System.Xml.Linq;
using EInvoice.Countries.Hungary;
using EInvoice.Countries.Italy;
using EInvoice.Erp;
using EInvoice.NAV;
using EInvoice.SdI;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

var directory = args[0];
if (args.Length == 3 && args[0] == "regional")
{
    var rules = PortableRulePackage.LoadWithIdentity(args[2]);
    if (rules.Standard != "peppol" || rules.Version != "3.1.0")
        throw new InvalidDataException("Expected Peppol BIS Billing 3.1.0.");
    var validator = new Validator(new SaxonSchematron());
    var regionalFailures = new List<string>();
    var routes = EuropeanBilling.Routes.Select(pair => (pair.Key, (PeppolCountry)pair.Value))
        .Concat(InternationalBilling.Routes.Select(pair => (pair.Key, (PeppolCountry)pair.Value)));
    foreach (var (name, route) in routes)
    {
        foreach (var suffix in new[] { "", "-credit" })
        {
            var key = name + suffix;
            var input = File.ReadAllBytes(Path.Combine(args[1], key + ".json"));
            var (verdict, output) = await route.ExecuteAsync("from-json", input,
                (xml, _) => Task.FromResult(rules.Registry.Validate(xml, rules.Version, validator)));
            if (!verdict.IsValid || output?.Content == null)
                regionalFailures.Add(key + " " + string.Join(", ", verdict.Issues.Select(i => i.Rule + " " + i.Message)));
            else
            {
                var parsed = InvoiceXml.Read(output.Content).Document;
                var source = InvoiceJson.Read(input).Document;
                if (parsed == null || parsed.Syntax != source.Syntax || parsed.CurrencyCode != source.CurrencyCode ||
                    parsed.Totals?.PayableAmount != source.Totals?.PayableAmount ||
                    parsed.Seller?.CountryCode != source.Seller?.CountryCode || parsed.Buyer?.CountryCode != source.Buyer?.CountryCode ||
                    parsed.Seller?.TaxRegistrationId != source.Seller?.TaxRegistrationId ||
                    parsed.Buyer?.PartyLocalId != source.Buyer?.PartyLocalId ||
                    parsed.Seller?.CompanyId != source.Seller?.CompanyId || parsed.Buyer?.CompanyId != source.Buyer?.CompanyId ||
                    parsed.Payment?.AccountId != source.Payment?.AccountId ||
                    parsed.Seller?.EndpointId != source.Seller?.EndpointId || parsed.Buyer?.EndpointId != source.Buyer?.EndpointId)
                    regionalFailures.Add(key + " changed syntax, participant or payment data");
                else Console.WriteLine("Passed BIS " + key);
            }
        }
    }
    if (regionalFailures.Count != 0) throw new Exception(string.Join(Environment.NewLine, regionalFailures));
    return;
}
if (args.Length == 3 && args[0] == "report")
{
    var report = new SaxonSchematron().Evaluate(File.ReadAllBytes(args[1]), Path.GetFullPath(args[2]));
    Console.WriteLine(report.Root?.Name);
    return;
}
byte[] Asset(string name) => File.ReadAllBytes(Path.Combine(directory,name));
static void Check(bool success, string label)
{
    if (!success) throw new Exception(label);
    Console.WriteLine("Passed " + label);
}
var it = new FatturaPa(directory,new("00001","RF01"));
var next = new FatturaPa(directory,version:"1.2.4");
var hu = new OnlineSzamla(directory,new("ELECTRONIC"));
foreach (var profile in new[]{"FPA","FPR"})
    foreach (var index in new[]{1,2,3})
    {
        var name = profile + index + ".xml";
        var sample = Asset(name);
        // The published FPR02 sample places ContattiTrasmittente after PECDestinatario.
        if (name == "FPR2.xml")
        {
            foreach (var schema in new[] { it, next })
                Check(schema.Validate(sample).Any(x => x.Contains("ContattiTrasmittente")), "reject legacy FPR02 ordering");
            var reordered = NationalXml.Parse(sample);
            var contact = reordered.Descendants("ContattiTrasmittente").Single();
            contact.Remove();
            reordered.Descendants("PECDestinatario").Single().AddBeforeSelf(contact);
            sample = NationalXml.Serialize(reordered);
        }
        if (profile == "FPR" && index is 2 or 3)
        {
            // In both examples the first taxable base is 27, while the two lines total 25.
            foreach (var schema in new[] { it, next })
                Check(schema.Validate(sample).SequenceEqual(["IT-BASE"]), name + " taxable base discrepancy");
            var aligned = NationalXml.Parse(sample);
            aligned.Descendants("ImponibileImporto").First().Value = "25.00";
            aligned.Descendants("Imposta").First().Value = "5.50";
            aligned.Descendants("ImportoPagamento").First().Value = "30.50";
            sample = NationalXml.Serialize(aligned);
        }
        var original = it.ReadNative(sample);
        Check(XNode.DeepEquals(original.Root,it.ReadNative(it.WriteNative(original)).Root),name);
        next.ReadNative(sample);
        if (index == 3)
        {
            try { it.Read(sample); throw new Exception("Batch silently collapsed"); }
            catch (InvalidDataException) { Console.WriteLine("Passed batch preservation"); }
        }
    }
var reports = Directory.GetFiles(directory,"hu*.xml");
Check(reports.Length == 30,"NAV example count");
var failures = new List<string>();
foreach (var path in reports.Order())
{
    var issues = hu.Validate(File.ReadAllBytes(path));
    var expected = Path.GetFileName(path) switch
    {
        "hu06.xml" or "hu15.xml" or "hu18.xml" or "hu30.xml" => "HU-GROSS",
        "hu13.xml" or "hu19.xml" => "HU-VAT",
        _ => null
    };
    if (expected == null ? issues.Count != 0 : !issues.SequenceEqual([expected]))
        failures.Add(Path.GetFileName(path) + ": " + string.Join(", ",issues));
}
foreach (var issue in failures) Console.WriteLine(issue);
var navExample = Asset("hu.xml");
Check(hu.Read(navExample).Document?.Id == "2021/000123","NAV official example");
var huModel = new InvoiceDocument
{
    Syntax = InvoiceSyntax.UblInvoice, TypeCode = "380", Id = "2026-001", IssueDate = new(2026,12,10),
    DeliveryDate = new(2026,12,9), CurrencyCode = "HUF",
    Seller = new InvoiceParty("Synthetic Seller", VatId:"HU99999999241",CountryCode:"HU",Street:"Utca 1",City:"Budapest",PostalCode:"1234"),
    Buyer = new InvoiceParty("Synthetic Buyer", VatId:"HU99887764202",CountryCode:"HU",Street:"Utca 2",City:"Budapest",PostalCode:"1234"),
    Lines = [new InvoiceLine("1","Item",2,"C62",50,100,"S",27,"VAT")],
    TaxSubtotals = [new InvoiceTaxSubtotal("S",27,100,27,"VAT")],
    Totals = new(100,100,27,127,null,null,null,null,127)
};
var itModel = huModel with
{
    DeliveryDate = null, CurrencyCode = "EUR",
    Seller = new InvoiceParty("Synthetic Seller",VatId:"IT01234567890",CountryCode:"IT",Street:"Via 1",City:"Roma",PostalCode:"00100"),
    Buyer = new InvoiceParty("Synthetic Buyer",EndpointId:"ABC1234",CompanyId:"09876543210",CountryCode:"IT",Street:"Via 2",City:"Roma",PostalCode:"00100"),
    Lines = [new InvoiceLine("1","Item",2,"C62",50,100,"S",22,"VAT")],
    TaxSubtotals = [new InvoiceTaxSubtotal("S",22,100,22,"VAT")],
    Totals = new(100,100,22,122,null,null,null,null,122)
};
byte[] Exercise(NationalInvoice adapter, InvoiceDocument model, string name, string field)
{
    var input = InvoiceJson.Write(new("1",model));
    File.WriteAllBytes(Path.Combine(directory,name+".json"),input);
    var mapped = adapter.Convert("from-json",input);
    Check(mapped.Content != null,name+" strict generation "+string.Join(",",mapped.Losses));
    var xml = mapped.Content!;
    var json = adapter.Convert("json",xml,true);
    Check(json.Losses.Count > 0 && adapter.Convert("json",xml).Content == null &&
        InvoiceJson.Read(json.Content!).Document.Id == model.Id,name+" loss-aware JSON round trip");
    foreach (var op in new[]{"ubl","cii"})
    {
        var converted = adapter.Convert(op,xml,true);
        Check(InvoiceXml.Read(converted.Content!).Document?.Id == model.Id,name+" "+op);
    }
    var changed = adapter.ReadNative(xml);
    changed.Descendants().First(e => e.Name.LocalName == field).Value = "300.00";
    Check(adapter.Validate(NationalXml.Serialize(changed)).Count > 0,name+" invalid amount");
    Check(adapter.Validate("<!DOCTYPE a><a/>"u8.ToArray()).Count > 0,name+" DTD");
    Check(adapter.Validate("<a/>"u8.ToArray()).Count > 0,name+" wrong namespace");
    Check(adapter.FromModel(model with { ProjectName = "unmapped" }).Content == null,name+" unsupported field");
    return xml;
}
var navXml = Exercise(hu,huModel,"hungary","invoiceGrossAmount");
var sdiXml = Exercise(it,itModel,"italy","Imposta");
var credit = itModel with { Syntax = InvoiceSyntax.UblCreditNote, TypeCode = "381", ReferencedInvoiceId = "INV1" };
Check(it.Read(it.Write(credit)).Document?.TypeCode == "381","TD04 credit note");
var publicInvoice = it.Write(itModel with { Buyer = itModel.Buyer! with { EndpointId = "ABC123" } });
Check((string?)it.ReadNative(publicInvoice).Root!.Attribute("versione") == "FPA12","Italian public routing");
var correction = hu.WithOptions(new("ELECTRONIC",ModificationIndex:1)).Write(huModel with
    { TypeCode = "384", ReferencedInvoiceId = "INV1" });
Check(hu.Read(correction).Document?.ReferencedInvoiceId == "INV1","NAV correction");
using var nav = new NAVClient(directory,new("tester01","99999999","fakePassword","syntheticKey","1234567890123456"),
    new("123456789012345678","Synthetic","1.0","Tester","test@example.invalid"),handler:new Peer(navXml));
var transaction = await nav.SubmitAsync(navXml);
Check(transaction == "T123" && (await nav.StatusAsync(transaction)).Name.LocalName == "QueryTransactionStatusResponse","NAV exchange and status");
var retrieved = await nav.DownloadAsync("2026-001");
Check(retrieved != null && navXml.SequenceEqual(retrieved),"NAV download");
using var sdi = new SdIClient(directory,new Uri("https://sdi.invalid/receiver"),new Peer(sdiXml));
var receipt = await sdi.SendAsync("IT01234567890_11111.xml",sdiXml);
Check(receipt.Identifier == "111" && receipt.Error == null,"SdI submission");
var notice = sdi.ReadNotification(Asset("receipt.xml"),"111","IT01234567890_11111.xml.p7m");
Check(notice.Kind == "RicevutaConsegna","official SdI receipt");
try { sdi.ReadNotification(Asset("receipt.xml"),"112",notice.FileName); throw new Exception("Wrong receipt accepted"); }
catch (InvalidDataException) { Console.WriteLine("Passed receipt correlation"); }

Check(failures.Count == 0,"NAV example outcomes");
await RomaniaSpain.Run(directory);
await Europe.Run(directory,Check);
