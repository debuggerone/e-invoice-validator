// Runs isolated fuzz targets against invoice parsing and related security boundaries.

using System.Text;
using EInvoice.SDK.Invoices;
using EInvoice.SDK.Hybrid;
using EInvoice.Validation;
using Peppol.Client;
using SharpFuzz;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml;

var target = Environment.GetEnvironmentVariable("EINVOICE_FUZZ_TARGET") ?? throw new InvalidOperationException("Missing fuzz target");
var root = Environment.GetEnvironmentVariable("EINVOICE_FUZZ_ROOT") ?? throw new InvalidOperationException("Missing isolated rule root");
// Instrumented methods must not run before libFuzzer has initialized its
// shared coverage map. Create the trust policy only inside the input callback.
var trust = new Lazy<(X509Certificate2 Root, As4CertificateTrust Policy)>(() =>
{
    using var key = RSA.Create(2048);
    var request = new CertificateRequest("CN=fuzz-root", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
    var rootCertificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    try
    {
        return (rootCertificate, new As4CertificateTrust(new byte[32], new X509Certificate2Collection(rootCertificate), X509RevocationMode.NoCheck));
    }
    catch { rootCertificate.Dispose(); throw; }
});
void RunCase(byte[] input)
{
    switch (target)
    {
        case "xml-canary":
            if (InvoiceXml.Read(input).Succeeded)
                throw new Exception("External entity document accepted");
            break;
        case "xml-differential":
            if (input.Length < 2 || input[0] > 1)
                throw new InvalidDataException("Invalid differential fixture");
            var expected = input[0] == 1;
            var actual = InvoiceXml.Read(input[1..]).Succeeded;
            if (actual != expected)
                throw new InvalidDataException("XML parser differential on generated synthetic input");
            break;
        case "xml":
            var result = InvoiceXml.Read(input);
            if (result.Succeeded && result.Document is null)
                throw new InvalidDataException("Successful XML parse has no document");
            if (result.Succeeded)
            {
                using var source = new MemoryStream(input);
                using var parser = XmlReader.Create(source, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1_000_000 });
                while (parser.Read())
                {
                }
            }
            break;
        case "mime":
            try
            {
                var parts = As4MimeReader.Parse(input, "multipart/related; boundary=b");
                if (parts.SoapContentId == parts.AttachmentContentId)
                    throw new InvalidDataException("Duplicate content IDs accepted");
            }
            catch (InvalidDataException e) when (e.Message != "Duplicate content IDs accepted") { }
            catch (ArgumentException) { }
            break;
        case "manifest":
            try
            {
                var path = Encoding.UTF8.GetString(input);
                new RuleAssetManifest("v1", "https://example.org", "test", [new RuleAsset(path, new string('0', 64))]).Verify(root);
                throw new Exception("Untrusted asset unexpectedly accepted");
            }
            catch (InvalidDataException) { }
            catch (IOException) { }
            catch (ArgumentException) { }
            break;
        case "manifest-json":
            File.WriteAllBytes(Path.Combine(root, "manifest.json"), input);
            try
            {
                _ = PortableRulePackage.Load(root);
            }
            catch (System.Text.Json.JsonException) { }
            catch (InvalidDataException) { }
            catch (IOException) { }
            catch (ArgumentException) { }
            break;
        case "pdf":
            var reader = new HybridInvoiceReader(new QpdfHybridBackend("/usr/bin/qpdf", root, TimeSpan.FromSeconds(2)), new RejectValidator(), new HybridPdfLimits(MaxPdfBytes: 65536));
            if (reader.Read(input).Succeeded)
                throw new Exception("PDF accepted without independent validation");
            break;
        case "trust":
            try
            {
                using var certificate = X509CertificateLoader.LoadCertificate(input);
                trust.Value.Policy.Validate(certificate);
                throw new Exception("Certificate accepted without matching pinned public key");
            }
            catch (CryptographicException) { }
            break;
        default:
            throw new InvalidOperationException("Unknown fuzz target");
    }
}
try
{
    if (args.Length > 0 && args[0] == "--replay")
    {
        foreach (var path in args.Skip(1))
            RunCase(File.ReadAllBytes(path));
        Console.WriteLine($"Replayed {args.Length - 1} {target} fixtures");
    }
    else
        Fuzzer.LibFuzzer.Run(input => RunCase(input.ToArray()));
}
finally { if (trust.IsValueCreated) trust.Value.Root.Dispose(); }

sealed class RejectValidator : IPdfAValidator
{
    public PdfAValidationResult Validate(byte[] pdf) => throw new InvalidDataException("Synthetic validator");
}
