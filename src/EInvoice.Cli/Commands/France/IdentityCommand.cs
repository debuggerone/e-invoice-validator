using System.Text.Json;
using EInvoice.SDK.RuleUpdates;
using EInvoice.SDK.France;
using static CliFiles;

internal static class IdentityCommand
{
    internal static int? Run(string[] args)
    {
        if (args.Length == 2 && args[0] == "france-invoice-1.5-identity-key")
        {
            var identity = FrenchInvoiceContext15.ReadIdentity(ReadInput(args[1]));
            Console.WriteLine(JsonSerializer.Serialize(new { scope = "duplicate-lookup-identity-only", identity }));
            return identity is null ? 3 : 0;
        }
        if (args.Length == 2 && args[0] == "france-invoice-1.5-extensions")
        {
            var extensions = French15ExtendedReader.Read(ReadInput(args[1]));
            Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-french-extensions-only", extensions }));
            return 0;
        }
        return null;
    }
}
