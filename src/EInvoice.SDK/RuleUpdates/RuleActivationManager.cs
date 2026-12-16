// Authenticates rule activations and pins each validation to an immutable snapshot.

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using EInvoice.Validation;

namespace EInvoice.SDK.RuleUpdates;

/// <summary>Signed authorization for a single package and exact profile. Sequence numbers must increase, including for rollbacks.</summary>
public sealed record RuleActivationAuthorization(string Scope, long Sequence, string Standard, string Version, string ManifestSha256,
    ProfileIdentity Profile, DateTimeOffset ValidFrom, DateTimeOffset ValidUntil);

/// <summary>
/// Durable, trusted monotonic state. Implementations must atomically compare and advance across all
/// processes using the same scope, persist before returning success, and prevent unauthorized writes.
/// A missing record is sequence zero; neither restoring old storage nor resetting the scope is safe.
/// </summary>
public interface IRuleActivationState
{
    RuleActivationStateRecord Read(string scope);
    bool TryAdvance(string scope, long expectedSequence, long nextSequence, string authorizationSha256);
}

/// <summary>Last durably accepted sequence and the hash of its exact signed authorization.</summary>
public sealed record RuleActivationStateRecord(long Sequence, string? AuthorizationSha256);

/// <summary>An activation and the exact authenticated package retained for in-flight work.</summary>
public sealed record ActiveRuleSnapshot(RuleActivationAuthorization Authorization, LoadedRulePackage Package)
{
    /// <summary>Trusted versioned directory used when an isolated worker captures its own signed assets.</summary>
    public string PackageRoot { get; init; } = "";
    public string RuleTrustPublicKey { get; init; } = "";
    public string RuleTrustSignature { get; init; } = "";

    public Result Validate(byte[] invoice, Validator validator)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(validator);
        if (invoice.Length > validator.InputLimits.MaxBytes)
            return new Result([new Issue("xml", "error", "Invoice exceeds the input byte limit.")], false);
        var snapshot = (byte[])invoice.Clone();
        var detected = ProfileDetection.Detect(snapshot, validator.InputLimits);
        if (detected.Identity != Authorization.Profile)
            return new Result([new Issue("profile", "error", "Invoice does not match the authorized profile.")], false);
        return Package.Registry.Validate(snapshot, Authorization.Version, validator);
    }

    /// <summary>Creates a worker tied to this snapshot's signed package and exact authorized profile.</summary>
    public IsolatedActiveRuleSnapshot CreateIsolated(ValidationWorkerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrEmpty(PackageRoot) || string.IsNullOrEmpty(RuleTrustPublicKey) || string.IsNullOrEmpty(RuleTrustSignature))
            throw new InvalidOperationException("Snapshot does not have authenticated worker inputs.");
        return new IsolatedActiveRuleSnapshot(this, new IsolatedValidator(options with
        {
            RuleTrustPublicKey = RuleTrustPublicKey,
            RuleTrustSignature = RuleTrustSignature
        }));
    }
}

/// <summary>Isolated worker pinned to the same signed manifest and exact profile as its captured snapshot.</summary>
public sealed class IsolatedActiveRuleSnapshot
{
    private readonly ActiveRuleSnapshot snapshot;
    private readonly IsolatedValidator worker;
    internal IsolatedActiveRuleSnapshot(ActiveRuleSnapshot snapshot, IsolatedValidator worker)
    {
        this.snapshot = snapshot;
        this.worker = worker;
    }
    public Task<Result> ValidateAsync(byte[] invoice, CancellationToken cancellationToken = default) =>
        ValidateAsync(invoice, false, cancellationToken);

    internal Task<Result> ValidateAsync(byte[] invoice, bool explainAmounts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (invoice.Length > worker.InputLimits.MaxBytes)
            return Task.FromResult(new Result([new Issue("xml", "error", "Invoice exceeds the input byte limit.")], false));
        var bytes = (byte[])invoice.Clone();
        if (ProfileDetection.Detect(bytes, worker.InputLimits).Identity != snapshot.Authorization.Profile)
            return Task.FromResult(new Result([new Issue("profile", "error", "Invoice does not match the authorized profile.")], false));
        return explainAmounts
            ? worker.ValidateWithCalculationsAsync(bytes, snapshot.PackageRoot, snapshot.Authorization.Version, cancellationToken)
            : worker.ValidateAsync(bytes, snapshot.PackageRoot, snapshot.Authorization.Version, cancellationToken);
    }
}

