// End-to-end national adapters and synthetic government service contracts.
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Xml.Linq;
using EInvoice.ANAF;
using EInvoice.Countries.Romania;
using EInvoice.Countries.Spain;
using EInvoice.Erp;
using EInvoice.FACe;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

internal static class RomaniaSpain
{
    private static void Check(bool success, string label)
    {
        if (!success) throw new Exception(label);
        Console.WriteLine("Passed " + label);
    }

    private static InvoiceDocument Model(bool spain)
    {
        InvoiceParty Party(string name, bool seller) => spain
            ? new(name,VatId:seller ? "ESA00000000" : "ESB00000000",CountryCode:"ES",Street:"Calle 1",City:"Madrid",PostalCode:"28001",Region:"Madrid")
            : new(name,VatId:seller ? "RO12345678" : "RO87654321",CountryCode:"RO",Street:"Strada 1",City:"Cluj-Napoca",PostalCode:"400001",Region:"RO-CJ");
        return new InvoiceDocument
        {
            Syntax = InvoiceSyntax.UblInvoice, TypeCode = "380", Id = "2026-002", IssueDate = new(2026,12,10),
            CurrencyCode = spain ? "EUR" : "RON", Seller = Party("Synthetic Seller",true), Buyer = Party("Synthetic Buyer",false),
            Lines = [new InvoiceLine("1","Item",2,"C62",50,100,"S",21,"VAT")],
            TaxSubtotals = [new InvoiceTaxSubtotal("S",21,100,21,"VAT")],
            Totals = new(100,100,21,121,null,null,null,null,121)
        };
    }

    private static byte[] Exercise(string directory, NationalInvoice adapter, string name, InvoiceDocument model)
    {
        var input = InvoiceJson.Write(new("1",model));
        File.WriteAllBytes(Path.Combine(directory,name+".json"),input);
        var output = adapter.Convert("from-json",input);
        Check(output.Content != null,name+" strict generation "+string.Join(",",output.Losses));
        var xml = output.Content!;
        var roundTrip = adapter.Convert("json",xml,true);
        Check(InvoiceJson.Read(roundTrip.Content!).Document.Totals?.PayableAmount == 121,name+" JSON totals");
        foreach (var syntax in new[]{"ubl","cii"})
        {
            var converted = adapter.Convert(syntax,xml,true);
            Check(InvoiceXml.Read(converted.Content!).Document?.Id == model.Id,name+" "+syntax+" export");
            Check(adapter.Convert("from-xml",converted.Content!,true).Content != null,name+" "+syntax+" import");
        }
        Check(adapter.Validate("<!DOCTYPE foo><foo/>"u8.ToArray()).Count > 0,name+" XML isolation");
        Check(adapter.Validate("<Invoice/>"u8.ToArray()).Count > 0,name+" root");
        return xml;
    }

    public static async Task Run(string directory)
    {
        var errors = new List<Exception>();
        foreach (var scenario in new Func<string,Task>[] { Romania, Spain })
        {
            try { await scenario(directory); }
            catch (Exception ex) { Console.WriteLine(ex); errors.Add(ex); }
        }
        if (errors.Count != 0) throw new AggregateException(errors);
    }

    private static async Task Romania(string directory)
    {
        var ro = new RoFactura(directory);
        var model = Model(false);
        var xml = Exercise(directory,ro,"romania",model);
        var credit = ro.Write(model with { Syntax = InvoiceSyntax.UblCreditNote, TypeCode = "381" });
        Check(RoFactura.Standard(ro.ReadNative(credit)) == "CN","Romanian credit note");
        var cii = ro.FromModel(model with { Syntax = InvoiceSyntax.CrossIndustryInvoice },true);
        Check(RoFactura.Standard(ro.ReadNative(cii.Content!)) == "CII","Romanian CII D16B");
        foreach (var (field,value,code) in new[] { ("CustomizationID","unrelated","BR-RO-001"),
            ("ID","AB","BR-RO-010"),("CountrySubentity","RO-XX","BR-RO-110"),
            ("CountrySubentity","RO-B","BR-RO-100"),("PayableAmount","120","RO-TOTAL") })
        {
            var bad = ro.ReadNative(xml);
            bad.Descendants().First(e => e.Name.LocalName == field).Value = value;
            Check(ro.Validate(NationalXml.Serialize(bad)).Contains(code),code);
        }
        using var anaf = new ANAFClient(directory,handler:new SimulatedGovernment(xml));
        var index = await anaf.UploadAsync("synthetic","12345678",xml);
        var status = await anaf.StatusAsync("synthetic",index);
        Check(status == new FilingStatus("ok","456"),"ANAF upload and status");
        Check((await anaf.MessagesAsync("synthetic","12345678",7)).GetProperty("mesaje").GetArrayLength() == 0,"ANAF inbox");
        var zip = await anaf.DownloadAsync("synthetic",status.DownloadId!);
        using var archive = new ZipArchive(new MemoryStream(zip));
        using var stream = archive.Entries.Single().Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        Check(copy.ToArray().SequenceEqual(xml),"ANAF original bytes");
    }

