using System.Text.Json;
using EInvoice.SDK.RuleUpdates;
using EInvoice.SDK.France;
using EInvoice.Validation;
using static CliOutput;
using static CliFiles;
using static CdarInputs;
using static ReportingInputs;

internal static class HistoricalCdarCommand
{
    internal static int? Run(string[] args)
    {
        if (args.Length is >= 3 and <= 13 && args[0] == "france-cdar-1.4")
        {
            FrenchCdar14InvoiceEvidence? evidence = null;
            FrenchCdar14FlowEvidence? flowEvidence = null;
            FrenchCdar14AnomalyEvidence? anomalyEvidence = null;
            string? codeListPath = null, codeListHash = null;
            string? reasonListPath = null, reasonListHash = null;
            string? transitionEvidencePath = null, transitionPolicyPath = null;
            string? partyPolicyPath = null;
            foreach (var option in args.Skip(3))
            {
                if (option.StartsWith("--invoice-evidence=", StringComparison.Ordinal) && option.Length > "--invoice-evidence=".Length && evidence is null)
                {
                    evidence = JsonSerializer.Deserialize<FrenchCdar14InvoiceEvidence>(ReadCdarContextJson(option["--invoice-evidence=".Length..]), CdarContextOptions())
                        ?? throw new InvalidDataException("Missing 1.4 invoice evidence.");
                    if (evidence.InputSha256 is not { Length: 64 } || !evidence.InputSha256.All(char.IsAsciiHexDigit) ||
                        evidence.References is null || evidence.References.Count > 10000)
                        throw new InvalidDataException("Invalid 1.4 invoice evidence.");
                }
                else if (option.StartsWith("--transport-evidence=", StringComparison.Ordinal) && option.Length > "--transport-evidence=".Length && flowEvidence is null)
                {
                    flowEvidence = JsonSerializer.Deserialize<FrenchCdar14FlowEvidence>(ReadCdarContextJson(option["--transport-evidence=".Length..]), CdarContextOptions())
                        ?? throw new InvalidDataException("Missing 1.4 transport evidence.");
                    if (flowEvidence.InputSha256 is not { Length: 64 } || !flowEvidence.InputSha256.All(char.IsAsciiHexDigit) ||
                        flowEvidence.References is null || flowEvidence.References.Count > 10000)
                        throw new InvalidDataException("Invalid 1.4 transport evidence.");
                }
                else if (option.StartsWith("--anomaly-evidence=", StringComparison.Ordinal) && option.Length > "--anomaly-evidence=".Length && anomalyEvidence is null)
                {
                    anomalyEvidence = JsonSerializer.Deserialize<FrenchCdar14AnomalyEvidence>(ReadCdarContextJson(option["--anomaly-evidence=".Length..]), CdarContextOptions())
                        ?? throw new InvalidDataException("Missing 1.4 anomaly evidence.");
                    if (anomalyEvidence.InputSha256 is not { Length: 64 } || !anomalyEvidence.InputSha256.All(char.IsAsciiHexDigit) ||
                        anomalyEvidence.Events is null || anomalyEvidence.Events.Count > 10000)
                        throw new InvalidDataException("Invalid 1.4 anomaly evidence.");
                }
                else if (option.StartsWith("--codelists=", StringComparison.Ordinal) && option.Length > "--codelists=".Length && codeListPath is null)
                    codeListPath = option["--codelists=".Length..];
                else if (option.StartsWith("--codelists-sha256=", StringComparison.Ordinal) && option.Length > "--codelists-sha256=".Length && codeListHash is null)
                    codeListHash = option["--codelists-sha256=".Length..];
                else if (option.StartsWith("--reason-lists=", StringComparison.Ordinal) && option.Length > "--reason-lists=".Length && reasonListPath is null)
                    reasonListPath = option["--reason-lists=".Length..];
                else if (option.StartsWith("--reason-lists-sha256=", StringComparison.Ordinal) && option.Length > "--reason-lists-sha256=".Length && reasonListHash is null)
                    reasonListHash = option["--reason-lists-sha256=".Length..];
                else if (option.StartsWith("--transition-evidence=", StringComparison.Ordinal) && option.Length > "--transition-evidence=".Length && transitionEvidencePath is null)
                    transitionEvidencePath = option["--transition-evidence=".Length..];
                else if (option.StartsWith("--transition-policy=", StringComparison.Ordinal) && option.Length > "--transition-policy=".Length && transitionPolicyPath is null)
                    transitionPolicyPath = option["--transition-policy=".Length..];
                else if (option.StartsWith("--party-policy=", StringComparison.Ordinal) && option.Length > "--party-policy=".Length && partyPolicyPath is null)
                    partyPolicyPath = option["--party-policy=".Length..];
                else return Usage();
            }
            if ((codeListPath is null) != (codeListHash is null)) return Usage();
            if ((reasonListPath is null) != (reasonListHash is null)) return Usage();
            if ((transitionEvidencePath is null) != (transitionPolicyPath is null)) return Usage();
            var codeLists = codeListPath is null ? null : FrenchReporting14CodeLists.Load(ReadInput(codeListPath, 16_000_000), codeListHash!);
            var reasonLists = reasonListPath is null ? null : FrenchCdar14ReasonLists.Load(ReadInput(reasonListPath, 16_000_000), reasonListHash!);
            var package = PortableRulePackage.LoadWithTrustedManifestHash(args[1], FrenchCdar14Validator.ManifestSha256);
            var cdarXml = ReadInput(args[2]);
            var result = FrenchCdar14Validator.Check(cdarXml, package, new Validator(new SaxonSchematron()), evidence, flowEvidence, anomalyEvidence, codeLists, reasonLists);
            if (transitionEvidencePath is not null)
            {
                var transitionEvidence = JsonSerializer.Deserialize<FrenchCdarTransitionEvidence15>(ReadCdarContextJson(transitionEvidencePath), CdarContextOptions())
                    ?? throw new InvalidDataException("Missing CDAR transition evidence.");
                var transitionPolicy = JsonSerializer.Deserialize<FrenchCdarTransitionPolicy15>(ReadCdarContextJson(transitionPolicyPath!), CdarContextOptions())
                    ?? throw new InvalidDataException("Missing CDAR transition policy.");
                result = FrenchCdar15Transitions.Apply14(result, cdarXml, transitionEvidence, transitionPolicy);
            }
            if (partyPolicyPath is not null)
            {
                var partyPolicy = JsonSerializer.Deserialize<FrenchCdarPartyPolicy>(ReadCdarContextJson(partyPolicyPath), CdarContextOptions())
                    ?? throw new InvalidDataException("Missing CDAR party policy.");
                result = FrenchCdarPartyPolicyChecks.Apply14(result, cdarXml, partyPolicy);
            }
            Console.WriteLine(JsonSerializer.Serialize(result));
            return result.Outcome == "rejected" ? 2 : 3;
        }
        if (args.Length == 3 && args[0] == "france-cdar-reporting-periods")
        {
            var result = FrenchCdar15Supplement.CheckReportingPeriods(ReadInput(args[1]), ReadReportingPeriods(args[2]));
            Console.WriteLine(JsonSerializer.Serialize(new { scope = "reporting-period-context-only", result.Complete, result.Issues }));
            return !result.Complete ? 3 : result.Issues.Count > 0 ? 2 : 0;
        }
        return null;
    }
}
