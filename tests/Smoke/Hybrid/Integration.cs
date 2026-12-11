// Exercises hybrid PDF embedding, extraction and PDF/A checks using external tools.

using EInvoice.SDK.Hybrid;
using EInvoice.SDK;
using System.Globalization;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace SmokeCases.Hybrid;

internal static class Integration
{
    public static void RunLarge(string qpdf, string veraPdf, string iccPath, string invoicePath, string privateRoot)
    {
        var template = PdfA3TemplateGenerator.Create(File.ReadAllBytes(iccPath), "MINIMUM");
        var original = File.ReadAllBytes(invoicePath);
        var declarationEnd = System.Text.Encoding.UTF8.GetString(original.AsSpan(0, Math.Min(original.Length, 200))).IndexOf("?>", StringComparison.Ordinal);
        if (declarationEnd < 0) throw new InvalidDataException("Synthetic invoice XML declaration is missing.");
        var random = new byte[55_000_000];
        System.Security.Cryptography.RandomNumberGenerator.Fill(random);
        var padding = Convert.ToBase64String(random);
        var split = declarationEnd + 2;
        var invoice = new byte[original.Length + padding.Length + 7];
        original.AsSpan(0, split).CopyTo(invoice);
        System.Text.Encoding.ASCII.GetBytes("<!--", invoice.AsSpan(split));
        System.Text.Encoding.ASCII.GetBytes(padding, invoice.AsSpan(split + 4));
        System.Text.Encoding.ASCII.GetBytes("-->", invoice.AsSpan(split + 4 + padding.Length));
        original.AsSpan(split).CopyTo(invoice.AsSpan(split + padding.Length + 7));
        var limits = new HybridPdfLimits(100_000_000, 32, 100_000_000, 100_000_000)
        {
            MaxIndexBytes = 20_000_000,
            InvoiceXmlLimits = new InvoiceReadLimits(100_000_000, 100_000_000, 100_000_000, 100_000_000)
        };
        var timeout = TimeSpan.FromMinutes(8);
        var qpdfWork = Path.Combine(privateRoot, "large-qpdf");
        var pdf = new QpdfHybridWriter(qpdf, qpdfWork, timeout).Embed(template, invoice, "MINIMUM", limits);
        if (pdf.Length <= 50_000_000 || pdf.Length > limits.MaxPdfBytes)
            throw new InvalidDataException("Synthetic hybrid PDF did not cross the previous size limit.");
        var reader = new HybridInvoiceReader(new QpdfHybridBackend(qpdf, qpdfWork, timeout),
            new VeraPdfValidator(veraPdf, Path.Combine(privateRoot, "large-verapdf"), timeout, PdfA3Level.B, limits.MaxPdfBytes), limits);
        var result = reader.Read(pdf);
        if (!result.Succeeded || result.Xml is null || !invoice.AsSpan().SequenceEqual(result.Xml))
            throw new InvalidDataException("Large hybrid invoice extraction or PDF/A validation failed.");
    }

