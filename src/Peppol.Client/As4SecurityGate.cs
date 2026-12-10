// Defines and applies security requirements for AS4 processing.

namespace Peppol.Client;

/// <summary>
/// Explicit security capability gate. PQC is an optional future extension,
/// not a replacement for the currently required Peppol AS4 security profile.
/// </summary>
public enum As4SecurityMode
{
    PeppolProfile,
    HybridPostQuantum
}

public interface IAs4SecurityProvider
{
    bool Supports(As4SecurityMode mode);
    Task<byte[]> ProtectAsync(ReadOnlyMemory<byte> message, As4SecurityMode mode,
        CancellationToken cancellationToken = default);
}

public static class As4SecurityGate
{
    public static async Task<byte[]> ProtectAsync(
        IAs4SecurityProvider provider, byte[] message, As4SecurityMode mode,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();
        if (message.Length == 0)
            throw new ArgumentException("Empty message", nameof(message));
        if (!provider.Supports(mode))
            throw new NotSupportedException($"AS4 security mode {mode} is not implemented by the configured provider.");
        var protectedMessage = await provider.ProtectAsync(message, mode, cancellationToken);
        if (protectedMessage is null || protectedMessage.Length == 0)
            throw new InvalidOperationException("Security provider returned no protected message.");
        return protectedMessage;
    }
}
