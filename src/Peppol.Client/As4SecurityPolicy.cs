// Defines required AS4 protection and security policy settings.

namespace Peppol.Client;

/// <summary>
/// Policy boundary for optional hybrid post-quantum protection.
/// Peppol interoperability requires the standard AS4 wire profile unless a
/// separately negotiated extension has been agreed by both endpoints.
/// </summary>
public sealed record As4SecurityPolicy(
    bool AllowHybridPostQuantum = false,
    bool PeerSupportsHybridPostQuantum = false,
    bool RequireHybridPostQuantum = false)
{
    public As4SecurityMode SelectMode()
    {
        if (RequireHybridPostQuantum && (!AllowHybridPostQuantum || !PeerSupportsHybridPostQuantum))
            throw new InvalidOperationException("Required hybrid post-quantum protection is unavailable.");
        return AllowHybridPostQuantum && PeerSupportsHybridPostQuantum
            ? As4SecurityMode.HybridPostQuantum
            : As4SecurityMode.PeppolProfile;
    }
}

public static class As4Protection
{
    /// <summary>Never silently downgrade when the caller requires hybrid PQC.</summary>
    public static Task<byte[]> ProtectAsync(
        IAs4SecurityProvider provider,
        byte[] message,
        As4SecurityPolicy policy,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return As4SecurityGate.ProtectAsync(provider, message, policy.SelectMode(), cancellationToken);
    }
}
