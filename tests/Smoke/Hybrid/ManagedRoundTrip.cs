using EInvoice.SDK.Hybrid;
using EInvoice.Validation;
using System.Text;

namespace SmokeCases.Hybrid;

internal static class ManagedRoundTrip
{
    internal static void Run(string icc, string invoice, string output)
    {
        var tools = new[] { "qpdf", "java", "verapdf", "gs", "pdftotext" };
        if (Environment.GetEnvironmentVariable("PATH")!.Split(Path.PathSeparator)
            .Any(dir => tools.Any(tool => File.Exists(Path.Combine(dir, tool)))))
            throw new Exception("Clean runtime required.");
        try
        {
            using var child = System.Diagnostics.Process.Start("/bin/true");
            throw new Exception("Process creation must be disabled.");
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1) { }

        var xml = File.ReadAllBytes(invoice);
        var source = PdfA3TemplateGenerator.Create(File.ReadAllBytes(icc), "MINIMUM");
        var backend = new ManagedHybridPdf();
        var limits = new HybridPdfLimits();
        var embedded = backend.Embed(source, xml, "MINIMUM", limits);
        var contents = backend.Read(embedded, limits);
        var attachment = contents.Attachments.Single();
        if (!xml.SequenceEqual(attachment.Content) || attachment.Relationship != "Data" ||
            contents.Metadata != new HybridPdfMetadata("factur-x.xml", "MINIMUM", "1.0", "INVOICE"))
            throw new Exception("Attachment round trip failed.");

        var bind = PdfTools.Bind(xml, new Result([], true));
        var changed = xml.ToArray();
        changed[0] ^= 1;
        if (bind(changed).IsValid || !bind(xml).IsValid) throw new Exception("Validation result reused for changed bytes.");

        var unavailable = new InProcessPdfAValidator();
        var read = new HybridInvoiceReader(backend, unavailable).Read(embedded);
        if (read.Succeeded || read.PdfA is not { Complete: false, IsConformant: false, Diagnostics.Count: > 0 })
            throw new Exception("Missing PDF/A verifier was not reported.");
        foreach (var validator in new[] { unavailable, new InProcessPdfAValidator(_ => false),
            new InProcessPdfAValidator(_ => throw new InvalidDataException()) })
        {
            var writer = new HybridInvoiceWriter(backend, backend, validator, bind);
            if (writer.Write(source, xml, "MINIMUM").Pdf != null)
                throw new Exception("Failed validation returned an artifact.");
        }

        Reject(() => backend.Embed(embedded, xml, "MINIMUM", limits));
        // Preserve the xref offsets while introducing a second association with the same invoice.
        const string association = "/AF [8 0 R] /Names << /EmbeddedFiles << /Names [";
        var duplicate = "/AF[8 0 R 8 0 R]/Names<</EmbeddedFiles<</Names[";
        Reject(() => backend.Read(Replace(embedded, association, duplicate.PadRight(association.Length)), limits));
        Reject(() => backend.Read(Replace(embedded, "fx:DocumentType", "fx:DocumentTypX"), limits));
        Reject(() => backend.Read(embedded, limits with { MaxAttachmentBytes = xml.Length - 1 }));
        Reject(() => backend.Read(embedded, limits with { MaxTotalAttachmentBytes = xml.Length - 1 }));
        Reject(() => backend.Read(embedded, limits with { MaxAttachments = 0 }));
        Reject(() => backend.Read(embedded, limits with { MaxIndexBytes = 1 }));
        Reject(() => backend.Read(embedded, limits with { MaxPdfBytes = embedded.Length - 1 }));
        File.WriteAllBytes(output, embedded);
    }

    private static byte[] Replace(byte[] input, string original, string replacement)
    {
        var copy = input.ToArray();
        int at = copy.AsSpan().IndexOf(Encoding.ASCII.GetBytes(original));
        if (at < 0 || original.Length != replacement.Length) throw new Exception("Missing test marker.");
        Encoding.ASCII.GetBytes(replacement).CopyTo(copy, at);
        return copy;
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new Exception("Invalid hybrid input accepted.");
    }

    internal static void Verify(string qpdf, string vera, string work, string path, string xml)
    {
        var verifier = new VeraPdfValidator(vera, Path.Combine(work, "managed-vera"));
        var reader = new HybridInvoiceReader(new QpdfHybridBackend(qpdf, Path.Combine(work, "managed-qpdf")), verifier);
        var result = reader.Read(File.ReadAllBytes(path));
        if (!result.Succeeded || !File.ReadAllBytes(xml).SequenceEqual(result.Xml!))
            throw new Exception("Independent PDF/A or XML check failed. " + string.Join(", ", result.Issues) +
                string.Join(", ", result.PdfA?.Diagnostics ?? []));
    }
}
