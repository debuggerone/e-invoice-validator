// Defines a versioned, cross-interface issuance identity and stored response.

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using EInvoice.Validation;

namespace EInvoice.SDK.Persistence;

/// <summary>Exact trusted rules and validator identity used by shared issuance.</summary>
public sealed record SharedIssuanceContext(string RuleVersion, string ManifestSha256, string TrustKeySha256, string EngineIdentity, string SdkIdentity)
{
    /// <summary>Hash of the current authenticated activation authorization, or empty for non-activated rules.</summary>
    public string ActivationAuthorizationSha256 { get; init; } = "";
    /// <summary>Hash of the independently trusted activation public key, or empty for non-activated rules.</summary>
    public string ActivationAuthoritySha256 { get; init; } = "";
    /// <summary>Creates a context from a verified package and its configured trust key; null means trusted-local unsigned rules.</summary>
    public static SharedIssuanceContext Create(LoadedRulePackage package, string version, byte[]? trustKey)
    {
        ArgumentNullException.ThrowIfNull(package);
        if (string.IsNullOrWhiteSpace(version) || !string.Equals(package.Version, version, StringComparison.Ordinal))
            throw new ArgumentException("The selected version must match the verified package.");
        return new(version, package.ManifestSha256, trustKey is null ? "unsigned" : Convert.ToHexString(SHA256.HashData(trustKey)).ToLowerInvariant(),
            ValidationEngineIdentity.Current, typeof(SharedIssuanceContext).Assembly.ManifestModule.ModuleVersionId.ToString("D"));
    }
}

/// <summary>Portable content and CLI diagnostic recorded for both HTTP and CLI replay.</summary>
public sealed record SharedIssuanceArtifact(byte[] Content, string Diagnostic, int ExitCode);

/// <summary>Versioned canonical request and result format backed by the existing durable store.</summary>
public static class SharedIssuanceIdempotency
{
    private const int MaxDiagnostic = 1_000_000;
    private static readonly byte[] Magic = "EIS1"u8.ToArray();

    /// <summary>Hashes length-delimited exact request parts and options; no JSON normalization or business calculation is performed.</summary>
    public static byte[] Fingerprint(SharedIssuanceContext context, string operation, IReadOnlyList<string> options, params byte[][] parts)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(parts);
        if (string.IsNullOrWhiteSpace(operation) || operation.Length > 128 || options.Count > 16 || parts.Length > 8)
            throw new ArgumentException("Invalid shared issuance identity.");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(byte[] bytes)
        {
            Span<byte> size = stackalloc byte[8];
            BinaryPrimitives.WriteInt64BigEndian(size, bytes.LongLength);
            hash.AppendData(size);
            hash.AppendData(bytes);
        }
        void Text(string value)
        {
            if (value is null || value.Length > 4096) throw new ArgumentException("Invalid shared issuance context.");
            Add(Encoding.UTF8.GetBytes(value));
        }
        Text("einvoice-shared-issuance-v1");
        Text(operation);
        Text(context.RuleVersion);
        Text(context.ManifestSha256.ToLowerInvariant());
        Text(context.TrustKeySha256.ToLowerInvariant());
        Text(context.EngineIdentity);
        Text(context.SdkIdentity);
        Text(context.ActivationAuthorizationSha256);
        Text(context.ActivationAuthoritySha256);
        Text(options.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Text(parts.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach (var option in options) Text(option);
        foreach (var part in parts) Add(part ?? throw new ArgumentException("Missing shared request part."));
        return hash.GetHashAndReset();
    }

    /// <summary>Stores successful outputs and complete batch responses; null leaves no record.
    /// The caller must revalidate the captured trust context in checkContext and pin validation to it.</summary>
    public static async Task<(SharedIssuanceArtifact? Artifact, bool Replayed)> ExecuteAsync(FileIssuanceIdempotency store, string key,
        byte[] fingerprint, Func<CancellationToken, Task<SharedIssuanceArtifact?>> issue, Func<CancellationToken, Task> checkContext,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(fingerprint);
        ArgumentNullException.ThrowIfNull(issue);
        ArgumentNullException.ThrowIfNull(checkContext);
        if (fingerprint.Length != 32) throw new ArgumentException("A SHA-256 fingerprint is required.");
        var stored = await store.ExecuteCheckedAsync(key, "shared-issuance-v1", fingerprint, async token =>
        {
            var artifact = await issue(token).ConfigureAwait(false);
            return artifact is null ? null : Encode(artifact, store.MaximumContentBytes);
        }, checkContext, cancellationToken).ConfigureAwait(false);
        return (stored.Content is null ? null : Decode(stored.Content), stored.Replayed);
    }

    private static byte[] Encode(SharedIssuanceArtifact artifact, int maximumContentBytes)
    {
        ArgumentNullException.ThrowIfNull(artifact.Content);
        ArgumentNullException.ThrowIfNull(artifact.Diagnostic);
        var diagnostic = Encoding.UTF8.GetBytes(artifact.Diagnostic);
        if (artifact.ExitCode is not (0 or 2 or 3) || diagnostic.Length > MaxDiagnostic ||
            (long)artifact.Content.Length + diagnostic.Length + 12 > maximumContentBytes)
            throw new InvalidDataException("Shared issuance result exceeds its limits.");
        var bytes = new byte[12 + diagnostic.Length + artifact.Content.Length];
        Magic.CopyTo(bytes, 0);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(4, 4), artifact.ExitCode);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(8, 4), diagnostic.Length);
        diagnostic.CopyTo(bytes, 12);
        artifact.Content.CopyTo(bytes, 12 + diagnostic.Length);
        return bytes;
    }

    private static SharedIssuanceArtifact Decode(byte[] bytes)
    {
        if (bytes.Length < 12 || !bytes.AsSpan(0, 4).SequenceEqual(Magic)) throw new InvalidDataException("Invalid shared issuance result.");
        var exitCode = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(4, 4));
        var length = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(8, 4));
        if (exitCode is not (0 or 2 or 3) || length < 0 || length > MaxDiagnostic || length > bytes.Length - 12)
            throw new InvalidDataException("Invalid shared issuance result.");
        return new(bytes[(12 + length)..], new UTF8Encoding(false, true).GetString(bytes, 12, length), exitCode);
    }
}
