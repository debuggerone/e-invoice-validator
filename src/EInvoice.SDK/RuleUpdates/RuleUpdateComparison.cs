// Compares validation outcomes across two explicitly selected rule packages.

using System.Security.Cryptography;
using EInvoice.Validation;

namespace EInvoice.SDK.RuleUpdates;

public sealed record RulePackageIdentity(string Standard, string Version, string ManifestSha256);
public sealed record SeverityChange(Issue Before, Issue After);
public sealed record RuleUpdateFindingDelta(IReadOnlyList<Issue> Added, IReadOnlyList<Issue> Removed, IReadOnlyList<SeverityChange> SeverityChanged);
public sealed record RuleUpdateComparisonResult(
    string InvoiceSha256, ProfileIdentity? Profile, RulePackageIdentity OldPackage, RulePackageIdentity NewPackage,
    Result OldResult, Result NewResult, RuleUpdateFindingDelta? Findings);

/// <summary>Compares one document using immutable registries loaded from two verified asset snapshots.</summary>
public sealed class RuleUpdateComparison
{
    private readonly LoadedRulePackage oldPackage;
    private readonly LoadedRulePackage newPackage;
    private readonly Validator validator = new(new SaxonSchematron());

    public RuleUpdateComparison(string oldPackageRoot, string newPackageRoot)
    {
        oldPackage = PortableRulePackage.LoadWithIdentity(oldPackageRoot);
        newPackage = PortableRulePackage.LoadWithIdentity(newPackageRoot);
        if (!string.Equals(oldPackage.Standard, newPackage.Standard, StringComparison.Ordinal))
            throw new ArgumentException("Both packages must represent the same standard.");
    }

    public RulePackageIdentity Previous => Identity(oldPackage);
    public RulePackageIdentity Candidate => Identity(newPackage);

    public RuleUpdateComparisonResult Compare(byte[] invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var oldResult = oldPackage.Registry.Validate(invoice, oldPackage.Version, validator);
        var newResult = newPackage.Registry.Validate(invoice, newPackage.Version, validator);
        // Incomplete execution cannot prove that a finding disappeared.
        var delta = oldResult.Complete && newResult.Complete ? Diff(oldResult.Issues, newResult.Issues) : null;
        return new(Convert.ToHexString(SHA256.HashData(invoice)).ToLowerInvariant(), ProfileDetection.Detect(invoice).Identity,
            Identity(oldPackage), Identity(newPackage), oldResult, newResult, delta);
    }

    private static RulePackageIdentity Identity(LoadedRulePackage package) => new(package.Standard, package.Version, package.ManifestSha256);

    private static RuleUpdateFindingDelta Diff(IReadOnlyList<Issue> before, IReadOnlyList<Issue> after)
    {
        // Include the message where no rule ID exists to avoid conflating unrelated schema failures.
        static string Key(Issue issue) => string.Join("\u001f", issue.Stage, issue.Rule ?? issue.Message, issue.Location ?? "", issue.StylesheetIndex?.ToString() ?? "");
        var remaining = after.ToList();
        var removed = new List<Issue>();
        var changed = new List<SeverityChange>();
        foreach (var oldIssue in before)
        {
            var exact = remaining.FindIndex(item => Key(item) == Key(oldIssue) && item.Severity == oldIssue.Severity);
            if (exact >= 0)
            {
                remaining.RemoveAt(exact);
                continue;
            }
            var match = remaining.FindIndex(item => Key(item) == Key(oldIssue));
            if (match < 0)
                removed.Add(oldIssue);
            else
            {
                changed.Add(new SeverityChange(oldIssue, remaining[match]));
                remaining.RemoveAt(match);
            }
        }
        return new(remaining, removed, changed);
    }
}
