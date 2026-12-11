// Restores an already-authorized rule activation without advancing its journal.

using System.Security.Cryptography;
using EInvoice.SDK.Persistence;
using EInvoice.SDK.RuleUpdates;
using EInvoice.Validation;

internal static class CliSharedRules
{
    private static readonly string[] ActivationSettings = ["EINVOICE_ACTIVATION_SCOPE", "EINVOICE_ACTIVATION_METADATA_PATH", "EINVOICE_ACTIVATION_SIGNATURE_PATH",
        "EINVOICE_ACTIVATION_KEY_PATH", "EINVOICE_ACTIVATION_STATE_PATH"];
    internal static bool ActivationConfigured() => ActivationSettings.Any(name => Environment.GetEnvironmentVariable(name) is not null);

    private sealed class ReadOnlyState(IRuleActivationState inner) : IRuleActivationState
    {
        public RuleActivationStateRecord Read(string scope) => inner.Read(scope);
        public bool TryAdvance(string scope, long expectedSequence, long nextSequence, string authorizationSha256) => false;
    }

    internal static (SharedIssuanceContext Context, ActiveRuleSnapshot? Active) Capture(
        string packageRoot, string version, byte[]? ruleKey, byte[]? signature)
    {
        var values = ActivationSettings.Select(Environment.GetEnvironmentVariable).ToArray();
        if (values.All(x => x is null))
        {
            var package = ruleKey is null ? PortableRulePackage.LoadWithIdentity(packageRoot) : new SignedRuleTrust(ruleKey, signature!).LoadWithIdentity(packageRoot);
            return (SharedIssuanceContext.Create(package, version, ruleKey), null);
        }
        if (values.Any(string.IsNullOrWhiteSpace) || ruleKey is null || signature is null)
            throw new InvalidOperationException("Shared activated issuance requires signed rules and all activation paths and scope.");
        var scope = values[0]!;
        foreach (var path in values.Skip(1).Select(x => x!))
        {
            if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("Activation paths must be absolute.");
            var relative = Path.GetRelativePath(Path.GetFullPath(packageRoot), Path.GetFullPath(path));
            if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new InvalidOperationException("Activation trust and state must be outside the rule package.");
        }
        var metadata = SignedRuleTrust.ReadProtectedFile(values[1]!, 16384);
        var metadataSignature = SignedRuleTrust.ReadProtectedFile(values[2]!, 8192);
        var keyPem = new System.Text.UTF8Encoding(false, true).GetString(SignedRuleTrust.ReadProtectedFile(values[3]!, 16384));
        if (keyPem.Contains("PRIVATE KEY", StringComparison.Ordinal)) throw new InvalidDataException("Expected an activation public key.");
        using var authority = RSA.Create();
        authority.ImportFromPem(keyPem);
        using var packageKey = RSA.Create();
        packageKey.ImportSubjectPublicKeyInfo(ruleKey, out _);
        var state = new FileRuleActivationState(values[4]!, scope);
        var saved = state.Read(scope);
        var authorizationHash = Convert.ToHexString(SHA256.HashData(metadata)).ToLowerInvariant();
        if (saved.Sequence <= 0 || !string.Equals(saved.AuthorizationSha256, authorizationHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The activation is not the current authorized journal entry.");
        var manager = new RuleActivationManager(scope, new ReadOnlyState(state), authority, packageKey, prewarmInProcess: false);
        // Restore only a journal entry already committed by the host's smoke-tested activation.
        // ReadOnlyState prevents this CLI path from approving or advancing a new authorization.
        var active = manager.Activate(packageRoot, signature, metadata, metadataSignature, _ => true);
        if (active.Authorization.Version != version) throw new InvalidOperationException("The selected rule version differs from the activation.");
        _ = manager.Capture();
        var context = SharedIssuanceContext.Create(active.Package, version, ruleKey) with
        {
            ActivationAuthorizationSha256 = authorizationHash,
            ActivationAuthoritySha256 = Convert.ToHexString(SHA256.HashData(authority.ExportSubjectPublicKeyInfo())).ToLowerInvariant()
        };
        return (context, active);
    }
}
