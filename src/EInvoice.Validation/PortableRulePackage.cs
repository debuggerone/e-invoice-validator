// Loads trusted portable rule packages into the validation registry.

using System.Text.Json;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace EInvoice.Validation;

/// <summary>Adapts a trusted local portable v1 package to the existing validation registry.</summary>
public static class PortableRulePackage
{
    /// <summary>Retire cached compilations after changing the trusted package or policy.
    /// Existing registries remain immutable snapshots and should be replaced as well.</summary>
    public static void InvalidateCaches()
    {
        VerifiedSchemaCache.Invalidate();
        SaxonSchematron.InvalidateCache();
    }
    private sealed record Asset(string Path, string Sha256, string Source, string License, string Distribution, string? LicenseEvidence);
    private sealed record Step(string Id, string Type, string Artifact, string[]? Dependencies, string? ResultFormat, string? OnFailure, string? XsltVersion, string[]? PreloadedSchemas, string[]? TrustedInternalDtdSchemas);
    private sealed record Profile(string Syntax, string[] DocumentIdentifiers, Step[] Steps, string[]? ProcessIdentifiers, Dictionary<string, string>? SeverityOverrides);
    private sealed record Manifest(int SchemaVersion, string Standard, string Version, Dictionary<string, Asset> Artifacts, Dictionary<string, Profile> Profiles);
    public static ProfileRuleRegistry Load(string packageRoot) => LoadCore(packageRoot, null, null, null).Registry;

    /// <summary>Loads verified assets and identifies the exact manifest used to create the registry.</summary>
    public static LoadedRulePackage LoadWithIdentity(string packageRoot) => LoadCore(packageRoot, null, null, null);

    /// <summary>Authenticate the exact manifest bytes using an externally trusted RSA public key and detached RSA-PSS/SHA-256 signature.</summary>
    public static ProfileRuleRegistry LoadSigned(string packageRoot, RSA trustedPublicKey, byte[] signature)
        => LoadSignedWithIdentity(packageRoot, trustedPublicKey, signature).Registry;

    /// <summary>Authenticates and captures a package, retaining the identity of the signed manifest.</summary>
    public static LoadedRulePackage LoadSignedWithIdentity(string packageRoot, RSA trustedPublicKey, byte[] signature)
    {
        ArgumentNullException.ThrowIfNull(trustedPublicKey);
        ArgumentNullException.ThrowIfNull(signature);
        if (trustedPublicKey.KeySize < 2048)
            throw new ArgumentException("RSA trust key must be at least 2048 bits", nameof(trustedPublicKey));
        return LoadCore(packageRoot, trustedPublicKey, signature, null);
    }
    /// <summary>Authenticates the captured manifest against an independently trusted SHA-256 digest.</summary>
    public static LoadedRulePackage LoadWithTrustedManifestHash(string packageRoot, string expectedSha256)
    {
        ArgumentNullException.ThrowIfNull(expectedSha256);
        if (expectedSha256.Length != 64 || expectedSha256.Any(c => !Uri.IsHexDigit(c)))
            throw new ArgumentException("A SHA-256 hex digest is required", nameof(expectedSha256));
        return LoadCore(packageRoot, null, null, expectedSha256);
    }

