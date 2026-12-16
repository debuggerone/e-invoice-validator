// Offline document commands. No government submission is triggered by conversion.
using System.Text.Json;
using EInvoice.Countries.Italy;
using EInvoice.Countries.Spain;
using EInvoice.Countries.Romania;
using EInvoice.Countries.Hungary;
using EInvoice.Erp;

internal static class NationalCommand
{
    internal static async Task<int> Run(string[] args, Func<string,int,byte[]> read)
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
            NationalInvoice adapter = args[0] switch
            {
                "italy" => new FatturaPa(args[1], version: parameters.GetValueOrDefault("version","1.2.3")),
                "hungary" => new OnlineSzamla(args[1]),
                "romania" => new RoFactura(args[1]),
                "spain" => new Facturae(args[1]),
                _ => throw new ArgumentException("Unknown country.")
            };
            var bytes = read(args[3],NationalXml.Limit);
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
