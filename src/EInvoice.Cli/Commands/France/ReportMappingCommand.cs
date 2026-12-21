using System.Text.Json;
using EInvoice.SDK.RuleUpdates;
using EInvoice.SDK.France;
using EInvoice.Validation;
using static CliOutput;
using static CliFiles;
using static ReportingInputs;

internal static class ReportMappingCommand
{
    internal static int? Run(string[] args)
    {
        if (args.Length is >= 3 and <= 7 && args[0] == "france-grouped-invoice-to-report-1.5")
        {
            string? sourcePath = null, sourceHash = null, targetPath = null, targetHash = null;
            foreach (var option in args.Skip(3))
            {
                if (option.StartsWith("--source-schema=", StringComparison.Ordinal) && sourcePath is null) sourcePath = option[16..];
                else if (option.StartsWith("--source-schema-sha256=", StringComparison.Ordinal) && sourceHash is null) sourceHash = option[23..];
                else if (option.StartsWith("--target-schema=", StringComparison.Ordinal) && targetPath is null) targetPath = option[16..];
                else if (option.StartsWith("--target-schema-sha256=", StringComparison.Ordinal) && targetHash is null) targetHash = option[23..];
                else return Usage();
            }
            if ((sourcePath is null) != (sourceHash is null) || (targetPath is null) != (targetHash is null)) return Usage();
            var sourceSchema = sourcePath is null ? null : FrenchExchangeSchemaValidator.Load(sourcePath, ReadInput(Path.Combine(sourcePath, "schema-definition.json")), sourceHash!);
            var targetSchema = targetPath is null ? null : FrenchExchangeSchemaValidator.Load(targetPath, ReadInput(Path.Combine(targetPath, "schema-definition.json")), targetHash!);
            var result = FrenchGroupedInvoiceReporting15.Create(ReadInput(args[1]), ReadGroupedReportingContext(args[2]), sourceSchema, targetSchema);
            Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-grouped-flow-10.1", result.Complete, result.FullCoverageEstablished, result.SourceSchemaChecked, result.SourceSchemaDescriptorSha256,
                Documents = result.Documents.Select(d => new { d.InvoiceId, d.SourceSha256, d.Document.SelectedSchemaChecked, d.Document.SchemaDescriptorSha256, Xml = System.Text.Encoding.UTF8.GetString(d.Document.Xml) }), result.Issues }));
            return result.Complete ? 0 : 3;
        }
        if (args.Length is >= 3 and <= 7 && args[0] == "france-invoice-to-report-1.5")
        {
            string? sourcePath = null, sourceHash = null, targetPath = null, targetHash = null;
            foreach (var option in args.Skip(3))
            {
                if (option.StartsWith("--source-schema=", StringComparison.Ordinal) && sourcePath is null) sourcePath = option[16..];
                else if (option.StartsWith("--source-schema-sha256=", StringComparison.Ordinal) && sourceHash is null) sourceHash = option[23..];
                else if (option.StartsWith("--target-schema=", StringComparison.Ordinal) && targetPath is null) targetPath = option[16..];
                else if (option.StartsWith("--target-schema-sha256=", StringComparison.Ordinal) && targetHash is null) targetHash = option[23..];
                else return Usage();
            }
            if ((sourcePath is null) != (sourceHash is null) || (targetPath is null) != (targetHash is null)) return Usage();
            var sourceSchema = sourcePath is null ? null : FrenchExchangeSchemaValidator.Load(sourcePath, ReadInput(Path.Combine(sourcePath, "schema-definition.json")), sourceHash!);
            var targetSchema = targetPath is null ? null : FrenchExchangeSchemaValidator.Load(targetPath, ReadInput(Path.Combine(targetPath, "schema-definition.json")), targetHash!);
            var result = FrenchOrdinaryInvoiceReporting15.Create(ReadInput(args[1]), ReadOrdinaryReportingContext(args[2]), sourceSchema, targetSchema);
            Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-flow-10.1", result.Complete, result.SourceSchemaChecked, result.SourceSchemaDescriptorSha256,
                TargetSchemaChecked = result.Document?.SelectedSchemaChecked ?? false, TargetSchemaDescriptorSha256 = result.Document?.SchemaDescriptorSha256,
                FullCoverageEstablished = result.Document?.FullCoverageEstablished ?? false,
                Xml = result.Document is null ? null : System.Text.Encoding.UTF8.GetString(result.Document.Xml), result.Issues }));
            return result.Complete ? 0 : 3;
        }
        if ((args.Length == 4 || args.Length == 5 && args[4] == "--large-input") && args[0] == "france-schema-check")
        {
            var definition = ReadInput(Path.Combine(args[1], "schema-definition.json"));
            var validator = FrenchExchangeSchemaValidator.Load(args[1], definition, args[2]);
            var limits = args.Length == 5 ? new XmlInputLimits(100_000_000, 100_000_000) : new XmlInputLimits();
            var result = validator.Check(ReadInput(args[3], limits.MaxBytes), limits);
            Console.WriteLine(JsonSerializer.Serialize(new { scope = "schema-only", result.Complete, result.SchemaConformant, result.Issues }));
            return !result.Complete ? 3 : result.SchemaConformant ? 0 : 2;
        }
        if ((args.Length is 4 or 5) && args[0] == "france-codelist-check")
        {
            if (args.Length == 5 && args[4] is not ("--rejected-emission" or "--rejected-reception")) return Usage();
            bool? rejectedAtEmission = args.Length == 4 ? null : args[4] == "--rejected-emission";
            var lists = French15CodeLists.Load(ReadInput(args[1]), args[2]);
            var result = French15CodeListChecks.Check(ReadInput(args[3]), lists, rejectedAtEmission);
            Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-codelists-only", result.Complete, result.DescriptorSha256, result.Issues }));
            return !result.Complete ? 3 : result.Issues.Count > 0 ? 2 : 0;
        }
        return null;
    }
}
