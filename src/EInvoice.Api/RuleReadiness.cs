// Checks whether configured rule packages are ready for validation.

using System.Security.Cryptography;
using System.Text.Json;
using EInvoice.Validation;
using EInvoice.SDK.Webhooks;
using EInvoice.SDK.RuleUpdates;

// A single background integrity probe per instance; requests never wait indefinitely.
internal sealed class RuleReadiness
{
    private readonly string root, version;
    private readonly FileWebhookOutbox? outbox;
    private readonly SignedRuleTrust? trust;
    private readonly RuleActivationManager? activation;
    private readonly byte[] initialManifestHash;
    private readonly object gate = new();
    private Task<bool>? inFlight;
    private long completedAt;
    public RuleReadiness(string root, string version, FileWebhookOutbox? outbox = null, SignedRuleTrust? trust = null, RuleActivationManager? activation = null)
    {
        this.root = Path.GetFullPath(root);
        this.version = version;
        this.outbox = outbox;
        this.trust = trust;
        this.activation = activation;
        initialManifestHash = ManifestHash();
    }
    private byte[] ManifestBytes()
    {
        using var stream = File.OpenRead(Path.Combine(root, "manifest.json"));
        if (stream.Length > 1_000_000)
            throw new InvalidDataException("Manifest exceeds readiness limit");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1)
            throw new InvalidDataException("Manifest changed during read");
        return bytes;
    }
    private byte[] ManifestHash() => SHA256.HashData(ManifestBytes());
    private bool Check()
    {
        try
        {
            if (activation is not null)
            {
                var snapshot = activation.Capture();
                using var key = RSA.Create();
                key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(snapshot.RuleTrustPublicKey), out _);
                var package = PortableRulePackage.LoadSignedWithIdentity(snapshot.PackageRoot, key, Convert.FromBase64String(snapshot.RuleTrustSignature));
                if (!string.Equals(package.ManifestSha256, snapshot.Package.ManifestSha256, StringComparison.OrdinalIgnoreCase) || package.Version != snapshot.Authorization.Version)
                    return false;
                if (outbox is not null)
                {
                    var capacity = outbox.GetCapacityAsync().GetAwaiter().GetResult();
                    if (capacity.Pending >= capacity.Limit) return false;
                }
                return true;
            }
            var bytes = ManifestBytes();
            if (!CryptographicOperations.FixedTimeEquals(initialManifestHash, SHA256.HashData(bytes)))
                return false;
            using var json = JsonDocument.Parse(bytes);
            if (!json.RootElement.TryGetProperty("version", out var v) || v.GetString() != version)
                return false;
            _ = trust is null ? PortableRulePackage.Load(root) : trust.Load(root);
            if (outbox is not null)
            {
                var capacity = outbox.GetCapacityAsync().GetAwaiter().GetResult();
                if (capacity.Pending >= capacity.Limit)
                    return false;
            }
            return CryptographicOperations.FixedTimeEquals(initialManifestHash, ManifestHash());
        }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException)) { return false; }
    }
    public async Task<bool> IsReadyAsync()
    {
        Task<bool> task;
        lock (gate)
        {
            if (inFlight is null || (inFlight.IsCompleted && System.Diagnostics.Stopwatch.GetElapsedTime(completedAt) > TimeSpan.FromSeconds(5)))
                inFlight = Task.Run(() => { try { return Check(); } finally { lock (gate) completedAt = System.Diagnostics.Stopwatch.GetTimestamp(); } });
            task = inFlight;
        }
        try
        {
            return await task.WaitAsync(TimeSpan.FromSeconds(3));
        }
        catch (TimeoutException) { return false; }
    }
}
