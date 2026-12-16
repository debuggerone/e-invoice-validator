// One ordered stream supplies the detailed JSON, spreadsheet, browser report and gate.
using System.Net;
using System.Text.Json;

namespace EInvoice.SDK.RuleUpdates;

public static class PortfolioReport
{
    private static string Csv(string value) => "\"" +
        ("=+-@".Contains(value.TrimStart().FirstOrDefault()) ? "'" : "") +
        value.Replace("\"", "\"\"").Replace('\r', ' ').Replace('\n', ' ') + "\"";

    public static async Task<int> ExportAsync(IAsyncEnumerable<PortfolioEntry> entries, string directory,
        RuleUpdateComparison packages, PortfolioLimits limits, string[] replay, CancellationToken cancellation = default)
    {
        if (limits.NewRejections < 0 || limits.SeverityChanges < 0 || limits.AddedFindings < 0)
            throw new ArgumentOutOfRangeException(nameof(limits));
        Directory.CreateDirectory(directory);
        var summary = Path.Combine(directory, "summary.json");
        File.Delete(summary);
        using var json = File.CreateText(Path.Combine(directory, "portfolio.jsonl"));
        using var csv = File.CreateText(Path.Combine(directory, "portfolio.csv"));
        using var html = File.CreateText(Path.Combine(directory, "portfolio.html"));
        html.WriteLine("<!doctype html><meta charset=utf-8><title>Rule migration</title><h1>Rule migration</h1><table>");
        void Write(bool heading, params string[] cells)
        {
            csv.WriteLine(string.Join(",", cells.Select(Csv)));
            var tag = heading ? "th" : "td";
            html.WriteLine("<tr>" + string.Concat(cells.Select(s => $"<{tag}>{WebUtility.HtmlEncode(s)}</{tag}>")) + "</tr>");
        }
        Write(true, "Document", "SHA256", "Profile", "Syntax", "Before", "After", "Changes", "Error");
        var groups = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int count = 0, rejected = 0, errors = 0, changes = 0, added = 0;
        await foreach (var entry in entries.WithCancellation(cancellation))
        {
            count++;
            var row = entry.Comparison;
            if (row != null && (row.OldPackage != packages.Previous || row.NewPackage != packages.Candidate))
                throw new InvalidDataException("Mixed package versions.");
            var profile = row?.Profile?.SpecificationId ?? "";
            var syntax = row?.Profile?.Syntax.ToString() ?? "";
            var before = row?.OldResult.Outcome ?? "incomplete";
            var after = row?.NewResult.Outcome ?? "incomplete";
            if (before == "incomplete" || after == "incomplete") errors++;
            if (before == "valid" && after == "rejected") rejected++;
            var events = new List<string>();
            void Count(string kind, string rule)
            {
                var key = JsonSerializer.Serialize(new[] { profile, syntax, kind, rule });
                groups[key] = groups.GetValueOrDefault(key) + 1;
                events.Add(kind + " " + rule);
            }
            Count(before + " -> " + after, "");
            if (row?.Findings is { } delta)
            {
                changes += delta.SeverityChanged.Count;
                added += delta.Added.Count;
                foreach (var i in delta.Added) Count("added", i.Rule ?? i.Stage);
                foreach (var i in delta.Removed) Count("resolved", i.Rule ?? i.Stage);
                foreach (var i in delta.SeverityChanged)
                    Count(i.Before.Severity + " -> " + i.After.Severity, i.After.Rule ?? i.After.Stage);
            }
            json.WriteLine(JsonSerializer.Serialize(entry));
            Write(false, entry.Document, row?.InvoiceSha256 ?? "", profile, syntax, before, after,
                string.Join(", ", events), entry.Error ?? "");
        }
        int exit = count == 0 || errors > 0 ? 3 :
            rejected > limits.NewRejections || changes > limits.SeverityChanges || added > limits.AddedFindings ? 2 : 0;
        var metadata = JsonSerializer.Serialize(new { packages.Previous, packages.Candidate, replay, count,
            rejected, errors, changes, added, limits, groups, exit }, new JsonSerializerOptions { WriteIndented = true });
        html.WriteLine("</table><pre>" + WebUtility.HtmlEncode(metadata) + "</pre>");
        json.Flush();
        csv.Flush();
        html.Flush();
        await File.WriteAllTextAsync(summary + ".tmp", metadata, cancellation);
        File.Move(summary + ".tmp", summary, true);
        return exit;
    }
}
