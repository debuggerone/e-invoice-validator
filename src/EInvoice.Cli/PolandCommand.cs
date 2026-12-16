// Polish invoice commands use the same schema and conversion policy as the HTTP adapter.
using System.Text.Json;
using EInvoice.Countries.Poland;
using EInvoice.KSeF;

internal static class PolandCommand
{
    internal static async Task<int> Run(string[] args, Func<string, int, byte[]> read)
    {
        if (args.Length < 4) return 64;
        try
        {
            var schema = new Fa3(args[1]);
            var command = args[2];
            if (command == "validate" && args.Length == 4)
            {
                var issues = schema.Validate(read(args[3], Fa3.MaximumBytes));
                Console.WriteLine(JsonSerializer.Serialize(new { valid = issues.Count == 0, issues }));
                return issues.Count == 0 ? 0 : 2;
            }
            if (command is "send" or "inbox" or "status" or "download" or "upo" or "list")
            {
                if (args.Length < 5 || command == "send" && args.Length != 5) return 64;
                var bytes = await PolandOperations.ExchangeAsync(schema, command, command == "send" ? [] : args[3..^1],
                    command == "send" ? read(args[3], Fa3.MaximumBytes) : null, CancellationToken.None);
                await File.WriteAllBytesAsync(args[^1], bytes);
                return 0;
            }
            if (args.Length < 5 || args.Skip(5).Any(x => x is not ("--allow-lossy" or "--outside-ksef") &&
                !x.StartsWith("--original-ksef=", StringComparison.Ordinal))) return 64;
            var options = new Fa3Options(args.Contains("--allow-lossy"), args.Contains("--outside-ksef"),
                args.Skip(5).SingleOrDefault(x => x.StartsWith("--original-ksef=", StringComparison.Ordinal))?["--original-ksef=".Length..]);
            var result = PolandOperations.Convert(schema, command, read(args[3], Fa3.MaximumBytes), options);
            Console.WriteLine(JsonSerializer.Serialize(new { result.Succeeded, result.Losses }));
            if (result.Content == null) return 2;
            await File.WriteAllBytesAsync(args[4], result.Content);
            return 0;
        }
        catch (SubmissionException ex)
        {
            Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "reconcile", ex.Session, ex.Sha256 }));
            return 3;
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or JsonException or System.Xml.XmlException or FormatException)
        {
            Console.Error.WriteLine("Invalid Polish invoice or command input.");
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Poland operation incomplete ({ex.GetType().Name}).");
            return 3;
        }
    }
}
