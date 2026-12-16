// Deterministic FA(3) tests plus an opt-in, TEST-only round trip using a fresh synthetic identity.
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using EInvoice.Countries.Poland;
using EInvoice.KSeF;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

var directory = args[0];
var fa = new Fa3(directory);
static void Check(bool value, string message)
{
    if (!value) throw new Exception(message);
    Console.WriteLine("Passed " + message);
}

static string SyntheticNip()
{
    while (true)
    {
        var nip = RandomNumberGenerator.GetInt32(100000000, 999999999).ToString() + RandomNumberGenerator.GetInt32(10);
        if (Fa3.IsNip(nip)) return nip;
    }
}

var seller = SyntheticNip();
var buyer = SyntheticNip();
var model = new InvoiceDocument
{
    Syntax = InvoiceSyntax.UblInvoice, TypeCode = "380", Id = "TEST-" + Guid.NewGuid().ToString("N"),
    IssueDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Europe/Warsaw").Date),
    CurrencyCode = "PLN",
    Seller = new InvoiceParty("Synthetic Seller", VatId: "PL" + seller, CountryCode: "PL", Street: "Testowa 1"),
    Buyer = new InvoiceParty("Synthetic Buyer", VatId: "PL" + buyer, CountryCode: "PL", Street: "Testowa 2"),
    Lines = [new InvoiceLine("1", "Test", 2, "C62", 50, 100, "S", 23, "VAT")],
    TaxSubtotals = [new InvoiceTaxSubtotal("S", 23, 100, 23, "VAT")],
    Totals = new InvoiceTotals(100, 100, 23, 123, null, null, null, null, 123)
};
var generated = fa.FromModel(model);
Check(generated.Succeeded, "strict generation " + string.Join(", ", generated.Losses));
var xml = generated.Content!;
var ns = (XNamespace)Fa3.Namespace;
if (args.Contains("--sandbox"))
{
#if MINISTRY_SIGNER
    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
    var ct = timeout.Token;
    using var client = new KsefClient(fa, KsefEnvironment.Test);
    using var key = RSA.Create(2048);
    var csr = new CertificateRequest($"2.5.4.10=Synthetic, 2.5.4.97=VATPL-{seller}, 2.5.4.3=Synthetic, 2.5.4.6=PL",
        key, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
    using var certificate = csr.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-61), DateTimeOffset.UtcNow.AddDays(1));
    var access = await client.AuthenticateWithSignatureAsync(seller,
        challenge => KSeF.Client.Api.Services.SignatureService.Sign(challenge, certificate), ct);
    Console.WriteLine("Passed TEST XAdES authentication");
    var sent = await client.SubmitAsync(access, xml, ct);
    if (!sent.Closed) await client.CloseAsync(access, sent.Session, ct);
    for (int attempt = 0; attempt < 30; attempt++)
    {
        await Task.Delay(TimeSpan.FromSeconds(5), ct);
        var status = await client.StatusAsync(access, sent.Session, sent.Invoice, ct);
        var code = status.GetProperty("status").GetProperty("code").GetInt32();
        Console.WriteLine($"TEST invoice status {code}");
        if (code is 100 or 150) continue;
        if (code != 200 && status.GetProperty("status").TryGetProperty("details", out var details))
            Console.WriteLine("Synthetic invoice diagnostics: " + details.GetRawText());
        Check(code == 200 && status.GetProperty("invoiceHash").GetString() == sent.Sha256, "accepted matching invoice");
        var number = status.GetProperty("ksefNumber").GetString()!;
        var downloaded = await client.DownloadAsync(access, number, ct);
        Check(xml.SequenceEqual(downloaded), "TEST byte-identical download");
        var upo = await client.UpoAsync(access, sent.Session, sent.Invoice, ct);
        Check(XDocument.Load(new MemoryStream(upo)).Descendants().Any(e => e.Value == number), "UPO identifies the submitted invoice");
        return;
    }
    throw new TimeoutException("Ministry processing did not finish in time.");
#else
    throw new InvalidOperationException("The pinned Ministry signing helper is required.");
#endif
}

Check(!xml.AsSpan().StartsWith(Encoding.UTF8.Preamble), "BOM-free UTF-8 invoice");
var altered = Directory.CreateDirectory(Path.Combine(directory, Guid.NewGuid().ToString("N")));
try
{
    foreach (var schema in Directory.GetFiles(directory, "*.xsd"))
        File.Copy(schema, Path.Combine(altered.FullName, Path.GetFileName(schema)));
    File.AppendAllText(Path.Combine(altered.FullName, "KodyKrajow_v10-0E.xsd"), " ");
    try
    {
        _ = new Fa3(altered.FullName);
        throw new Exception("Modified dependency accepted");
    }
    catch (InvalidDataException e) when (e.Message.Contains("KodyKrajow"))
    {
        Console.WriteLine("Passed rejection of a modified imported schema");
    }
}
finally { altered.Delete(true); }

