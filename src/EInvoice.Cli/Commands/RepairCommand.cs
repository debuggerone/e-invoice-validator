using System.Text.Json;
using EInvoice.SDK;
using EInvoice.SDK.RuleUpdates;
using static CliOutput;
using static CliFiles;
using static IssuanceContext;

internal static class RepairCommand
{
    internal static async Task<int?> Run(string[] args)
    {
        if (args.Length == 8 && args[0] == "kosit" && args[3] == "-s" && args[5] == "-o")
        {
            var directory = Path.GetFullPath(args[6]);
            Directory.CreateDirectory(directory);
            var engine = new EInvoice.KoSIT.KositValidator(args[1], args[2], args[4], directory);
            try
            {
                var assessment = await engine.ValidateAsync(ReadInput(args[7], 8_000_000));
                var prefix = Path.Combine(directory, Path.GetFileNameWithoutExtension(args[7]) + "-report");
                await WriteOutputAsync(prefix + ".xml", assessment.Xml, privateFile: true, overwrite: false);
                await WriteOutputAsync(prefix + ".html", System.Text.Encoding.UTF8.GetBytes(assessment.Html), privateFile: true, overwrite: false);
                Console.WriteLine(JsonSerializer.Serialize(new { assessment.Scenario, assessment.Accepted }));
                return assessment.Accepted ? 0 : 1;
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or
                System.Xml.XmlException or OperationCanceledException or System.ComponentModel.Win32Exception)
            {
                Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "incomplete", error = ex.GetType().Name }));
                return 3;
            }
        }

        if (args.Length is 3 or 7 && args[0] == "repair")
        {
            if (CliSharedRules.ActivationConfigured()) throw new InvalidDataException("Use the activated HTTP service for repair.");
            var package = LoadOfflinePackage(args[1]);
            var sdk = new EInvoiceSdk(package.Registry);
            var module = new EInvoice.Repair.InvoiceRepair(package.Version, package.ManifestSha256,
                (bytes, _) => Task.FromResult(sdk.Validate(bytes, package.Version)));
            var apply = args.Length == 7;
            var result = await module.RunAsync(ReadInput(args[2], 8_000_000), apply ? args[5].Split(',') : [],
                apply ? args[3] : null, apply ? args[4] : null);
            Console.WriteLine(JsonSerializer.Serialize(new { result.Plan, result.Validation }));
            if (!apply) return 0;
            if (result.Xml == null) return result.Validation.Outcome == "incomplete" ? 3 : 2;
            await using var targetFile = File.Open(args[6], FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await targetFile.WriteAsync(result.Xml);
            return 0;
        }
        return null;
    }
}
