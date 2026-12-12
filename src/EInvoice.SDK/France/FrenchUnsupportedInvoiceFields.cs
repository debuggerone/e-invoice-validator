// Reports source-reader omissions without exposing invoice field values.
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

internal static class FrenchUnsupportedInvoiceFields
{
    internal static IReadOnlyList<Issue> Collect(InvoiceReadResult result, string stage,
        Func<string, bool>? excludePath = null, Func<InvoiceExtension, bool>? excludeExtension = null)
    {
        const int maxFields = 999;
        var issues = new List<Issue>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var truncated = false;

        void Add(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !seen.Add(path)) return;
            if (issues.Count == maxFields) { truncated = true; return; }
            issues.Add(new Issue(stage, "information", "The source invoice field is not supported by this reporting projection.", "BR-FR-MAP-UNSUPPORTED")
            { Location = path });
        }

        foreach (var path in result.UnsupportedPaths)
            if (excludePath?.Invoke(path) != true) Add(path);
        if (result.Document is { } document)
            foreach (var extension in document.Extensions)
                if (excludeExtension?.Invoke(extension) != true) Add(extension.SourcePath);
        if (truncated)
            issues.Add(new Issue(stage, "information", "Additional unsupported invoice fields were omitted from the diagnostics.", "BR-FR-MAP-LIMIT"));
        return issues.AsReadOnly();
    }
}