var examples = Directory.GetFiles(Path.Combine(directory, "examples"), "*.xml");
Check(examples.Length == 26, "complete Ministry FA(3) example set");
foreach (var file in examples.Order())
{
    var input = File.ReadAllBytes(file);
    var doc = fa.Read(input);
    var findings = fa.Validate(input);
    // Example 1 declares PLN 2051.00 while the four components add up to PLN 2050.99.
    if (Path.GetFileName(file) == "01.xml")
    {
        Check(findings is [{ Code: "PL-GROSS" }], "Ministry example 1 gross discrepancy");
        continue;
    }
    Check(findings.Count == 0, "business rules " + Path.GetFileName(file));
    if (Path.GetFileName(file) == "04.xml")
        Check(fa.ToModel(input).Document!.Lines[1].Adjustments!.Single().Amount == 2000, "per-unit to line discount");
    Check(XNode.DeepEquals(doc.Root, fa.Read(fa.Write(doc)).Root), "native round trip " + Path.GetFileName(file));
}

var template = File.ReadAllText(Path.Combine(directory, "invoice-template-fa-3.xml"))
    .Replace("#nip#", seller).Replace("#invoice_number#", "123").Replace("1111111111", buyer);
var official = Encoding.UTF8.GetBytes(template);
var officialIssues = fa.Validate(official);
Check(officialIssues.Count == 0, "Ministry client template " + string.Join(", ", officialIssues));
Check(XNode.DeepEquals(fa.Read(official).Root, fa.Read(fa.Write(fa.Read(official))).Root), "native extension preservation");
Check(!fa.Export(official, InvoiceSyntax.UblInvoice, true).Succeeded, "reject unmodeled content");
Check(fa.Export(official, InvoiceSyntax.UblInvoice, true, true).Losses.Any(p => p.Contains("Stopka")), "explain omitted footer");
Check(!fa.FromModel(model with { ProjectName = "unmapped" }).Succeeded, "block project loss");
Check(fa.Import(InvoiceJson.Write(new("1", model)), true).Succeeded, "JSON v1 input");
Check(InvoiceJson.Read(fa.Export(xml, model.Syntax, true).Content!).Document.Id == model.Id, "JSON v1 output");
foreach (var syntax in new[] { InvoiceSyntax.UblInvoice, InvoiceSyntax.CrossIndustryInvoice })
{
    var exported = fa.Export(xml, syntax, false, true);
    var read = InvoiceXml.Read(exported.Content!);
    Check(read.Document?.Id == model.Id && read.Document.Totals?.TaxAmount == 23, syntax + " output");
    Check(fa.Import(exported.Content!, false, new(true)).Succeeded, syntax + " input");
}
foreach (var (field, value, code) in new[] { ("P_15", "124", "PL-GROSS"), ("P_14_1", "24", "PL-VAT"),
    ("P_13_1", "99", "PL-TAX-BASE"), ("NIP", "1234563219", "PL-NIP"), ("P_9A", "49", "PL-LINE-NET"),
    ("KodWaluty", "INVALID", "PL-XSD"), ("RodzajFaktury", "KOR", "PL-CORRECTION") })
{
    var changed = fa.Read(xml);
    changed.Descendants(ns + field).First().Value = value;
    Check(fa.Validate(Encoding.UTF8.GetBytes(changed.ToString())).Any(x => x.Code == code), code);
}
Check(fa.Validate("<!DOCTYPE x><x/>"u8.ToArray()).Count != 0, "reject DTD");
Check(fa.Validate("<Faktura/>"u8.ToArray()).Count != 0, "reject wrong namespace");
var duplicate = fa.Read(xml);
var row = duplicate.Descendants(ns + "FaWiersz").Single();
row.AddAfterSelf(new XElement(row));
Check(fa.Validate(Encoding.UTF8.GetBytes(duplicate.ToString())).Any(x => x.Code == "PL-LINE-ID"), "duplicate line in the same state");
var correction = fa.FromModel(model with { TypeCode = "384", ReferencedInvoiceDate = model.IssueDate,
    ReferencedInvoiceId = "OLD" }, new(true, true));
Check(correction.Succeeded, "outside-KSeF correction");
await Simulation.Exercise(fa, xml, seller);
File.WriteAllBytes(Path.Combine(directory, "generated.xml"), xml);
File.WriteAllBytes(Path.Combine(directory, "source.json"), InvoiceJson.Write(new("1", model)));
