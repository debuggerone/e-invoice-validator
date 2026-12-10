// Exercises mutated XML and PDF inputs against parser and validation invariants.

using System.Security.Cryptography;
using EInvoice.SDK.Hybrid;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace SmokeCases.Adversarial;

internal static class Cases
{
    internal static void Run()
    {
        // Fixed seed and bounded iteration count make failures reproducible.
        var random = new Random(880112);
        var root = Path.Combine(AppContext.BaseDirectory, "var", "adversarial-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes("synthetic rule");
            File.WriteAllBytes(Path.Combine(root, "rule.xsl"), bytes);
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            var backend = new UnreachableBackend();
            var pdfValidator = new UnreachableValidator();
            var reader = new HybridInvoiceReader(backend, pdfValidator, new HybridPdfLimits(MaxPdfBytes: 32));
            var baseline = SmokeCases.Documents.Cases.UblInvoice;
            const string report = "<report><jobs><job><validationReport profileName=\"PDF/A-3b validation profile\" isCompliant=\"true\"/></job></jobs><batchSummary totalJobs=\"1\" failedToParse=\"0\" encrypted=\"0\" outOfMemory=\"0\" veraExceptions=\"0\"><validationReports compliant=\"1\" nonCompliant=\"0\" failedJobs=\"0\">1</validationReports></batchSummary></report>";
            if (!VeraPdfValidator.ParseReport(report).IsConformant)
                throw new Exception("PDF report seed invalid");
            for (var i = 0; i < 128; i++)
            {
                var name = "x" + random.Next().ToString("x");
                var xml = System.Text.Encoding.UTF8.GetBytes($"<!DOCTYPE Invoice [<!ENTITY x SYSTEM 'file:///{name}'>]><Invoice>&x;</Invoice>");
                if (InvoiceXml.Read(xml).Succeeded)
                    throw new Exception($"DTD accepted at iteration {i}");
                // XML comments are semantically inert: the parsed invoice identity must survive.
                var commented = System.Text.Encoding.UTF8.GetBytes("<!-- " + name + " -->" + baseline);
                var invoice = InvoiceXml.Read(commented);
                if (!invoice.Succeeded || invoice.Document?.Id != "INV-1")
                    throw new Exception($"XML comment property failed at iteration {i}");
                // Exercise arbitrary bounded byte mutations too; success must have a document.
                var mutated = System.Text.Encoding.UTF8.GetBytes(baseline);
                mutated[random.Next(mutated.Length)] ^= (byte)(1 << random.Next(8));
                var mutatedResult = InvoiceXml.Read(mutated);
                if (mutatedResult.Succeeded && mutatedResult.Document is null)
                    throw new Exception($"XML result invariant failed at iteration {i}");
                var cut = random.Next(report.Length);
                if (VeraPdfValidator.ParseReport(report[..cut]).IsConformant)
                    throw new Exception($"Truncated PDF report accepted at iteration {i}");
                var pdf = new byte[33 + random.Next(64)];
                random.NextBytes(pdf);
                if (reader.Read(pdf).Succeeded || backend.Called || pdfValidator.Called)
                    throw new Exception($"Oversized PDF reached a backend at iteration {i}");
                var asset = new RuleAsset("../" + name + "/rule.xsl", hash);
                var manifest = new RuleAssetManifest("v1", "https://example.org", "test", [asset]);
                try
                {
                    manifest.Verify(root);
                    throw new Exception($"Traversal accepted at iteration {i}");
                }
                catch (InvalidDataException) { }
            }
            Console.WriteLine("Adversarial seed 880112: 128 iterations passed.");
        }
        finally { Directory.Delete(root, true); }
    }

    private sealed class UnreachableBackend : IHybridPdfBackend
    {
        public bool Called
        {
            get; private set;
        }
        public HybridPdfContents Read(byte[] pdf, HybridPdfLimits limits)
        {
            Called = true;
            throw new InvalidDataException();
        }
    }
    private sealed class UnreachableValidator : IPdfAValidator
    {
        public bool Called
        {
            get; private set;
        }
        public PdfAValidationResult Validate(byte[] pdf)
        {
            Called = true;
            throw new InvalidDataException();
        }
    }
}
