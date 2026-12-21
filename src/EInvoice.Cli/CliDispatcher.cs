using EInvoice.SDK.Provisioning;
using static CliOutput;
using static CliFiles;
using static IssuanceContext;

internal sealed class CliDispatcher(string[] arguments)
{
    internal string[] Arguments { get; private set; } = arguments;

    internal async Task<int> Run()
    {
        var args = Arguments;
        if (args.Length > 0 && CountryCommand.IsNational(args[0])) return await NationalCommand.Run(args, ReadInput, LoadOfflinePackage);
        if (args.Length > 0 && args[0] == "poland") return await PolandCommand.Run(args, ReadInput);
        if (args.Length > 0 && args[0] == "offline") args = Arguments = CliOffline.Resolve(args, LoadOfflinePackage);
        if (args.Length == 1 && (args[0] == "--help" || args[0] == "-h"))
            return Usage(0);
        if (args.Length > 0 && args[0] == "countries") return CountryCommand.Run(args);

        return await RuleCacheCommand.Run(args, LoadOfflinePackage, static (path, load) => new RuleCache(path, load)) ??
            InstallationCommand.Run(args) ??
            await DocumentPresentationCommand.Run(args) ??
            await BatchIssueCommand.Run(args) ??
            await IssueCommand.Run(args) ??
            IdentityCommand.Run(args) ??
            HistoricalCdarCommand.Run(args) ??
            await ReportingPackageCommand.Run(args) ??
            TransactionCommand.Run(args) ??
            ReportMappingCommand.Run(args) ??
            InvoiceCommand.Run(args) ??
            CdarCommand.Run(args) ??
            InvoiceViewCommand.Run(args) ??
            RuleStateCommand.Run(args) ??
            await EdifactCommand.Run(args) ??
            await ConversionCommand.Run(args) ??
            await RuleSignatureCommand.Run(args) ??
            await RepairCommand.Run(args) ??
            await ComparisonCommand.Run(args) ??
            ValidationCommand.Run(args) ??
            (IsIssuanceCommand(args) ? IssuanceUsage() : Usage());
    }
}
