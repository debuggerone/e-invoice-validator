// Registers and selects explicitly versioned profile rule bundles.

using System.Xml.Schema;

namespace EInvoice.Validation;

/// <summary>A trusted, explicitly versioned rule bundle. Versions are selected by the caller, never by invoice data. Process-independent matching is an explicit opt-in.</summary>
[method: System.Text.Json.Serialization.JsonConstructor]
public sealed partial record ProfileRuleBundle(ProfileIdentity Identity, string Version, XmlSchemaSet Schemas, IReadOnlyList<string> Stylesheets, bool IgnoreProcessId = false, IReadOnlyDictionary<string, string>? SeverityOverrides = null, IReadOnlyList<IReadOnlyDictionary<string, string>>? StylesheetAssets = null)
{
    internal IReadOnlyList<IReadOnlyDictionary<string, byte[]>>? StylesheetSnapshots
    {
        get; init;
    }
}

public sealed record ProfileRuleRegistration(ProfileIdentity Identity, string Version, bool IgnoreProcessId);

public sealed class ProfileRuleRegistry
{
    private readonly Dictionary<(ProfileIdentity Identity, string Version), ProfileRuleBundle> bundles = new();

    /// <summary>Identities and versions registered in this immutable registry snapshot.</summary>
    public IReadOnlyList<(ProfileIdentity Identity, string Version)> Registrations =>
        bundles.Keys.Select(key => (key.Identity, key.Version)).ToArray();

    public IReadOnlyList<ProfileRuleRegistration> RegistrationDetails =>
        bundles.Values.Select(bundle => new ProfileRuleRegistration(bundle.Identity, bundle.Version, bundle.IgnoreProcessId)).ToArray();

    /// <summary>Compile registered verified stylesheets before accepting requests.</summary>
    public void Prewarm(SaxonSchematron engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        foreach (var bundle in bundles.Values)
        {
            if (bundle.StylesheetAssets is null)
                throw new InvalidOperationException("Prewarming requires verified stylesheet assets");
            for (var i = 0; i < bundle.Stylesheets.Count; i++)
                if (bundle.StylesheetSnapshots is not null)
                    engine.PrewarmSnapshot(bundle.Stylesheets[i], bundle.StylesheetSnapshots[i]);
                else
                    engine.Prewarm(bundle.Stylesheets[i], bundle.StylesheetAssets[i]);
        }
    }

    public ProfileRuleRegistry(IEnumerable<ProfileRuleBundle> registrations)
    {
        ArgumentNullException.ThrowIfNull(registrations);
        foreach (var bundle in registrations)
        {
            ArgumentNullException.ThrowIfNull(bundle);
            ArgumentNullException.ThrowIfNull(bundle.Identity);
            ArgumentNullException.ThrowIfNull(bundle.Schemas);
            ArgumentNullException.ThrowIfNull(bundle.Stylesheets);
            if (string.IsNullOrWhiteSpace(bundle.Version) || string.IsNullOrWhiteSpace(bundle.Identity.SpecificationId)
               || bundle.Schemas.Count == 0 || bundle.Stylesheets.Count == 0 || bundle.Stylesheets.Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException("Incomplete profile rule registration", nameof(registrations));
            if (bundle.IgnoreProcessId && bundle.Identity.ProcessId is not null)
                throw new ArgumentException("Process-independent registration requires a null process ID");
            if (bundle.SeverityOverrides is not null && bundle.SeverityOverrides.Any(p => string.IsNullOrWhiteSpace(p.Key) || p.Value is not ("error" or "fatal" or "warning" or "information")))
                throw new ArgumentException("Invalid severity overrides", nameof(registrations));
            if (bundle.StylesheetAssets is not null && bundle.StylesheetAssets.Count != bundle.Stylesheets.Count)
                throw new ArgumentException("Stylesheet asset registration mismatch", nameof(registrations));
            var copiedAssets = bundle.StylesheetAssets?.Select(a => (IReadOnlyDictionary<string, string>)new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(a.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal))).ToArray();
            if (!bundles.TryAdd((bundle.Identity, bundle.Version), bundle with
            {
                Stylesheets = Array.AsReadOnly(bundle.Stylesheets.ToArray()),
                SeverityOverrides = bundle.SeverityOverrides is null ? null : new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(bundle.SeverityOverrides.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal)),
                StylesheetAssets = copiedAssets is null ? null : Array.AsReadOnly(copiedAssets)
            }))
                throw new ArgumentException("Duplicate profile rule registration", nameof(registrations));
        }
    }

    /// <summary>Checks an exact registration without process-independent fallback.</summary>
    public bool ContainsExact(ProfileIdentity profile, string version)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        return bundles.ContainsKey((profile, version));
    }

    // Validate one selected registration directly. This avoids switching to a
    // more specific registration when an explicitly selected bundle ignores process.
    internal Result ValidateSelectedSnapshot(byte[] xml, ProfileIdentity registration, ProfileIdentity actual, string version, Validator validator)
    {
        if (!bundles.TryGetValue((registration, version), out var bundle) || actual.Syntax != registration.Syntax ||
            actual.SpecificationId != registration.SpecificationId || (!bundle.IgnoreProcessId && actual.ProcessId != registration.ProcessId))
            return new([new Issue("profile", "error", "The document does not match the selected profile.")], false);
        return validator.ValidateSnapshot(xml, bundle.Schemas, bundle.Stylesheets, bundle.SeverityOverrides, bundle.StylesheetAssets, bundle.StylesheetSnapshots) with { Profile = actual };
    }

    public Result Validate(byte[] xml, string version, Validator validator)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(validator);
        if (string.IsNullOrWhiteSpace(version))
            return new([new("configuration", "error", "Explicit rule version required")], false);
        // The caller owns the byte array. Capture bounded input once so profile
        // selection, schema validation and both rule layers see the same bytes.
        var captured = xml.Length <= validator.InputLimits.MaxBytes ? (byte[])xml.Clone() : xml;
        var detected = ProfileDetection.Detect(captured, validator.InputLimits);
        if (detected.Error is not null)
            return new Result([detected.Error], false)
            {
                // A parser exception with a location establishes malformed input.
                // Resource limits and unsupported profiles remain inconclusive.
                RejectedDuringSchema = detected.Error.Stage == "xml" && detected.Error.Line is > 0
            };
        if (detected.Identity is null)
            return new([new("profile", "error", "Missing identity")], false);
        if (!bundles.TryGetValue((detected.Identity, version), out var bundle) &&
           !(detected.Identity.ProcessId is not null && bundles.TryGetValue((detected.Identity with
           {
               ProcessId = null
           }, version), out bundle) && bundle.IgnoreProcessId))
            return new([new("profile", "error", "No registered rule bundle for exact syntax, profile, process and version")], false);
        return validator.ValidateSnapshot(captured, bundle!.Schemas, bundle.Stylesheets, bundle.SeverityOverrides, bundle.StylesheetAssets, bundle.StylesheetSnapshots) with { Profile = detected.Identity };
    }
}