    private static LoadedRulePackage LoadCore(string packageRoot, RSA? trustedPublicKey, byte[]? signature, string? expectedSha256)
    {
        var root = Path.GetFullPath(packageRoot);
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
        // licenseEvidence is optional upstream metadata and is accepted by the DTO below.
        byte[] manifestBytes;
        using (var stream = SecureRuleFile.Open(root, "manifest.json"))
        {
            if (stream.Length > 16_000_000)
                throw new InvalidDataException("Manifest exceeds byte limit");
            manifestBytes = new byte[checked((int)stream.Length)];
            stream.ReadExactly(manifestBytes);
            if (stream.ReadByte() != -1)
                throw new InvalidDataException("Manifest changed while reading");
        }
        if (trustedPublicKey is not null && !trustedPublicKey.VerifyData(manifestBytes, signature!, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
            throw new InvalidDataException("Manifest signature verification failed");
        var manifestHash = Convert.ToHexString(SHA256.HashData(manifestBytes)).ToLowerInvariant();
        if (expectedSha256 is not null && !string.Equals(manifestHash, expectedSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Manifest identity mismatch");
        var manifest = JsonSerializer.Deserialize<Manifest>(manifestBytes, options)
         ?? throw new InvalidDataException("Missing manifest");
        if (manifest.Standard is "france-invoice" or "france-cdar")
        {
            using var document = JsonDocument.Parse(manifestBytes);
            RejectDuplicateProperties(document.RootElement);
        }
        if (manifest.SchemaVersion != 1 || string.IsNullOrWhiteSpace(manifest.Standard) || string.IsNullOrWhiteSpace(manifest.Version) ||
           manifest.Artifacts is null || manifest.Artifacts.Count == 0 || manifest.Profiles is null || manifest.Profiles.Count == 0)
            throw new InvalidDataException("Incomplete or unsupported package");
        // This partial composite is assembled from pinned Factur-X 1.10 and FNFE inputs.
        // Its label alone cannot authenticate its profile, syntax, steps or assets.
        if (manifest.Standard == "france-invoice" && manifest.Version == "1.5-partial-facturx-1.10.0" &&
            manifestHash != "f52ade3468797e2d0fc7a75ae25850e5bb8fc2a46037d4133ce0e55ece8c450e")
            throw new InvalidDataException("French 1.5 partial composite manifest identity mismatch");
        if (manifest.Standard == "france-invoice" && manifest.Version == "1.4.0.04" && manifestHash is not (
            "766a4bbd572b1d702c57b18b82fbd22e32c3871b9e142b2c9fc221b8ce99fd9e" or // Factur-X BASIC-WL CII
            "4f2667a8fd3721deac3ddddc02a713d248ac0e03d0edca344ebfa26236b8e654" or // Factur-X EN 16931 CII
            "0af8ac4f6feef440076e46edaf55b9cf8a5f1842bacbb86e6f1433e31775b948" or // Factur-X EXTENDED CII
            "a71a7cd901c95fdad8275b8810528d66dca54e1f92a6e114899208909d1ace90" or // EXTENDED-CTC-FR CII
            "3c5500134d495764ed6a8c39c62568ed39501bc1fc5c16367dff2c1b2c408fd3" or // EXTENDED-CTC-FR UBL
            "c58be11e82b5f3b69003d7f36b050fd7e2d57db65e1946f78eeed9a9bb186d66" or // EN 16931 CII
            "15274e72f079a3463357d84e54addb375ffea878cdcda13557f46aaa7f2944e0")) // EN 16931 UBL
            throw new InvalidDataException("Historical French invoice manifest does not match a pinned FNFE profile package");
        if ((manifest.Standard is "france-invoice" or "france-cdar") &&
            !(manifest.Standard == "france-invoice" && manifest.Version == "1.5-partial-facturx-1.10.0") &&
            trustedPublicKey is null && expectedSha256 is null)
            throw new InvalidDataException("French packages require a trusted manifest hash or signature");
        var assets = new List<RuleAsset>();
        foreach (var asset in manifest.Artifacts.Values)
        {
            if (asset is null || string.IsNullOrWhiteSpace(asset.License) || asset.Distribution is not ("bundled" or "download") ||
               !Uri.TryCreate(asset.Source, UriKind.Absolute, out var source) || source.Scheme != Uri.UriSchemeHttps)
                throw new InvalidDataException("Invalid asset metadata");
            assets.Add(new(asset.Path, asset.Sha256));
        }
        var verified = new RuleAssetManifest(manifest.Version, manifest.Artifacts.Values.First().Source, "See per-asset terms", assets);
        var snapshot = verified.Capture(root);
        string Resolve(string key) => manifest.Artifacts.TryGetValue(key, out var asset) ? asset.Path : throw new InvalidDataException("Unknown artifact reference");
        var bundles = new List<ProfileRuleBundle>();
        foreach (var profile in manifest.Profiles.Values)
        {
            if (profile is null || profile.DocumentIdentifiers is null || profile.DocumentIdentifiers.Length == 0 ||
               profile.Steps is null || profile.Steps.Length < 2)
                throw new InvalidDataException("Incomplete profile");
            var syntax = profile.Syntax switch
            {
                "CrossIndustryInvoice" => InvoiceSyntax.CrossIndustryInvoice,
                "UblInvoice" => InvoiceSyntax.UblInvoice,
                "UblCreditNote" => InvoiceSyntax.UblCreditNote,
                "CrossDomainAcknowledgementAndResponse" => InvoiceSyntax.CrossDomainAcknowledgementAndResponse,
                _ => throw new InvalidDataException("Unsupported invoice syntax")
            };
            var processes = profile.ProcessIdentifiers;
            if (processes is not null && (processes.Length == 0 || processes.Any(string.IsNullOrWhiteSpace)))
                throw new InvalidDataException("Invalid process identifiers");
            if (manifest.Standard == "zugferd" && (syntax != InvoiceSyntax.CrossIndustryInvoice || processes is not null))
                throw new InvalidDataException("ZUGFeRD requires CII with process-independent registration");
            if (manifest.Standard == "peppol" && (syntax is not (InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) || processes is null))
                throw new InvalidDataException("Peppol requires UBL and explicit process identifiers");
            if (manifest.Standard == "peppol-self-billing" &&
                (syntax is not (InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) || processes is null ||
                 profile.DocumentIdentifiers.Any(id => id != "urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:selfbilling:3.0") ||
                 processes.Any(id => id != "urn:fdc:peppol.eu:2017:poacc:selfbilling:01:1.0")))
                throw new InvalidDataException("Peppol Self-Billing requires its exact UBL profile and process identifiers");
            if (manifest.Standard.StartsWith("pint-", StringComparison.Ordinal) &&
                (syntax is not (InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) || processes is null))
                throw new InvalidDataException("PINT requires UBL and explicit process identifiers");
            var pintIdentity = manifest.Standard switch
            {
                "pint-jp" => "urn:peppol:pint:billing-1@jp-1",
                "pint-aunz" => "urn:peppol:pint:billing-1@aunz-1",
                "pint-sg" => "urn:peppol:pint:billing-1@sg-1",
                "pint-my" => "urn:peppol:pint:billing-1@my-1",
                "pint-ae" => "urn:peppol:pint:billing-1@ae-1",
                "pint-om" => "urn:peppol:pint:billing-1@om-1",
                "pint-ae-sb" => "urn:peppol:pint:selfbilling-1@ae-1",
                "pint-om-sb" => "urn:peppol:pint:selfbilling-1@om-1",
                _ => null
            };
            if (manifest.Standard.StartsWith("pint-", StringComparison.Ordinal) && pintIdentity is null)
                throw new InvalidDataException("Unsupported PINT jurisdiction");
            if (pintIdentity is not null &&
                (profile.DocumentIdentifiers.Any(id => !string.Equals(id, pintIdentity, StringComparison.Ordinal) &&
                     !(manifest.Standard == "pint-jp" && string.Equals(id, "urn:fdc:peppol:jp:billing:3.0", StringComparison.Ordinal))) ||
                 processes is null || processes.Any(id => !string.Equals(id, manifest.Standard is "pint-ae-sb" or "pint-om-sb" ? "urn:peppol:bis:selfbilling" : "urn:peppol:bis:billing", StringComparison.Ordinal) &&
                     !(manifest.Standard == "pint-jp" && string.Equals(id, "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0", StringComparison.Ordinal)))))
                throw new InvalidDataException("PINT jurisdiction or process identifier does not match the package standard");
            if (manifest.Standard == "france-cdar" && (syntax != InvoiceSyntax.CrossDomainAcknowledgementAndResponse || processes is not null))
                throw new InvalidDataException("French CDAR requires the CDAR syntax and process-independent registration");
            if (manifest.Standard == "france-invoice" && (syntax is not (InvoiceSyntax.CrossIndustryInvoice or InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) || processes is not null))
                throw new InvalidDataException("French invoice profiles require CII or UBL and process-independent registration");
            var steps = profile.Steps;
            if (manifest.Version == "1.4.0.04" && manifest.Standard == "france-invoice" &&
                (steps.Length != 3 || steps[1].Artifact == steps[2].Artifact))
                throw new InvalidDataException("Historical French invoice profiles require distinct base and French rule layers");
            if (manifest.Version == "1.4.0.04" && manifest.Standard == "france-cdar" && steps.Length != 2)
                throw new InvalidDataException("Historical French CDAR profiles require a schema and rule layer");
            if (steps.Any(s => s is null || string.IsNullOrWhiteSpace(s.Id)) || steps.Select(s => s.Id).Distinct(StringComparer.Ordinal).Count() != steps.Length ||
               steps[0].Type != "xsd" || steps[0].OnFailure != "stop" || steps[0].ResultFormat != "schema-diagnostics" ||
               steps.Skip(1).Any(s => s.Type != "xslt" || s.OnFailure != "continue" || s.ResultFormat != "svrl" || s.XsltVersion is not (null or "1.0" or "2.0" or "3.0")))
                throw new InvalidDataException("Unsupported validation sequence");
            foreach (var step in steps)
            {
                Resolve(step.Artifact);
                foreach (var dependency in step.Dependencies ?? [])
                    Resolve(dependency);
            }
            if (manifest.Standard == "france-cdar" && manifest.Version == "1.4.0.04")
            {
                var ids = new HashSet<string>(StringComparer.Ordinal) { "urn.cpro.gouv.fr:1p0:CDV:invoice", "urn.cpro.gouv.fr:1p0:CDV:einvoicingF2" };
                var expectedDependencies = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "18267230b49b9dd8e29a31209a85d06f9180859c3ac2b81d900a00a3f7272656", "7bb5eb6768f89625c72a6c71fcca33d2083aecc4f16ad45d3b34919b822a01c1",
                    "e93ee4bbb3ee68c9bd7fe11ca4c109b66ea28a555c4b3f0ffc8bf6988b530418", "7534c7f4e6c51959f7cb75d53391d9f47d8787f25ca7656702d3fb79c5618202",
                    "99ecdaf8a07492dc1f77c7a485a066310f2b2dea3c161aa72e1113bba2db3ae2", "8fefe501824aaa9098169dbf530b75037a428ba338129c9ed5d03a109f79bc8d",
                    "1b33f192fd1575223c5829be8e8c9930f1fef560aec5de193219ad0ad90a34e4", "1c90c2de5327eb50c5f28a0b84339a057590dd650ab49094167f6ab9d8178d0c",
                    "35fb52e4ce999bebe065291a000456bd1e916994639e8ddddfda20790e3ba3c1", "055355fac00e61a9475a154c8f1361bee517049aaff6adecdcc966d0baaf33f4",
                    "1953681991569751c95fbc34a39c8aea5a5a0e9c82234185ad30df902958b4c9", "72d714dd50415d7fccd8f9e2ab143c108e3a0c87a7a03bc1a0095fa3ed4d9cda",
                    "23eb942f0b02dae57330512c362efcc63f925ec1cf832745e2b59241a12c3c34"
                };
                var historicalDependencies = steps[0].Dependencies ?? [];
                if (profile.DocumentIdentifiers.Any(id => !ids.Contains(id)) || profile.DocumentIdentifiers.Distinct(StringComparer.Ordinal).Count() != profile.DocumentIdentifiers.Length ||
                    !string.Equals(manifest.Artifacts[steps[0].Artifact].Sha256, "cacdfe3cfe0e105f9f53d8392ccc36d0a322dd2eed270a569b725f23b16b85a1", StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(manifest.Artifacts[steps[1].Artifact].Sha256, "9dc332d7375583043a525961471b3df33e1dc074ed467b6bb9d4edaabc59ecdd", StringComparison.OrdinalIgnoreCase) ||
                    historicalDependencies.Length != expectedDependencies.Count || !expectedDependencies.SetEquals(historicalDependencies.Select(key => manifest.Artifacts[key].Sha256)) ||
                    (steps[1].Dependencies?.Length ?? 0) != 0 || steps[1].XsltVersion is not null || (steps[0].PreloadedSchemas?.Length ?? 0) != 0 || (steps[0].TrustedInternalDtdSchemas?.Length ?? 0) != 0 ||
                    profile.SeverityOverrides is { Count: > 0 })
                    throw new InvalidDataException("Historical French CDAR profile or asset identities do not match the pinned FNFE package");
            }
            // Different manifest keys can name the same captured bytes.  Such aliases
            // do not supply the two independent historical invoice rule layers.
            if (manifest.Version == "1.4.0.04" && manifest.Standard == "france-invoice" &&
                string.Equals(manifest.Artifacts[steps[1].Artifact].Sha256, manifest.Artifacts[steps[2].Artifact].Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Historical French invoice rule layers must have distinct content");
            if (steps.Skip(1).Any(s => s.PreloadedSchemas is not null || s.TrustedInternalDtdSchemas is not null))
                throw new InvalidDataException("Schema preload options are restricted to the XSD step");
            var dependencies = new HashSet<string>(steps[0].Dependencies ?? [], StringComparer.Ordinal);
            string[] ResolveSchemaOptions(string[]? keys)
            {
                if (keys is null)
                    return [];
                if (keys.Any(k => !dependencies.Contains(k)) || keys.Distinct(StringComparer.Ordinal).Count() != keys.Length)
                    throw new InvalidDataException("Schema preload must reference declared dependencies exactly once");
                return keys.Select(Resolve).ToArray();
            }
            var preloaded = ResolveSchemaOptions(steps[0].PreloadedSchemas);
            var internalDtd = ResolveSchemaOptions(steps[0].TrustedInternalDtdSchemas);
            if (internalDtd.Any(p => !preloaded.Contains(p, StringComparer.Ordinal)))
                throw new InvalidDataException("Internal DTD schemas must be explicitly preloaded");
            var schemas = VerifiedSchemaCache.Get(root, verified, Resolve(steps[0].Artifact), preloaded, internalDtd, (steps[0].Dependencies ?? []).Select(Resolve).ToArray(), snapshot);
            var sheets = steps.Skip(1).Select(s => Path.Combine(root, Resolve(s.Artifact))).ToArray();
            var stylesheetAssets = steps.Skip(1).Select(step => (IReadOnlyDictionary<string, string>)
             new[] { step.Artifact }.Concat(step.Dependencies ?? []).Distinct(StringComparer.Ordinal)
              .ToDictionary(key => new Uri(Path.Combine(root, Resolve(key))).AbsoluteUri, key => manifest.Artifacts[key].Sha256, StringComparer.Ordinal)).ToArray();
            var stylesheetSnapshots = steps.Skip(1).Select(step => (IReadOnlyDictionary<string, byte[]>)
             new[] { step.Artifact }.Concat(step.Dependencies ?? []).Distinct(StringComparer.Ordinal)
              .ToDictionary(key => new Uri(Path.Combine(root, Resolve(key))).AbsoluteUri, key => snapshot[Resolve(key)], StringComparer.Ordinal)).ToArray();
            foreach (var identity in profile.DocumentIdentifiers)
            {
                if (string.IsNullOrWhiteSpace(identity))
                    throw new InvalidDataException("Missing document identifier");
                foreach (var process in processes?.Cast<string?>() ?? new string?[] { null })
                    bundles.Add(new(new(syntax, identity, process), manifest.Version, schemas, sheets, IgnoreProcessId: (manifest.Standard is "zugferd" or "xrechnung" or "en16931" or "france-cdar" or "france-invoice") && processes is null, SeverityOverrides: profile.SeverityOverrides, StylesheetAssets: stylesheetAssets)
                    {
                        StylesheetSnapshots = stylesheetSnapshots
                    });
            }
        }
        var registry = new ProfileRuleRegistry(bundles);
        return new LoadedRulePackage(registry, manifest.Standard, manifest.Version, manifestHash)
        {
            VerifiedSnapshot = new(registry, manifest.Standard, manifest.Version, manifestHash, trustedPublicKey is not null || expectedSha256 is not null)
        };
    }

    private static void RejectDuplicateProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate French package manifest property");
                RejectDuplicateProperties(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) RejectDuplicateProperties(item);
    }
}

/// <summary>Identity of a registry and the exact verified manifest from which it was loaded.</summary>
public sealed record LoadedRulePackage(ProfileRuleRegistry Registry, string Standard, string Version, string ManifestSha256)
{
    internal sealed record Snapshot(ProfileRuleRegistry Registry, string Standard, string Version, string ManifestSha256, bool Authenticated);
    internal Snapshot? VerifiedSnapshot { get; init; }

    /// <summary>Whether the exact captured manifest was authenticated by caller-provided trust.</summary>
    public bool IsAuthenticatedSnapshot => IsVerifiedSnapshot && VerifiedSnapshot!.Authenticated;

    /// <summary>Whether this exact registry and identity were captured by the portable package loader.
    /// This does not authenticate an arbitrary manifest or establish rule coverage.</summary>
    public bool IsVerifiedSnapshot => VerifiedSnapshot is { } snapshot &&
        ReferenceEquals(Registry, snapshot.Registry) && Standard == snapshot.Standard && Version == snapshot.Version &&
        ManifestSha256 == snapshot.ManifestSha256;
}
