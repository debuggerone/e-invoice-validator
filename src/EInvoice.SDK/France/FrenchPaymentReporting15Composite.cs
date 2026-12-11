// Combines selected French payment-reporting checks on a single captured document.

using System.Security.Cryptography;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Selected payment-reporting diagnostics with an explicit overall coverage state.</summary>
public sealed record FrenchPaymentReporting15CompositeResult(string Outcome, string InputSha256, IReadOnlyList<Issue> Issues)
{
    /// <summary>The selected checks do not yet establish complete reporting conformance.</summary>
    public bool FullCoverageEstablished => false;
}

/// <summary>Combines the available transmission, timing and payment rules without claiming full coverage.</summary>
public static class FrenchPaymentReporting15Composite
{
    public static FrenchPaymentReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, XmlInputLimits? inputLimits = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var limits = inputLimits ?? new XmlInputLimits();
        if (limits.MaxBytes is < 1 or > XmlInputLimits.HardMaxBytes || limits.MaxCharacters is < 1 or > XmlInputLimits.HardMaxBytes)
            throw new ArgumentOutOfRangeException(nameof(inputLimits));
        if (xml.Length > limits.MaxBytes)
            return new("incomplete", "", [new Issue("france-reporting-1.5", "information", "The reporting document exceeds the configured byte limit.")]);
        var snapshot = (byte[])xml.Clone();
        var hash = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
        using var limitScope = FrenchBoundedXml.UseLimits(limits);
        var transmission = FrenchReporting15Supplement.CheckXml(snapshot);
        var timing = FrenchReporting15Supplement.CheckXmlTiming(snapshot, controlDate);
        var payment = FrenchPaymentReporting15Validator.Check(snapshot, controlDate);
        // Payment checks preserve individually established rule violations when another field is incomplete.
        var decisive = transmission.Complete ? transmission.Issues.FirstOrDefault(IsRuleError) : null;
        decisive ??= timing.Issues.FirstOrDefault(IsRuleError);
        decisive ??= payment.Issues.FirstOrDefault(IsRuleError);
        var issues = transmission.Issues.Concat(timing.Issues).Concat(payment.Issues).Take(1001).ToArray();
        if (issues.Length > 1000)
        {
            var limited = issues.Take(999).ToList();
            if (decisive is not null && !limited.Contains(decisive)) limited[^1] = decisive;
            limited.Add(new Issue("france-reporting-1.5", "information", "Combined diagnostics were truncated at 1000 entries."));
            issues = limited.ToArray();
        }
        return new(decisive is null ? "incomplete" : "rejected", hash, Array.AsReadOnly(issues));
    }

    private static bool IsRuleError(Issue issue) => issue.Severity == "error" && issue.Rule is not null;
}
