// Applies operator-published, signed rule updates without changing in-flight snapshots.

using System.Text.Json;
using System.Text.Json.Serialization;
using EInvoice.SDK.RuleUpdates;
using EInvoice.Validation;

internal sealed record RuleUpdateFile(string PackageRoot, string PackageSignaturePath, string MetadataPath, string MetadataSignaturePath,
    string? RollbackPackageRoot = null, string? RollbackPackageSignaturePath = null,
    string? RollbackMetadataPath = null, string? RollbackMetadataSignaturePath = null);

internal sealed class RuleActivationUpdateWorker : BackgroundService
{
    private readonly RuleActivationManager manager;
    private readonly ValidationWorkerOptions options;
    private readonly string updatePath;
    private readonly string root;
    private readonly byte[] smoke;
    private readonly ILogger<RuleActivationUpdateWorker> logger;
    private string? lastAppliedHash;
    private static readonly JsonSerializerOptions JsonOptions = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    public RuleActivationUpdateWorker(RuleActivationManager manager, ValidationWorkerOptions options, string updatePath,
        string root, byte[] smoke, ILogger<RuleActivationUpdateWorker> logger)
    {
        this.manager = manager;
        this.options = options;
        this.updatePath = updatePath;
        this.root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        this.smoke = (byte[])smoke.Clone();
        this.logger = logger;
        if (!Path.IsPathFullyQualified(updatePath) || !Path.IsPathFullyQualified(root) ||
            !Directory.Exists(root) || this.root == Path.GetPathRoot(this.root) || !Inside(updatePath))
            throw new ArgumentException("Invalid protected rule-update paths.");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (File.Exists(updatePath)) Apply();
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or OperationCanceledException))
            {
                logger.LogWarning("Rule update was not activated ({ErrorType}).", ex.GetType().Name);
            }
            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken).ConfigureAwait(false);
        }
    }

    internal void ApplyOnce() => Apply();

    private void Apply()
    {
        var bytes = SignedRuleTrust.ReadProtectedFile(updatePath, 16384);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        if (hash == lastAppliedHash) return;
        var update = JsonSerializer.Deserialize<RuleUpdateFile>(bytes, JsonOptions) ?? throw new InvalidDataException("Missing rule update.");
        var candidate = ReadInput(update.PackageRoot, update.PackageSignaturePath, update.MetadataPath, update.MetadataSignaturePath);
        var rollbackValues = new[] { update.RollbackPackageRoot, update.RollbackPackageSignaturePath, update.RollbackMetadataPath, update.RollbackMetadataSignaturePath };
        if (rollbackValues.Any(value => value is not null) && rollbackValues.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("Rollback inputs must be supplied together.");
        RuleActivationInput? rollback = rollbackValues[0] is null ? null : ReadInput(rollbackValues[0]!, rollbackValues[1]!, rollbackValues[2]!, rollbackValues[3]!);
        bool Smoke(ActiveRuleSnapshot snapshot) => snapshot.CreateIsolated(options with { PrewarmRules = true })
            .ValidateAsync(smoke).GetAwaiter().GetResult().IsValid;
        // An already active sequence is a no-op; this does not authorize or activate the file contents.
        try
        {
            var current = manager.Capture();
            var activeSequence = current.Authorization.Sequence;
            static long Sequence(byte[] metadata) { using var json = JsonDocument.Parse(metadata); return json.RootElement.GetProperty("Sequence").GetInt64(); }
            if (Sequence(candidate.Metadata) == activeSequence)
            {
                if (rollback is not null && !Smoke(current))
                    _ = manager.Activate(rollback.PackageRoot, rollback.PackageSignature, rollback.Metadata, rollback.MetadataSignature, Smoke);
                lastAppliedHash = hash;
                return;
            }
            if (rollback is not null && Sequence(rollback.Metadata) == activeSequence)
            {
                lastAppliedHash = hash;
                return;
            }
        }
        catch (InvalidOperationException) { /* Another instance may have advanced the journal; adopt its exact authorization below. */ }
        RuleActivationOutcome outcome;
        if (rollback is null)
        {
            var active = manager.Activate(candidate.PackageRoot, candidate.PackageSignature, candidate.Metadata, candidate.MetadataSignature, Smoke);
            outcome = new(active, false);
        }
        else
        {
            try { outcome = manager.ActivateWithRollback(candidate, rollback, Smoke, Smoke); }
            catch (InvalidOperationException)
            {
                // A different instance may already have activated the signed rollback.
                var active = manager.Activate(rollback.PackageRoot, rollback.PackageSignature, rollback.Metadata, rollback.MetadataSignature, Smoke);
                outcome = new(active, true);
            }
        }
        lastAppliedHash = hash;
        logger.LogInformation("Rule update activated: sequence {Sequence}, manifest {Manifest}, rollback {Rollback}.",
            outcome.Active.Authorization.Sequence, outcome.Active.Package.ManifestSha256, outcome.RolledBack);
    }

    private RuleActivationInput ReadInput(string packageRoot, string packageSignature, string metadata, string metadataSignature)
    {
        if (new[] { packageRoot, packageSignature, metadata, metadataSignature }.Any(value => string.IsNullOrWhiteSpace(value) || !Path.IsPathFullyQualified(value) || !Inside(value)))
            throw new InvalidDataException("Rule update inputs must be absolute paths under the protected update root.");
        var canonicalPackage = Path.GetFullPath(packageRoot);
        foreach (var path in new[] { packageSignature, metadata, metadataSignature })
        {
            var relative = Path.GetRelativePath(canonicalPackage, Path.GetFullPath(path));
            if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new InvalidDataException("Rule authorization material must be outside the package.");
        }
        return new(canonicalPackage, SignedRuleTrust.ReadProtectedFile(packageSignature, 8192),
            SignedRuleTrust.ReadProtectedFile(metadata, 16384), SignedRuleTrust.ReadProtectedFile(metadataSignature, 8192));
    }

    private bool Inside(string path)
    {
        var relative = Path.GetRelativePath(root, Path.GetFullPath(path));
        return relative != "." && !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }
}
