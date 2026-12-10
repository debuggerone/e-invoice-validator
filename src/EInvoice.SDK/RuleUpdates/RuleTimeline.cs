// Resolves explicitly supplied rule releases by profile and historical date.

using EInvoice.Validation;
using System.Security.Cryptography;

namespace EInvoice.SDK.RuleUpdates;

/// <summary>Dates use an inclusive effective start and an exclusive retirement date.</summary>
public sealed record RuleTimelineEntry(ProfileIdentity Profile, string PackageRoot, string ManifestSha256,
    string Version, DateOnly PublishedOn, DateOnly EffectiveFrom, DateOnly? RetiredOn);

/// <summary>A verified rule registry together with the interval used to select it.</summary>
public sealed record ResolvedRuleRelease(RuleTimelineEntry Entry, LoadedRulePackage Package);

/// <summary>Serializable evidence identifying the input, rule context and complete validation result.</summary>
public sealed record HistoricalValidationReport(string InvoiceSha256, DateOnly AsOf, ProfileIdentity Profile,
    string Standard, string Version, string ManifestSha256, DateOnly PublishedOn, DateOnly EffectiveFrom,
    DateOnly? RetiredOn, Result Result)
{
    /// <summary>Writes the report to caller-controlled storage; it can contain sensitive diagnostics.</summary>
    public void WriteTo(Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        System.Text.Json.JsonSerializer.Serialize(destination, this);
    }
}

/// <summary>Resolves exact profile and date; ambiguous intervals and gaps are errors.</summary>
public sealed class RuleTimeline
{
    private readonly RuleTimelineEntry[] entries;

    public RuleTimeline(IEnumerable<RuleTimelineEntry> releases)
    {
        ArgumentNullException.ThrowIfNull(releases);
        entries = releases.ToArray();
        if (entries.Length is < 1 or > 10000)
            throw new ArgumentException("Between one and 10000 releases are required.", nameof(releases));
        foreach (var item in entries)
        {
            if (item is null || item.Profile is null || string.IsNullOrWhiteSpace(item.Profile.SpecificationId) ||
                string.IsNullOrWhiteSpace(item.PackageRoot) || string.IsNullOrWhiteSpace(item.Version) ||
                item.ManifestSha256 is null || item.ManifestSha256.Length != 64 ||
                item.ManifestSha256.Any(c => !char.IsAsciiHexDigit(c)) ||
                item.RetiredOn is not null && item.RetiredOn <= item.EffectiveFrom)
                throw new ArgumentException("Invalid historical rule release.", nameof(releases));
        }
        foreach (var group in entries.GroupBy(item => item.Profile))
        {
            var intervals = group.OrderBy(item => item.EffectiveFrom).ToArray();
            for (var i = 1; i < intervals.Length; i++)
                if (intervals[i - 1].RetiredOn is null || intervals[i - 1].RetiredOn > intervals[i].EffectiveFrom)
                    throw new ArgumentException("Historical rule intervals overlap for the same profile.", nameof(releases));
        }
    }

    /// <summary>Validates once against the exact release and returns serializable historical context.</summary>
    public HistoricalValidationReport Validate(byte[] invoice, DateOnly asOf)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var profile = ProfileDetection.Detect(invoice).Identity ?? throw new InvalidDataException("Cannot select rules without an exact invoice profile.");
        var release = Resolve(profile, asOf);
        var result = release.Package.Registry.Validate(invoice, release.Entry.Version, new Validator(new SaxonSchematron()));
        return new(Convert.ToHexString(SHA256.HashData(invoice)).ToLowerInvariant(), asOf, profile,
            release.Package.Standard, release.Package.Version, release.Package.ManifestSha256,
            release.Entry.PublishedOn, release.Entry.EffectiveFrom, release.Entry.RetiredOn, result);
    }

    public ResolvedRuleRelease Resolve(ProfileIdentity profile, DateOnly asOf)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var entry = entries.SingleOrDefault(item => item.Profile == profile && item.PublishedOn <= asOf &&
            item.EffectiveFrom <= asOf && (item.RetiredOn is null || asOf < item.RetiredOn));
        if (entry is null)
            throw new InvalidOperationException("No published rule release covers the exact profile and requested date.");
        var package = PortableRulePackage.LoadWithIdentity(entry.PackageRoot);
        if (package.Version != entry.Version || !string.Equals(package.ManifestSha256, entry.ManifestSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Historical rule package differs from the selected identity.");
        if (!package.Registry.ContainsExact(profile, entry.Version))
            throw new InvalidDataException("Historical package does not register the exact selected profile.");
        return new(entry, package);
    }
}
