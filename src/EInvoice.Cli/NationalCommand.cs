// Offline document commands. No government submission is triggered by conversion.
using System.Text.Json;
using EInvoice.Countries.Austria;
using EInvoice.Countries.Denmark;
using EInvoice.SDK.Invoices;
using EInvoice.Countries.Switzerland;
using EInvoice.SDK;
using EInvoice.Validation;
using EInvoice.Countries.Italy;
using EInvoice.Countries.Spain;
using EInvoice.Countries.Romania;
using EInvoice.Countries.Hungary;
using EInvoice.Erp;

internal static class NationalCommand
{
    internal static async Task<int> Run(string[] args, Func<string,int,byte[]> read, Func<string,LoadedRulePackage> load)
    {
        if (args.Length < 4) return 64;
        try
        {
            var operation = args[2];
            var validation = operation == "validate";
            if (!validation && args.Length < 5) return 64;
            var options = args.Skip(validation ? 4 : 5).ToArray();
            if (options.Any(o => !o.StartsWith("--", StringComparison.Ordinal) || (!o.Contains('=') && o != "--allow-lossy"))) return 64;
            var parameters = options.Where(o => o.Contains('=')).Select(o => o[2..].Split('=',2)).ToDictionary(x => x[0],x => x[1]);
            var bytes = read(args[3],NationalXml.Limit);
            if (args[0] == "switzerland")
            {
                var response = SwissQr.Process(operation,bytes,key => parameters.GetValueOrDefault(key));
                if (validation) Console.WriteLine(System.Text.Encoding.UTF8.GetString(response.Content));
                else await File.WriteAllBytesAsync(args[4],response.Content);
                return 0;
            }
            if (args[0] == "oioubl")
            {
                if (operation != "from-json" || CliSharedRules.ActivationConfigured()) return 64;
                var package = load(args[1]);
                if (package.Standard != "oioubl" || package.Version != OioUbl.Rules)
                    throw new InvalidDataException("Expected the pinned OIOUBL package.");
                var sdk = new EInvoiceSdk(package.Registry);
                var (check,xml) = await OioUbl.IssueAsync(InvoiceJson.Read(bytes).Document,
                    parameters.GetValueOrDefault("sellerHouse",""),parameters.GetValueOrDefault("buyerHouse",""),
                    (document,_) => Task.FromResult(sdk.Validate(document,package.Version)));
                Console.Error.WriteLine(JsonSerializer.Serialize(new { check.Outcome,check.Issues }));
                if (xml == null) return check.Outcome == "rejected" ? 2 : 3;
                if (args[4] == "-") await Console.OpenStandardOutput().WriteAsync(xml);
                else await File.WriteAllBytesAsync(args[4],xml);
                return 0;
            }
            if (NationalOptions.Region(args[0]) is { } region)
            {
                if (CliSharedRules.ActivationConfigured())
                    throw new InvalidOperationException("Use the active validation host for managed rules.");
                var package = load(args[1]);
                if (package.Standard != "peppol" || package.Version != "3.1.0")
                    throw new InvalidDataException("A verified Peppol BIS Billing 3.1.0 package is required.");
                var sdk = new EInvoiceSdk(package.Registry);
                var (check,output) = await region.ExecuteAsync(operation,bytes,
                    (xml,_) => Task.FromResult(sdk.Validate(xml,package.Version)),options.Contains("--allow-lossy"));
                (validation ? Console.Out : Console.Error).WriteLine(JsonSerializer.Serialize(new { valid = check.IsValid, check.Outcome, check.Issues, losses = output?.Losses }));
                if (!check.IsValid) return check.Outcome == "rejected" ? 2 : 3;
                if (validation) return 0;
                if (output?.Content == null) return 2;
                if (args[4] == "-") await Console.OpenStandardOutput().WriteAsync(output.Content);
                else await File.WriteAllBytesAsync(args[4],output.Content);
                return 0;
            }
            NationalInvoice adapter = args[0] switch
            {
                "austria" => new EbInterface(args[1]),
                "italy" => new FatturaPa(args[1], version: parameters.GetValueOrDefault("version","1.2.3")),
                "hungary" => new OnlineSzamla(args[1]),
                "romania" => new RoFactura(args[1]),
                "spain" => new Facturae(args[1]),
                _ => throw new ArgumentException("Unknown country.")
            };

            if (validation)
            {
                var issues = adapter.Validate(bytes);
                Console.WriteLine(JsonSerializer.Serialize(new { valid = issues.Count == 0, issues }));
                return issues.Count == 0 ? 0 : 2;
            }
            if (operation is "from-json" or "from-xml")
                adapter = NationalOptions.Configure(adapter, key => parameters.GetValueOrDefault(key));
            var result = adapter.Convert(operation,bytes,options.Contains("--allow-lossy"));
            Console.WriteLine(JsonSerializer.Serialize(new { success = result.Content != null, result.Losses }));
            if (result.Content == null) return 2;
            await File.WriteAllBytesAsync(args[4],result.Content);
            return 0;
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or FormatException or OverflowException or
            InvalidOperationException or JsonException or System.Xml.XmlException)
        {
            Console.Error.WriteLine("Invalid national document or command parameters.");
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"National operation incomplete ({ex.GetType().Name}).");
            return 3;
        }
    }
}
