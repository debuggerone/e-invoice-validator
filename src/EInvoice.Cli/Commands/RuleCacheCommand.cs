using System.Text.Json;
using EInvoice.SDK;
using EInvoice.SDK.Provisioning;
using EInvoice.SDK.Persistence;
using EInvoice.SDK.RuleUpdates;
using EInvoice.Validation;
using static CliOutput;
using static CliFiles;

internal static class RuleCacheCommand
{
    internal static async Task<int?> Run(string[] args,
        Func<string, LoadedRulePackage> load, Func<string, Func<string, LoadedRulePackage>, RuleCache> openCache)
    {
        if (args.Length >= 2 && (args[0] is "setup" or "update" or "rollback" ||
            (args[0] is "doctor" or "validate" && File.Exists(Path.Combine(args[1], "rules.lock.json")))))
        {
            if (CliSharedRules.ActivationConfigured())
                throw new InvalidDataException("Use signed activation commands for managed installations.");
            var cache = openCache(args[1], load);
            try
            {
                if (args.Length >= 5 && args[0] is "setup" or "update")
                    Console.WriteLine(JsonSerializer.Serialize(await cache.InstallAsync(args[2], args[3], args[4..], args[0] == "update")));
                else if (args.Length == 2 && args[0] == "rollback")
                    Console.WriteLine(JsonSerializer.Serialize(cache.Rollback()));
                else if (args.Length == 2 && args[0] == "doctor")
                    Console.WriteLine(JsonSerializer.Serialize(cache.Current().Select(x => new
                    {
                        x.Package.Standard, x.Package.Version, x.Package.ManifestSha256,
                        profiles = new EInvoiceSdk(x.Package.Registry).AvailableProfileRegistrations
                    })));
                else if (args[0] == "validate" && (args.Length == 3 || (args.Length == 4 && args[3].StartsWith("--version=", StringComparison.Ordinal))))
                {
                    var bytes = ReadInput(args[2]);
                    var package = cache.Resolve(bytes, args.Length == 4 ? args[3][10..] : null).Package;
                    var result = new EInvoiceSdk(package.Registry).Validate(bytes, package.Version);
                    Console.WriteLine(JsonSerializer.Serialize(new { package.Version, package.ManifestSha256,
                        outcome = result.Outcome, result.Issues, guidance = DiagnosticGuidance.Report(result, "en") }));
                    return ValidationExit(result);
                }
                else return Usage();
                return 0;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidDataException or IOException)
            {
                Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "incomplete", error = ex.GetType().Name,
                    reason = ex is InvalidDataException ? ex.Message : "Check the pinned bundle, installation directory and licensed assets." }));
                return 3;
            }
        }
        return null;
    }
}