    public static void IssueFromBusinessData(string qpdf, string veraPdf, string iccPath, string fontPath, string rules, string invoicePath, string privateRoot)
    {
        var sdk = EInvoiceSdk.FromRulePackage(rules);
        var model = InvoiceXml.Read(File.ReadAllBytes(invoicePath));
        if (!model.Succeeded || model.Document is null)
            throw new InvalidDataException("Synthetic business input could not be read.");
        var comparisonInvoice = model.Document with
        {
            Id = "INV-1",
            Totals = new InvoiceTotals(null, null, null, null, null, null, null, null, 123.45m),
            Lines = [new InvoiceLine("L1", "Item", 2m, "C62", 50m, 100m, "S", 19m)],
            TaxSubtotals = [new InvoiceTaxSubtotal("S", 19m, 100m, 19m)]
        };
        var compared = HybridInvoiceComparer.CompareFields(comparisonInvoice, new Dictionary<string, IReadOnlyList<string>>
        {
            ["invoice.id"] = ["INV-1"],
            ["totals.payable"] = ["123.46"],
            ["seller.name"] = ["first", "second"],
            ["lines[0].net"] = ["99.00"],
            ["tax[0].amount"] = ["19.00"]
        });
        if (!compared.Fields.Any(field => field.Field == "invoice.id" && field.Status == HybridFieldComparisonStatus.Match) ||
            !compared.Fields.Any(field => field.Field == "totals.payable" && field.Status == HybridFieldComparisonStatus.Mismatch) ||
            compared.Fields.Any(field => field.Field == "seller.name" && field.Status != HybridFieldComparisonStatus.Inconclusive) ||
            !compared.Fields.Any(field => field.Field == "lines[0].net" && field.Status == HybridFieldComparisonStatus.Mismatch) ||
            !compared.Fields.Any(field => field.Field == "tax[0].amount" && field.Status == HybridFieldComparisonStatus.Match))
            throw new InvalidDataException("Hybrid field comparison did not preserve match, mismatch and ambiguity.");
        var labeledText = new HybridInvoiceTextExtractor(_ => "Rechnungsnummer: INV-1\nZahlbetrag: 123,46\nVerkäufer: A\nVerkäufer: B\nPosition L1 Nettobetrag: 99,00\nSteuer S 19% Betrag: 19,00", CultureInfo.GetCultureInfo("de-DE"));
        var extractedFields = labeledText.Extract([]);
        if (extractedFields["totals.payable"].Single() != "123.46" || extractedFields["seller.name"].Count != 2 ||
            HybridInvoiceComparer.CompareFields(comparisonInvoice, extractedFields).Fields.Single(field => field.Field == "totals.payable").Status != HybridFieldComparisonStatus.Mismatch ||
            HybridInvoiceComparer.CompareFields(comparisonInvoice, extractedFields).Fields.Single(field => field.Field == "lines[0].net").Status != HybridFieldComparisonStatus.Mismatch ||
            HybridInvoiceComparer.CompareFields(comparisonInvoice, extractedFields).Fields.Single(field => field.Field == "tax[0].amount").Status != HybridFieldComparisonStatus.Match)
            throw new InvalidDataException("Labeled text extraction did not preserve amounts or ambiguous candidates.");
        var qpdfWork = Path.Combine(privateRoot, "issue-qpdf");
        var verifier = new VeraPdfValidator(veraPdf, Path.Combine(privateRoot, "issue-verapdf"));
        var writer = new HybridInvoiceWriter(new QpdfHybridWriter(qpdf, qpdfWork),
            new QpdfHybridBackend(qpdf, qpdfWork), verifier, xml => sdk.Validate(xml, "2026-08-31"));
        var issuer = new InvoiceIssuer(sdk, new HybridInvoiceGenerator(writer));
        var reader = new HybridInvoiceReader(new QpdfHybridBackend(qpdf, qpdfWork), verifier);
        foreach (var typeCode in new[] { "380", "381" })
        foreach (var design in Enum.GetValues<HybridInvoiceDesign>())
        {
            var result = issuer.Issue(model.Document with { TypeCode = typeCode }, "2026-08-31", "XRECHNUNG",
                File.ReadAllBytes(iccPath), File.ReadAllBytes(fontPath), CultureInfo.GetCultureInfo("de-DE"), design);
            if (!result.Succeeded || result.Pdf is null || result.Xml is null)
                throw new InvalidDataException($"Invoice issuance failed ({typeCode}, {design}): " + string.Join("; ", result.Issues.Select(i => i.Rule + ": " + i.Message)));
            var read = reader.Read(result.Pdf);
            if (!read.Succeeded || read.Xml is null || !read.Xml.AsSpan().SequenceEqual(result.Xml))
                throw new InvalidDataException("Issued PDF did not contain the exact validated XML.");
            var pdfText = Environment.GetEnvironmentVariable("EINVOICE_PDFTOTEXT_PATH");
            if (!string.IsNullOrEmpty(pdfText))
            {
                var comparer = new HybridInvoiceComparer(reader,
                    new PdftotextInvoiceExtractor(pdfText, Path.Combine(privateRoot, "pdf-text"), CultureInfo.GetCultureInfo("de-DE")));
                var fields = comparer.Compare(result.Pdf);
                if (fields.Error is not null || !fields.Fields.Any(field => field.Field == "invoice.id" && field.Status == HybridFieldComparisonStatus.Match))
                    throw new InvalidDataException("Independent PDF text extraction did not recover the generated invoice number.");
            }
        }
        Console.WriteLine("Invoice and credit note calculated, validated and embedded using all PDF designs.");
    }

