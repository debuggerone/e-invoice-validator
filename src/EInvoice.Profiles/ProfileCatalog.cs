using EInvoice.Validation;

namespace EInvoice.Profiles;

/// <summary>Application-assigned labels and the exact rule version; labels do not establish legal coverage.</summary>
public sealed record ProfileKey(string Standard, string Jurisdiction, string Profile, string RuleVersion);

/// <summary>A caller-selected rule bundle and the exact XML profile registration it contains.</summary>
public sealed record RegisteredProfile(ProfileKey Key, ProfileIdentity Identity, LoadedRulePackage Package);

/// <summary>Immutable, explicit selection of separately provisioned standard and country profiles.</summary>
public sealed class ProfileCatalog
{
    private readonly IReadOnlyDictionary<ProfileKey, (RegisteredProfile Entry, bool IgnoreProcess)> entries;

    /// <remarks>The caller authenticates each package and the accuracy of its labels. No normative assets are loaded by this constructor.</remarks>
    public ProfileCatalog(IEnumerable<RegisteredProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        var selected = new Dictionary<ProfileKey, (RegisteredProfile, bool)>();
        foreach (var item in profiles)
        {
            ArgumentNullException.ThrowIfNull(item);
            ArgumentNullException.ThrowIfNull(item.Key);
            ArgumentNullException.ThrowIfNull(item.Identity);
            ArgumentNullException.ThrowIfNull(item.Package);
            if (item.Package.Registry is null)
                throw new ArgumentException("A profile requires a rule registry.", nameof(profiles));
            if (new[] { item.Key.Standard, item.Key.Jurisdiction, item.Key.Profile, item.Key.RuleVersion }
                .Any(value => string.IsNullOrWhiteSpace(value) || value.Length > 256))
                throw new ArgumentException("Profile labels and rule version must be nonempty and at most 256 characters.", nameof(profiles));
            var registrations = item.Package.Registry.RegistrationDetails.Where(r => r.Identity == item.Identity && r.Version == item.Key.RuleVersion).Take(2).ToArray();
            if (registrations.Length != 1 || !selected.TryAdd(item.Key, (item, registrations[0].IgnoreProcessId)))
                throw new ArgumentException("A profile key must be unique and match one exact rule registration.", nameof(profiles));
        }
        entries = new System.Collections.ObjectModel.ReadOnlyDictionary<ProfileKey, (RegisteredProfile, bool)>(selected);
    }

    public IReadOnlyCollection<ProfileKey> Keys => entries.Keys.ToArray();

    /// <summary>Validates only against the selected registration; a different declared profile never falls back.</summary>
    public Result Validate(ProfileKey key, byte[] xml, Validator validator)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(validator);
        if (!entries.TryGetValue(key, out var selected))
            return new([new Issue("profile", "error", "The requested profile is not registered.")], false);
        if (xml.Length > validator.InputLimits.MaxBytes)
            return new([new Issue("xml", "error", "XML input exceeds byte limit")], false);
        var snapshot = (byte[])xml.Clone();
        var detected = ProfileDetection.Detect(snapshot, validator.InputLimits);
        if (detected.Error is not null)
            return new([detected.Error], false) { RejectedDuringSchema = detected.Error.Stage == "xml" && detected.Error.Line is > 0 };
        var actual = detected.Identity;
        var expected = selected.Entry.Identity;
        if (actual is null || actual.Syntax != expected.Syntax || actual.SpecificationId != expected.SpecificationId ||
            (!selected.IgnoreProcess && actual.ProcessId != expected.ProcessId))
            return new([new Issue("profile", "error", "The document does not match the selected profile.")], false);
        return selected.Entry.Package.Registry.ValidateSelectedSnapshot(snapshot, expected, actual, key.RuleVersion, validator);
    }
}
