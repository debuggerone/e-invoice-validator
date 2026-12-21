using System.Text.Json;
using System.Globalization;
using EInvoice.SDK.RuleUpdates;
using EInvoice.SDK.France;
using EInvoice.Validation;
using static CliOutput;
using static CliFiles;

internal static class ComparisonCommand
{
    internal static async Task<int?> Run(string[] args)
    {
        if (args.Length is 5 or 9 && args[0] == "compare-portfolio")
        {
            static int Number(string value) => int.Parse(value, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture);
            var parallelism = args.Length == 9 ? Number(args[5]) : 1;
            var thresholds = args.Length == 9
                ? new PortfolioLimits(Number(args[6]), Number(args[7]), Number(args[8])) : new PortfolioLimits();
            using var stop = new CancellationTokenSource();
            ConsoleCancelEventHandler handler = (_, e) => { e.Cancel = true; stop.Cancel(); };
            Console.CancelKeyPress += handler;
            try
            {
                var packages = new RuleUpdateComparison(args[1], args[2]);
                var portfolio = new RulePortfolio(packages);
                var paths = File.ReadLines(args[3]).Where(line => !string.IsNullOrWhiteSpace(line));
                var rows = portfolio.CompareAsync(paths, args[4], parallelism, stop.Token);
                return await PortfolioReport.ExportAsync(rows, args[4], packages, thresholds, args, stop.Token);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return 3; }
            finally { Console.CancelKeyPress -= handler; }
        }

        if (args.Length >= 4 && args[0] == "compare-rules")
        {
            var human = args[3] == "--human";
            var files = args.Skip(human ? 4 : 3).ToArray();
            if (files.Length is < 1 or > 1000)
                throw new ArgumentException("Between one and 1000 invoice paths are required per invocation.");
            var comparison = new RuleUpdateComparison(args[1], args[2]);
            var exit = 0;
            foreach (var path in files)
            {
                try
                {
                    var compared = comparison.Compare(ReadInput(path));
                    if (human)
                    {
                        Console.WriteLine($"{SafeText(path)} [{compared.InvoiceSha256}]: {Outcome(compared.OldResult)} -> {Outcome(compared.NewResult)}");
                        Console.WriteLine($"  {SafeText(compared.OldPackage.Standard)} {SafeText(compared.OldPackage.Version)} ({compared.OldPackage.ManifestSha256}) -> {SafeText(compared.NewPackage.Version)} ({compared.NewPackage.ManifestSha256})");
                        Console.WriteLine($"  profile: {SafeText(compared.Profile?.SpecificationId)}; process: {SafeText(compared.Profile?.ProcessId)}");
                        if (compared.Findings is null) Console.WriteLine("  Finding comparison unavailable: at least one evaluation stopped early.");
                        else
                        {
                            foreach (var issue in compared.Findings.Added) Console.WriteLine($"  + {SafeText(issue.Rule)} {SafeText(issue.Severity)} {SafeText(issue.Location)} {SafeText(issue.Message)}");
                            foreach (var issue in compared.Findings.Removed) Console.WriteLine($"  - {SafeText(issue.Rule)} {SafeText(issue.Severity)} {SafeText(issue.Location)} {SafeText(issue.Message)}");
                            foreach (var change in compared.Findings.SeverityChanged) Console.WriteLine($"  ~ {SafeText(change.Before.Rule)} {SafeText(change.Before.Severity)} -> {SafeText(change.After.Severity)} {SafeText(change.After.Location)} {SafeText(change.After.Message)}");
                        }
                    }
                    else
                        Console.WriteLine(JsonSerializer.Serialize(new
                        {
                            input = path,
                            oldOutcome = Outcome(compared.OldResult),
                            newOutcome = Outcome(compared.NewResult),
                            comparison = compared
                        }));
                    exit = Math.Max(exit, Math.Max(ValidationExit(compared.OldResult), ValidationExit(compared.NewResult)));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    if (human) Console.WriteLine($"{SafeText(path)}: incomplete ({ex.GetType().Name})");
                    else Console.WriteLine(JsonSerializer.Serialize(new { input = path, outcome = "incomplete", error = ex.GetType().Name }));
                    exit = 3;
                }
            }
            return exit;
        }
        return null;
    }
}