    // These are integration checks for external PDF engines and packaging. Official invoice
    // rule validation is a separate suite and is not simulated or claimed here.
    public static void Run(string qpdf, string veraPdf, string templatePath, string invoicePath, string privateRoot, string profile, bool generateTemplate = false)
    {
        var source = File.ReadAllBytes(templatePath);
        var template = generateTemplate ? PdfA3TemplateGenerator.Create(source, profile) : source;
        var invoice = File.ReadAllBytes(invoicePath);
        var invoiceModel = InvoiceXml.Read(invoice);
        if (!invoiceModel.Succeeded || invoiceModel.Document?.Syntax != InvoiceSyntax.CrossIndustryInvoice)
            throw new InvalidDataException("Integration XML is not readable CII.");
        var limits = new HybridPdfLimits();
        var qpdfWork = Path.Combine(privateRoot, "qpdf");
        var veraWork = Path.Combine(privateRoot, "verapdf");
        var embedding = new QpdfHybridWriter(qpdf, qpdfWork);
        byte[] output;
        try
        {
            output = embedding.Embed(template, invoice, profile, limits);
        }
        catch (QpdfExecutionException ex) when (generateTemplate && Environment.GetEnvironmentVariable("EINVOICE_SYNTHETIC_HYBRID_DIAGNOSTICS") == "1")
        {
            // Explicit opt-in is restricted to the generated CI fixture; do not
            // print qpdf output for operator-supplied invoices or templates.
            var diagnostic = System.Text.Encoding.UTF8.GetString(ex.Diagnostic);
            diagnostic = diagnostic.Replace(privateRoot, "[private-work-directory]", StringComparison.Ordinal);
            diagnostic = new string(diagnostic.Take(2048).Select(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t') ? '?' : c).ToArray());
            Console.Error.WriteLine($"Synthetic qpdf integration failure (exit {ex.ExitCode}): {diagnostic}");
            throw;
        }
        var level = (Environment.GetEnvironmentVariable("EINVOICE_HYBRID_PDFA_LEVEL") ?? "3b") switch
        {
            "3a" => PdfA3Level.A,
            "3b" => PdfA3Level.B,
            "3u" => PdfA3Level.U,
            _ => throw new ArgumentException("Unsupported PDF/A level.")
        };
        var jurisdiction = (Environment.GetEnvironmentVariable("EINVOICE_HYBRID_JURISDICTION") ?? "factur-x") switch
        {
            "factur-x" => HybridInvoiceJurisdiction.FacturX,
            "germany" => HybridInvoiceJurisdiction.Germany,
            _ => throw new ArgumentException("Unsupported jurisdiction.")
        };
        var reader = new HybridInvoiceReader(new QpdfHybridBackend(qpdf, qpdfWork), new VeraPdfValidator(veraPdf, veraWork, level: level), limits, jurisdiction);
        var extracted = reader.Read(output);
        if (!extracted.Succeeded || extracted.Xml is null || !invoice.AsSpan().SequenceEqual(extracted.Xml))
        {
            if (generateTemplate && Environment.GetEnvironmentVariable("EINVOICE_SYNTHETIC_HYBRID_DIAGNOSTICS") == "1")
            {
                Console.Error.WriteLine("Synthetic veraPDF adapter result: " + string.Join("; ", extracted.PdfA?.Diagnostics ?? Array.Empty<string>()));
                // The input is the synthetic CI fixture only. Retain the report under
                // the ignored project-local runtime directory for diagnosis.
                var pdfPath = Path.Combine(privateRoot, "synthetic-diagnostic.pdf");
                File.WriteAllBytes(pdfPath, output);
                var start = new System.Diagnostics.ProcessStartInfo(veraPdf) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (var arg in new[] { "--format", "xml", "--flavour", "3b", "--maxfailuresdisplayed", "1", pdfPath })
                    start.ArgumentList.Add(arg);
                using var process = System.Diagnostics.Process.Start(start) ?? throw new InvalidOperationException("Could not start synthetic veraPDF diagnosis.");
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(120000))
                {
                    process.Kill(true);
                    throw new TimeoutException("Synthetic veraPDF diagnosis timed out.");
                }
                var report = stdout.GetAwaiter().GetResult().Replace(privateRoot, "[private-work-directory]", StringComparison.Ordinal);
                var errors = stderr.GetAwaiter().GetResult().Replace(privateRoot, "[private-work-directory]", StringComparison.Ordinal);
                Console.Error.WriteLine($"Synthetic veraPDF exit {process.ExitCode}: {new string(report.Take(12000).ToArray())} {new string(errors.Take(2000).ToArray())}");
            }
            throw new InvalidDataException("Hybrid writer/reader or PDF/A validation failed: " + string.Join("; ", extracted.Issues.Select(i => i.Message)));
        }
        if (extracted.Metadata?.ConformanceLevel != profile)
            throw new InvalidDataException("Hybrid profile metadata did not round-trip.");
        Console.WriteLine("qpdf embedding, association, XMP, XML identity and independent veraPDF check passed.");
    }
}