/// <summary>Signed inputs supplied by a trusted deployment operator.</summary>
public sealed record RuleActivationInput(string PackageRoot, byte[] PackageSignature, byte[] Metadata, byte[] MetadataSignature);

public sealed record RuleActivationOutcome(ActiveRuleSnapshot Active, bool RolledBack);

/// <summary>
/// Stages signed packages and atomically swaps in-process snapshots after authenticated policy and smoke checks.
/// The application must provision independent trust keys and durable monotonic state outside the package.
/// </summary>
public sealed class RuleActivationManager
{
    private readonly object gate = new();
    private readonly string scope;
    private readonly IRuleActivationState state;
    private readonly RSA metadataKey;
    private readonly RSA packageKey;
    private readonly bool prewarmInProcess;
    private ActiveRuleSnapshot? current;
    private bool retired;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public RuleActivationManager(string scope, IRuleActivationState state, RSA metadataKey, RSA packageKey, bool prewarmInProcess = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        this.scope = scope;
        this.state = state ?? throw new ArgumentNullException(nameof(state));
        this.metadataKey = metadataKey ?? throw new ArgumentNullException(nameof(metadataKey));
        this.packageKey = packageKey ?? throw new ArgumentNullException(nameof(packageKey));
        this.prewarmInProcess = prewarmInProcess;
        if (metadataKey.KeySize < 2048 || packageKey.KeySize < 2048)
            throw new ArgumentException("Rule trust keys must be at least 2048 bits.");
    }

    /// <summary>Returns a snapshot reference that remains valid after subsequent activation.</summary>
    public ActiveRuleSnapshot Capture()
    {
        if (Volatile.Read(ref retired))
            throw new InvalidOperationException("Rule trust has been retired.");
        var snapshot = Volatile.Read(ref current) ??
            throw new InvalidOperationException("No authorized rule snapshot is active.");
        var now = DateTimeOffset.UtcNow;
        if (now < snapshot.Authorization.ValidFrom || now >= snapshot.Authorization.ValidUntil ||
            state.Read(scope).Sequence != snapshot.Authorization.Sequence)
            throw new InvalidOperationException("The active authorization is expired or has been superseded.");
        return snapshot;
    }

    /// <summary>Stops new captures and activations after a trust key is revoked; already captured work is not interrupted.</summary>
    public void RetireTrust()
    {
        lock (gate)
        {
            Volatile.Write(ref retired, true);
            Volatile.Write(ref current, null);
        }
    }

