using System.Text.Json;
using System.Text.Json.Serialization;
using EInvoice.SDK.Edifact;
using EInvoice.SDK.RuleUpdates;
using EInvoice.Validation;
using static CliOutput;
using static CliFiles;

internal static class EdifactCommand
{
    internal static async Task<int?> Run(string[] args)
    {
        if (args.Length == 2 && args[0] == "edifact-eancom-check")
        {
            var data = ReadInput(args[1]);
            var raw = EdifactRaw.Read(data);
            var result = raw.Message?.MessageType == "ORDERS" ? EdifactOrders.ValidateEancom(data) : EdifactInvoic.ValidateEancom(data);
            Console.WriteLine(JsonSerializer.Serialize(result));
            return result.SubsetMatches ? 3 : 2;
        }
        if (args.Length >= 4 && args[0] == "edifact-directory-check")
        {
            if (!Enum.TryParse<EdifactDirectory>(args[1], true, out var directory) || directory is not (EdifactDirectory.D96A or EdifactDirectory.D22A)) return Usage();
            if ((args.Length - 4) % 3 != 0 || (args.Length - 4) / 3 > 256) return Usage();
            var external = new List<EdifactExternalCodeList>();
            for (var i = 4; i < args.Length; i += 3)
            {
                if (args[i] != "--external") return Usage();
                external.Add(EdifactExternalCodeList.Load(args[i + 1], args[i + 2]));
            }
            var rules = EdifactDirectoryRules.Load(args[2], directory);
            var result = rules.Validate(ReadInput(args[3]), external);
            Console.WriteLine(JsonSerializer.Serialize(result));
            return result.Issues.Any(x => x.Severity == "error") ? 2 : result.Complete ? 0 : 3;
        }
        if (args.Length == 3 && args[0] == "edifact-read" && args[1] is "invoice" or "order" or "raw")
        {
            var bytes = ReadInput(args[2]);
            if (args[1] == "invoice")
            {
                var result = EdifactInvoic.Read(bytes);
                Console.WriteLine(JsonSerializer.Serialize(result));
                return result.Succeeded ? 0 : 2;
            }
            if (args[1] == "order")
            {
                var orderResult = EdifactOrders.Read(bytes);
                Console.WriteLine(JsonSerializer.Serialize(orderResult));
                return orderResult.Succeeded ? 0 : 2;
            }
            var raw = EdifactRaw.Read(bytes);
            Console.WriteLine(JsonSerializer.Serialize(raw));
            return raw.Succeeded ? 0 : 2;
        }
        if (args.Length == 4 && args[0] == "edifact-write" && args[1] is "invoice" or "order" or "raw")
        {
            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter<EdifactDirectory>());
            var request = ReadInput(args[2]);
            EdifactWriteResult result;
            if (args[1] == "invoice")
            {
                var invoice = JsonSerializer.Deserialize<EdifactInvoiceWriteRequest>(request, options) ?? throw new InvalidDataException("Missing invoice request.");
                result = EdifactInvoic.Write(invoice.Document, invoice.Envelope, invoice.AllowLossy);
            }
            else if (args[1] == "order")
            {
                var order = JsonSerializer.Deserialize<EdifactOrderWriteRequest>(request, options) ?? throw new InvalidDataException("Missing order request.");
                result = EdifactOrders.Write(order.Order, order.Envelope, order.AllowLossy);
            }
            else result = EdifactRaw.Write(JsonSerializer.Deserialize<EdifactMessage>(request, options) ?? throw new InvalidDataException("Missing interchange."));
            if (!result.Succeeded) { Console.Error.WriteLine(JsonSerializer.Serialize(new { result.Losses, result.MissingFields, result.Issues })); return 2; }
            await WriteOutputAsync(args[3], result.Data!);
            Console.WriteLine(JsonSerializer.Serialize(new { result.Losses, result.MissingFields, result.Issues }));
            return 0;
        }
        if (args.Length is 4 or 5 && args[0] == "edifact-from-xml")
        {
            if (args.Length == 5 && args[4] != "--allow-lossy") return Usage();
            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter<EdifactDirectory>());
            var envelope = JsonSerializer.Deserialize<EdifactEnvelope>(ReadInput(args[2]), options) ?? throw new InvalidDataException("Missing envelope.");
            var result = EdifactConversion.FromXml(ReadInput(args[1]), envelope, args.Length == 5);
            if (!result.Succeeded) { Console.Error.WriteLine(JsonSerializer.Serialize(new { result.Losses, result.MissingFields, result.Issues })); return 2; }
            await WriteOutputAsync(args[3], result.Data!);
            Console.WriteLine(JsonSerializer.Serialize(new { result.Losses, result.MissingFields, result.Issues }));
            return 0;
        }
        if (args.Length is 4 or 5 && args[0] == "edifact-to-xml")
        {
            if (!Enum.TryParse<InvoiceSyntax>(args[1], true, out var target) || target is not (InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote or InvoiceSyntax.CrossIndustryInvoice) || (args.Length == 5 && args[4] != "--allow-lossy")) return Usage();
            var result = EdifactConversion.ToXml(ReadInput(args[2]), target, args.Length == 5);
            if (!result.Succeeded) { Console.Error.WriteLine(JsonSerializer.Serialize(new { result.Losses, result.Issues })); return 2; }
            await WriteOutputAsync(args[3], result.Xml!);
            Console.WriteLine(JsonSerializer.Serialize(new { result.Losses, result.Issues }));
            return 0;
        }
        return null;
    }
}
