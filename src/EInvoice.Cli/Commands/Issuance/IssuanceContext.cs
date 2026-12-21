using System.Security.Cryptography;
using EInvoice.SDK.Persistence;
using EInvoice.SDK.RuleUpdates;
using EInvoice.Validation;

internal static class IssuanceContext
{
    internal static string? ValidationWorker()
    {
        var configured = Environment.GetEnvironmentVariable("EINVOICE_VALIDATION_WORKER");
        if (configured is not null) return configured;
        var name = OperatingSystem.IsWindows() ? "EInvoice.Validation.Worker.exe" : "EInvoice.Validation.Worker";
        var bundled = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "worker", name));
        return File.Exists(bundled) ? bundled : null;
    }
    internal static bool ConfiguredFile(string name)
    {
        var path = Environment.GetEnvironmentVariable(name);
        return !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && File.Exists(path);
    }
    internal static bool ConfiguredDirectory(string name)
    {
        var path = Environment.GetEnvironmentVariable(name);
        return !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && Directory.Exists(path);
    }
    internal static bool ConfiguredAbsolutePath(string name)
    {
        var path = Environment.GetEnvironmentVariable(name);
        return !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path);
    }
    internal static (string? PublicKey, string? Signature) IssuanceTrust(string packageRoot)
    {
        var publicKeyPath = Environment.GetEnvironmentVariable("EINVOICE_RULE_PUBLIC_KEY_PATH");
        var signaturePath = Environment.GetEnvironmentVariable("EINVOICE_RULE_SIGNATURE_PATH");
        if (publicKeyPath is null && signaturePath is null) return (null, null);
        if (string.IsNullOrWhiteSpace(publicKeyPath) || string.IsNullOrWhiteSpace(signaturePath) ||
            !Path.IsPathFullyQualified(publicKeyPath) || !Path.IsPathFullyQualified(signaturePath))
            throw new InvalidDataException("Both absolute rule public key and signature paths are required.");
        var relative = Path.GetRelativePath(Path.GetFullPath(packageRoot), Path.GetFullPath(publicKeyPath));
        if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException("The rule trust key must be outside the package directory.");
        var pem = new System.Text.UTF8Encoding(false, true).GetString(SignedRuleTrust.ReadProtectedFile(publicKeyPath, 16384));
        if (pem.Contains("PRIVATE KEY", StringComparison.Ordinal)) throw new InvalidDataException("Expected a public key PEM.");
        using var key = RSA.Create();
        key.ImportFromPem(pem);
        if (key.KeySize < 2048) throw new InvalidDataException("The rule trust key is too small.");
        var proof = SignedRuleTrust.ReadProtectedFile(signaturePath, 8192);
        return (Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()), Convert.ToBase64String(proof));
    }
    internal static LoadedRulePackage LoadOfflinePackage(string packageRoot)
    {
        var trust = IssuanceTrust(packageRoot);
        if (CliSharedRules.ActivationConfigured() && trust.PublicKey is null)
            throw new InvalidOperationException("Activated rule discovery requires signed rule trust.");
        return trust.PublicKey is null ? PortableRulePackage.LoadWithIdentity(packageRoot) :
            new SignedRuleTrust(Convert.FromBase64String(trust.PublicKey), Convert.FromBase64String(trust.Signature!)).LoadWithIdentity(packageRoot);
    }
    internal static (SharedIssuanceContext Context, ActiveRuleSnapshot? Active) CliSharedCapture(string packageRoot, string version)
    {
        var trust = IssuanceTrust(packageRoot);
        var key = trust.PublicKey is null ? null : Convert.FromBase64String(trust.PublicKey);
        return CliSharedRules.Capture(packageRoot, version, key, trust.Signature is null ? null : Convert.FromBase64String(trust.Signature));
    }
    internal static SharedIssuanceContext CliSharedContext(string packageRoot, string version) => CliSharedCapture(packageRoot, version).Context;

    internal static IsolatedValidator IssuanceValidator(string worker, string packageRoot, SharedIssuanceContext? context = null, XmlInputLimits? inputLimits = null)
    {
        var trust = IssuanceTrust(packageRoot);
        if (context is not null)
        {
            var keyHash = trust.PublicKey is null ? "unsigned" : Convert.ToHexString(SHA256.HashData(Convert.FromBase64String(trust.PublicKey))).ToLowerInvariant();
            if (context.TrustKeySha256 != keyHash) throw new InvalidOperationException("Shared rule trust changed.");
        }
        return new IsolatedValidator(new ValidationWorkerOptions(worker, [], TimeSpan.FromSeconds(30), 1_000_000_000, 512_000_000)
        { RuleTrustPublicKey = trust.PublicKey, RuleTrustSignature = trust.Signature,
          ExpectedManifestSha256 = context?.ManifestSha256, ExpectedEngineIdentity = context?.EngineIdentity, InputLimits = inputLimits ?? new XmlInputLimits() });
    }
    internal static async Task<Result> CliValidateIssuanceAsync(string worker, string packageRoot, string version, byte[] xml,
        SharedIssuanceContext? context, CancellationToken token = default, XmlInputLimits? inputLimits = null)
    {
        if (context is not null && context.ActivationAuthorizationSha256.Length != 0)
        {
            var captured = CliSharedCapture(packageRoot, version);
            if (captured.Context != context || captured.Active is null) throw new InvalidOperationException("Shared activation changed.");
            var pinned = captured.Active.CreateIsolated(new ValidationWorkerOptions(worker, [], TimeSpan.FromSeconds(30), 1_000_000_000, 512_000_000)
            { ExpectedManifestSha256 = context.ManifestSha256, ExpectedEngineIdentity = context.EngineIdentity, InputLimits = inputLimits ?? new XmlInputLimits() });
            return await pinned.ValidateAsync(xml, token);
        }
        return await IssuanceValidator(worker, packageRoot, context, inputLimits).ValidateAsync(xml, Path.GetFullPath(packageRoot), version, token);
    }
}
