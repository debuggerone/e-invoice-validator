using System.Security.Cryptography;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Selected 1.4 checks and the exact authenticated official baseline used.</summary>
public sealed record FrenchInvoice14Result(string Outcome, string BaselineManifestSha256, string? InputSha256, Result Baseline, FrenchInvoice15BusinessResult AddressCheck)
{
    /// <summary>The selected checks do not establish complete French 1.4 conformance.</summary>
    public bool Full14CoverageEstablished => false;
}

/// <summary>Runs a pinned, authenticated published 1.4 invoice package and selected 1.4 checks.</summary>
public sealed class FrenchInvoice14Validator
{
    private readonly LoadedRulePackage package;
    private readonly Validator validator;

    public FrenchInvoice14Validator(LoadedRulePackage package, Validator? validator = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        if (package.Standard != "france-invoice" || package.Version != "1.4.0.04" || !package.IsAuthenticatedSnapshot)
            throw new ArgumentException("An authenticated published French invoice 1.4.0.04 package is required.", nameof(package));
        this.package = package;
        this.validator = validator ?? new Validator(new SaxonSchematron());
    }

    public FrenchInvoice14Result Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        // Bound the allocation before capturing the bytes shared by both checks.
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes)
        {
            var issue = new Issue("france-invoice-1.4", "information", "Invoice exceeds the input byte limit.");
            return new("incomplete", package.ManifestSha256, null, new Result([issue], false), new(false, []));
        }
        var snapshot = (byte[])xml.Clone();
        var hash = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
        var baseline = package.Registry.Validate(snapshot, package.Version, validator);
        // A missing registered identity means this package did not select a rule set
        // for the input; never turn that mismatch into a supplemental rejection.
        var address = baseline.Profile is null
            ? new FrenchInvoice15BusinessResult(false, [new Issue("france-invoice-1.4", "information", "Address checks require a matching baseline profile.")])
            : FrenchInvoice14PartyAddressSupplement.Check(snapshot);
        var independentFailure = address.Issues.Any(i => i.Rule is "BR-08" or "BR-10" && i.Severity == "error");
        var outcome = baseline.Outcome == "rejected" || independentFailure ? "rejected" :
            baseline.Outcome == "valid" && address.Complete ? "valid" : "incomplete";
        return new(outcome, package.ManifestSha256, hash, baseline, address);
    }
}