    private static async Task Spain(string directory)
    {
        var es = new Facturae(directory);
        var model = Model(true);
        var xml = Exercise(directory,es,"spain",model);
        var changed = es.ReadNative(xml);
        changed.Descendants("InvoicesCount").Single().Value = "2";
        Check(es.Validate(NationalXml.Serialize(changed)).Contains("ES-BATCH-COUNT"),"Facturae batch count");
        Check(es.Convert("json",xml).Content == null && es.FromModel(model with { ProjectName = "loss" }).Content == null,"Facturae loss gate");
        var corrected = es.WithOptions(new(Correction:new("16","02",new(2026,11,1),new(2026,11,30))))
            .Write(model with { TypeCode = "384",ReferencedInvoiceId = "OLD1" });
        Check(es.Read(corrected).Document?.ReferencedInvoiceId == "OLD1","Facturae correction");
        var routed = es.WithOptions(new(new("DIR000001","DIR000002","DIR000003"))).Write(model);
        var signed = es.ReadNative(routed);
        signed.Root!.Add(SimulatedGovernment.PlaceholderSignature());
        var bytes = es.WriteNative(signed);
        using var face = new FACeClient(directory,new Uri("https://face.invalid/facturasspp2"),(body,_) =>
        {
            var message = NationalXml.Parse(body);
            message.Descendants().Single(e => e.Name.LocalName == "Header").Add(SimulatedGovernment.PlaceholderSignature());
            return Task.FromResult(NationalXml.Serialize(message));
        },new SimulatedGovernment(bytes));
        try { await face.SubmitAsync("test@example.invalid","test.xml",routed); throw new Exception("Unsigned submission accepted"); }
        catch (InvalidDataException) { Console.WriteLine("Passed FACe unsigned rejection"); }
        var result = await face.SubmitAsync("test@example.invalid","test.xsig",bytes);
        Check(result.Registration == "R01" && (await face.StatusAsync("R01")).ProcessingCode == "1200","FACe SOAP submission and status");
    }
}

internal sealed class SimulatedGovernment(byte[] expected) : HttpMessageHandler
{
    // Schema-shaped test data only. It has no cryptographic or legal validity.
    internal static XElement PlaceholderSignature()
    {
        XNamespace ds = "http://www.w3.org/2000/09/xmldsig#";
        XElement Method(string key) => new(ds+key,new XAttribute("Algorithm","urn:test"));
        return new XElement(ds+"Signature",new XElement(ds+"SignedInfo",Method("CanonicalizationMethod"),
            Method("SignatureMethod"),new XElement(ds+"Reference",Method("DigestMethod"),new XElement(ds+"DigestValue","AQ=="))),
            new XElement(ds+"SignatureValue","AQ=="));
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        static HttpResponseMessage Reply(byte[] data) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
        var uri = request.RequestUri!;
        if (uri.Host == "api.anaf.ro" && request.Headers.Authorization?.ToString() == "Bearer synthetic")
        {
            switch (uri.PathAndQuery)
            {
                case "/test/FCTEL/rest/upload?standard=UBL&cif=12345678":
                    var bytes = await request.Content!.ReadAsByteArrayAsync(ct);
                    if (request.Method != HttpMethod.Post || !expected.SequenceEqual(bytes)) throw new Exception("Wrong ANAF body");
                    return Reply("<header ExecutionStatus='0' index_incarcare='123'/>"u8.ToArray());
                case "/test/FCTEL/rest/stareMesaj?id_incarcare=123":
                    return Reply("<header stare='ok' id_descarcare='456'/>"u8.ToArray());
                case "/test/FCTEL/rest/listaMesajeFactura?zile=7&cif=12345678":
                    return Reply("{\"mesaje\":[]}"u8.ToArray());
                case "/test/FCTEL/rest/descarcare?id=456":
                    using (var buffer = new MemoryStream())
                    {
                        using (var archive = new ZipArchive(buffer,ZipArchiveMode.Create,true))
                        using (var stream = archive.CreateEntry("invoice.xml").Open()) stream.Write(expected);
                        return Reply(buffer.ToArray());
                    }
            }
        }
        if (uri.Host != "face.invalid") throw new Exception("Unexpected host");
        XNamespace soap = "http://schemas.xmlsoap.org/soap/envelope/";
        XNamespace service = "https://webservice.face.gob.es";
        var envelope = NationalXml.Parse(await request.Content!.ReadAsByteArrayAsync(ct));
        var method = envelope.Root!.Element(soap+"Body")!.Elements().Single();
        if (method.Name.Namespace != service || request.Headers.GetValues("SOAPAction").Single() !=
            $"\"{service}#{method.Name.LocalName}\"") throw new Exception("Invalid FACe action");
        if (method.Name.LocalName == "enviarFactura")
        {
            var encoded = method.Element("request")!.Element("factura")!.Element("factura")!.Value;
            if (!expected.SequenceEqual(Convert.FromBase64String(encoded))) throw new Exception("Invalid FACe bytes");
        }
        else if (method.Name.LocalName != "consultarFactura" || (string?)method.Element("numeroRegistro") != "R01")
            throw new Exception("Unexpected FACe operation");
        var result = new XElement("return",new XElement("resultado",new XElement("codigo","0"),new XElement("descripcion","OK")),
            new XElement("factura",new XElement("numeroRegistro","R01"),new XElement("tramitacion",new XElement("codigo","1200"))));
        return Reply(NationalXml.Serialize(new XDocument(new XElement(soap+"Envelope",new XElement(soap+"Body",
            new XElement(service+(method.Name.LocalName+"Response"),result))))));
    }
}