    /// <summary>
    /// Verifies and compiles before activation. A rollback requires a newly signed authorization
    /// with a higher sequence and a currently valid window; an old authorization cannot be replayed.
    /// </summary>
    public ActiveRuleSnapshot Activate(string packageRoot, byte[] packageSignature, byte[] metadata,
        byte[] metadataSignature, Func<ActiveRuleSnapshot, bool> smokeCheck)
    {
        ArgumentNullException.ThrowIfNull(packageSignature);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(metadataSignature);
        ArgumentNullException.ThrowIfNull(smokeCheck);
        if (Volatile.Read(ref retired)) throw new InvalidOperationException("Rule trust has been retired.");
        if (metadata.Length is 0 or > 65536 || metadataSignature.Length is 0 or > 8192 || packageSignature.Length is 0 or > 8192)
            throw new InvalidDataException("Invalid activation authorization or signature size.");
        metadata = (byte[])metadata.Clone();
        packageSignature = (byte[])packageSignature.Clone();
        metadataSignature = (byte[])metadataSignature.Clone();
        if (!metadataKey.VerifyData(metadata, metadataSignature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
            throw new InvalidDataException("Invalid activation authorization signature.");
        var authorization = JsonSerializer.Deserialize<RuleActivationAuthorization>(metadata, JsonOptions)
            ?? throw new InvalidDataException("Missing activation authorization.");
        var now = DateTimeOffset.UtcNow;
        if (!string.Equals(authorization.Scope, scope, StringComparison.Ordinal) || authorization.Sequence <= 0 || authorization.Profile is null || string.IsNullOrWhiteSpace(authorization.Profile.SpecificationId) ||
            string.IsNullOrWhiteSpace(authorization.Standard) || string.IsNullOrWhiteSpace(authorization.Version) ||
            authorization.ManifestSha256 is null || authorization.ManifestSha256.Length != 64 ||
            authorization.ManifestSha256.Any(c => !char.IsAsciiHexDigit(c)) ||
            authorization.ValidUntil <= authorization.ValidFrom || now < authorization.ValidFrom || now >= authorization.ValidUntil)
            throw new InvalidDataException("Invalid or expired activation authorization.");
        var package = PortableRulePackage.LoadSignedWithIdentity(packageRoot, packageKey, packageSignature);
        if (package.Standard != authorization.Standard || package.Version != authorization.Version ||
            !string.Equals(package.ManifestSha256, authorization.ManifestSha256, StringComparison.OrdinalIgnoreCase) ||
            !package.Registry.ContainsExact(authorization.Profile, authorization.Version))
            throw new InvalidDataException("Authorized package identity or exact profile does not match.");
        if (prewarmInProcess) package.Registry.Prewarm(new SaxonSchematron());
        var candidate = new ActiveRuleSnapshot(authorization, package)
        {
            PackageRoot = Path.GetFullPath(packageRoot),
            RuleTrustPublicKey = Convert.ToBase64String(packageKey.ExportSubjectPublicKeyInfo()),
            RuleTrustSignature = Convert.ToBase64String(packageSignature)
        };
        if (!smokeCheck(candidate))
            throw new InvalidDataException("Rule package smoke check failed.");
        lock (gate)
        {
            if (retired) throw new InvalidOperationException("Rule trust has been retired.");
            now = DateTimeOffset.UtcNow;
            if (now < authorization.ValidFrom || now >= authorization.ValidUntil)
                throw new InvalidDataException("Activation authorization expired during staging.");
            var previous = state.Read(scope);
            if (previous is null || previous.Sequence < 0 || (previous.Sequence > 0 &&
                (previous.AuthorizationSha256 is null || previous.AuthorizationSha256.Length != 64 ||
                 previous.AuthorizationSha256.Any(c => !char.IsAsciiHexDigit(c)))))
                throw new InvalidDataException("Invalid trusted activation state.");
            var authorizationHash = Convert.ToHexString(SHA256.HashData(metadata)).ToLowerInvariant();
            if (authorization.Sequence == previous.Sequence && (current is null || current.Authorization.Sequence < authorization.Sequence) &&
                string.Equals(previous.AuthorizationSha256, authorizationHash, StringComparison.OrdinalIgnoreCase))
            {
                Volatile.Write(ref current, candidate);
                return candidate;
            }
            if (authorization.Sequence <= previous.Sequence || !state.TryAdvance(scope, previous.Sequence, authorization.Sequence, authorizationHash))
                throw new InvalidOperationException("Activation authorization is stale or concurrent activation won the race.");
            Volatile.Write(ref current, candidate);
            return candidate;
        }
    }

    /// <summary>
    /// Activates a candidate and immediately evaluates an application health gate. If the gate fails
    /// or throws, activates the separately signed rollback authorization with a higher sequence.
    /// If rollback is unavailable or rejected, subsequent captures fail closed.
    /// The health gate must not perform unbounded work or call back into this manager.
    /// </summary>
    public RuleActivationOutcome ActivateWithRollback(RuleActivationInput candidate, RuleActivationInput rollback,
        Func<ActiveRuleSnapshot, bool> smokeCheck, Func<ActiveRuleSnapshot, bool> healthCheck)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(rollback);
        ArgumentNullException.ThrowIfNull(smokeCheck);
        ArgumentNullException.ThrowIfNull(healthCheck);
        lock (gate)
        {
            var active = Activate(candidate.PackageRoot, candidate.PackageSignature, candidate.Metadata, candidate.MetadataSignature, smokeCheck);
            var healthy = false;
            try { healthy = healthCheck(active); }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException)) { }
            if (healthy) return new(active, false);
            try
            {
                var restored = Activate(rollback.PackageRoot, rollback.PackageSignature, rollback.Metadata, rollback.MetadataSignature, smokeCheck);
                return new(restored, true);
            }
            catch
            {
                Volatile.Write(ref current, null);
                throw;
            }
        }
    }
}
