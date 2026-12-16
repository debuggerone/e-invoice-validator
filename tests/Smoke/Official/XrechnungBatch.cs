// Validates a bounded list of XRechnung inputs and writes batch results.

using System.Text.Json;
using EInvoice.Validation;

namespace SmokeCases.Official;

/// <summary>Validate a corpus with one immutable registry, retaining every per-file result.</summary>
internal static class XrechnungBatch
{
    internal static void Run(string packageRoot, string inputFile, string outputFile)
    {
        var paths = JsonSerializer.Deserialize<string[]>(File.ReadAllText(inputFile)) ?? throw new InvalidDataException("Missing input paths");
        if (paths.Length == 0 || paths.Length > 100_000 || paths.Any(string.IsNullOrWhiteSpace) || paths.Distinct(StringComparer.Ordinal).Count() != paths.Length)
            throw new InvalidDataException("Invalid or duplicate input paths");
        var registry = PortableRulePackage.Load(packageRoot);
        var validator = new Validator(SaxonSchematron.ForVerifiedBatch());
        var rows = new List<object>(paths.Length);
        foreach (var path in paths)
        {
            try
            {
                var info = new FileInfo(path);
                if (info.Length > 40_000_000)
                    throw new InvalidDataException("Input exceeds byte limit");
                var result = registry.Validate(File.ReadAllBytes(path), "2026-08-31", validator);
                rows.Add(new
                {
                    path,
                    valid = result.IsValid,
                    complete = result.Complete,
                    syntax = result.Profile?.Syntax.ToString(),
                    specificationId = result.Profile?.SpecificationId,
                    processId = result.Profile?.ProcessId,
                    issues = result.Issues.Select(i => new
                    {
                        stage = i.Stage, severity = i.Severity, rule = i.Rule,
                        originalSeverity = i.OriginalSeverity, location = i.Location,
                        stylesheetIndex = i.StylesheetIndex
                    }).ToArray()
                });
            }
            catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException or OperationCanceledException))
            {
                rows.Add(new
                {
                    path,
                    valid = false,
                    complete = false,
                    error = e.GetType().Name,
                    issues = Array.Empty<object>()
                });
            }
        }
        var json = JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(outputFile, json);
    }
}
