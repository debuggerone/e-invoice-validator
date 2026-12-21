using System.Text.Json;
using EInvoice.SDK.Invoices;
using EInvoice.SDK.Hybrid;
using EInvoice.SDK.Persistence;
using EInvoice.Validation;
using static CliOutput;
using static CliFiles;
using static IssuanceContext;
using static PresentationOptions;

internal static class IssueCommand
{
    internal static async Task<int?> Run(string[] args)
    {
        if ((args.Length == 5 && args[0] == "issue-xml") || (args.Length is >= 11 and <= 13 && args[0] == "issue-pdf") ||
            (args.Length == 13 && args[0] == "issue-existing-pdf") || (args.Length == 10 && args[0] == "embed-pdf"))
        {
            var json = args[3] == "-" ? await ReadStandardInputAsync(InvoiceJson.MaximumBytes) : ReadInput(args[3], InvoiceJson.MaximumBytes);
            byte[]? sourcePdf = args[0] is "issue-existing-pdf" or "embed-pdf" ? ReadInput(args[4]) : null;
            byte[]? icc = args[0] == "issue-pdf" ? ReadInput(args[6]) : args[0] == "issue-existing-pdf" ? ReadInput(args[7]) : null;
            byte[]? font = args[0] == "issue-pdf" ? ReadInput(args[7]) : null;
            var outputPath = args[0] is "issue-existing-pdf" or "embed-pdf" ? args[5] : args[4];
            var outputIndex = args[0] is "issue-existing-pdf" or "embed-pdf" ? 5 : 4;
            var assets = new[] { sourcePdf, icc, font }.OfType<byte[]>().ToArray();
            var shared = CliIdempotency.SharedEnabled();
            var activated = CliSharedRules.ActivationConfigured();
            if (activated && !shared && Environment.GetEnvironmentVariable("EINVOICE_IDEMPOTENCY_KEY") is not null)
                throw new InvalidOperationException("Activated issuance with an idempotency key requires shared-v1 mode.");
            var context = shared || activated ? CliSharedContext(args[1], args[2]) : null;
            byte[] fingerprint;
            if (!shared) fingerprint = CliIdempotency.Fingerprint(args, outputIndex, json, assets);
            else if (args[0] == "issue-xml") fingerprint = SharedIssuanceIdempotency.Fingerprint(context!, "issue-xml", [], json);
            else if (args[0] == "issue-pdf")
            {
                var selection = CliPresentation(args);
                fingerprint = SharedIssuanceIdempotency.Fingerprint(context!, "issue-pdf", [args[5], selection.Culture.Name, selection.Design.ToString()], json, icc!, font!);
            }
            else
            {
                if (sourcePdf is null || sourcePdf.Length is 0 or > 20_000_000) throw new InvalidDataException("Shared PDF input exceeds the HTTP envelope limit.");
                fingerprint = args[0] == "issue-existing-pdf"
                    ? SharedIssuanceIdempotency.Fingerprint(context!, "issue-existing-pdf", [args[6], "convert"], json, sourcePdf, icc!)
                    : SharedIssuanceIdempotency.Fingerprint(context!, "issue-existing-pdf", [args[6], "template"], json, sourcePdf);
            }
            var issued = await CliIdempotency.ExecuteAsync(fingerprint, async () =>
            {
                var worker = ValidationWorker();
                if (string.IsNullOrWhiteSpace(worker) || !Path.IsPathFullyQualified(worker) || !File.Exists(worker))
                    throw new InvalidDataException("EINVOICE_VALIDATION_WORKER must identify an available absolute worker executable.");
                var xml = InvoiceJson.PrepareXml(InvoiceJson.Read(json));
                var result = await CliValidateIssuanceAsync(worker, args[1], args[2], xml, context);
                if (!result.IsValid)
                {
                    return new CliIssueArtifact(null, JsonSerializer.Serialize(new { outcome = result.Outcome, result.Complete, result.Issues }), ValidationExit(result));
                }
                byte[] output = xml;
                if (args[0] == "issue-pdf")
                {
                    var presentation = CliPresentation(args);
                    var writer = PdfTools.Generated(args).Writer(xml, result);
                    var generated = InvoiceIssuer.IssueValidated(xml, result, new HybridInvoiceGenerator(writer), args[5], icc!, font!,
                        presentation.Culture, presentation.Design);
                    if (!generated.Succeeded)
                    {
                        return new CliIssueArtifact(null, JsonSerializer.Serialize(new { outcome = "incomplete", generated.Issues }), 3);
                    }
                    output = generated.Pdf!;
                }
                if (args[0] == "issue-existing-pdf")
                {
                    var tools = PdfTools.Existing(args);
                    var (converter, writer) = tools.ExistingWriter(xml, result, icc!);
                    var generated = new ExistingPdfHybridIssuer(converter, writer).Issue(sourcePdf!, xml, args[6]);
                    if (!generated.Succeeded)
                    {
                        return new CliIssueArtifact(null, JsonSerializer.Serialize(new { outcome = "incomplete", generated.Issues }), 3);
                    }
                    output = generated.Pdf!;
                }
                if (args[0] == "embed-pdf")
                {
                    var writer = PdfTools.Embedded(args).Writer(xml, result);
                    var embedded = writer.Write(sourcePdf!, xml, args[6]);
                    if (!embedded.Succeeded)
                    {
                        return new CliIssueArtifact(null, JsonSerializer.Serialize(new { outcome = "incomplete", embedded.Issues }), 3);
                    }
                    output = embedded.Pdf!;
                }
                return new CliIssueArtifact(output, JsonSerializer.Serialize(new { outcome = result.Outcome, result.Complete, result.Issues }), 0);
            }, shared: shared, checkContext: shared ? () =>
            {
                if (CliSharedContext(args[1], args[2]) != context) throw new InvalidOperationException("Shared validation context changed.");
            } : null);
            if (activated && !shared && CliSharedContext(args[1], args[2]) != context)
                throw new InvalidOperationException("The active validation authorization changed.");
            if (issued.Output is not null)
            {
                if (outputPath == "-") await Console.OpenStandardOutput().WriteAsync(issued.Output);
                else await WriteOutputAsync(outputPath, issued.Output);
            }
            Console.Error.WriteLine(issued.Diagnostic);
            return issued.ExitCode;
        }
        return null;
    }
}
